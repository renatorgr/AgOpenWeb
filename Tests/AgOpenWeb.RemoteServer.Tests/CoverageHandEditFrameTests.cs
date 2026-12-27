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
/// The painted area fixed by hand on the page (fork only): the change that can be taken back is in the Status frame's tail
/// (u8 kind, f32 m²), <c>transport.js</c> reads it only when the frame has it, the area panel holds the buttons, and a
/// strip is drawn as wide as the implement, centred on the line between its two ends.
/// </summary>
[TestFixture]
public class CoverageHandEditFrameTests
{
    /// <summary>The Status frame's tail bytes this adds.</summary>
    public const int TailBytes = 1 + 4;

    /// <summary>The bytes of the tail after it: the simulator steered by the real wheels, and what follows.</summary>
    public const int After = SimulatorRealWheelsPageTests.TailBytes + SimulatorRealWheelsPageTests.After;

    private static StatusDto Status(CoverageHandEditDto? edit)
    {
        var settings = Substitute.For<ISettingsService>();
        settings.Settings.Returns(new AppSettings { FieldsDirectory = "" });
        var autoSteer = Substitute.For<IAutoSteerService>();
        autoSteer.LastSteerData.Returns(new SteerModuleData(0, 0, 0, false, false, false, false, 0));
        var persist = Substitute.For<IPersistentStateService>();
        persist.State.Returns(new PersistentAppState());
        var udp = Substitute.For<IUdpCommunicationService>();
        udp.GetLocalIpAddresses().Returns(new[] { "192.168.5.10" });
        return new SceneProjector(new ApplicationState(), Substitute.For<ISectionControlService>(),
            Substitute.For<IToolPositionService>(), new ConfigurationStore(), Substitute.For<ICoverageMapService>(),
            Substitute.For<IJobService>(), Substitute.For<IConfigurationService>(), autoSteer,
            Substitute.For<ISmartWasCalibrationService>(), udp, Substitute.For<INtripProfileService>(),
            Substitute.For<IFieldService>(), settings, Substitute.For<IVehicleProfileService>(), persist)
        { HandEditProvider = () => edit }.BuildStatus();
    }

    [Test]
    public void It_is_in_the_Status_frames_tail_and_the_page_reads_it_only_when_it_is_there()
    {
        byte[] painted = WireCodec.EncodeStatus(Status(new CoverageHandEditDto(1, 3100))),
            erased = WireCodec.EncodeStatus(Status(new CoverageHandEditDto(2, 12.5))),
            none = WireCodec.EncodeStatus(Status(null));
        Assert.Multiple(() =>
        {
            Assert.That(painted.Length, Is.EqualTo(none.Length), "always written");
            Assert.That(painted[..^(TailBytes + After)], Is.EqualTo(none[..^(TailBytes + After)]), "every byte before it as before");
            Assert.That(painted[^(TailBytes + After)], Is.EqualTo(1));
            Assert.That(BitConverter.ToSingle(painted, painted.Length - After - 4), Is.EqualTo(3100f));
            Assert.That(none[^(TailBytes + After)..^After], Is.All.EqualTo(0), "nothing to take back");
            Assert.That(RunTransport(painted), Is.EqualTo("1 3100"));
            Assert.That(RunTransport(erased), Is.EqualTo("2 12.5"));
            Assert.That(RunTransport(none), Is.EqualTo("0 0"));
            Assert.That(RunTransport(painted[..^(TailBytes + After)]), Is.EqualTo("0 0"), "a host from before it");
        });
    }

    [Test]
    public void A_strip_is_as_wide_as_the_implement_centred_on_the_line_between_its_ends()
    {
        var overlays = File.ReadAllText(Path.Combine(WwwRoot(), "js", "overlays.js"));
        var script = new StringBuilder();
        script.AppendLine(Regex.Match(overlays, @"function stripCorners\(.*?\n\}", RegexOptions.Singleline).Value);
        script.AppendLine("""
            const r = p => p ? p.map(c => c.e.toFixed(2) + ',' + c.n.toFixed(2)).join(' ') : 'null';
            process.stdout.write([
              r(stripCorners({ e: 0, n: 0 }, { e: 0, n: 10 }, 4)),
              r(stripCorners({ e: 0, n: 0 }, { e: 30, n: 40 }, 3)),
              r(stripCorners({ e: 5, n: 5 }, { e: 5.1, n: 5 }, 3)),
              r(stripCorners({ e: 0, n: 0 }, { e: 0, n: 10 }, 0)),
            ].join('|'));
            """);
        var said = Node(script.ToString()).Split('|');
        Assert.Multiple(() =>
        {
            Assert.That(said[0], Is.EqualTo("-2.00,0.00 -2.00,10.00 2.00,10.00 2.00,0.00"), "north: 2 m either side");
            Assert.That(said[1], Is.EqualTo("-1.20,0.90 28.80,40.90 31.20,39.10 1.20,-0.90"), "1.5 m square to the line");
            Assert.That(said[2], Is.EqualTo("null"), "the two ends in one place");
            Assert.That(said[3], Is.EqualTo("null"), "no implement width");
        });
    }

    [Test]
    public void The_area_panel_holds_the_buttons_and_they_send_the_three_commands()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        var overlays = File.ReadAllText(Path.Combine(WwwRoot(), "js", "overlays.js"));
        var panel = Regex.Match(html, @"<div id=""area-panel"" data-fx=""fieldTools"">.*?\n      </div>", RegexOptions.Singleline).Value;
        Assert.Multiple(() =>
        {
            foreach (var id in new[] { "ap-strip", "ap-paint", "ap-erase", "ap-undo", "ap-redraw", "ap-close" })
                Assert.That(panel, Does.Contain($"id=\"{id}\""), id + ": in the panel, hidden with Field tools off");
            foreach (var cmd in new[] { "coverage.paint", "coverage.erase", "coverage.undo" })
                Assert.That(overlays, Does.Contain($"transport.send('{cmd}')"), cmd);
            Assert.That(Regex.Match(overlays, @"AP\.erase\.addEventListener.*?\n\}\);", RegexOptions.Singleline).Value,
                Does.Contain("showConfirm("), "an erase is asked first");
        });
    }

    private static string RunTransport(byte[] frame)
    {
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.WebCards));
        var script = new StringBuilder("""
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

            """);
        script.AppendLine(File.ReadAllText(Path.Combine(WwwRoot(), "transport.js")));
        script.AppendLine($$"""
            const deliver = (s, b64) => { const b = Buffer.from(b64, 'base64'); s.onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
            window.RemoteTransport.create({ onStatusBar: s => process.stdout.write(s.handEdit.kind + ' ' + s.handEdit.areaSqM) }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(frame)}}');
            """);
        return Node(script.ToString());
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-handedit-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script);
        try
        {
            var start = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true };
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

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
