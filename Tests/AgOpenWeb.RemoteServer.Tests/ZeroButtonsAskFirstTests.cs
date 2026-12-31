// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using AgOpenWeb.Models.GPS;
using AgOpenWeb.Services.AutoSteer;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// Every button that puts a calibration back to zero asks first, on a click (fork only). In a slope test on 26 Dec 2026 the
/// implement's roll zero was taken twice at a touch in a U-turn, 5 s before its neighbour was ticked as the test asked, and
/// placed the implement 14 cm off for the rest of the day; the tester asked that none can be set by accident. The roll
/// zeros' own tests are <see cref="TractorRollTurnCardTests"/> and <see cref="ImplementRollTurnZeroFrameTests"/>; here are
/// Zero WAS, Remove Offset, GPS Offset Fix's 0 and the steer wizard's two, pressed in node.
/// </summary>
[TestFixture]
public class ZeroButtonsAskFirstTests
{
    private const string Page = """
        const out = [], on = {}, sent = [];
        const node = id => ({ addEventListener: (kind, f) => { (on[id] ??= {})[kind] = f; } });
        const document = { getElementById: node };
        const transport = { send: c => sent.push(c) }, rnSend = c => sent.push(c), cfgSend = (k, v) => sent.push(k + '=' + v);
        const cfgGet = key => key === 'roll.rollZero' ? -2.124 : undefined;
        const tr = (text, v) => text.replace(/\{(\w+)\}/g, (_, k) => v[k]);
        const fmtUnit = (v, u, d) => v.toFixed(d) + ' ' + u;
        let iHoldControl = true, tick = { roll: 5.31 }, yes = null;
        let statusBar = { actualSteerAngle: 3.42, driftEasting: 0.12, driftNorthing: -0.04 };
        let ms = 1e6;   // the page's clock
        const performance = { now: () => ms };
        const showConfirm = (title, text, ok) => { out.push('  ' + title + ' ' + text); yes = ok; };
        const told = () => sent.splice(0).join() || 'nothing';
        // a finger that rests on the button, or scrolls by it: a touch and no click; then a tap, then the question's Confirm
        function press(id, target) {
          yes = null;
          const e = { stopPropagation() {}, target };
          out.push(id);
          if (on[id].pointerdown) on[id].pointerdown(e);
          out.push('  touch: ' + told());
          on[id].click(e);
          out.push('  tap: ' + told());
          if (yes) { yes(); out.push('  confirmed: ' + told()); }
        }

        """;

    [Test]
    public void Zero_WAS_asks_first_with_the_angle_it_takes_as_straight()
    {
        string js = Js("config-panels.js");
        string run = Node(Page + Slice(js, "function askZeroWas(", "\n}\n") + Line(js, "as-zerowas") + """

            press('as-zerowas');
            iHoldControl = false;
            press('as-zerowas');
            process.stdout.write(out.join('\n'));
            """);
        Assert.That(run, Is.EqualTo("""
            as-zerowas
              touch: nothing
              Zero the wheel angle sensor? Only with the front wheels straight ahead: the angle they read now, 3.4°, becomes 0°.
              tap: nothing
              confirmed: autosteer.zeroWas
            as-zerowas
              touch: nothing
              tap: nothing
            """.Replace("\r\n", "\n")));
    }

    [Test]
    public void Remove_Offset_asks_first_with_the_zero_it_would_lose()
    {
        string run = Node(Page + Slice(Js("settings-panels.js"), "document.getElementById('vc-rollremove')", "\n});\n") + """

            press('vc-rollremove');
            process.stdout.write(out.join('\n'));
            """);
        Assert.That(run, Is.EqualTo("""
            vc-rollremove
              touch: nothing
              Remove the tractor's roll zero? The zero goes from -2.12° back to 0°, as if it had never been measured.
              tap: nothing
              confirmed: roll.setZero=1
            """.Replace("\r\n", "\n")));
    }

    [Test]
    public void The_GPS_offsets_0_asks_first_unless_there_is_no_offset_to_lose()
    {
        string js = Js("field-builder.js");
        string run = Node(Page + Slice(js, "document.getElementById('of-z')", "\n});\n") + Slice(js, "function moveInWords(", "\n}\n") + """

            press('of-z');
            statusBar = { driftEasting: 0.001, driftNorthing: 0 };
            press('of-z');
            process.stdout.write(out.join('\n'));
            """);
        Assert.That(run, Is.EqualTo("""
            of-z
              touch: nothing
              Set the GPS offset to 0? The offset now is 0.12 m east, 0.04 m south. At 0 the tractor goes back by that on the map.
              tap: nothing
              confirmed: offset.zero
            of-z
              touch: nothing
              tap: offset.zero
            """.Replace("\r\n", "\n")));
    }

    [Test]
    public void The_steer_wizards_zeros_ask_first_and_its_other_buttons_still_act_at_a_touch()
    {
        string js = Js("wizards.js");
        string run = Node(Page + """
            const _wzStageAt = 0;
            const wzContent = node('wizard'), button = act => ({ closest: () => ({ dataset: { act } }) });

            """ + RollZeros() + Slice(Js("config-panels.js"), "function askZeroWas(", "\n}\n")
            + Slice(js, "const WZ_ASKED = ", "\n});\n") + Slice(js, "wzContent.addEventListener('pointerdown'", "\n});\n") + """

            for (const act of ['ZeroRoll', 'ZeroWas', 'StopTest']) press('wizard', button(act));
            rollZeroSample({ speed: 2, t: ms });
            press('wizard', button('ZeroRoll'));
            ms += 1000;
            iHoldControl = false;
            press('wizard', button('ZeroRoll'));
            process.stdout.write(out.join('\n'));
            """);
        Assert.That(run, Is.EqualTo("""
            wizard
              touch: nothing
              Zero the tractor's roll? Only with the tractor standing still on level ground: the roll it reads now becomes level. The zero goes from -2.12° to about 3.2°.
              tap: nothing
              confirmed: wizard.action|ZeroRoll
            wizard
              touch: nothing
              Zero the wheel angle sensor? Only with the front wheels straight ahead: the angle they read now, 3.4°, becomes 0°.
              tap: nothing
              confirmed: wizard.action|ZeroWas
            wizard
              touch: wizard.action|StopTest
              tap: nothing
            wizard
              touch: nothing
              tap: nothing
            wizard
              touch: nothing
              tap: nothing
            """.Replace("\r\n", "\n")));
    }

    [Test]
    public void The_roll_zeros_are_off_while_the_tractor_moves_and_a_second_after_it_and_say_why()
    {
        // a touch by mistake on the way still opened the question, to be cancelled (a tester, 27 Dec 2026)
        string run = Node(Page + """
            const els = { 'rc-zero': { textContent: 'Zero Roll' }, 'vc-rollzero': { textContent: 'Zero Now' } };
            document.getElementById = id => Object.assign(els[id] ??= {}, node(id));
            let _confirmCb = null;
            const closeDialog = () => out.push('closed'), showToast = text => out.push(text);

            """ + RollZeros() + Line(Js("left-nav.js"), "rc-zero") + """

            const at = (what, speed, wait) => {
              ms += wait;
              rollZeroSample({ speed, t: ms });
              renderRollZeros();
              out.push(what + ': ' + ['rc-zero', 'vc-rollzero'].map(id => els[id].textContent + (els[id].disabled ? ' (off)' : '')).join(', '));
            };
            at('standing', 0, 0);
            at('receiver noise', 0.13, 100);
            at('driving', 2, 100);
            press('rc-zero');
            at('reverse', -1, 5000);
            at('no speed', NaN, 5000);
            at('stopped', 0, 900);
            at('a second later', 0, 100);
            press('rc-zero');
            process.stdout.write(out.join('\n'));
            """);
        Assert.That(run, Is.EqualTo("""
            standing: Zero Roll, Zero Now
            receiver noise: Zero Roll, Zero Now
            driving: Stop to zero the roll (off), Stop to zero the roll (off)
            rc-zero
              touch: nothing
              tap: nothing
            reverse: Stop to zero the roll (off), Stop to zero the roll (off)
            no speed: Stop to zero the roll (off), Stop to zero the roll (off)
            stopped: Stop to zero the roll (off), Stop to zero the roll (off)
            a second later: Zero Roll, Zero Now
            rc-zero
              touch: nothing
              Zero the tractor's roll? Only with the tractor standing still on level ground: the roll it reads now becomes level. The zero goes from -2.12° to about 3.2°.
              tap: nothing
              confirmed: roll.zeroCalibrate
            """.Replace("\r\n", "\n")));
    }

    [Test]
    public void The_roll_zeros_question_closes_as_the_tractor_drives_off_and_no_other_question_does()
    {
        string run = Node(Page + """
            let _confirmCb = null;
            const closeDialog = () => { _confirmCb = null; out.push('closed'); }, showToast = text => out.push(text);

            """ + RollZeros() + """

            document.getElementById = () => ({});
            const drive = (what, speed) => { out.push(what); rollZeroSample({ speed, t: ms += 100 }); renderRollZeros(); };
            const e = { stopPropagation() {} };
            askRollZero(e); _confirmCb = rollZeroAsk;
            drive('standing', 0); drive('driving off', 2); drive('driving on', 2);
            ms += 5000; askRollZero(e); _confirmCb = () => {};
            drive('another question open', 2);
            process.stdout.write(out.filter(l => !l.startsWith(' ')).join('\n') + '\nsent: ' + told());
            """);
        Assert.That(run, Is.EqualTo("""
            standing
            driving off
            closed
            The tractor is moving: the roll zero is not changed
            driving on
            another question open
            sent: nothing
            """.Replace("\r\n", "\n")));
    }

    /// <summary>The unsaved work's question comes from the host at any time: over a roll zero's question, it was closed as
    /// the tractor drove off, and the field's close waited for an answer nobody was asked for (Sourcery on fork #797).</summary>
    [Test]
    public void A_question_another_dialog_takes_the_place_of_is_over()
    {
        string run = Node("""
            const cards = ['dlg-confirm', 'dlg-unsavedcov'].map(id => ({ id, open: false, classList: { toggle(_, on) { this.card.open = on; } } }));
            for (const c of cards) c.classList.card = c;
            const dialogHost = { querySelectorAll: () => cards, classList: { add() {} } };
            const document = { getElementById: () => ({}) }, tr = t => t;
            let _confirmCb = null, _confirmBack = null;

            """ + Slice(Js("dialogs.js"), "function openDialog(", "\n}\n") + Slice(Js("dialogs.js"), "function showConfirm(", "\n}\n") + """

            showConfirm('Zero?', '', () => {}, () => {});
            const asked = !!_confirmCb && !!_confirmBack;
            openDialog('dlg-unsavedcov');
            process.stdout.write([asked, _confirmCb, _confirmBack, cards.filter(c => c.open).map(c => c.id)].join());
            """);
        Assert.That(run, Is.EqualTo("true,,,dlg-unsavedcov"));
    }

    [Test]
    public void The_page_calls_the_tractor_moving_as_the_host_does()
    {
        string still = FormattableString.Invariant(
            $"const ROLL_STILL_KMH = {RollTurnZero.MaxSpeedKmh}, ROLL_STILL_MS = {TractorRollTurnZeroService.LevelRollWindowMs};");
        Assert.That(Js("left-nav.js").Contains(still), Is.True, $"left-nav.js without: {still}");
        // from every Tick, drawn every frame, the wizard's and the implement's with their own cards
        Assert.That(Js("core.js").Contains("rollZeroSample(lastTick);"), Is.True, "core.js: rollZeroSample");
        Assert.That(Js("frame.js").Contains("    renderRollZeros();\n"), Is.True, "frame.js: renderRollZeros");
        Assert.That(Js("wizards.js").Contains("if (el.dataset.act === 'ZeroRoll') rollZeroButton(el, "), Is.True, "wizards.js: rollZeroButton");
        Assert.That(Js("network.js").Contains("rollZeroButton(levelZero, "), Is.True, "network.js: rollZeroButton");
    }

    [Test]
    public void No_button_of_the_page_sends_a_zero_at_a_touch()
    {
        // data-cmd and data-key buttons act on pointerdown (wireCfgControls and the panels' own loops)
        string html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        Assert.That(html, Does.Not.Match("data-(cmd|key)=\"(autosteer\\.zeroWas|offset\\.zero|roll\\.setZero|roll\\.zeroCalibrate|conn\\.implementGpsRollZero)\""));
    }

    // askRollZero and the rule that turns the roll zeros off while the tractor moves
    private static string RollZeros() => Slice(Js("left-nav.js"), "function askRollZero(", "roll zero is not changed'));\n  }\n}\n");

    private static string Js(string file) => File.ReadAllText(Path.Combine(WwwRoot(), "js", file)).Replace("\r\n", "\n");

    private static string Line(string js, string id) =>
        js.Split('\n').Single(l => l.StartsWith($"document.getElementById('{id}').addEventListener("));

    private static string Slice(string text, string start, string end)
    {
        int from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.That(from, Is.GreaterThanOrEqualTo(0), $"no {start}");
        int to = text.IndexOf(end, from, StringComparison.Ordinal);
        Assert.That(to, Is.GreaterThan(from), $"no end of {start}");
        return text[from..(to + end.Length)];
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-zeroasks-" + Guid.NewGuid().ToString("N") + ".js");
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
