// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The (i) beside a setting that works only with this fork's own board firmware (fork only, <c>js/own-firmware.js</c>; an
/// installer, 28 Dec 2026: nothing said that <i>Slow the Faster Side</i> does nothing with any other firmware): each such
/// setting has its button, on the page and in the steer wizard, and a tap opens and closes the line that says what it needs,
/// never the tick box beside it. With another firmware on the board connected (<see cref="SteerFirmware"/>) those the steer
/// module takes are locked.
/// </summary>
[TestFixture]
public class OwnFirmwareInfoTests
{
    [Test]
    public void Every_setting_of_the_forks_own_firmware_has_its_button_on_the_page()
    {
        var html = Read("index.html");
        Assert.Multiple(() =>
        {
            Assert.That(KeyBeside(html, "Minimum To Move Right"), Is.EqualTo("minToMove"));
            Assert.That(KeyBeside(html, "Minimum To Move Left"), Is.EqualTo("minToMove"));
            Assert.That(KeyBeside(html, "Slow the Faster Side (%)"), Is.EqualTo("sideBalance"));
            var row = Regex.Match(html, "<label class=\"nio-bcrow\"[^>]*>(?:(?!</label>).)*id=\"nio-impl-on\".*?</label>", RegexOptions.Singleline);
            Assert.That(row.Success && row.Value.Contains("data-ownfw=\"implementGps\""), Is.True, "Implement GPS, in its own row");
        });
    }

    [TestCase("autosteer.minPwmRight", "minToMove")]
    [TestCase("autosteer.minPwmLeft", "minToMove")]
    [TestCase("autosteer.sideBalance", "sideBalance")]
    public void The_steer_wizards_rows_have_it_too(string setting, string key)
    {
        var call = Regex.Match(Read("js", "wizards.js"), @"wzNum\((?:(?!wzNum\().)*?'" + Regex.Escape(setting) + @"'[^)]*\)");
        Assert.That(call.Success, Is.True, setting + " is not in the wizard");
        Assert.That(call.Value, Does.Contain($"'{key}'"));
    }

    [Test]
    public void Every_button_has_a_text_and_every_text_a_button()
    {
        var used = Regex.Matches(Read("index.html"), "data-ownfw=\"(\\w+)\"").Select(m => m.Groups[1].Value).Distinct().Order();
        var texts = Node(Script("process.stdout.write(Object.keys(OWN_FIRMWARE).sort().map(k => k + '=' + OWN_FIRMWARE[k]()).join('\\n'));")).Split('\n');
        Assert.Multiple(() =>
        {
            Assert.That(texts.Select(t => t.Split('=')[0]), Is.EqualTo(used));
            Assert.That(texts, Has.All.Contains("only with the AiO_WEB firmware (github.com/renatorgr/Boards)"));
        });
    }

    [Test]
    public void A_tap_opens_the_line_and_the_next_one_closes_it_and_neither_is_the_tick_boxs()
    {
        var said = Node(Script("""
            const row = { nextElementSibling: null, after(n) { this.nextElementSibling = n; n.remove = () => { this.nextElementSibling = null; }; } };
            const button = { dataset: { ownfw: 'implementGps' }, attributes: {}, closest: s => s === '[data-ownfw]' ? button : row,
              setAttribute(k, v) { this.attributes[k] = v; } };
            let kept = 0;
            const tap = target => click({ target, preventDefault: () => kept++ });
            const now = () => [button.attributes['aria-expanded'], row.nextElementSibling ? row.nextElementSibling.textContent.slice(0, 15) : 'no line', kept].join('|');
            const out = [];
            tap({ closest: () => null }); out.push('elsewhere ' + kept);
            tap(button); out.push(now());
            tap(button); out.push(now());
            tap(button); out.push(now());
            process.stdout.write(out.join('\n'));
            """));
        Assert.That(said.Split('\n'), Is.EqualTo(new[] { "elsewhere 0", "true|Works only with|1", "false|no line|2", "true|Works only with|3" }));
    }

    [Test]
    public void The_button_a_script_builds_is_the_pages_own_and_its_file_loads_before_the_wizard()
    {
        var html = Read("index.html");
        var built = Node(Script("process.stdout.write(ownFwButton('sideBalance'));"));
        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain(built));
            Assert.That(html.IndexOf("/js/own-firmware.js", StringComparison.Ordinal),
                Is.Positive.And.LessThan(html.IndexOf("/js/wizards.js", StringComparison.Ordinal)));
        });
    }

    /// <summary>The Status frame's tail bytes this adds, last of all, with no module heard.</summary>
    public const int TailBytes = 1 + 4;

    /// <summary>The tail's bytes after them.</summary>
    public const int After = ScreenBrightnessFrameTests.StatusTail;

    [Test]
    public void The_boards_firmware_ends_the_Status_frame_and_the_page_reads_it_only_when_it_is_there()
    {
        byte[] none = BatterySignTests.Frame(null), old = BatterySignTests.Frame(null, new(SteerFirmwareSides.TooOld, "v4.5_AiO_WEB 4.5, 3 Nov 2026"));
        Assert.Multiple(() =>
        {
            Assert.That(none[^(TailBytes + After)..^After], Is.All.EqualTo(0));
            Assert.That(old[..(none.Length - TailBytes - After)], Is.EqualTo(none[..^(TailBytes + After)]), "every byte before it as before");
            Assert.That(old[^After..], Is.EqualTo(none[^After..]), "and after it");
            Assert.That(ReadByThePage(none), Is.EqualTo("""{"sides":0,"name":""}"""));
            Assert.That(ReadByThePage(old), Is.EqualTo("""{"sides":2,"name":"v4.5_AiO_WEB 4.5, 3 Nov 2026"}"""));
            Assert.That(ReadByThePage(old[..^After]), Is.EqualTo("""{"sides":2,"name":"v4.5_AiO_WEB 4.5, 3 Nov 2026"}"""), "a host from before what follows");
            Assert.That(ReadByThePage(none[..^(TailBytes + After)]), Is.EqualTo("""{"sides":0,"name":""}"""), "a host from before it");
        });
    }

    [Test]
    public void With_another_firmware_connected_the_settings_are_locked_and_an_open_line_says_so()
    {
        var said = Node(Script("""
            const note = { dataset: { about: 'sideBalance' } };
            notes.push(note);
            const out = [];
            for (const [sides, name] of [[1, 'v4.5_AiO_WEB 4.5, 23 Dec 2026'], [2, 'v4.5_AiO_WEB 4.5, 3 Nov 2026'], [3, ''], [0, '']]) {
              applyOwnFirmware({ sides, name });
              out.push([[...locked].join(), controls[0].inert, note.textContent.split('\n')[1] ?? '-'].join('|'));
            }
            applyOwnFirmware({ sides: 3, name: '' });
            out.push(OWN_FIRMWARE.implementGps().includes('\n'));
            process.stdout.write(out.join('\n'));
            """));
        Assert.That(said.Split('\n'), Is.EqualTo(new[]
        {
            "|false|The board connected can use it: v4.5_AiO_WEB 4.5, 23 Dec 2026.",
            "fw-nosides|true|Locked: the board connected has an older one, v4.5_AiO_WEB 4.5, 3 Nov 2026. Update it to use this.",
            "fw-nosides|true|Locked: the board connected has another firmware, which cannot use it.",
            "|false|-", // no board heard, or not known yet
            "false",    // the implement's own board is another one
        }));
    }

    [Test]
    public void Only_the_three_settings_are_locked_and_the_one_value_every_firmware_reads_is_shown_then()
    {
        string html = Read("index.html"), css = Read("css", "fork-extras.css");
        Assert.Multiple(() =>
        {
            Assert.That(Regex.Matches(html, "<div class=\"as-valrow needfw-ctl\">.*?data-key=\"([\\w.]+)\"").Select(m => m.Groups[1].Value),
                Is.EqualTo(new[] { "autosteer.minPwmRight", "autosteer.minPwmLeft", "autosteer.sideBalance" }));
            Assert.That(Regex.Match(html, "<div class=\"fw-one\">.*?data-key=\"([\\w.]+)\"", RegexOptions.Singleline).Groups[1].Value, Is.EqualTo("autosteer.minPwm"));
            Assert.That(Read("js", "wizards.js"), Does.Contain("'autosteer.minPwm', '1', '').replace('wz-fld', 'wz-fld fw-one')"));
            Assert.That(css, Does.Contain("body:not(.fw-nosides) .fw-one { display: none; }"));
            Assert.That(css, Does.Contain("body.fw-nosides .needfw-ctl { opacity: 0.35; pointer-events: none; }"), "not the name's row, which has the (i)");
            Assert.That(Read("js", "overlays.js"), Does.Contain("  applyOwnFirmware(s.steerFirmware);"));
        });
    }

    private static string ReadByThePage(byte[] frame) => BatterySignTests.RunTransport(frame, "steerFirmware");

    private static string KeyBeside(string html, string caption) =>
        Regex.Match(html, "<div class=\"as-caphdr needfw\">" + Regex.Escape(caption) + "<button[^>]*data-ownfw=\"(\\w+)\"").Groups[1].Value;

    private static string Script(string body) => """
        let click;
        const locked = new Set(), controls = [{ inert: false }], notes = [];
        const document = { body: { classList: { toggle: (c, on) => locked[on ? 'add' : 'delete'](c) } },
          querySelectorAll: s => s === '.needfw-ctl' ? controls : s === '.ownfw-note' ? notes : [],
          addEventListener: (type, f) => { if (type === 'click') click = f; },
          createElement: () => { const n = { className: '', textContent: '', dataset: {} }; n.classList = { contains: c => n.className === c }; return n; } };
        const tr = (s, v = {}) => s.replace(/\{(\w+)\}/g, (_, k) => v[k]), esc = s => s;

        """ + Read("js", "own-firmware.js") + "\n" + body;

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-own-firmware-" + Guid.NewGuid().ToString("N") + ".js");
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

    private static string Read(params string[] file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return File.ReadAllText(Path.Combine([dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot", .. file]));
    }
}
