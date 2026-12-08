// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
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
/// <c>FieldCardFrameTests</c>): the ImplementGps block is not grown. <c>transport.js</c>, the card's words
/// (<c>implGpsTurnTexts</c> in <c>js/network.js</c>), the card drawn (<c>renderImplementGps</c>) and its two buttons
/// pressed are run in node.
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

    // what the frame's tail has after them: where the sections are placed (u8, f32; ImplementSectionsFrameTests)
    private const int After = 5;

    [Test]
    public void Its_step_first_way_and_seconds_left_are_nine_bytes_of_the_Status_frame_s_tail_and_nothing_else()
    {
        byte[] idle = Frame(Heard), waiting = Frame(Heard with { TurnStep = 2, TurnFirstDeg = 3.31, TurnSecondsLeft = 0 }),
            measuring = Frame(Heard with { TurnStep = 3, TurnFirstDeg = 3.31, TurnSecondsLeft = 6.5 });
        int at = idle.Length - 9 - After;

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
        int at = off.Length - 9 - After;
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
            Assert.That(RunTransport(frame[..^(9 + After)]), Is.EqualTo("step=0 first=NaN left=0 roll=3.30|"),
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
    public void The_card_shows_each_step_on_its_buttons_and_hint()
    {
        // renderImplementGps itself (Sourcery on fork #651: the words were tested, not what the card does with them)
        string shown = RunNetwork("""
            const show = () => {
              const b = el('nio-impl-turn'), c = el('nio-impl-turnstop'), level = el('nio-impl-zero');
              out(b.textContent + ' / ' + (b.classList.contains('disabled') ? 'disabled' : 'enabled')
                + ' / Cancel ' + (c.hidden ? 'hidden' : 'shown' + (c.classList.contains('disabled') ? ', disabled' : ''))
                + ' / level ' + (level.classList.contains('disabled') ? 'disabled' : 'enabled')
                + ' / ' + el('nio-impl-turnhint').textContent + '|');
            };
            const g = step => ({ implementGps: { listening: true, heard: false, turnStep: step, turnLeft: 7.2, turnFirst: 3.314,
              rollZero: 0.13, lineWould: 0 } });
            for (const step of [0, 1, 2, 3]) { renderImplementGps(g(step)); show(); }
            iHoldControl = false;   // a screen that only looks
            renderImplementGps(g(2)); show();
            """);
        var lines = shown.Split('|', StringSplitOptions.RemoveEmptyEntries);
        Assert.Multiple(() =>
        {
            Assert.That(lines, Has.Length.EqualTo(5));
            Assert.That(lines[0], Does.StartWith("Zero by turning round / enabled / Cancel hidden / level enabled / No level ground"));
            // the level-ground zero waits while it is under way: its end puts its own zero over it (Sourcery on fork #651)
            Assert.That(lines[1], Does.StartWith("Measuring the first way… 8 s / disabled / Cancel shown / level disabled / Keep still"));
            Assert.That(lines[2], Does.StartWith("Turned round: measure the second way / enabled / Cancel shown / level disabled / First way: roll 3.31° as sent."));
            Assert.That(lines[3], Does.StartWith("Measuring the second way… 8 s / disabled / Cancel shown / level disabled / Keep still. First way: roll 3.31°"));
            Assert.That(lines[4], Does.StartWith("Turned round: measure the second way / disabled / Cancel shown, disabled / level disabled /"));
        });
    }

    [Test]
    public void The_button_starts_then_measures_the_second_way()
    {
        // the handlers network.js puts on the two buttons, pressed (Sourcery on fork #651: a pattern in the file was tested);
        // what the host does with the commands goes through the wiring's door in ImplementRollTurnZeroServiceTests
        string sent = RunNetwork("""
            const press = id => el(id).listeners.pointerdown.forEach(f => f({ stopPropagation() {} }));
            const tell = what => { out(what + ': ' + (sent.join(',') || 'nothing') + '\n'); sent.length = 0; };
            for (const step of [0, 1, 2, 3]) { statusBar = { implementGps: { turnStep: step } }; press('nio-impl-turn'); tell('step ' + step); }
            press('nio-impl-turnstop'); tell('Cancel');
            for (const step of [2, 0]) { statusBar = { implementGps: { turnStep: step, rollRaw: 1.234 } }; press('nio-impl-zero'); tell('level, step ' + step); }
            statusBar = { implementGps: null }; press('nio-impl-turn'); tell('Implement GPS off');
            iHoldControl = false;
            for (const step of [0, 2]) { statusBar = { implementGps: { turnStep: step } }; press('nio-impl-turn'); tell('looking, step ' + step); }
            press('nio-impl-turnstop'); tell('looking, Cancel');
            """);
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        Assert.Multiple(() =>
        {
            Assert.That(sent.Split('\n', StringSplitOptions.RemoveEmptyEntries), Is.EqualTo(new[]
            {
                "step 0: implGps.rollZeroTurn|start",
                "step 1: nothing",                                // measuring the first way
                "step 2: implGps.rollZeroTurn|second",            // turned round
                "step 3: nothing",                                // measuring the second way
                "Cancel: implGps.rollZeroTurn|cancel",
                "level, step 2: nothing",                         // the zero on level ground waits while it is under way
                "level, step 0: config.set|conn.implementGpsRollZero:1.23",
                "Implement GPS off: nothing",
                "looking, step 0: nothing",                       // a screen without control sends nothing
                "looking, step 2: nothing",
                "looking, Cancel: nothing",
            }).AsCollection);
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

    // The whole js/network.js in node on a stub page: every element asked for by its id is made the first time (its
    // listeners kept, to be pressed), the screen holds control, sent commands are kept in sent; then body.
    private static string RunNetwork(string body)
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "network.js"));
        var script = new StringBuilder("""
            const els = {};
            const el = id => els[id] ??= { id, textContent: '', value: '', checked: false, hidden: false, style: {}, dataset: {},
              classList: { s: new Set(), toggle(c, on) { (on ?? !this.s.has(c)) ? this.s.add(c) : this.s.delete(c); },
                add(c) { this.s.add(c); }, remove(c) { this.s.delete(c); }, contains(c) { return this.s.has(c); } },
              listeners: {}, addEventListener(t, f) { (this.listeners[t] ??= []).push(f); },
              querySelector(q) { return el(id + ' ' + q); }, querySelectorAll() { return []; }, appendChild() {}, replaceChildren() {},
              setAttribute() {}, removeAttribute() {}, getAttribute() { return null; }, closest() { return null; }, focus() {}, blur() {} };
            globalThis.document = { getElementById: el, querySelector: q => el(q), querySelectorAll: () => [], addEventListener() {},
              createElement: t => el('new ' + t + Math.random()), activeElement: null, body: el('body') };
            globalThis.window = globalThis;
            globalThis.setInterval = () => 0;
            globalThis.setTimeout = () => 0;
            const tr = (s, v) => v ? s.replace(/\{(\w+)\}/g, (_, k) => String(v[k])) : s;
            const out = v => process.stdout.write(String(v));
            const sent = [];
            const transport = { send: m => sent.push(m) };
            const cfgSend = (key, v) => sent.push('config.set|' + key + ':' + v);
            let iHoldControl = true, statusBar = null;

            """);
        script.AppendLine(js);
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
