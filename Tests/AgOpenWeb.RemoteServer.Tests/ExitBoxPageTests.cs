// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The app's own window closing on Windows (fork only): the box on the page with Exit, Switch Off the Computer and Cancel,
/// the count once the power is gone, and App Settings › This Computer. The page's <c>js/exit-box.js</c> runs in node over
/// stand-in elements made from the box in <c>index.html</c>; the window's steps are held by <c>WindowExitTests</c> and
/// <c>PowerGoneTests</c>, and its side that needs Windows by its source.
/// </summary>
[TestFixture]
public class ExitBoxPageTests
{
    [Test]
    public void Each_step_has_its_buttons_and_the_window_knows_them_all()
    {
        var steps = BoxSteps();
        Assert.Multiple(() =>
        {
            Assert.That(steps.Select(s => $"{s.Name}: {string.Join(' ', s.Buttons)}"), Is.EqualTo(new[]
            {
                "ask: exit|close exit|canoff exit|cancel",
                "sure: exit|back exit|off",
                "power: exit|keep",
                "saving: ",
            }), "from the bottom, Back lies where Switch Off the Computer was pressed, and Switch Off where Cancel was");
            var window = File.ReadAllText(Path.Combine(RepoRoot(), "Shared", "AgOpenWeb.Services", "Exit", "WindowExit.cs"));
            foreach (var send in steps.SelectMany(s => s.Buttons).Append("exit|shown"))
                Assert.That(window, Does.Contain($"case \"{send}\""), send);
        });
    }

    [Test]
    public void The_box_shows_what_the_window_says_and_sends_what_is_pressed()
    {
        Assert.That(Run("""
            say('exit|ask');        log();
            wait(700); tap('exit|canoff'); log();
            say('exit|confirm');    log();
            wait(700); tap('exit|back');   log();
            say('exit|ask');        log();
            wait(700); tap('exit|close');  log();
            say('exit|saving');     log(); text(el['xb-saving'].textContent);
            say('exit|saving|off');        text(el['xb-saving'].textContent);
            say('exit|gone');       log();
            """), Is.EqualTo(new[]
        {
            "ask [exit|shown]", "ask [exit|canoff]", "sure []", "sure [exit|back]", "ask [exit|shown]", "ask [exit|close]",
            "saving []", "The computer stays on.", "Then this computer switches off.", "hidden []",
        }));
    }

    [Test]
    public void A_second_tap_and_a_finger_that_slides_off_press_nothing()
    {
        Assert.That(Run("""
            say('exit|ask'); sent.length = 0;
            wait(699); tap('exit|canoff');                  log('meant for what was under the box');
            wait(1);
            down('exit|cancel'); wait(50); up('exit|close'); click('exit|close'); log('pressed on one, let go on another');
            down('exit|cancel'); up(null);                  log('let go off every button');
            click('exit|close');                            log('no press on it');
            down('exit|close'); cancelled(); up('exit|close'); click('exit|close'); log('the system took the touch');
            down('exit|close', { button: 2 }); up('exit|close'); click('exit|close'); log('the right button');
            down('exit|close', { pointerType: 'pen', button: 5 }); up('exit|close'); log("the pen's eraser");
            tap('exit|canoff');                             log('a tap');
            say('exit|confirm');
            wait(300); tap('exit|off');                     log('the double tap, on the next box');
            down('exit|off'); wait(700); up('exit|off'); click('exit|off'); log('held since before');
            tap('exit|off');                                log('a tap on it');
            """), Is.EqualTo(new[]
        {
            "meant for what was under the box ask []", "pressed on one, let go on another ask []",
            "let go off every button ask []", "no press on it ask []",
            "the system took the touch ask []", "the right button ask []", "the pen's eraser ask []", "a tap ask [exit|canoff]",
            "the double tap, on the next box sure []", "held since before sure []", "a tap on it sure [exit|off]",
        }));
    }

    // Panasonic FZ-G1, 27 Dec 2026 (fork issue #805): none of the three buttons did anything. A press that moved a few
    // millimetres made no click (the browser took it for a drag), and a press not "primary" was refused: in Chromium on
    // Windows a pen pointer kept from an earlier press makes every later pen press not primary.
    [Test]
    public void A_press_is_answered_on_its_release_by_finger_pen_or_mouse_with_or_without_a_click()
    {
        Assert.That(Run("""
            const again = () => { say('exit|ask'); sent.length = 0; };
            again(); wait(700);
            down('exit|cancel'); up('exit|cancel');                         log('a finger whose press made no click');
            again();
            down('exit|cancel', { pointerType: 'pen', isPrimary: false }); up('exit|cancel', { pointerType: 'pen' });
            log('a pen press that is not primary');
            again();
            down('exit|cancel', { pointerType: 'pen' }); wait(1500); up('exit|cancel', { pointerType: 'pen' });
            log('a pen held a while');
            again();
            down('exit|cancel', { isPrimary: false, pointerId: 7 }); up('exit|cancel', { pointerId: 7 });
            log('a finger with a hand resting on the screen');
            again();
            down('exit|cancel', { pointerType: 'mouse' }); click('exit|cancel'); log('a click, its release never seen');
            again();
            tap('exit|cancel'); click('exit|cancel');                       log('a tap and its click: one answer');
            """), Is.EqualTo(new[]
        {
            "a finger whose press made no click ask [exit|cancel]", "a pen press that is not primary ask [exit|cancel]",
            "a pen held a while ask [exit|cancel]", "a finger with a hand resting on the screen ask [exit|cancel]",
            "a click, its release never seen ask [exit|cancel]", "a tap and its click: one answer ask [exit|cancel]",
        }));
    }

    [Test]
    public void The_first_pointer_on_a_button_decides_until_it_has_been_held_3_s()
    {
        Assert.That(Run("""
            say('exit|ask'); sent.length = 0;
            wait(700);
            down('exit|close');
            down('exit|cancel', { pointerId: 2 }); up('exit|cancel', { pointerId: 2 }); log('a second finger on Cancel');
            up('exit|close');                                                 log('the first one let go on Exit');
            say('exit|gone'); say('exit|ask'); sent.length = 0; wait(700);
            down('exit|close'); wait(3000);
            down('exit|cancel', { pointerId: 2 }); up('exit|cancel', { pointerId: 2 }); log('Exit held 3 s, its release lost');
            """), Is.EqualTo(new[]
        {
            "a second finger on Cancel ask []", "the first one let go on Exit ask [exit|close]",
            "Exit held 3 s, its release lost ask [exit|cancel]",
        }));
    }

    [Test]
    public void Each_answer_and_each_press_not_taken_says_so_in_the_log()
    {
        Assert.That(Run("""
            say('exit|ask'); notes.length = 0;
            tap('exit|close'); logged();
            wait(700);
            down('exit|close', { pointerType: 'pen' }); up(null, { pointerType: 'pen' }); logged();
            down('exit|close', { pointerType: 'mouse', button: 2 }); logged();
            down('exit|canoff'); cancelled(); logged();
            down('exit|close', { pointerType: 'pen', isPrimary: false }); up('exit|close', { pointerType: 'pen' }); logged();
            """), Is.EqualTo(new[]
        {
            "diag.page|exit box: Exit: pressed too soon after the box changed (touch)",
            "diag.page|exit box: Exit: let go off the button (pen)",
            "diag.page|exit box: Exit: not the main button (mouse)",
            "diag.page|exit box: Switch Off the Computer: the system took the press (touch)",
            "diag.page|exit box: Exit pressed (pen)",
        }), "the release's own pointer is named: a pen's release does not say whether its press was primary");
    }

    [Test]
    public void The_buttons_take_no_drag_and_a_long_press_opens_no_menu()
    {
        var css = File.ReadAllText(Path.Combine(WwwRoot(), "css", "fork-extras.css"));
        var rule = Regex.Match(css, @"\n\.xb-btn \{[^}]*\}").Value;
        Assert.Multiple(() =>
        {
            Assert.That(rule, Does.Contain("touch-action: none"), "a press that moves a little is not taken for a drag");
            Assert.That(Run("""
                let kept = false;
                el.exitbox.fire('contextmenu', { preventDefault() { kept = true; } });
                text(kept ? 'no menu' : 'menu');
                """), Is.EqualTo(new[] { "no menu" }));
        });
    }

    [Test]
    public void Escape_is_Cancel_and_no_other_key_does_anything()
    {
        Assert.That(Run("""
            log(key('Escape'));                             // no box: the page's own
            say('exit|ask'); sent.length = 0;
            log(key('Enter')); log(key(' ')); log(key('Escape', { repeat: true })); log(key('Escape'));
            say('exit|confirm');
            log(key('Enter')); log(key('Escape'));
            say('exit|power|60'); sent.length = 0;
            log(key('Enter')); log(key('Escape'));
            """), Is.EqualTo(new[]
        {
            "for the page hidden []",
            "kept ask []", "kept ask []", "kept ask []", "kept ask [exit|cancel]",
            "kept sure []", "kept sure [exit|cancel]",
            "kept power []", "kept power []",
        }));
    }

    [Test]
    public void Why_the_computer_can_not_be_switched_off_is_said_on_the_button_and_goes_with_the_next_box()
    {
        Assert.That(Run("""
            const note = () => text(el['xb-off'].textContent + (el['xb-off'].classes.has('warn') ? ' !' : ''));
            say('exit|ask'); note();
            say('exit|blocked|autosteer'); note();
            say('exit|blocked|moving'); note();
            sent.length = 0; tap('exit|canoff');            log('pressed at once');
            wait(700); tap('exit|canoff');                  log('pressed later');
            say('exit|gone'); say('exit|ask'); note();
            """), Is.EqualTo(new[]
        {
            "AgOpenWeb saves and closes first", "Switch AutoSteer off first !", "Stop the tractor first !",
            "pressed at once ask []", "pressed later ask [exit|canoff]", "AgOpenWeb saves and closes first",
        }));
    }

    [Test]
    public void The_count_is_answered_only_while_it_is_in_sight_and_sounds_once()
    {
        Assert.That(Run("""
            say('exit|power|60'); text(el['xb-left'].textContent);
            log(); say('exit|power|59'); log();
            visible(false); say('exit|power|58'); log('behind the taskbar'); say('exit|power|58'); log('and still');
            visible(true); log('back');
            visible(false); visible(true); log('nothing new to say');
            text(sounds.join());
            wait(700); tap('exit|keep'); log();
            say('exit|gone'); visible(false); visible(true); log();
            """), Is.EqualTo(new[]
        {
            "60 s", "power [exit|shown]", "power [exit|shown]", "behind the taskbar power []", "and still power []",
            "back power [exit|shown]", "nothing new to say power []", "0", "power [exit|keep]", "hidden []",
        }));
    }

    [Test]
    public void The_power_setting_shows_what_the_window_kept_and_only_where_it_answers()
    {
        const string power = "const p = () => text((el['as-power'].hidden ? 'hidden' : el['as-power-btn'].classes.has('active') ? 'on' : 'off'));";
        Assert.Multiple(() =>
        {
            Assert.That(Run(power + """
                text(atLoad); p();
                say('poweroff|0'); p();
                el['as-power-btn'].fire('pointerdown'); p(); log();
                say('poweroff|1'); p();
                el['as-power-btn'].fire('pointerdown'); say('poweroff|1'); p(); log();   // the disk refused it: still on
                say('fullscreen|0'); p();
                """), Is.EqualTo(new[] { "poweroff|state", "hidden", "off", "off", "hidden [poweroff|1]", "on", "on",
                    "hidden [poweroff|0]", "on" }));
            Assert.That(Run(power + "text(atLoad + '-'); p();", browser: true), Is.EqualTo(new[] { "-", "hidden" }), "a browser");
            Assert.That(Index(), Does.Contain("<div id=\"as-power\" hidden>"));
            Assert.That(Index(), Does.Contain("<div id=\"exitbox\" hidden>"));
        });
    }

    [Test]
    public void Only_the_window_on_Windows_has_it_and_the_computer_is_switched_off_in_one_place()
    {
        var root = RepoRoot();
        var launcher = Path.Combine(root, "Platforms", "AgOpenWeb.Desktop", "Launcher");
        var window = File.ReadAllText(Path.Combine(launcher, "WebViewLauncher.cs"));
        var exit = File.ReadAllText(Path.Combine(launcher, "LauncherExit.cs"));
        var steps = File.ReadAllText(Path.Combine(root, "Shared", "AgOpenWeb.Services", "Exit", "WindowExit.cs"));
        Assert.Multiple(() =>
        {
            Assert.That(window, Does.Contain("if (OperatingSystem.IsWindows()) _exit = new LauncherExit("));
            Assert.That(window, Does.Contain("_exit?.OnClosing() ?? LauncherEntry.StopThenClose("), "every other window asks as before");
            Assert.That(exit, Does.Contain("bool saved = stopped && _backend.WorkSaved;"));
            Assert.That(Regex.Matches(steps, @"SwitchOffComputer\.Finish\("), Has.Count.EqualTo(1));
            var others = Directory.EnumerateFiles(Path.Combine(root, "Platforms", "AgOpenWeb.Desktop"), "*.cs", SearchOption.AllDirectories)
                .Concat(Directory.EnumerateFiles(Path.Combine(root, "Shared"), "*.cs", SearchOption.AllDirectories))
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                .Where(f => File.ReadAllText(f).Contains("shutdown.exe\"", StringComparison.Ordinal))
                .Select(Path.GetFileName);
            Assert.That(others, Is.EqualTo(new[] { "SwitchOffComputer.cs" }));
        });
    }

    private sealed record Step(string Name, string[] Buttons);

    // The box in index.html, step by step.
    private static Step[] BoxSteps()
    {
        var html = Index();
        int from = html.IndexOf("<div id=\"exitbox\"", StringComparison.Ordinal);
        int to = html.IndexOf("<!-- Hand Tests", from, StringComparison.Ordinal);
        Assert.That(to, Is.GreaterThan(from), "the box and what follows it");
        return html[from..to].Split("<div class=\"xb-step\" data-step=\"").Skip(1)
            .Select(s => new Step(s[..s.IndexOf('"')], Regex.Matches(s, "<button class=\"xb-btn[^\"]*\" data-send=\"([^\"]+)\"")
                .Select(m => m.Groups[1].Value).ToArray()))
            .ToArray();
    }

    /// <summary>Runs <c>js/exit-box.js</c> over stand-in elements, then <paramref name="body"/>: <c>say</c> is the window's
    /// message, <c>tap</c>, <c>down</c> and <c>click</c> a finger on the button that sends that, <c>wait</c> the time that
    /// passes, <c>log</c> a line of the result (its words, the step shown and what the page sent since the last one) and
    /// <c>text</c> one of its words alone. What the page sent as it loaded is <c>atLoad</c>.</summary>
    private static string[] Run(string body, bool browser = false)
    {
        var steps = string.Join(",\n", BoxSteps().Select(s =>
            $"['{s.Name}', [{string.Join(", ", s.Buttons.Select(b => $"'{b}'"))}]]"));
        var script = $$"""
            class El {
              constructor(data = {}) {
                this.on = {}; this.hidden = false; this.dataset = data; this.textContent = '';
                const c = this.classes = new Set();
                this.classList = { add: n => c.add(n), remove: n => c.delete(n), contains: n => c.has(n),
                  toggle(n, on) { if (on) c.add(n); else c.delete(n); } };
              }
              addEventListener(type, f) { (this.on[type] = this.on[type] || []).push(f); }
              fire(type, e = {}) { for (const f of this.on[type] || []) f({ type, stopPropagation() {}, ...e }); }
              closest() { return this.dataset.send ? this : null; }
              querySelector() { return { textContent: names[this.dataset.send] || '' }; }
              querySelectorAll() { return steps; }
            }
            const el = {}, steps = [], buttons = {}, listeners = [], sent = [], lines = [], sounds = [], notes = [];
            const names = { 'exit|close': 'Exit', 'exit|canoff': 'Switch Off the Computer', 'exit|cancel': 'Cancel',
              'exit|back': 'Back', 'exit|off': 'Switch Off', 'exit|keep': 'Keep It On' };
            const transport = { send: m => { notes.push(m); } };
            let under = null; // what is under the pointer where it is let go
            for (const id of ['exitbox', 'xb-off', 'xb-left', 'xb-saving', 'as-power', 'as-power-btn']) el[id] = new El();
            el.exitbox.hidden = el['as-power'].hidden = true;
            el['xb-off'].textContent = 'AgOpenWeb saves and closes first';
            for (const [name, sends] of [{{steps}}]) {
              steps.push(new El({ step: name }));
              for (const send of sends) buttons[send] = new El({ send });
            }
            const page = new El(), win = new El();
            const document = { getElementById: id => el[id], visibilityState: 'visible', activeElement: null,
              addEventListener: (t, f) => page.addEventListener(t, f), elementFromPoint: () => under };
            const window = { addEventListener: (t, f) => win.addEventListener(t, f),
              external: {{(browser ? "{ AddSearchProvider() {} }" : "{ receiveMessage: f => { listeners.push(f); }, sendMessage: m => { sent.push(m); } }")}} };
            let now = 5000;
            const performance = { now: () => now };
            const Sounds = { play: n => { sounds.push(n); } };
            const tr = (s, v = {}) => s.replace(/\{(\w+)\}/g, (_, k) => v[k]);

            const say = m => { for (const f of listeners) f(m); };
            const wait = ms => { now += ms; };
            const down = (b, e = {}) => el.exitbox.fire('pointerdown',
              { target: buttons[b], isPrimary: true, button: 0, pointerId: 1, pointerType: 'touch', ...e });
            // Let go over b (null: over the box's card, off every button); the release goes to the window.
            const up = (b, e = {}) => { under = b ? buttons[b] : null; win.fire('pointerup', { pointerId: 1, pointerType: 'touch', ...e }); };
            const click = b => el.exitbox.fire('click', { target: buttons[b] });
            const tap = b => { down(b); up(b); click(b); };
            const cancelled = (e = {}) => win.fire('pointercancel', { pointerId: 1, pointerType: 'touch', ...e });
            const visible = on => { document.visibilityState = on ? 'visible' : 'hidden'; page.fire('visibilitychange'); };
            const key = (k, e = {}) => {
              let kept = false;
              win.fire('keydown', { key: k, preventDefault() { kept = true; }, stopImmediatePropagation() {}, ...e });
              return kept ? 'kept' : 'for the page';
            };
            const log = words => {
              const on = steps.filter(s => s.classes.has('on')).map(s => s.dataset.step).join('+');
              const state = (el.exitbox.hidden ? 'hidden' : on) + ' [' + sent.join() + ']';
              lines.push((words ? words + ' ' : '') + state);
              sent.length = 0;
            };
            const logged = () => { lines.push(...notes.splice(0)); };
            const text = words => { lines.push(words); };

            """ + File.ReadAllText(Path.Combine(WwwRoot(), "js", "exit-box.js")) + "\nconst atLoad = sent.splice(0).join();\n" + body
            + "\nprocess.stdout.write(lines.join('\\n'));\n";
        return Node(script).Split('\n');
    }

    private static string Index() => File.ReadAllText(Path.Combine(WwwRoot(), "index.html")).Replace("\r\n", "\n");

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-exitbox-" + Guid.NewGuid().ToString("N") + ".js");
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

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return dir!.FullName;
    }

    private static string WwwRoot() => Path.Combine(RepoRoot(), "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
}
