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
/// Network IO › Implement GPS › <i>Zero by turning round</i> on the screen (fork only; a tester's seed drill with no level
/// ground, 8 Dec 2026). Where it is (its step, the first way's roll, the seconds to go) ends the Status frame's tail, as
/// a field added to a frame goes last and is read only when the frame has it (the rule of fork #380,
/// <c>FieldCardFrameTests</c>): the ImplementGps block is not grown. <c>transport.js</c> and the card's words
/// (<c>implGpsTurnTexts</c> in <c>js/network.js</c>) are run in node.
/// </summary>
[TestFixture]
public class ImplementRollTurnZeroFrameTests
{
    private static StatusDto Base()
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
            Substitute.For<ISmartWasCalibrationService>(), udp,
            Substitute.For<INtripProfileService>(), Substitute.For<IFieldService>(), settings,
            Substitute.For<IVehicleProfileService>(), persist).BuildStatus();
    }

    private static readonly ImplementGpsDto Heard = new(true, "", "192.168.5.130", "PAOGI", true, 10, 4, 30, 0.8, true, 0,
        10, 3.3, 3.17, false, 0, 0, 0, double.NaN, "", 0, "ImplementGps/ImplementGps_2026-12-08.csv", 400,
        2.5, 0.75, false, 0.13, 3, true);

    private static byte[] Frame(ImplementGpsDto? g) => WireCodec.EncodeStatus(Base() with { ImplementGps = g });

    [Test]
    public void Its_step_first_way_and_seconds_left_are_the_Status_frame_s_last_nine_bytes_and_nothing_else()
    {
        byte[] idle = Frame(Heard), waiting = Frame(Heard with { TurnStep = 2, TurnFirstDeg = 3.31, TurnSecondsLeft = 0 }),
            measuring = Frame(Heard with { TurnStep = 3, TurnFirstDeg = 3.31, TurnSecondsLeft = 6.5 });
        int at = idle.Length - 9;

        Assert.Multiple(() =>
        {
            Assert.That(idle.Length, Is.EqualTo(waiting.Length).And.EqualTo(measuring.Length), "always written");
            Assert.That(idle[..at], Is.EqualTo(measuring[..at]), "every byte before them as before");
            Assert.That(idle[at], Is.EqualTo(0));
            Assert.That(float.IsNaN(BitConverter.ToSingle(idle, at + 1)), Is.True, "no first way yet");
            Assert.That(waiting[at], Is.EqualTo(2));
            Assert.That(BitConverter.ToSingle(waiting, at + 1), Is.EqualTo(3.31f));
            Assert.That(measuring[at], Is.EqualTo(3));
            Assert.That(BitConverter.ToSingle(measuring, at + 5), Is.EqualTo(6.5f));
        });
    }

    [Test]
    public void With_Implement_GPS_off_they_are_written_as_not_started()
    {
        byte[] off = Frame(null);
        int at = off.Length - 9;
        Assert.Multiple(() =>
        {
            Assert.That(off[at], Is.EqualTo(0));
            Assert.That(float.IsNaN(BitConverter.ToSingle(off, at + 1)), Is.True);
            Assert.That(BitConverter.ToSingle(off, at + 5), Is.EqualTo(0));
        });
    }

    [Test]
    public void The_page_reads_them_when_the_frame_has_them_and_goes_on_without_them_from_an_older_host()
    {
        byte[] frame = Frame(Heard with { TurnStep = 3, TurnFirstDeg = 3.31, TurnSecondsLeft = 6.5 });
        Assert.Multiple(() =>
        {
            Assert.That(RunTransport(frame), Is.EqualTo("step=3 first=3.31 left=6.5 roll=3.30|"));
            Assert.That(RunTransport(frame[..^9]), Is.EqualTo("step=0 first=NaN left=0 roll=3.30|"),
                "a host from before them: not started, and the rest of the frame read as before");
            Assert.That(RunTransport(Frame(null)), Is.EqualTo("off|"), "Implement GPS off: nothing to put them on");
        });
    }

    [Test]
    public void The_card_says_what_to_do_at_each_step()
    {
        string said = RunTexts("""
            for (const g of [{ turnStep: 0 }, { turnStep: 1, turnLeft: 7.2 }, { turnStep: 2, turnFirst: 3.314 },
                             { turnStep: 3, turnLeft: 0.4, turnFirst: 3.314 }]) {
              const t = implGpsTurnTexts(g);
              out(t.button + ' / ' + t.hint + '|');
            }
            """);
        var lines = said.Split('|', StringSplitOptions.RemoveEmptyEntries);
        Assert.Multiple(() =>
        {
            Assert.That(lines, Has.Length.EqualTo(4));
            Assert.That(lines[0], Does.StartWith("Zero by turning round / No level ground"));
            Assert.That(lines[1], Does.StartWith("Measuring the first way… 8 s / Keep still"));
            Assert.That(lines[2], Does.StartWith("Turned round: measure the second way / First way: roll 3.31° as sent. Turn round"));
            Assert.That(lines[3], Does.StartWith("Measuring the second way… 1 s / Keep still. First way: roll 3.31°"));
        });
    }

    [Test]
    public void The_button_starts_then_measures_the_second_way_and_the_host_takes_the_command()
    {
        var network = File.ReadAllText(Path.Combine(WwwRoot(), "js", "network.js")).Replace("\r\n", "\n");
        var wiring = File.ReadAllText(Path.Combine(WwwRoot(), "..", "..", "AgOpenWeb.RemoteWiring", "RemoteServerWiring.cs"));
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        Assert.Multiple(() =>
        {
            Assert.That(Regex.IsMatch(network,
                @"if \(g\.turnStep === 0\) transport\.send\('implGps\.rollZeroTurn\|start'\);\n\s*else if \(g\.turnStep === 2\) transport\.send\('implGps\.rollZeroTurn\|second'\);"),
                Is.True, "one button: start, then the second way once turned round; nothing while measuring");
            Assert.That(network, Does.Contain("transport.send('implGps.rollZeroTurn|cancel')"));
            Assert.That(wiring, Does.Contain("case \"implGps.rollZeroTurn\": implementGps.RollZeroTurn(arg); return;"));
            Assert.That(html, Does.Contain("id=\"nio-impl-turn\"").And.Contain("id=\"nio-impl-turnstop\""));
        });
    }

    // transport.js in node: a Hello, then the Status frame; prints the implement's turn-round fields and its raw roll.
    private static string RunTransport(byte[] status)
    {
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.WebCards));
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "transport.js"));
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
        script.AppendLine(js);
        script.AppendLine($$"""
            const out = v => process.stdout.write(String(v));
            const deliver = (s, b64) => { const b = Buffer.from(b64, 'base64'); s.onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
            window.RemoteTransport.create({
              onStatusBar: s => { const g = s.implementGps; out(g ? 'step=' + g.turnStep + ' first=' + (Number.isNaN(g.turnFirst) ? 'NaN' : g.turnFirst.toFixed(2))
                + ' left=' + g.turnLeft + ' roll=' + g.rollRaw.toFixed(2) + '|' : 'off|'); },
            }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(status)}}');
            """);
        return Node(script.ToString());
    }

    // implGpsTurnTexts from js/network.js in node, tr() filling in the values as i18n.js does in English.
    private static string RunTexts(string body)
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "network.js"));
        int fn = js.IndexOf("function implGpsTurnTexts(g)", StringComparison.Ordinal);
        Assert.That(fn, Is.GreaterThanOrEqualTo(0), "network.js has no implGpsTurnTexts");
        int i = js.IndexOf('{', fn), depth = 0;
        for (; i < js.Length; i++)
        {
            if (js[i] == '{') depth++;
            else if (js[i] == '}' && --depth == 0) break;
        }
        var script = new StringBuilder("""
            const tr = (s, v) => v ? s.replace(/\{(\w+)\}/g, (_, k) => String(v[k])) : s;
            const out = v => process.stdout.write(String(v));

            """);
        script.AppendLine(js[fn..(i + 1)]);
        script.AppendLine(body);
        return Node(script.ToString());
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-implturn-" + Guid.NewGuid().ToString("N") + ".js");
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
