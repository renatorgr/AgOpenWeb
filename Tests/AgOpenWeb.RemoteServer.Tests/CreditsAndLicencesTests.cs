// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// Whose work the app is built on, with their licences, is in the app itself (Renato, 1 Jan 2027: no download had any of
/// it): the host serves THIRD-PARTY-NOTICES.txt, LICENSE.md and the files of Licences/ from its assembly, which every
/// download has, the Android app's too, and About › Credits and Licences (<c>js/credits.js</c>) reads its list from
/// there. That every library has its entry is checked by <c>Tools/third-party-notices.py</c>.
/// </summary>
[TestFixture]
public class CreditsAndLicencesTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "the repository's folder");
        return dir!.FullName;
    }

    private static string Page(string file) =>
        File.ReadAllText(Path.Combine(Root(), "Shared", "AgOpenWeb.RemoteServer", "wwwroot", file));

    [Test]
    public void The_host_serves_the_notices_the_licence_and_every_text_word_for_word()
    {
        var files = new List<string> { Path.Combine(Root(), "THIRD-PARTY-NOTICES.txt"), Path.Combine(Root(), "LICENSE.md") };
        files.AddRange(Directory.GetFiles(Path.Combine(Root(), "Licences")));
        Assert.That(files, Has.Count.GreaterThan(3));
        Assert.Multiple(() =>
        {
            foreach (var file in files)
            {
                var served = RemoteServerHost.LicenceFile(Path.GetFileName(file));
                Assert.That(served.Status, Is.EqualTo(200), Path.GetFileName(file));
                Assert.That(Encoding.UTF8.GetString(served.Body), Is.EqualTo(File.ReadAllText(file)), Path.GetFileName(file));
                Assert.That(served.ContentType, Is.EqualTo("text/plain; charset=utf-8"));
            }
            foreach (var wrong in new[] { "", "missing.txt", "../index.html", "index.html", "..txt", "a/dotnet.txt", "THIRD-PARTY-NOTICES" })
                Assert.That(RemoteServerHost.LicenceFile(wrong).Status, Is.EqualTo(404), wrong);
        });
    }

    [Test]
    public void About_opens_the_credits()
    {
        var html = Regex.Replace(Page("index.html"), "<!--.*?-->", "", RegexOptions.Singleline);
        var about = Regex.Match(html, "<div id=\"about\" class=\"ln-panel fm-panel\">(.*?)\n  </div>", RegexOptions.Singleline);
        Assert.That(about.Groups[1].Value, Does.Contain("<button class=\"fo-btn\" id=\"ab-credits\">Credits and Licences</button>"));
        foreach (var id in new[] { "credits", "cr-back", "cr-list", "cr-text", "cr-files", "cr-tolist" })
            Assert.That(Regex.Matches(html, $"id=\"{id}\""), Has.Count.EqualTo(1), id);
        Assert.That(html, Does.Contain("<script src=\"/js/credits.js\"></script>"));
    }

    /// <summary>The page's own script on the real notices: everybody in the file is on the list, with a link and a licence,
    /// and each text it offers is one the host has.</summary>
    [Test]
    public void The_page_lists_everybody_in_the_notices()
    {
        string notices = File.ReadAllText(Path.Combine(Root(), "THIRD-PARTY-NOTICES.txt"));
        string script = "const tr = s => s;\n" + Page(Path.Combine("js", "credits.js")) +
            $"\nconst all = Credits.parse({JsonSerializer.Serialize(notices)});" +
            "\nprocess.stdout.write(JSON.stringify({ all, licences: all.map(Credits.licence), texts: Credits.TEXTS.map(t => t[0]), words: Credits.TEXTS.map(t => t[1]()) }));";
        using var read = JsonDocument.Parse(RunNode(script));
        var all = read.RootElement.GetProperty("all").EnumerateArray().ToList();
        var names = all.Select(e => e.GetProperty("name").GetString()).ToList();
        var licences = read.RootElement.GetProperty("licences").EnumerateArray().Select(e => e.GetString()).ToList();
        var texts = read.RootElement.GetProperty("texts").EnumerateArray().Select(e => e.GetString()!).ToList();

        // As many as the file has "By" lines before the licences' texts.
        int entries = Regex.Matches(notices[..notices.IndexOf("\nText A.", StringComparison.Ordinal)], @"^  By: ", RegexOptions.Multiline).Count;
        Assert.Multiple(() =>
        {
            Assert.That(all, Has.Count.EqualTo(entries));
            Assert.That(names, Is.SupersetOf(new[] { "AgOpenGPS", "Fields2Cover", "SharpIsoTerm", "AgIsoStack++", "CanvasKit (Skia)", "Clipper2" }));
            foreach (var e in all)
            {
                string name = e.GetProperty("name").GetString()!;
                Assert.That(e.GetProperty("By").GetString(), Is.Not.Empty, name);
                Assert.That(e.GetProperty("Link").GetString(), Does.StartWith("https://").And.Not.Contain(" "), name);
                Assert.That(e.GetProperty("What").GetString(), Is.Not.Empty.And.Not.Contain("  "), name);
            }
            Assert.That(licences, Has.None.Contains("(text").And.None.Empty);
            Assert.That(licences[names.IndexOf("SharpIsoTerm")], Is.EqualTo("MIT"));
            foreach (var text in texts) Assert.That(RemoteServerHost.LicenceFile(text).Status, Is.EqualTo(200), text);
            Assert.That(texts, Is.EquivalentTo(Directory.GetFiles(Path.Combine(Root(), "Licences")).Select(Path.GetFileName)
                .Concat(new[] { "THIRD-PARTY-NOTICES.txt", "LICENSE.md" })), "a button for each text the host has");
        });
    }

    /// <summary>A text that comes late (CodeRabbit on fork #903) never takes the place of one chosen after it, nor hides
    /// the list the operator went back to. The host's answers are held and given in the order the test wants.</summary>
    [Test]
    public void A_text_that_comes_late_never_takes_the_place_of_a_later_choice()
    {
        const string before = """
            const made = {};
            const make = () => ({ on: {}, kids: [], hidden: false, textContent: '', addEventListener(k, f) { this.on[k] = f; },
              append(...k) { this.kids.push(...k); }, replaceChildren(...k) { this.kids = k; } });
            globalThis.document = { getElementById: id => made[id] ??= make(), createElement: make };
            const tr = s => s, LN_NAV_PANELS = [], openExternal = () => {}, renderAbout = () => {}, lnOpen = (id, from, draw) => draw();
            const held = {};
            globalThis.fetch = url => new Promise(go => { held[url.split('/').pop()] = text => go({ ok: true, text: async () => text }); });

            """;
        const string after = """

            const press = e => e.on.pointerdown({ stopPropagation() {} });
            const rest = () => new Promise(r => setTimeout(r, 0));
            const answer = async (file, text) => { held[file](text); await rest(); };
            const button = file => made['cr-files'].kids[Credits.TEXTS.findIndex(t => t[0] === file)];
            const now = () => made['cr-list'].hidden ? made['cr-text'].textContent : 'the list';
            (async () => {
              const seen = [];
              press(made['ab-credits']); await answer('THIRD-PARTY-NOTICES.txt', ''); seen.push(now());
              press(button('dotnet.txt')); press(button('skia.txt'));
              await answer('skia.txt', 'Skia text'); seen.push(now());
              await answer('dotnet.txt', '.NET text'); seen.push(now());
              press(button('photino.txt')); press(made['cr-tolist']); await rest();
              await answer('photino.txt', 'Photino text'); seen.push(now());
              press(button('photino.txt')); await answer('photino.txt', 'Photino text'); seen.push(now());
              process.stdout.write(JSON.stringify(seen));
            })();
            """;
        Assert.That(RunNode(before + Page(Path.Combine("js", "credits.js")) + after),
            Is.EqualTo("""["the list","Skia text","Skia text","the list","Photino text"]"""));
    }

    private static string RunNode(string script)
    {
        var info = new ProcessStartInfo("node", "-") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        Process? node;
        try { node = Process.Start(info); }
        catch (System.ComponentModel.Win32Exception) { Assert.Ignore("node is not installed"); return ""; }
        using (node)
        {
            var errors = node!.StandardError.ReadToEndAsync();
            var output = node.StandardOutput.ReadToEndAsync();
            node.StandardInput.Write(script);
            node.StandardInput.Close();
            Assert.That(node.WaitForExit(30000), Is.True, "node ended");
            Assert.That(node.ExitCode, Is.Zero, errors.Result);
            return output.Result;
        }
    }
}
