// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// App Settings › Switch Off with AgOpenWeb (fork only): closing the app's own window on Windows also offers to switch the
/// computer off. Only that window answers the page (<c>window.external</c>), so nothing else shows the setting, and the
/// button shows the choice the window kept. The page's own code from <c>js/app-menu.js</c> runs in node over stand-in
/// elements; the window's side, which needs Windows, is held by its source, and its words and command by
/// <c>SwitchOffWithAppTests</c>.
/// </summary>
[TestFixture]
public class SwitchOffWithAppPageTests
{
    [Test]
    public void The_windows_app_shows_it_and_the_button_follows_what_the_window_kept()
    {
        var r = Run("windows", """
            const lines = ['start ' + state()];
            btn.fire('pointerdown'); lines.push('on ' + state());
            btn.fire('pointerdown'); lines.push('off ' + state());
            refuses = true;                                    // the disk refused it: the window says it is still off
            btn.fire('pointerdown'); lines.push('refused ' + state());
            for (const f of listeners) f('fullscreen|1');       // the window's other answers are not this one's
            lines.push('fullscreen ' + state());
            out(lines.join('|'));
            """);
        Assert.That(r.Split('|'), Is.EqualTo(new[]
        {
            "start shown active=false kept=false sent=state",
            "on shown active=true kept=true sent=state,1",
            "off shown active=false kept=false sent=state,1,0",
            "refused shown active=false kept=false sent=state,1,0,1",
            "fullscreen shown active=false kept=false sent=state,1,0,1",
        }));
    }

    [TestCase("other", "hidden active=false kept=false sent=state", TestName = "On_macOS_and_Linux_the_window_does_not_answer_and_it_stays_hidden")]
    [TestCase("browser", "hidden active=false kept=false sent=", TestName = "A_browser_does_not_show_it")]
    public void Elsewhere_it_stays_hidden(string where, string expected)
    {
        Assert.That(Run(where, "out(state());"), Is.EqualTo(expected));
        Assert.That(File.ReadAllText(Path.Combine(WwwRoot(), "index.html")), Does.Contain("<div id=\"as-off\" hidden>"));
    }

    [Test]
    public void The_window_offers_it_on_Windows_only_and_switches_off_after_the_app_has_stopped()
    {
        var launcher = Path.Combine(RepoRoot(), "Platforms", "AgOpenWeb.Desktop", "Launcher");
        var window = File.ReadAllText(Path.Combine(launcher, "WebViewLauncher.cs"));
        var entry = File.ReadAllText(Path.Combine(launcher, "LauncherEntry.cs"));
        int stopped = entry.IndexOf("stop.Wait(", StringComparison.Ordinal);
        int off = entry.IndexOf("SwitchOffWithApp.Finish(stopped, stopped && backend.WorkSaved, SwitchOffWithApp.Run)", StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(window, Does.Contain("offerSwitchOff: OperatingSystem.IsWindows() && SwitchOffWithApp.IsOn("));
            Assert.That(window, Does.Contain("(message is \"switchoff|state\" or \"switchoff|1\" or \"switchoff|0\") && OperatingSystem.IsWindows()"));
            Assert.That(stopped, Is.GreaterThan(0));
            Assert.That(off, Is.GreaterThan(stopped), "the app's save comes first, and what it gave decides");
            Assert.That(entry, Does.Not.Contain("SwitchOffWithApp.SwitchOff("), "no other way to it");
            Assert.That(entry, Does.Contain("PhotinoDialogResult.Yes => ExitAnswer.ExitAndSwitchOff,"));
            Assert.That(entry, Does.Contain("_ => ExitAnswer.Stay,"), "the box closed any other way switches nothing off");
        });
    }

    /// <summary>Runs the setting's code from <c>js/app-menu.js</c> over stand-in elements, in the app's window on Windows
    /// (<c>windows</c>), in its window on another system, which answers nothing (<c>other</c>), or in a browser.</summary>
    private static string Run(string where, string body)
    {
        var js = AppMenu();
        int from = js.IndexOf("const appWindow = window.external", StringComparison.Ordinal);
        int to = js.IndexOf("// Language picker", from, StringComparison.Ordinal);
        Assert.That(from, Is.GreaterThan(0), "the setting's code");
        Assert.That(to, Is.GreaterThan(from), "the code after it");
        var script = new StringBuilder($$"""
            class El {
              constructor() {
                this.on = {}; this.hidden = false;
                const c = this.classes = new Set();
                this.classList = { toggle(n, on) { if (on) c.add(n); else c.delete(n); }, contains: n => c.has(n) };
              }
              addEventListener(type, f) { (this.on[type] = this.on[type] || []).push(f); }
              fire(type) { for (const f of this.on[type] || []) f({ type, stopPropagation() {} }); }
            }
            const box = new El(), btn = new El();
            box.hidden = true;
            const document = { getElementById: id => ({ 'as-off': box, 'as-off-btn': btn })[id] };
            const where = '{{where}}', listeners = [], sent = [];
            let kept = false, refuses = false;
            const window = where === 'browser' ? { external: { AddSearchProvider() {} } } : { external: {
              receiveMessage: f => { listeners.push(f); },
              sendMessage: m => {
                const [what, arg] = m.split('|');
                if (what !== 'switchoff') throw new Error(m);
                sent.push(arg);
                if (where !== 'windows') return;
                if (arg !== 'state' && !refuses) kept = arg === '1';
                for (const f of listeners) f('switchoff|' + (kept ? '1' : '0'));
              },
            } };
            const out = v => process.stdout.write(String(v));
            const state = () => (box.hidden ? 'hidden' : 'shown') + ' active=' + btn.classes.has('active') + ' kept=' + kept
              + ' sent=' + sent.join(',');

            """);
        script.AppendLine(js[from..to]);
        script.AppendLine(body);
        return Node(script.ToString());
    }

    private static string AppMenu() => File.ReadAllText(Path.Combine(WwwRoot(), "js", "app-menu.js")).Replace("\r\n", "\n");

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-switchoff-" + Guid.NewGuid().ToString("N") + ".js");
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
