// AgOpenWeb
// Copyright (C) 2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The U-turn tab's orange notes start folded, each behind a "?" beside the setting it explains, and say what the
/// setting does in a sentence or two (fork only). Shown whole, they made the tab scroll by more than half its height
/// on a tablet (a tester, 12 Dec 2026: Tool › U-Turn at 1280 x 800, 1005 px of tab, now 724). The "?" is wired by
/// <c>wireCfgControls</c> (js/cfg-controls.js), run here under node over fake elements.
/// </summary>
[TestFixture]
public class UTurnTabNotesTests
{
    /// <summary>The most a note may say: the longest of them before was 940 characters.</summary>
    private const int MaxNoteChars = 400;

    [Test]
    public void Every_orange_note_on_the_U_turn_tab_starts_folded_behind_its_question_mark()
    {
        var tab = UTurnTab();
        var notes = Regex.Matches(tab, @"<div class=""cfg-note""([^>]*)>").ToList();
        Assert.That(notes, Has.Count.EqualTo(7), "the seven notes of the fork's U-turn settings");
        foreach (var note in notes)
        {
            var attrs = note.Groups[1].Value;
            var id = Regex.Match(attrs, @"\bid=""([^""]+)""").Groups[1].Value;
            Assert.That(id, Is.Not.Empty, "a note has an id for its button: " + note.Value);
            Assert.That(Regex.IsMatch(attrs, @"\bhidden\b"), Is.True, id + " starts folded");

            var buttons = Regex.Matches(tab, @"<button class=""cfg-why""([^>]*)>\?</button>")
                .Where(b => b.Groups[1].Value.Contains($"data-why=\"{id}\"", StringComparison.Ordinal)).ToList();
            Assert.That(buttons, Has.Count.EqualTo(1), "one \"?\" shows " + id);
            Assert.That(buttons[0].Groups[1].Value, Does.Contain("aria-expanded=\"false\"").And.Contain("aria-label=\"What it does\""), id);
            Assert.That(buttons[0].Index, Is.LessThan(note.Index), "the \"?\" comes before " + id + ", beside the setting");

            int row = tab.LastIndexOf('<', buttons[0].Index - 1);
            while (row >= 0 && (tab[row + 1] == '/' || tab.AsSpan(row).StartsWith("<span"))) row = tab.LastIndexOf('<', row - 1);
            Assert.That(tab[row..buttons[0].Index], Does.Contain("cfg-whyrow"),
                "the label holding the \"?\" for " + id + " is a row, so a long label wraps beside it");
        }
    }

    [Test]
    public void Each_U_turn_note_says_what_its_setting_does_in_a_sentence_or_two()
    {
        foreach (Match note in Regex.Matches(UTurnTab(), @"<div class=""cfg-note""[^>]*>([^<]*)</div>"))
        {
            var text = WebUtility.HtmlDecode(note.Groups[1].Value).Trim();
            Assert.That(text, Is.Not.Empty);
            Assert.That(text.Length, Is.LessThanOrEqualTo(MaxNoteChars), text);
        }
    }

    [Test]
    public void A_tap_or_a_key_shows_the_note_and_the_next_hides_it()
    {
        Assert.That(RunToggle(), Is.EqualTo(
            "tap:shown,true,true|tap:hidden,false,false|key:shown,true,true|mouse-click-after-tap:shown,true,true|unknown:ok"));
    }

    private static string RunToggle()
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "cfg-controls.js"));
        var main = $$"""
            const note = { hidden: true };
            const document = { getElementById: id => (id === 'ut-why-test' ? note : null) };
            const fakeButton = why => {
              const h = {}, cls = new Set(), attrs = { 'aria-expanded': 'false' };
              return {
                dataset: { why },
                addEventListener: (t, f) => { h[t] = f; },
                fire: (t, e) => h[t]({ stopPropagation() {}, preventDefault() {}, ...e }),
                classList: { toggle: (c, on) => (on ? cls.add(c) : cls.delete(c)) },
                setAttribute: (k, v) => { attrs[k] = v; },
                state: () => (note.hidden ? 'hidden' : 'shown') + ',' + cls.has('active') + ',' + attrs['aria-expanded'],
              };
            };
            const b = fakeButton('ut-why-test'), lost = fakeButton('no-such-note');
            const panel = { querySelectorAll: sel => (sel === '.cfg-why' ? [b, lost] : []), querySelector: () => null };
            {{js}}
            wireCfgControls(panel);
            const out = [];
            b.fire('pointerdown'); out.push('tap:' + b.state());
            b.fire('pointerdown'); out.push('tap:' + b.state());
            b.fire('click', { detail: 0 }); out.push('key:' + b.state());
            b.fire('pointerdown'); b.fire('click', { detail: 1 }); b.fire('pointerdown'); out.push('mouse-click-after-tap:' + b.state());
            lost.fire('pointerdown'); lost.fire('click', { detail: 0 }); out.push('unknown:ok');
            process.stdout.write(out.join('|'));
            """;
        var file = Path.Combine(Path.GetTempPath(), $"uturn-notes-{Guid.NewGuid():N}.js");
        File.WriteAllText(file, main);
        try
        {
            var psi = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            psi.ArgumentList.Add(file);
            Process p;
            try { p = Process.Start(psi)!; }
            catch (System.ComponentModel.Win32Exception) { Assert.Ignore("node is not installed"); throw; }
            string output = p.StandardOutput.ReadToEnd(), error = p.StandardError.ReadToEnd();
            p.WaitForExit();
            Assert.That(p.ExitCode, Is.Zero, error);
            return output;
        }
        finally { File.Delete(file); }
    }

    private static string UTurnTab()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        int start = html.IndexOf("<div id=\"tc-uturn\"", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), "the U-turn tab is in index.html");
        int end = html.IndexOf("<!-- ===== MACHINE ===== -->", start, StringComparison.Ordinal);
        Assert.That(end, Is.GreaterThan(start), "the Machine tab follows it");
        return html[start..end];
    }

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
