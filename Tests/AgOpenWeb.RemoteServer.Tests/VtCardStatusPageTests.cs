// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// What the VT card says while it has no screen to show looks at every implement the terminal has, not the first one in
/// the list: a tractor's own ECU can be a client of the terminal too, waiting with nothing loaded, and the card said
/// "No implement" while a sprayer's screens were loaded and held back by the sprayer itself (fork #830, #832). The page's
/// own function, run in node.
/// </summary>
[TestFixture]
public class VtCardStatusPageTests
{
    private const string Deutz = "{ name: '1', address: 240, state: 'waiting', progress: 0, objects: null, selectable: null }";
    private const string HiddenAmazone = "{ name: '2', address: 135, state: 'ready', progress: 100, objects: 8715, selectable: false }";
    private const string ShownAmazone = "{ name: '2', address: 135, state: 'ready', progress: 100, objects: 8715, selectable: true }";
    private const string Loading = "{ name: '3', address: 136, state: 'transferring', progress: 42, objects: null, selectable: null }";
    private const string Parsing = "{ name: '4', address: 137, state: 'parsing', progress: 100, objects: null, selectable: null }";
    private const string Refused = "{ name: '5', address: 138, state: 'failed', progress: 100, objects: null, selectable: null }";

    private static string Status(string list)
    {
        string js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "vt.js"));
        string functions = js.Substring(0, js.IndexOf("const Vt = ", StringComparison.Ordinal));
        return Node(functions + "\nconst s = vtPoolStatus(" + list + ");\n"
            + "console.log(s ? s.kind + ' ' + s.ws.address : 'none');\n").Trim();
    }

    [Test]
    public void A_loaded_implement_that_does_not_let_its_screens_be_shown_is_told_whoever_is_first()
    {
        Assert.That(Status($"[{Deutz}, {HiddenAmazone}]"), Is.EqualTo("hidden 135"));
        Assert.That(Status($"[{HiddenAmazone}, {Deutz}]"), Is.EqualTo("hidden 135"));
    }

    [Test]
    public void Screens_on_their_way_are_told_before_screens_held_back()
    {
        Assert.That(Status($"[{HiddenAmazone}, {Loading}]"), Is.EqualTo("loading 136"));
        Assert.That(Status($"[{Deutz}, {Parsing}, {HiddenAmazone}]"), Is.EqualTo("parsing 137"));
    }

    [Test]
    public void Refused_screens_are_told()
    {
        Assert.That(Status($"[{Deutz}, {Refused}]"), Is.EqualTo("failed 138"));
        Assert.That(Status($"[{Refused}, {HiddenAmazone}]"), Is.EqualTo("hidden 135"));
    }

    [Test]
    public void Nothing_to_tell_with_no_implement_or_screens_that_may_be_shown()
    {
        Assert.That(Status("[]"), Is.EqualTo("none"));
        Assert.That(Status("null"), Is.EqualTo("none"));
        Assert.That(Status("undefined"), Is.EqualTo("none"));
        Assert.That(Status($"[{Deutz}]"), Is.EqualTo("none"));
        Assert.That(Status($"[{Deutz}, {ShownAmazone}]"), Is.EqualTo("none"));
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-vt-status-" + Guid.NewGuid().ToString("N") + ".js");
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

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
