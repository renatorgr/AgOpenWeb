// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// Two of the page's text boxes (fork only; Sourcery on the review copies of official #826 and #1033). Enter in a new
/// field's name box is that box's alone: creating closes the panel and the box loses the focus, so a hotkey set on
/// Enter (on the window) acted on it too. Screen &amp; Alerts' number boxes show what the host kept after a value sent
/// with Enter, the box still focused (a count of 80 is kept as 50, and the box went on showing 80). The page's own
/// code (<c>js/fields.js</c>, <c>js/settings-panels.js</c>) is run in node, the page's elements stood in for.
/// </summary>
[TestFixture]
public class PageBoxesKeysTests
{
    [Test]
    public void Enter_in_a_new_fields_name_box_creates_the_field_and_goes_no_further()
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "fields.js"));
        var loop = Regex.Match(js, @"^for \(const \[box, create\] of \[\['nf-name'.*?^  \}\);", RegexOptions.Multiline | RegexOptions.Singleline);
        Assert.That(loop.Success, Is.True, "fields.js has the name boxes' Enter");
        var r = Run(new StringBuilder("""
            const made = [], handlers = {};
            const document = { getElementById: id => ({ addEventListener: (type, f) => { handlers[id + ':' + type] = f; } }) };
            const createNewField = () => made.push('new'), createFromExisting = () => made.push('copy'),
              createFromIsoXml = () => made.push('iso'), createFromKml = () => made.push('kml');

            """).AppendLine(loop.Value).AppendLine("""
            const press = (id, key, repeat) => {
              const e = { key, repeat, isComposing: false, stopped: false, prevented: false,
                preventDefault() { this.prevented = true; }, stopPropagation() { this.stopped = true; } };
              handlers[id + ':keydown'](e);
              return e;
            };
            const enter = press('nf-name', 'Enter', false), held = press('kml-name', 'Enter', true), letter = press('nf-name', 'a', false);
            out([enter.prevented, enter.stopped, held.stopped, letter.stopped, made.join('+')].join(','));
            """).ToString());
        Assert.That(r, Is.EqualTo("true,true,true,false,new"),
            "Enter creates once and is kept from the window's hotkeys; a held Enter creates nothing; a letter goes on");
    }

    [Test]
    public void A_Screen_and_Alerts_box_sent_with_Enter_shows_what_the_host_kept()
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "settings-panels.js"));
        var r = Run(new StringBuilder("""
            const sent = [];
            const cfgSend = (k, v) => sent.push(k + '=' + v);
            const box = { value: '', dataset: {}, handlers: {}, addEventListener(t, f) { this.handlers[t] = f; } };
            const document = { activeElement: null };

            """).AppendLine(Definition(js, "saSentBox")).AppendLine(Const(js, "saShowKept")).AppendLine("""
            saSentBox(box, 'display.extraGuidelinesCount');
            document.activeElement = box;
            const typing = saShowKept(box);          // being typed in: left alone
            box.value = '80'; box.handlers.change();  // Enter: sent, the box keeps the focus
            const afterSend = saShowKept(box);       // the host's value (50) shows in it
            box.handlers.input();                     // typed in again
            const typingAgain = saShowKept(box);
            document.activeElement = null;
            out([typing, afterSend, typingAgain, saShowKept(box), sent.join()].join(','));
            """).ToString());
        Assert.That(r, Is.EqualTo("false,true,false,true,display.extraGuidelinesCount=80"));
    }

    private static string Run(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-boxes-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, "const out = v => process.stdout.write(String(v));\n" + script + "\n");
        try
        {
            var start = new ProcessStartInfo("node", path) { RedirectStandardOutput = true, RedirectStandardError = true };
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

    // A `const name = ...;` on one line of the page, as written.
    private static string Const(string js, string name)
    {
        var m = Regex.Match(js, @"^const " + Regex.Escape(name) + @" = .*;$", RegexOptions.Multiline);
        Assert.That(m.Success, Is.True, $"the page has no {name}");
        return m.Value;
    }

    // A `function name(...) { ... }` of the page, as written.
    private static string Definition(string js, string name)
    {
        var f = Regex.Match(js, @"^function " + Regex.Escape(name) + @"\(", RegexOptions.Multiline);
        Assert.That(f.Success, Is.True, $"the page has no {name}");
        int i = js.IndexOf('{', f.Index), depth = 0;
        for (; i < js.Length; i++)
        {
            if (js[i] == '{') depth++;
            else if (js[i] == '}' && --depth == 0) break;
        }
        return js[f.Index..(i + 1)].Trim();
    }

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
