// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using AgOpenWeb.IntegrationTests;
using AgOpenWeb.VirtualTerminal;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Tests.Isobus;

/// <summary>
/// The VT cards on a CAN connection on the network that several programs share (Proemion's CANlink protocol): a CANlink,
/// can-tcp-hub, or a steer-ready Teensy with its ISO-Bus hub on, so the terminals and AOG-TaskController can use one
/// connection to the implement bus. Against a pretend CANlink on this computer, with the library the app is built with.
/// </summary>
[TestFixture, NonParallelizable] // the library allows one stack per process
public class VirtualTerminalCanlinkTests
{
    /// <summary>A CANlink on the loopback: gives its name and its bit rate (250 kbit/s), keeps the frames it is sent.</summary>
    private sealed class PretendCanlink : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private volatile Socket? _client;
        public readonly ConcurrentQueue<(uint Id, byte[] Data)> Sent = new();
        public int Port { get; }

        public PretendCanlink()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(async () =>
            {
                try { while (true) Serve(_client = await _listener.AcceptSocketAsync()); }
                catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException) { }
            });
        }

        // 43 length command data.. xor 0D
        private static byte[] Pdu(params byte[] commandAndData)
        {
            byte[] m = [0x43, (byte)commandAndData.Length, .. commandAndData, 0, 0x0D];
            for (int i = 0; i < m.Length - 2; i++) m[^2] ^= m[i];
            return m;
        }

        private void Serve(Socket s)
        {
            var got = new List<byte>();
            var buffer = new byte[4096];
            try
            {
                while (s.Receive(buffer) is > 0 and var n)
                {
                    got.AddRange(buffer.AsSpan(0, n));
                    while (got.Count >= 2 && got.Count >= got[1] + 4)
                    {
                        byte[] body = got.GetRange(2, got[1]).ToArray();
                        got.RemoveRange(0, got[1] + 4);
                        if (body[0] == 0x40) s.Send(Pdu([0x40, .. "Pretend CANlink"u8]));
                        else if (body[0] == 0x56) s.Send(Pdu(0x56, 0x04));
                        else if (body[0] == 0x02)
                            Sent.Enqueue(((uint)(body[1] << 24 | body[2] << 16 | body[3] << 8 | body[4]), body[5..]));
                    }
                }
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
        }

        /// <summary>Its error status: 8 is "bus off".</summary>
        public void Report(byte errors) => _client!.Send(Pdu(0x42, errors, 0));

        public void Dispose()
        {
            _listener.Stop();
            _client?.Dispose();
        }
    }

    private sealed class Lines : ILogger<VirtualTerminalService>
    {
        public readonly ConcurrentQueue<string> All = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> text) =>
            All.Enqueue(text(state, e));
    }

    private string _folder = "";

    [SetUp]
    public void SetUp()
    {
        _folder = Directory.CreateTempSubdirectory("vt-canlink-").FullName;
        try { SharpIsoTerm.Interop.IsoShim.isoshim_version(); }
        catch (DllNotFoundException e) { Assert.Ignore("No native library for this computer: " + e.Message); }
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, recursive: true);

    [Test]
    public void The_terminal_reaches_the_bus_through_a_shared_connection_on_the_network()
    {
        using var canlink = new PretendCanlink();
        string address = $"127.0.0.1:{canlink.Port}";
        var settings = new TestSettingsService(_folder);
        settings.Settings.VtAdapter = "COM4";
        var log = new Lines();
        var link = new ConcurrentQueue<string>();
        using var service = new VirtualTerminalService(settings, log);
        service.Message += (t, json) => { if (t < 0) link.Enqueue(json); };

        service.SetCanlink(" " + address + " ");

        Assert.That(() => link.Any(m => m.Contains("\"state\":\"connected\"")), Is.True.After(10_000, 20), string.Join('\n', link));
        Assert.Multiple(() =>
        {
            Assert.That(settings.Settings.VtCanlink, Is.EqualTo(address));
            Assert.That(settings.Settings.VtAdapter, Is.Empty, "one connection at a time");
            Assert.That(link.Last(), Does.Contain($"\"canlink\":\"{address}\"").And.Contain("Pretend CANlink"));
            Assert.That(log.All, Has.Some.EqualTo($"VT link: 1 terminal started, on the CANlink at {address}"));
            Assert.That(log.All, Has.Some.EqualTo($"VT link: connected to the CANlink at {address} (Pretend CANlink)"));
        });
        // The terminal claims its address on the bus (PGN 60928, as every ISOBUS device does).
        Assert.That(() => canlink.Sent.Any(f => (f.Id >> 16 & 0xFF) == 0xEE && f.Data.Length == 8), Is.True.After(10_000, 20));
    }

    [Test]
    public void What_the_device_says_is_wrong_with_the_bus_is_told_once()
    {
        using var canlink = new PretendCanlink();
        var settings = new TestSettingsService(_folder);
        settings.Settings.VtCanlink = $"127.0.0.1:{canlink.Port}";
        var log = new Lines();
        var link = new ConcurrentQueue<string>();
        using var service = new VirtualTerminalService(settings, log);
        service.Message += (t, json) => { if (t < 0) link.Enqueue(json); };
        service.Start();
        Assert.That(() => link.Any(m => m.Contains("\"state\":\"connected\"")), Is.True.After(10_000, 20), string.Join('\n', link));

        canlink.Report(8);
        canlink.Report(8);
        canlink.Report(0);

        Assert.That(() => log.All.Any(l => l.EndsWith("reports no errors")), Is.True.After(10_000, 20), string.Join('\n', log.All));
        Assert.That(log.All.Count(l => l.EndsWith("reports BusOff")), Is.EqualTo(1));
        Assert.That(link.Any(m => m.Contains("\"bus\":\"BusOff\"")), Is.True);
    }

    [Test]
    public void Another_connection_takes_its_place()
    {
        var settings = new TestSettingsService(_folder);
        using var service = new VirtualTerminalService(settings, new Lines());

        service.SetCanlink("192.0.2.1");
        service.SetAdapter("COM4");
        Assert.That((settings.Settings.VtAdapter, settings.Settings.VtCanlink), Is.EqualTo(("COM4", "")));

        service.SetCanlink("192.0.2.1");
        service.SetGateway("");
        Assert.That((settings.Settings.VtGateway, settings.Settings.VtAdapter, settings.Settings.VtCanlink), Is.EqualTo(("", "", "")));
    }

    [TestCase("192.168.5.126", "192.168.5.126", 30000)]
    [TestCase("192.168.5.126:30002", "192.168.5.126", 30002)]
    [TestCase("tablet:1", "tablet", 1)]
    [TestCase("tablet:70000", "tablet:70000", 30000)]
    [TestCase("tablet:-1", "tablet:-1", 30000)]
    [TestCase("tablet:", "tablet:", 30000)]
    public void An_address_has_its_port_or_the_usual_one(string address, string host, int port) =>
        Assert.That(VirtualTerminalService.HostAndPort(address, 30000), Is.EqualTo((host, port)));
}
