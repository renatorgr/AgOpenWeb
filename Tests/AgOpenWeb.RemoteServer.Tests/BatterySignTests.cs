// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The battery of the device AgOpenWeb runs on, in the status bar (fork only, <c>js/battery-sign.js</c>; an installer
/// asked to see on the main screen whether the tablet is charging, 27 Dec 2026): the Status frame's tail ends with its
/// charge and whether the charger is there (u8, u8), <c>transport.js</c> reads them only when they are there, and the sign
/// is green with a bolt on the charger, red without one and hidden with no battery.
/// </summary>
[TestFixture]
public class BatterySignTests
{
    /// <summary>The Status frame's tail bytes this adds.</summary>
    public const int TailBytes = 1 + 1;

    /// <summary>The tail's bytes after them.</summary>
    public const int After = OwnFirmwareInfoTests.TailBytes + OwnFirmwareInfoTests.After;

    internal static byte[] Frame(BatteryStatus? battery, SteerFirmware? steerFirmware = null, Action<ApplicationState, SceneProjector>? change = null)
    {
        var settings = Substitute.For<ISettingsService>();
        settings.Settings.Returns(new AppSettings { FieldsDirectory = "" });
        var persist = Substitute.For<IPersistentStateService>();
        persist.State.Returns(new PersistentAppState());
        var udp = Substitute.For<IUdpCommunicationService>();
        udp.GetLocalIpAddresses().Returns(new[] { "192.168.5.10" });
        var state = new ApplicationState();
        var projector = new SceneProjector(state, Substitute.For<ISectionControlService>(), Substitute.For<IToolPositionService>(),
            new ConfigurationStore(), Substitute.For<ICoverageMapService>(), Substitute.For<IJobService>(),
            Substitute.For<IConfigurationService>(), Substitute.For<IAutoSteerService>(), Substitute.For<ISmartWasCalibrationService>(), udp,
            Substitute.For<INtripProfileService>(), Substitute.For<IFieldService>(), settings,
            Substitute.For<IVehicleProfileService>(), persist);
        if (battery is { } b) projector.BatteryProvider = () => b;
        if (steerFirmware != null) projector.SteerFirmwareProvider = () => steerFirmware;
        change?.Invoke(state, projector);
        return WireCodec.EncodeStatus(projector.BuildStatus());
    }

    private static BatteryStatus On(double level, bool charger) => new() { IsAvailable = true, Level = level, IsCharging = charger };

    [Test]
    public void It_ends_the_Status_frame_and_the_page_reads_it_only_when_it_is_there()
    {
        byte[] none = Frame(null), charging = Frame(On(0.655, true)), off = Frame(On(0.07, false));
        Assert.Multiple(() =>
        {
            Assert.That(charging[..^(TailBytes + After)], Is.EqualTo(none[..^(TailBytes + After)]), "every byte before it as before");
            Assert.That(RunTransport(none), Is.EqualTo("null"), "a host that reads none");
            Assert.That(RunTransport(Frame(BatteryStatus.Unavailable)), Is.EqualTo("null"), "a desktop with no battery");
            Assert.That(RunTransport(Frame(On(double.NaN, true))), Is.EqualTo("null"), "a charge that is no number");
            Assert.That(RunTransport(charging), Is.EqualTo("""{"percent":66,"onCharger":true}"""));
            Assert.That(RunTransport(off), Is.EqualTo("""{"percent":7,"onCharger":false}"""));
            Assert.That(RunTransport(Frame(On(1.02, true))), Is.EqualTo("""{"percent":100,"onCharger":true}"""), "never over 100");
            Assert.That(RunTransport(off[..^(TailBytes + After)]), Is.EqualTo("null"), "a host from before it");
        });
    }

    [Test]
    public void The_sign_is_red_with_no_charger_and_hidden_with_no_battery()
    {
        string said = Node(Js("battery-sign.js") + """

            const els = {}, el = id => els[id] ??= { hidden: true, textContent: '—', w: '', cls: new Set(),
              setAttribute(k, v) { this[k === 'width' ? 'w' : k] = v; },
              classList: { toggle(c, on) { els[id].cls[on ? 'add' : 'delete'](c); } } };
            globalThis.document = { getElementById: el };
            const look = battery => { renderBatterySign({ battery });
              const s = el('sb-batt'); return s.hidden ? 'hidden' : [el('sb-battpct').textContent, el('sb-battfill').w, ...s.cls].join(' '); };
            process.stdout.write([ look(null), look({ percent: 80, onCharger: true }), look({ percent: 80, onCharger: false }),
              look({ percent: 79, onCharger: false }), look({ percent: 79, onCharger: true }), look(null) ].join('|'));
            """);
        Assert.That(said, Is.EqualTo("hidden|80% 18.4|80% 18.4 nocharger|79% 18.2 nocharger|79% 18.2|hidden"));
    }

    [Test]
    public void It_is_in_the_status_bar_hidden_until_a_battery_is_told_and_drawn_with_it()
    {
        string html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html")), css = File.ReadAllText(Path.Combine(WwwRoot(), "css", "fork-extras.css"));
        Assert.Multiple(() =>
        {
            Assert.That(Regex.IsMatch(html, @"<div id=""sb-batt"" title=""[^""]+"" hidden>.*?id=""sb-battfill"".*?id=""sb-battbolt"".*?id=""sb-battpct"".*?</div>\s*<button id=""sb-fs""", RegexOptions.Singleline),
                Is.True, "just before the full screen button, hidden");
            Assert.That(css, Does.Contain("#sb-batt[hidden] { display: none; }"), "its display would show it with hidden set");
            Assert.That(css, Does.Contain("#sb-batt.nocharger #sb-battbolt { display: none; }"));
            Assert.That(Js("overlays.js"), Does.Contain("  renderBatterySign(s);"));
            Assert.That(html.IndexOf("/js/battery-sign.js", StringComparison.Ordinal),
                Is.InRange(1, html.IndexOf("/js/overlays.js\"></script>", StringComparison.Ordinal)));
        });
    }

    internal static string RunTransport(byte[] frame, string part = "battery")
    {
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.WebCards));
        return Node("""
            const sockets = [];
            globalThis.window = { addEventListener() {} };
            globalThis.document = { hidden: false, addEventListener() {} };
            globalThis.location = { protocol: 'http:', host: 'host', reload() {} };
            globalThis.setInterval = () => 0;
            globalThis.setTimeout = () => 0;
            class FakeSocket {
              constructor() { this.readyState = 0; sockets.push(this); }
              send() {}
              close() {}
            }
            FakeSocket.CONNECTING = 0; FakeSocket.OPEN = 1;
            globalThis.WebSocket = FakeSocket;

            """ + File.ReadAllText(Path.Combine(WwwRoot(), "transport.js")) + $$"""

            const deliver = (s, b64) => { const b = Buffer.from(b64, 'base64'); s.onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
            window.RemoteTransport.create({ onStatusBar: s => process.stdout.write(JSON.stringify(s.{{part}})) }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(frame)}}');
            """);
    }

    internal static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-battery-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script);
        try
        {
            var start = new ProcessStartInfo("node")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            start.ArgumentList.Add(path);
            Process p;
            try { p = Process.Start(start)!; }
            catch (System.ComponentModel.Win32Exception) { Assert.Ignore("node is not installed"); throw; }
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEnd();
            Assert.That(p.WaitForExit(30_000), Is.True, "node did not finish");
            Assert.That(p.ExitCode, Is.Zero, stderr);
            return stdout.Result;
        }
        finally { File.Delete(path); }
    }

    internal static string Js(string file) => File.ReadAllText(Path.Combine(WwwRoot(), "js", file));

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
