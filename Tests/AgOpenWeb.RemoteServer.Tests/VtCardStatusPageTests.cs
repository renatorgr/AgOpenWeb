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

    private static string Functions()
    {
        string js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "vt.js"));
        return js.Substring(0, js.IndexOf("const Vt = ", StringComparison.Ordinal));
    }

    private static string Status(string list) =>
        Node(Functions() + "\nconst s = vtPoolStatus(" + list + ");\n"
            + "console.log(s ? s.kind + ' ' + s.ws.address : 'none');\n").Trim();

    private const string Choice = "{ port: 'COM4', canlink: '192.168.5.126:30002', address: '192.168.5.20', name: 'HAT' }";

    /// <summary>What Connect sends for the connection chosen: the one chosen, and nothing when only the number of
    /// terminals was changed (that connects the one in use again by itself) or nothing was chosen.</summary>
    [TestCase("'adapter'", Choice, "null", "false", "vt.adapter|COM4")]
    [TestCase("'canlink'", Choice, "null", "false", "vt.canlink|192.168.5.126:30002")]
    [TestCase("'gateway'", Choice, "null", "false", "vt.gateway|192.168.5.20\tHAT")]
    [TestCase("'canlink'", Choice, "{ canlink: '192.168.5.126:30002' }", "true", "null")]
    [TestCase("'canlink'", Choice, "{ canlink: '192.168.5.126:30002' }", "false", "vt.canlink|192.168.5.126:30002")]
    [TestCase("'canlink'", Choice, "{ canlink: '192.168.5.126:30001' }", "true", "vt.canlink|192.168.5.126:30002")]
    [TestCase("'canlink'", Choice, "{ canlink: '192.168.5.126:30002', adapter: 'COM4' }", "true", "vt.canlink|192.168.5.126:30002")]
    [TestCase("'gateway'", Choice, "{ gateway: '192.168.5.20', gatewayName: 'HAT' }", "true", "null")]
    [TestCase("'gateway'", Choice, "{ gateway: '192.168.5.20', gatewayName: 'HAT', canlink: '192.168.5.126' }", "true", "vt.gateway|192.168.5.20\tHAT")]
    [TestCase("'canlink'", "{ canlink: '' }", "null", "false", "null")]
    [TestCase("'adapter'", "{ port: '' }", "null", "false", "null")]
    public void Connect_sends_the_connection_chosen(string kind, string choice, string link, string countChanged, string sent) =>
        Assert.That(Node(Functions() + $"\nconsole.log(String(vtConnectCommand({kind}, {choice}, {link}, {countChanged})));\n").Trim(),
            Is.EqualTo(sent));

    [Test]
    public void The_card_names_the_connection_in_use()
    {
        string Where(string link) => Node(Functions() + $"\nconsole.log(vtWhere({link}));\n").Trim();
        Assert.That(Where("{ canlink: '192.168.5.126:30002', gateway: '192.168.5.20', gatewayName: 'HAT' }"), Is.EqualTo("192.168.5.126:30002"));
        Assert.That(Where("{ canlink: '', gateway: '192.168.5.20', gatewayName: 'HAT' }"), Is.EqualTo("HAT"));
        Assert.That(Where("{ gateway: '192.168.5.20', gatewayName: '' }"), Is.EqualTo("192.168.5.20"));
    }

    /// <summary>The terminal's own ACK key shows with an alarm on the screen and only then, over the last soft key
    /// places the alarm leaves empty: a sprayer's alarms have no key of their own, and could not be closed.</summary>
    [TestCase("null", 0, "null")]
    [TestCase("{ kind: 'data', keys: { keys: [] } }", 0, "null")]
    [TestCase("{ kind: 'alarm' }", 0, "wide")]
    [TestCase("{ kind: 'alarm', keys: { keys: Array(5).fill({}) } }", 0, "wide")]
    [TestCase("{ kind: 'alarm', keys: { keys: Array(6).fill({}) } }", 0, "half")]
    [TestCase("{ kind: 'alarm', keys: { keys: Array(11).fill({}) } }", 0, "half")]
    [TestCase("{ kind: 'alarm', keys: { keys: Array(12).fill({}) } }", 0, "mask")]
    [TestCase("{ kind: 'alarm', keys: { keys: Array(20).fill({}) } }", 0, "mask")]
    [TestCase("{ kind: 'alarm', keys: { keys: Array(14).fill({}) } }", 1, "wide")]
    public void The_ACK_key_shows_with_an_alarm_where_no_soft_key_is(string screen, int page, string place) =>
        Assert.That(Node(Functions() + $"\nconsole.log(String(vtAckPlace({screen}, {page}, 12)));\n").Trim(), Is.EqualTo(place));

    /// <summary>A key down on the card ends once, by the pointer that pressed it: let go on the key is a release, off it
    /// or lost an abort, and a second finger on the same key ends nothing.</summary>
    [TestCase("up 2 on, cancel 2 on, move 2 off, up 1 on, up 1 on", "p r ended")]
    [TestCase("move 1 on, move 1 off, up 1 off", "p a ended")]
    [TestCase("lost 2 on, lost 1 on", "p a ended")]
    public void A_key_is_let_go_by_the_finger_that_pressed_it(string events, string sent)
    {
        string js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "vt.js"));
        int from = js.IndexOf("function trackPress(", StringComparison.Ordinal), to = js.IndexOf("function wireKey(", StringComparison.Ordinal);
        string run = Node("const out = []; const send = (cmd, arg) => out.push(arg.split(',')[2]);\n" + js[from..to] + $$"""

            const heard = {}, names = { up: 'pointerup', cancel: 'pointercancel', move: 'pointermove', lost: 'lostpointercapture' };
            const el = { addEventListener: (n, f) => heard[n] = f, removeEventListener: n => delete heard[n] };
            trackPress(el, 1, 'a', 0, e => e.on, () => out.push('ended'));
            for (const ev of '{{events}}'.split(', ')) {
              const [name, id, where] = ev.split(' '), f = heard[names[name]];
              if (f) f({ pointerId: +id, on: where === 'on' });
            }
            console.log(out.join(' '));
            """);
        Assert.That(run.Trim(), Is.EqualTo(sent));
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
