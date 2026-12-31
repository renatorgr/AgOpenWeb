// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using AgOpenWeb.IntegrationTests;
using AgOpenWeb.VirtualTerminal;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Tests.Isobus;

/// <summary>
/// The VT cards' link to the bus (a CAN adapter on this device, or a gateway on the network) says in the app's log each
/// time it changes: a bug report of an implement whose screens loaded again and again said nothing of an adapter that
/// came and went (fork #830, #832). Each change once, and 30 a minute at most, so a link coming and going every second
/// does not push the rest of the log out.
/// </summary>
[TestFixture]
public class VirtualTerminalLinkLogTests
{
    private sealed class Lines : ILogger<VirtualTerminalService>
    {
        public readonly ConcurrentQueue<(LogLevel Level, string Text)> All = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> text) =>
            All.Enqueue((level, text(state, e)));
    }

    private string _folder = "";

    [SetUp]
    public void SetUp() => _folder = Directory.CreateTempSubdirectory("vt-link-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, recursive: true);

    [Test]
    public void Each_state_of_the_link_has_its_line()
    {
        Assert.Multiple(() =>
        {
            Assert.That(VirtualTerminalService.LinkLine("connecting", "", "COM4", "", ""),
                Is.EqualTo((LogLevel.Information, "VT link: connecting to the CAN adapter on COM4")));
            Assert.That(VirtualTerminalService.LinkLine("connecting", "The port 'COM4' does not exist.", "COM4", "", ""),
                Is.EqualTo((LogLevel.Warning, "VT link: not connected to the CAN adapter on COM4 (The port 'COM4' does not exist.)")));
            Assert.That(VirtualTerminalService.LinkLine("connected", "", "COM4", "", "COM4 (V1013)"),
                Is.EqualTo((LogLevel.Information, "VT link: connected to the CAN adapter COM4 (V1013)")));
            Assert.That(VirtualTerminalService.LinkLine("connecting", "ReadFailed: the port was closed", "COM4", "", "COM4 (V1013)"),
                Is.EqualTo((LogLevel.Warning, "VT link: not connected to the CAN adapter on COM4 (ReadFailed: the port was closed)")));
            Assert.That(VirtualTerminalService.LinkLine("connected", "", "", "192.168.5.20", "aow-linkd on the HAT"),
                Is.EqualTo((LogLevel.Information, "VT link: connected to the gateway aow-linkd on the HAT at 192.168.5.20")));
            Assert.That(VirtualTerminalService.LinkLine("busy", "AgOpenWeb on TABLET", "", "192.168.5.20", ""),
                Is.EqualTo((LogLevel.Warning, "VT link: the gateway at 192.168.5.20 in use by AgOpenWeb on TABLET")));
            Assert.That(VirtualTerminalService.LinkLine("off", "", "", "", ""), Is.EqualTo((LogLevel.Information, "VT link: off")));
            // The exception's own line says it.
            Assert.That(VirtualTerminalService.LinkLine("failed", "no native library", "COM4", "", ""), Is.Null);
        });
    }

    /// <summary>31 Dec 2026, a tester's Android tablet: the 64-bit app carried the Linux library, and choosing his CAN
    /// adapter closed the whole app, then every start of it, until he deleted it with all its settings.</summary>
    [TestCase("COM4", "")]
    [TestCase("", "192.0.2.1:2323")]
    public void A_native_library_that_cannot_be_loaded_is_said_on_the_card_and_the_app_goes_on(string adapter, string gateway)
    {
        var log = new Lines();
        var settings = new TestSettingsService(_folder);
        settings.Settings.VtAdapter = adapter;
        settings.Settings.VtGateway = gateway;
        var said = new ConcurrentQueue<string>();
        using var service = new VirtualTerminalService(settings, log)
        {
            LoadNativeLibrary = () => throw new DllNotFoundException("isoshim"),
        };
        service.Message += (_, json) => said.Enqueue(json);

        service.Start();

        Assert.That(() => said.Any(m => m.Contains("\"state\":\"failed\"") && m.Contains("isoshim")), Is.True.After(10_000, 20),
            string.Join('\n', said));
        Assert.That(log.All.Any(l => l.Level == LogLevel.Error && l.Text == "VT could not start"), Is.True);
    }

    [Test]
    public void A_change_of_the_link_is_said_once()
    {
        var log = new Lines();
        using var service = new VirtualTerminalService(new TestSettingsService(_folder), log);

        service.SetLink("connected", "", "COM4 (V1013)");
        service.SetLink("connected", "", "COM4 (V1013)");
        service.SetLink("connecting", "ReadFailed: the port was closed", null);
        service.SetLink("connecting", "ReadFailed: the port was closed", null);
        service.SetLink("connected", "", "COM4 (V1013)");

        string[] said = log.All.Select(l => l.Text).ToArray();
        Assert.That(said, Has.Length.EqualTo(3), string.Join('\n', said));
        Assert.That(said[0], Does.StartWith("VT link: connected to"));
        Assert.That(said[1], Does.StartWith("VT link: not connected to").And.EndWith("(ReadFailed: the port was closed)"));
        Assert.That(said[2], Does.StartWith("VT link: connected to"));
    }

    [Test]
    public void A_link_coming_and_going_is_said_30_times_a_minute_and_the_rest_counted()
    {
        var log = new Lines();
        long now = 1_000_000;
        using var service = new VirtualTerminalService(new TestSettingsService(_folder), log) { LinkLogClock = () => now };

        for (int i = 0; i < 25; i++)
        {
            service.SetLink("connected", "", "COM4 (V1013)");
            service.SetLink("connecting", "ReadFailed: the port was closed", null);
            now += 1000;
        }
        Assert.That(log.All, Has.Count.EqualTo(VirtualTerminalService.LinkLinesPerMinute), "50 changes in 25 s");

        now += 60_000;
        service.SetLink("connected", "", "COM4 (V1013)");

        var last = log.All.Skip(VirtualTerminalService.LinkLinesPerMinute).Select(l => l.Text).ToArray();
        Assert.That(last, Has.Length.EqualTo(2), string.Join('\n', last));
        Assert.That(last[0], Is.EqualTo("VT link: 20 more changes of the link not written in the minute before"));
        Assert.That(last[1], Does.StartWith("VT link: connected to"));
    }
}
