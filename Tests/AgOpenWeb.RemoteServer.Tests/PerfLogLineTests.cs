// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The diagnostics line's numbers kept in the log (fork only; Renato, 28 Dec 2026: is the map as smooth on the tablet
/// with Moving Parts on as with them off?). The page adds up LINK, CTRL, TICK and the Moving Parts state over the stretch
/// of its minute report (<c>js/perf-log.js</c>), and the hub writes one line of the report in the app's log
/// (<see cref="PerfLogLine"/>), which the day's log keeps.
/// </summary>
[TestFixture]
public class PerfLogLineTests
{
    private const string Full =
        "gl=webgl2\trenderer=Mali-G57 MC2\tfps=29.8\tdrawMs=12.3 / 41.0\tframes=29.6/s over 60 s\traf=60.1/s\t" +
        "frameGapMs=33.8 / 120.4, 3 over 100, 0 over 500\tcameraMs=0.4 / 2.0\toverlayMs=3.1 / 9.9\t" +
        "hostFrameMs=0.6 / 3.0, 12/s\ttickGapMs=100.2 / 180.0\tlongTasks=0\tlink=3.2 / 9.8\tctrl=1.2 / 3.4\t" +
        "tick=99.8 / 97.1 of 100 Hz, worst gap 14.2 ms\tparts=on\tmoving=92 %\tworking=64 %\tcanvas=1920x1200\tua=x";

    [Test]
    public void A_report_is_one_line_of_its_numbers()
    {
        Assert.That(PerfLogLine.Text(Full), Is.EqualTo(
            "FPS 29.6 over 60 s; draw 12.3 / 41.0 ms; frame to frame 33.8 / 120.4 ms, 3 over 100, 0 over 500; held 0; " +
            "LINK 3.2 / 9.8 ms; CTRL 1.2 / 3.4 ms; TICK 99.8 / 97.1 of 100 Hz, worst gap 14.2 ms; Moving Parts on; " +
            "moving 92 %, working 64 %"));
    }

    [Test]
    public void A_page_from_before_it_gives_the_numbers_it_has()
    {
        const string old = "gl=webgl2\tfps=11.0\tdrawMs=71.0 / 140.2\tframes=10.8/s over 48 s, page hidden in it\t" +
            "frameGapMs=92.0 / 912.5, 61 over 100, 3 over 500\tlongTasks=12, 210.0 / 480.0 ms\tua=x";
        Assert.That(PerfLogLine.Text(old), Is.EqualTo(
            "FPS 10.8 over 48 s, page hidden in it; draw 71.0 / 140.2 ms; frame to frame 92.0 / 912.5 ms, 61 over 100, " +
            "3 over 500; held 12, 210.0 / 480.0 ms"));
    }

    [TestCase("gl=webgl2\tfps=0.0\tua=x")]                // the page's first half second: no stretch yet
    [TestCase("gl=webgl2\tframes=fast\tua=x")]            // not the page's words
    [TestCase("")]
    public void A_report_with_no_stretch_is_no_line(string report)
    {
        Assert.That(PerfLogLine.Text(report), Is.Null);
    }

    [Test]
    public void The_rate_is_taken_in_Hz_too_and_a_long_part_is_cut()
    {
        var text = PerfLogLine.Text("frames=30.0 Hz over 61 s\tparts=" + new string('y', 500) + "\nforged\tmoving=50 %");
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.StartWith("FPS 30.0 over 61 s; Moving Parts " + new string('y', 80) + "; moving 50 %"));
            Assert.That(text, Does.Not.Contain("\n"));
            Assert.That(text!.Length, Is.LessThan(150));
        });
    }

    [Test]
    public void The_dump_names_the_new_numbers()
    {
        var d = new ClientDiagnostics();
        var conn = Guid.NewGuid();
        d.Report(conn, Full);
        var text = d.Summary(c => c == conn);
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("LINK, round trip to the host (ms, avg / max): 3.2 / 9.8"));
            Assert.That(text, Does.Contain("CTRL, GPS fix to PGN sent on the host (ms, avg / max): 1.2 / 3.4"));
            Assert.That(text, Does.Contain("TICK, the host's control loop (avg / lowest of target): 99.8 / 97.1 of 100 Hz, worst gap 14.2 ms"));
            Assert.That(text, Does.Contain("Moving Parts: on"));
            Assert.That(text, Does.Contain("Tractor moving (share of host ticks): 92 %"));
            Assert.That(text, Does.Contain("Working, a section on (share of host ticks): 64 %"));
        });
    }

    // The page: perf-log.js run in node over the globals it reads (config, extraOn, tick, transport, sendClientDiag).
    private static string Page(string body) => Node("""
        let config = { display: { rollingWheels: true } }, tick = null, sentReports = 0;
        const FX = { MAP_DRAWINGS: 262144 }, extraOn = bit => !((config.forkExtrasOff >>> 0) & bit);
        const sent = [], transport = { send: c => sent.push(c) };
        const timers = [], setInterval = (f, ms) => timers.push([f, ms]);
        const performance = { now: () => 1234.5 };
        function sendClientDiag() { sentReports++; const r = {}; PerfLog.report((k, v) => { r[k] = v; }); reports.push(r); }
        const reports = [];
        const tickAt = (speed, sections) => { tick = { pose: { speed }, sections }; PerfLog.tick(); };

        """ + Js("perf-log.js") + "\n" + body);

    [Test]
    public void The_page_adds_up_the_stretch_and_starts_again_after_each_report()
    {
        string said = Page("""
            PerfLog.status({ gpsToPgnLatencyMs: 1.0, controlLoopHz: 100, controlLoopTargetHz: 100, controlLoopWorstMs: 11 });
            PerfLog.status({ gpsToPgnLatencyMs: 3.0, controlLoopHz: 96.5, controlLoopTargetHz: 100, controlLoopWorstMs: 19.5 });
            PerfLog.status({ gpsToPgnLatencyMs: 0, controlLoopHz: 0, controlLoopTargetHz: 100, controlLoopStalled: true });
            PerfLog.pong(2); PerfLog.pong(8); PerfLog.pong(-1);
            tickAt(2.5, [1, 0]); tickAt(2.5, [0, 0]); tickAt(0, [1, 1]); tickAt(-1.2, [2]);
            const r = {}; PerfLog.report((k, v) => { r[k] = v; });
            const again = {}; PerfLog.report((k, v) => { again[k] = v; });
            timers[0][0]();
            console.log(JSON.stringify({ r, again, sent, every: timers[0][1], sentReports }));
            """);
        Assert.That(said.Trim(), Is.EqualTo(
            "{\"r\":{\"link\":\"5.0 / 8.0\",\"ctrl\":\"2.0 / 3.0\"," +
            "\"tick\":\"98.3 / 96.5 of 100 Hz, worst gap 19.5 ms, not ticking in 1 Status frames\"," +
            "\"parts\":\"on\",\"moving\":\"75 %\",\"working\":\"50 %\"}," +
            "\"again\":{},\"sent\":[\"diag.ping|1234.5\"],\"every\":5000,\"sentReports\":0}"));
    }

    [Test]
    public void Switching_Moving_Parts_sends_the_report_at_once_so_a_stretch_has_one_state()
    {
        string said = Page("""
            tickAt(3, [1]); tickAt(3, [1]);
            config = { display: { rollingWheels: false } };
            tickAt(3, [0]);
            config = { display: { rollingWheels: true }, forkExtrasOff: FX.MAP_DRAWINGS };
            tickAt(0, [0]);
            const last = {}; PerfLog.report((k, v) => { last[k] = v; });
            config = null; tickAt(3, [1]);
            const none = {}; PerfLog.report((k, v) => { none[k] = v; });
            console.log(JSON.stringify({ reports, last, none, sentReports }));
            """);
        Assert.That(said.Trim(), Is.EqualTo(
            "{\"reports\":[{\"parts\":\"on\",\"moving\":\"100 %\",\"working\":\"100 %\"}," +
            "{\"parts\":\"off\",\"moving\":\"100 %\",\"working\":\"0 %\"}]," +
            "\"last\":{\"parts\":\"on, Map drawings off\",\"moving\":\"0 %\",\"working\":\"0 %\"},\"none\":{},\"sentReports\":2}"));
    }

    [Test]
    public void The_page_loads_it_and_feeds_it_from_its_frames_and_its_report()
    {
        string html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        string core = Js("core.js"), alerts = Js("alerts.js");
        Assert.Multiple(() =>
        {
            Assert.That(html.IndexOf("<script src=\"/js/perf-log.js\"></script>", StringComparison.Ordinal),
                Is.GreaterThan(0).And.LessThan(html.IndexOf("<script src=\"/js/frame.js\"></script>", StringComparison.Ordinal)));
            Assert.That(core, Does.Contain("if (isTick && typeof PerfLog !== 'undefined') PerfLog.tick();"));
            Assert.That(core, Does.Contain("if (typeof PerfLog !== 'undefined') PerfLog.status(s);"));
            Assert.That(core, Does.Contain("if (typeof PerfLog !== 'undefined') PerfLog.pong(rtt);"));
            Assert.That(alerts, Does.Contain("if (typeof PerfLog !== 'undefined') PerfLog.report(put);"));
            Assert.That(alerts.IndexOf("PerfLog.report(put)", StringComparison.Ordinal),
                Is.LessThan(alerts.IndexOf("put('ua', navigator.userAgent)", StringComparison.Ordinal)),
                "before the long user agent, so the report's cut at 1900 never takes them");
        });
    }

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }

    private static string Js(string file) => File.ReadAllText(Path.Combine(WwwRoot(), "js", file));

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-perf-log-" + Guid.NewGuid().ToString("N") + ".js");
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
}
