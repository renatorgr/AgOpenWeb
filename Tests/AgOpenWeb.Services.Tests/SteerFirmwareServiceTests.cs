// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.Models;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Network;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// Which firmware the steer module has, asked of its own web page (fork only): asked when it is heard, after a silence and at
/// another address; another firmware only after three tries with no answer; nothing known with no module, and a module on
/// this computer never asked.
/// </summary>
[TestFixture]
public class SteerFirmwareServiceTests
{
    private static readonly SteerFirmware Newer = new(SteerFirmwareSides.Taken, "v4.5_AiO_WEB 4.5, 23 Dec 2026");
    private static readonly SteerFirmware Older = new(SteerFirmwareSides.TooOld, "v4.5_AiO_WEB 4.5, 3 Nov 2026");

    private IUdpCommunicationService _udp = null!;
    private HostLoop _loop = null!;
    private SteerFirmwareService _service = null!;
    private readonly List<string> _asked = new();
    private Func<SteerFirmware?> _answer = null!;
    private double _now;

    // The host loop: an answer is posted to it from the thread pool, and taken as the test waits for it.
    private sealed class HostLoop : IUiDispatcher
    {
        private readonly SemaphoreSlim _posted = new(0);
        private Action? _action;
        public bool CheckAccess() => true;
        public void Post(Action action, UiDispatcherPriority priority = UiDispatcherPriority.Default) { _action = action; _posted.Release(); }
        public Task InvokeAsync(Action action, UiDispatcherPriority priority = UiDispatcherPriority.Default) { action(); return Task.CompletedTask; }
        public void TakeAnswer()
        {
            Assert.That(_posted.Wait(10_000), Is.True, "no answer posted");
            _action!();
        }
        public bool IsEmpty => _posted.CurrentCount == 0;
    }

    [SetUp]
    public void SetUp()
    {
        _udp = Substitute.For<IUdpCommunicationService>();
        _loop = new HostLoop();
        _asked.Clear();
        _answer = () => Newer;
        _now = 1000;
        _service = new SteerFirmwareService(_udp, Substitute.For<IUiTimerFactory>(), _loop, NullLogger<SteerFirmwareService>.Instance)
        {
            Ask = (address, _) => { _asked.Add(address); return Task.FromResult(_answer()); },
            Now = () => _now,
        };
        Heard("192.168.5.126");
    }

    private void Heard(string? address)
    {
        _udp.GetModuleIpAddress(ModuleType.AutoSteer).Returns(address);
        _udp.IsModuleHelloOk(ModuleType.AutoSteer).Returns(address != null);
    }

    // Looks once a second for a while, taking each answer as it comes.
    private void Look(double seconds)
    {
        for (double end = _now + seconds; _now < end; _now++)
        {
            int before = _asked.Count;
            _service.Look();
            // The asking runs on the thread pool: the clock stands still until its answer is here.
            if (_service.IsAsking) _loop.TakeAnswer();
            Assert.That(_asked.Count - before, Is.LessThan(2));
        }
    }

    [Test]
    public void A_firmware_that_takes_them_is_asked_once_and_again_after_a_silence_or_at_another_address()
    {
        Look(300);
        Assert.That((_service.View, _asked.Count), Is.EqualTo((Newer, 1)));

        Heard(null);
        Look(5);
        Assert.That(_service.View, Is.EqualTo(Newer), "kept through a short silence");
        _answer = () => Older; // it was updated, or put back
        Heard("192.168.5.126");
        Look(1);
        Assert.That((_service.View, _asked.Count), Is.EqualTo((Older, 2)));

        _answer = () => Newer;
        Heard("192.168.5.127");
        Look(1);
        Assert.That((_service.View, _asked[^1]), Is.EqualTo((Newer, "192.168.5.127")));
    }

    [Test]
    public void No_answer_is_another_firmware_only_after_three_tries_and_it_is_asked_again()
    {
        _answer = () => null;
        Look(SteerFirmwareService.RetrySeconds * 2);
        Assert.That((_service.View, _asked.Count), Is.EqualTo((SteerFirmware.Unknown, 2)), "it may still be starting");
        Look(2);
        Assert.That((_service.View, _asked.Count), Is.EqualTo((SteerFirmware.Another, 3)));

        _answer = () => Newer;
        Look(SteerFirmwareService.AgainSeconds + 2);
        Assert.That((_service.View, _asked.Count), Is.EqualTo((Newer, 4)));
    }

    [Test]
    public void With_no_module_nothing_is_known_and_none_on_this_computer_is_asked()
    {
        _answer = () => Older;
        Look(2);
        Heard(null);
        Look(SteerFirmwareService.ForgetSeconds + 2);
        Assert.That(_service.View, Is.EqualTo(SteerFirmware.Unknown));

        int asked = _asked.Count;
        Heard("127.0.0.1");
        Look(20);
        Assert.That((_service.View, _asked.Count), Is.EqualTo((SteerFirmware.Unknown, asked)));
    }

    [Test]
    public void An_answer_of_the_board_before_or_after_the_stop_is_dropped()
    {
        _answer = () => Older;
        _service.Look();
        Heard("192.168.5.127");
        _service.Look(); // the first one's answer still on its way
        _loop.TakeAnswer();
        Assert.That(_service.View, Is.EqualTo(SteerFirmware.Unknown), "another board's");
        _service.Look();
        _service.Stop();
        _loop.TakeAnswer();
        Assert.That(_service.View, Is.EqualTo(SteerFirmware.Unknown), "the backend stopped");
        Assert.That(_loop.IsEmpty, Is.True);
    }

    private const string Status = """{"fw":"v4.5_AiO_WEB 4.5","built":"Dec 23 2026 05:56:25"}""";

    [Test]
    public async Task It_is_read_from_the_boards_page_or_through_its_Wi_Fi_add_on()
    {
        Assert.That(await AskAPage(("/api/status", Status)), Is.EqualTo(Newer));
        Assert.That(await AskAPage(("/api/teensy", $$$"""{"ago":0.4,"s":{{{Status}}}}""")), Is.EqualTo(Newer));
        Assert.That(await AskAPage(), Is.EqualTo(SteerFirmware.Another), "a page of its own, and neither of the two");
    }

    [Test]
    public async Task A_board_with_no_web_page_gives_no_answer()
    {
        var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        int port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        Assert.That(await SteerFirmwareService.AskAsync("127.0.0.1", port, CancellationToken.None), Is.Null);
    }

    // A module's web page on a port of its own: the paths it has, 404 for any other.
    private static async Task<SteerFirmware?> AskAPage(params (string Path, string Answer)[] pages)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var serving = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    await using var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                    string path = (await reader.ReadLineAsync() ?? "").Split(' ')[1];
                    while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }
                    string? body = Array.Find(pages, p => p.Path == path).Answer;
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(body == null ? "404 Not Found" : "200 OK")}\r\n"
                        + $"Content-Length: {(body ?? "").Length}\r\nConnection: close\r\n\r\n{body}"));
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or OperationCanceledException) { }
        });
        try { return await SteerFirmwareService.AskAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, CancellationToken.None); }
        finally { listener.Stop(); await serving; }
    }
}
