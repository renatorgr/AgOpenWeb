// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The Bug Report panel's attachments (fork only; Sourcery on the review copy of official #824): Send waits while a
/// file, a screenshot or the notes go into the report (sent then, the report went without them); a file or a
/// screenshot goes to the report it was taken for, not one created while it was on its way; and the screenshot is
/// taken at the map's own pixel ratio, and with the card drawer full over the map. The page's own functions
/// (<c>js/app-menu.js</c>) are run in node, the page's elements stood in for.
/// </summary>
[TestFixture]
public class BugReportPanelPageTests
{
    [Test]
    public void Send_waits_while_something_is_being_added_to_the_report()
    {
        var r = Run("""
            brUpdateSend(); const before = el('br-send').disabled;
            brSetAttaching(true);
            const during = [el('br-send').disabled, el('br-attach').disabled, el('br-screenshot').disabled].join(',');
            brSetAttaching(false);
            out(before + '|' + during + '|' + el('br-send').disabled + ',' + el('br-attach').disabled);
            """);
        Assert.That(r, Is.EqualTo("false|true,true,true|false,false"));
    }

    [Test]
    public void A_file_goes_to_the_report_it_was_for_and_a_report_created_meanwhile_keeps_its_list()
    {
        var r = Run("""
            brFile = 'bugreport_a.zip'; brFiles = [{ name: 'kept.txt', size: 1 }];
            let answer;
            fetch = (url) => { asked.push(url); return new Promise(ok => { answer = ok; }); };
            const p = brChangeFiles('attach', 'screen.jpg', new Uint8Array(1), brFile);
            brFile = 'bugreport_b.zip';                       // Create pressed again while it was on its way
            answer({ ok: true, status: 200, json: async () => ({ files: [{ name: 'screen.jpg', size: 1 }] }) });
            p.then(ok => out(ok + '|' + new URLSearchParams(asked[0].split('?')[1]).get('zip') + '|' + brFiles.map(f => f.name)));
            """);
        Assert.That(r, Is.EqualTo("true|bugreport_a.zip|kept.txt"));
    }

    [Test]
    public void The_list_shown_follows_a_file_added_to_the_report_shown()
    {
        var r = Run("""
            brFile = 'bugreport_a.zip'; brFiles = [];
            fetch = async () => ({ ok: true, status: 200, json: async () => ({ files: [{ name: 'screen.jpg', size: 1 }] }) });
            brChangeFiles('attach', 'screen.jpg', new Uint8Array(1)).then(ok => out(ok + '|' + brFiles.map(f => f.name)));
            """);
        Assert.That(r, Is.EqualTo("true|screen.jpg"));
    }

    [TestCase(false, "2|map")]
    [TestCase(true, "2|")]
    public void The_screenshot_is_taken_at_the_maps_pixel_ratio_and_with_the_drawer_over_the_map(bool drawerFull, string expected)
    {
        var r = Run($$"""
            CardPane.coversMap = {{(drawerFull ? "true" : "false")}};
            brScreenshot().then(b => out(htmlToImage.ratio + '|' + drawn.filter(d => d === 'map').join()));
            """);
        Assert.That(r, Is.EqualTo(expected), "the map's dpr (2) on a 3x screen; no map drawn under a full drawer, and no failure");
    }

    private static string Run(string body)
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "app-menu.js"));
        var script = new StringBuilder("""
            let brFile = 'bugreport_x.zip', brFiles = [], brFilesFor = null, brAttaching = false, brSendBusy = false, myClientId = 'c1';
            let fetch = null; const asked = [];
            const els = new Map();
            const el = id => { if (!els.has(id)) els.set(id, { id, value: '', disabled: false, textContent: '' }); return els.get(id); };
            const document = { getElementById: el, body: {}, createElement: () => canvas() };
            el('br-ghuser').value = 'renatorgr';
            const tr = (s, v) => s, brToNow = () => 'fork', brAttachHint = () => '', renderBrFiles = () => {};
            const drawn = [];
            const canvas = () => ({ width: 0, height: 0,
              getContext: () => ({ fillRect() {}, drawImage: x => drawn.push(x === 'mapcv' ? 'map' : 'page') }),
              toBlob: cb => cb('jpeg') });
            const CardPane = { coversMap: false };
            const mapPictureCanvas = () => CardPane.coversMap ? Promise.reject(new Error('map not drawn')) : Promise.resolve('mapcv');
            const htmlToImage = { ratio: 0, toCanvas: async (n, o) => { htmlToImage.ratio = o.pixelRatio; const c = canvas(); c.width = 10; c.height = 10; return c; } };
            const ckcv = { getBoundingClientRect: () => ({ left: 0, top: 0, width: 10, height: 10 }) };
            const getComputedStyle = () => ({ backgroundColor: '#000', display: 'block' });
            const devicePixelRatio = 3, dpr = 2, innerWidth = 10, innerHeight = 10;
            const BR_MIN_TITLE = 15, BR_MIN_DESC = 40;
            const brOne = id => document.getElementById(id).value.replace(/\t/g, ' ').trim();
            const brChars = s => [...s].length;

            """);
        foreach (var name in new[] { "brSetAttaching", "brUpdateSend", "brMissing", "brChangeFiles", "brScreenshot" })
            script.AppendLine(Definition(js, name));
        script.AppendLine("const out = v => process.stdout.write(String(v));");
        script.AppendLine(body);
        var path = Path.Combine(Path.GetTempPath(), "aow-bugreport-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script.ToString());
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

    // A `function name(...) { ... }` (or `async function`) of the page, as written.
    private static string Definition(string js, string name)
    {
        var f = Regex.Match(js, @"^(async )?function " + Regex.Escape(name) + @"\(", RegexOptions.Multiline);
        Assert.That(f.Success, Is.True, $"app-menu.js has no {name}");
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
