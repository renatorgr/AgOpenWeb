// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using AgOpenWeb.Models;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The day's work sent to the shared folder, on the page (fork only): the DaySend frame (106, one JSON object) read by
/// <c>transport.js</c>, and the box on the Fork Extras page drawn by <c>js/day-send.js</c> (run in node over stand-ins for
/// its elements), whose buttons send only <c>daysend.*</c> and the hand tests' own <c>handtest.findFolder</c>.
/// </summary>
[TestFixture]
public class DaySendPageTests
{
    private const string Sent = """
        {"auto":true,"folder":"G:\\My Drive\\Agopenweb","sub":"Work records","busy":false,"status":"Sent 18:00: 2026-12-27 (5 files, 3.1 MB)",
         "last":{"day":"2026-12-27","at":"2026-12-27 18:00","names":["gps_2026-12-27_SURFACE4.zip","day_2026-12-27_SURFACE4.txt"]}}
        """;

    [Test]
    public void The_frame_carries_the_box_s_state_and_the_page_reads_it()
    {
        Assert.That(WireCodec.DaySend, Is.EqualTo(106));
        var said = RunTransport(WireCodec.EncodeDaySend(Sent.Replace("\n", "")));
        Assert.That(said, Is.EqualTo("true|G:\\My Drive\\Agopenweb|Work records|2026-12-27|2"));
    }

    [Test]
    public void The_box_says_the_folder_the_setting_and_the_last_send()
    {
        var box = Page($"DaySend.set({Sent.Replace("\n", "")});");
        Assert.Multiple(() =>
        {
            Assert.That(box["ds-folder"], Is.EqualTo("G:\\My Drive\\Agopenweb › Work records"));
            Assert.That(box["ds-auto"], Is.EqualTo("On|on"));
            Assert.That(box["ds-find"], Is.EqualTo("hidden"), "the folder is found: no Find button");
            Assert.That(box["ds-now"], Is.EqualTo("Send Today's Work Now|enabled"));
            Assert.That(box["ds-daylogs"], Is.EqualTo("hidden"), "the whole day's logs are on");
            Assert.That(box["ds-status"], Is.EqualTo("Sent 18:00: 2026-12-27 (5 files, 3.1 MB)|send-ok"), "a send that went: the green box");
            Assert.That(box["ds-last"], Is.EqualTo("Last sent 2026-12-27 18:00: 2026-12-27, gps_2026-12-27_SURFACE4.zip, day_2026-12-27_SURFACE4.txt"));
        });
    }

    [Test]
    public void With_no_folder_it_offers_to_find_it_and_sends_nothing()
    {
        var box = Page("""
            DaySend.set({ auto: false, folder: null, sub: 'Work records', busy: false, status: 'No shared folder: find it (Find Drive Folder) or set it in Hand Tests.', last: null });
            """, dayLogsOn: false);
        Assert.Multiple(() =>
        {
            Assert.That(box["ds-folder"], Is.EqualTo("none (find it, or set it in Hand Tests)"));
            Assert.That(box["ds-auto"], Is.EqualTo("Off|"));
            Assert.That(box["ds-find"], Is.EqualTo("shown"));
            Assert.That(box["ds-now"], Is.EqualTo("Send Today's Work Now|disabled"));
            Assert.That(box["ds-daylogs"], Is.EqualTo("shown"), "the whole day's logs off: said, as only the implement's GPS and the jobs go");
            Assert.That(box["ds-status"], Does.EndWith("|ds-bad"), "not sent: red, never the green box");
            Assert.That(box["ds-last"], Is.Empty);
        });
    }

    [Test]
    public void While_it_sends_the_button_waits()
    {
        var box = Page("DaySend.set({ auto: true, folder: 'D:/Drive/Agopenweb', sub: 'Work records', busy: true, status: 'Sending…', last: null });");
        Assert.That(box["ds-now"], Is.EqualTo("Sending…|disabled"));
    }

    [Test]
    public void The_buttons_send_the_commands_and_nothing_else()
    {
        var box = Page($"""
            DaySend.set({Sent.Replace("\n", "")});
            press('ds-auto'); press('ds-now');
            DaySend.set({"{"} auto: false, folder: null, busy: false {"}"});
            press('ds-find'); press('ds-now');
            """);
        Assert.That(box["sent"], Is.EqualTo("daysend.auto|0,daysend.now,handtest.findFolder"), "Send Now pressed with no folder sends nothing");
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "day-send.js"));
        var sends = System.Text.RegularExpressions.Regex.Matches(js, @"transport\.send\('([a-zA-Z.]+)").Select(m => m.Groups[1].Value);
        Assert.That(sends, Is.EquivalentTo(new[] { "daysend.auto", "daysend.now", "handtest.findFolder" }));
    }

    [Test]
    public void The_box_is_on_the_Fork_Extras_page_and_its_script_is_loaded_after_the_page_s()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        var core = File.ReadAllText(Path.Combine(WwwRoot(), "js", "core.js"));
        int panel = html.IndexOf("<div id=\"forkextras\"", StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(panel, Is.GreaterThan(0));
            foreach (var id in new[] { "ds-folder", "ds-auto", "ds-find", "ds-now", "ds-daylogs", "ds-status", "ds-last" })
                Assert.That(html.IndexOf($"id=\"{id}\"", StringComparison.Ordinal), Is.GreaterThan(panel), id);
            Assert.That(html.IndexOf("/js/day-send.js", StringComparison.Ordinal),
                Is.GreaterThan(html.IndexOf("/js/fork-extras.js", StringComparison.Ordinal)), "it reads extraOn and FX");
            Assert.That(core, Does.Contain("onDaySend(v) { if (typeof DaySend !== 'undefined') DaySend.set(v); }"));
        });
    }

    // day-send.js run over stand-ins for its elements; returns each element's state and the commands sent.
    private static Dictionary<string, string> Page(string actions, bool dayLogsOn = true)
    {
        var script = new StringBuilder($$"""
            const sent = [];
            const els = {};
            const el = id => els[id] || (els[id] = {
              id, textContent: '', hidden: false, disabled: false, listeners: {},
              classList: { set: new Set(), toggle(c, on) { on ? this.set.add(c) : this.set.delete(c); }, contains(c) { return this.set.has(c); } },
              addEventListener(type, f) { this.listeners[type] = f; },
            });
            globalThis.document = { getElementById: el };
            globalThis.transport = { send: c => sent.push(c) };
            globalThis.tr = (s, v) => s.replace(/\{(\w+)\}/g, (_, k) => v[k]);
            globalThis.FX = { DAY_LOGS: 67108864 };
            globalThis.extraOn = bit => {{(dayLogsOn ? "true" : "false")}};
            const press = id => els[id].listeners.pointerdown({ stopPropagation() {} });

            """);
        script.AppendLine(File.ReadAllText(Path.Combine(WwwRoot(), "js", "day-send.js")));
        script.AppendLine(actions);
        script.AppendLine("""
            const out = {
              'ds-folder': els['ds-folder'].textContent,
              'ds-auto': els['ds-auto'].textContent + '|' + [...els['ds-auto'].classList.set].join(' '),
              'ds-find': els['ds-find'].hidden ? 'hidden' : 'shown',
              'ds-now': els['ds-now'].textContent + '|' + (els['ds-now'].disabled ? 'disabled' : 'enabled'),
              'ds-daylogs': els['ds-daylogs'].hidden ? 'hidden' : 'shown',
              'ds-status': els['ds-status'].textContent + '|' + [...els['ds-status'].classList.set].join(' '),
              'ds-last': els['ds-last'].textContent,
              sent: sent.join(','),
            };
            process.stdout.write(JSON.stringify(out));
            """);
        return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(Node(script.ToString()))!;
    }

    private static string RunTransport(byte[] frame)
    {
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.WebCards));
        var script = new StringBuilder("""
            const sockets = [];
            globalThis.window = { addEventListener() {} };
            globalThis.document = { hidden: false, addEventListener() {} };
            globalThis.location = { protocol: 'http:', host: 'host', reload() {} };
            globalThis.setInterval = () => 0;
            globalThis.setTimeout = () => 0;
            class FakeSocket {
              constructor() { this.readyState = 0; sockets.push(this); }
              send() {}
              close() {}
            }
            FakeSocket.CONNECTING = 0; FakeSocket.OPEN = 1;
            globalThis.WebSocket = FakeSocket;

            """);
        script.AppendLine(File.ReadAllText(Path.Combine(WwwRoot(), "transport.js")));
        script.AppendLine($$"""
            const deliver = (s, b64) => { const b = Buffer.from(b64, 'base64'); s.onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
            window.RemoteTransport.create({ onDaySend: d => process.stdout.write([d.auto, d.folder, d.sub, d.last.day, d.last.names.length].join('|')) }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(frame)}}');
            """);
        return Node(script.ToString());
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-daysend-" + Guid.NewGuid().ToString("N") + ".js");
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
