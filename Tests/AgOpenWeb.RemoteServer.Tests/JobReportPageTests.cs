// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Job;
using AgOpenWeb.Services.Fields;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The job's report on the page (fork only): the JobReport frame (102, one JSON object) read by <c>transport.js</c>,
/// the rows <c>js/job-report.js</c> makes of it, and the button and panel in Fields and Jobs.
/// </summary>
[TestFixture]
public class JobReportPageTests
{
    private static AgOpenWeb.Services.Fields.JobReportView View(bool counted)
    {
        var report = JobReport.None.WithOff("AutoSteer off: GPS data lost") with
        {
            DistanceM = 12_345, UTurns = 31, WorkedSqM = 52_000, MovingSeconds = 7200, RtkFixedSeconds = 6480,
            RtkFloatSeconds = 360, AutoSteerSeconds = 5400, NtripDrops = 2, WorkChanges = 70, WorkShortDrops = 4,
            Litres = 1480, FirstMovingAt = new DateTime(2026, 12, 25, 8, 5, 0), LastMovingAt = new DateTime(2026, 12, 25, 11, 40, 0),
        };
        var view = new JobReportView("Couto", "2026-12-25_Sow", "Sowing", "", new DateTime(2026, 12, 25, 8, 0, 0),
            DateTime.Now, "InProgress", true, 9000, 7000, 50_000, double.NaN, counted, report);
        return view;
    }

    // The frame's JSON, as the page gets it.
    private static string Json(bool counted)
    {
        var frame = WireCodec.EncodeJobReport(View(counted));
        using var r = new BinaryReader(new MemoryStream(frame));
        Assert.That(r.ReadByte(), Is.EqualTo(WireCodec.JobReport));
        int n = r.ReadInt32();
        return Encoding.UTF8.GetString(r.ReadBytes(n));
    }

    [Test]
    public void The_frame_carries_the_report_and_the_page_reads_it()
    {
        var said = RunTransport(WireCodec.EncodeJobReport(View(counted: true)));
        Assert.That(said, Is.EqualTo("Couto|2026-12-25_Sow|true|31|AutoSteer off: GPS data lost:1|NaN"));
    }

    [Test]
    public void The_rows_say_the_report_in_the_operators_units()
    {
        Assert.Multiple(() =>
        {
            var rows = Rows(Json(counted: true));
            Assert.That(rows, Does.Contain("Ground worked=5.20 ha"));
            Assert.That(rows, Does.Not.Contain("Ground covered now"), "the ground covered is not known: left out");
            Assert.That(rows, Does.Contain("Work time=2:30"));
            Assert.That(rows, Does.Contain("Pace=2.0 ha/h"));
            Assert.That(rows, Does.Contain("Driven=12.35 km"));
            Assert.That(rows, Does.Contain("U-turns=31"));
            Assert.That(rows, Does.Contain("RTK fixed=90 %"));
            Assert.That(rows, Does.Contain("AutoSteer on=75 %"));
            Assert.That(rows, Does.Contain("AutoSteer off=1 time\n"));
            Assert.That(rows, Does.Contain("NTRIP lost=2 times"));
            Assert.That(rows, Does.Contain("Work switch=70 changes, 4 lifted under 2 s"));
            Assert.That(rows, Does.Contain("Sprayer litres=1480 L"));
            Assert.That(rows, Does.Contain("First and last move=25/12 08:05 – 25/12 11:40"));
            var old = Rows(Json(counted: false));
            Assert.That(old, Does.Contain("Work time=2:30"));
            Assert.That(old, Does.Not.Contain("U-turns"), "a job saved before the report: only its own numbers");
        });
    }

    [Test]
    public void Fields_and_Jobs_has_the_button_and_the_panel_asks_and_saves()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "job-report.js"));
        var fields = File.ReadAllText(Path.Combine(WwwRoot(), "js", "fields.js"));
        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain("id=\"fj-report\""));
            Assert.That(html, Does.Contain("<div id=\"jobreport\" class=\"ln-panel sa-panel\">"));
            Assert.That(html.IndexOf("/js/job-report.js", StringComparison.Ordinal),
                Is.GreaterThan(html.IndexOf("/js/fields.js", StringComparison.Ordinal)), "after the Fields and Jobs page's script");
            Assert.That(js, Does.Contain("transport.send('job.report|' + asked.field + '\\t' + asked.job)"));
            Assert.That(js, Does.Contain("transport.send('job.reportSave|' + asked.field + '\\t' + asked.job)"));
            Assert.That(fields, Does.Contain("document.getElementById('fj-report').disabled = !picked"), "only with a job picked");
        });
    }

    private static string Rows(string json)
    {
        var core = File.ReadAllText(Path.Combine(WwwRoot(), "js", "core.js"));
        var overlays = File.ReadAllText(Path.Combine(WwwRoot(), "js", "overlays.js"));
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "job-report.js"));
        var script = new StringBuilder();
        script.AppendLine("const statusBar = { isMetric: true };");
        script.AppendLine("const tr = (s, v) => s.replace(/\\{(\\w+)\\}/g, (_, k) => v[k]);");
        script.AppendLine(Regex.Match(core, @"const UNIT_DEFS = \{.*?\n\};", RegexOptions.Singleline).Value);
        foreach (var name in new[] { "isMetric", "unitLabel", "toDisplayUnit" })
            script.AppendLine(Regex.Match(core, $@"function {name}\(.*").Value);
        script.AppendLine(Regex.Match(core, @"function fmtUnit\(.*?\n\}", RegexOptions.Singleline).Value);
        foreach (var name in new[] { "fmtArea", "fmtRate" })
            script.AppendLine(Regex.Match(overlays, $@"function {name}\(.*").Value);
        script.AppendLine(Regex.Match(overlays, @"function fmtHoursMinutes\(.*?\n\}", RegexOptions.Singleline).Value);
        script.AppendLine(Regex.Match(js, @"function jobReportRows\(.*?\n\}", RegexOptions.Singleline).Value);
        script.AppendLine(Regex.Match(js, @"function jobReportTime\(.*?\n\}", RegexOptions.Singleline).Value);
        script.AppendLine($"process.stdout.write(jobReportRows(JSON.parse({System.Text.Json.JsonSerializer.Serialize(json)})).map(r => r[0] + '=' + r[1]).join('\\n'));");
        return Node(script.ToString());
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
            window.RemoteTransport.create({ onJobReport: r => process.stdout.write([r.field, r.job, r.live, r.report.uTurns,
              r.report.offReasons.map(x => x.reason + ':' + x.count).join(','), r.coveredSqM].join('|')) }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(frame)}}');
            """);
        return Node(script.ToString());
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-jobreport-" + Guid.NewGuid().ToString("N") + ".js");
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
