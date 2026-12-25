// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Implement;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Replay;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// Replay a Day on the screen: the host's /replay/ routes on a day made up here, and <c>js/day-replay.js</c> run in node on
/// what those routes answer: when it opens and closes, what it shows of a piece, and that it sends nothing.
/// </summary>
[TestFixture]
public class DayReplayPageTests
{
    private const string Day = "2026-05-04";
    private string _folder = "";
    private bool _steering;

    [SetUp]
    public void MakeFolder()
    {
        _folder = Path.Combine(Path.GetTempPath(), "aow-replaypage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        _steering = false;
    }

    [TearDown]
    public void RemoveFolder() => Directory.Delete(_folder, true);

    // ---- the routes

    [Test]
    public void The_routes_give_the_days_one_day_and_one_piece()
    {
        WriteDay();
        var host = Host();
        var days = Json(host.ReplayPart("days")).GetProperty("days");
        var runs = Json(host.ReplayPart("day/" + Day)).GetProperty("runs");
        Assert.Multiple(() =>
        {
            Assert.That(days.GetArrayLength(), Is.EqualTo(1));
            Assert.That(days[0].GetProperty("day").GetString(), Is.EqualTo(Day));
            Assert.That(runs.GetArrayLength(), Is.EqualTo(1));
        });
        var run = Json(host.ReplayPart($"run/{Day}/{runs[0].GetProperty("id").GetString()}"));
        Assert.That(run.GetProperty("passes").GetArrayLength(), Is.EqualTo(1));
    }

    [TestCase("")]
    [TestCase("day")]
    [TestCase("day/2026-05-05")]
    [TestCase("day/../../appsettings")]
    [TestCase("run/2026-05-04/9999")]
    [TestCase("run/2026-05-04")]
    [TestCase("other")]
    public void A_day_or_a_piece_there_is_not_is_not_found(string path)
    {
        WriteDay();
        Assert.That(Host().ReplayPart(path).Status, Is.EqualTo(404));
    }

    [Test]
    public void With_AutoSteer_on_no_day_is_read_and_a_host_without_the_service_has_none()
    {
        WriteDay();
        _steering = true;
        Assert.Multiple(() =>
        {
            Assert.That(Host().ReplayPart("days").Status, Is.EqualTo(409));
            Assert.That(new RemoteServerHost().ReplayPart("days").Status, Is.EqualTo(404));
        });
    }

    // ---- the page

    [Test]
    public void A_day_is_opened_and_a_piece_of_it_shown_at_its_first_pass()
    {
        var r = Page("""
            open(); await settled();
            out(shows('dr-list') + ' ' + shows('dr-show') + ' ' + byId('dr-days').children.length + ' ' + byId('dr-runs').children.length);
            byId('dr-runs').children[0].fire('click'); await settled(); frame();
            out(shows('dr-list') + ' ' + shows('dr-show'));
            out([...byId('dr-tb').children].map(row => row.children.map(c => c.textContent).join('|')).join('\n'));
            out(['dr-pass', 'dr-steer', 'dr-fix', 'dr-xte', 'dr-shift', 'dr-v0', 'dr-v1', 'dr-v2'].map(id => byId(id).textContent).join('|'));
            out(sent.length);
            """);
        Assert.That(r, Is.EqualTo(new[]
        {
            "true false 1 1",
            "false true",
            // The pass, its start, the average, the furthest and the share within 5 cm of the implement, the two rolls.
            "2L|12:00:00|−4.0 cm|−4 cm|100 %|−2.0°|+1.0°",
            "Pass 2L|AutoSteer on|RTK Fixed|Tractor 5 cm right|Line moved 3 cm right|4cm left|−2.0°|+1.0°",
            "0",
        }));
    }

    [Test]
    public void It_plays_on_at_the_speed_chosen_and_stops_at_the_end()
    {
        var r = Page("""
            open(); await settled(); byId('dr-runs').children[0].fire('click'); await settled(); frame();
            const clock = () => byId('dr-clock').textContent;
            out(clock());
            byId('dr-pp').fire('click'); frame(100); out(clock());           // 1x: a tenth of a second
            byId('dr-spd').children[4].fire('click');                        // 30x
            for (let i = 0; i < 10; i++) frame(100);
            out(clock());
            for (let i = 0; i < 40; i++) frame(100);
            out(clock() + ' ' + byId('dr-pp').textContent);
            byId('dr-pp').fire('click'); frame(100); out(clock());           // from the start again
            """);
        Assert.That(r, Is.EqualTo(new[]
            { "12:00:00 / 12:01:00", "12:00:00 / 12:01:00", "12:00:30 / 12:01:00", "12:01:00 / 12:01:00 ▶", "12:00:03 / 12:01:00" }));
    }

    [TestCase("tick.op.autoSteer = true;", "AutoSteer is on.")]
    [TestCase("lastTick.speed = 1;", "The tractor is moving.")] // 3.6 km/h
    public void On_the_screen_in_control_it_neither_opens_nor_stays_over_the_map_while_working(string working, string why)
    {
        var r = Page($$"""
            {{working}} open(); await settled(); out(DayReplay.open + ' ' + asked.length + ' ' + toasts.pop());
            Object.assign(tick.op, { autoSteer: false }); lastTick.speed = 0;
            open(); await settled(); frame(); out(DayReplay.open);
            {{working}} frame(); out(DayReplay.open + ' ' + byId('dayreplay').classList.contains('open') + ' ' + toasts.pop());
            """);
        Assert.That(r, Is.EqualTo(new[]
        {
            "false 0 A day can be replayed with the tractor stopped and AutoSteer off. " + why,
            "true",
            "false false The replay was closed. " + why,
        }));
    }

    [TestCase("iHoldControl = false; tick.op.autoSteer = true; lastTick.speed = 3;")] // a screen that only looks
    [TestCase("statusBar.simEnabled = true; lastTick.speed = 3;")]                    // the simulator drives, no tractor
    [TestCase("lastTick.speed = 0.5;")]                                               // a receiver's noise
    [TestCase("lastTick = null; tick = null;")]                                       // no position yet
    public void It_opens_where_nobody_is_being_driven_from(string set)
    {
        Assert.That(Page(set + " open(); await settled(); frame(); out(DayReplay.open + ' ' + toasts.length);"), Is.EqualTo(new[] { "true 0" }));
    }

    [TestCase("answers = {};", "That recording can no longer be read.")]
    [TestCase("status = 409;", "A day can be replayed with the tractor stopped and AutoSteer off. AutoSteer is on.")]
    [TestCase("offline = true;", "No answer from AgOpenWeb.")]
    public void What_cannot_be_read_is_said(string set, string text)
    {
        Assert.That(Page(set + " open(); await settled(); out(byId('dr-msg').textContent + byId('dr-msg').hidden);"), Is.EqualTo(new[] { text + "false" }));
    }

    [Test]
    public void With_nothing_recorded_it_says_how_a_day_is_recorded()
    {
        var r = Page("answers = { days: '{\"days\":[]}' }; open(); await settled(); out(byId('dr-cols').hidden + ' ' + byId('dr-msg').textContent);");
        Assert.That(r[0], Does.StartWith("true No recorded days on this computer yet. A day is recorded while"));
    }

    [Test]
    public void An_answer_that_comes_after_it_was_closed_or_something_else_was_asked_is_let_go()
    {
        var r = Page("""
            open(); await settled();
            byId('dr-runs').children[0].fire('click'); byId('dr-close1').fire('click'); await settled();
            out(DayReplay.open + ' ' + byId('dr-show').hidden);
            open(); await settled();
            const row = byId('dr-runs').children[0];
            row.fire('click'); byId('dr-days').children[0].fire('click'); await settled();
            out(shows('dr-list') + ' ' + shows('dr-show'));
            """);
        Assert.That(r, Is.EqualTo(new[] { "false true", "true false" }));
    }

    [Test]
    public void While_it_is_open_no_key_reaches_the_map_and_Escape_goes_back_then_closes()
    {
        var r = Page("""
            out(key('ArrowLeft'));                     // closed: the map's, the simulator's
            open(); await settled(); out(key('a'));
            byId('dr-runs').children[0].fire('click'); await settled(); frame();
            key('ArrowRight'); frame(0); out(byId('dr-clock').textContent);
            out(key('Escape') + ' ' + shows('dr-list') + ' ' + DayReplay.open);
            key('Escape'); out(DayReplay.open);
            """);
        Assert.That(r, Is.EqualTo(new[] { "reached", "kept", "12:00:05 / 12:01:00", "kept true true", "false" }));
    }

    [Test]
    public void A_table_row_a_finger_on_a_chart_and_the_time_bar_move_the_cursor()
    {
        var r = Page("""
            open(); await settled(); byId('dr-runs').children[0].fire('click'); await settled(); frame();
            const clock = () => { frame(0); return byId('dr-clock').textContent.split(' ')[0]; };
            const bar = byId('dr-time');                                       // 400 px wide, 8 px left at each end
            bar.fire('pointerdown', { clientX: 200 }); out(clock());
            bar.fire('pointermove', { clientX: 392 }); out(clock());
            bar.fire('pointerup'); bar.fire('pointermove', { clientX: 8 }); out(clock());
            byId('dr-c1').fire('pointerdown', { clientX: 58 }); out(clock());  // the chart's left edge
            byId('dr-c1').fire('pointerup');
            bar.fire('pointerdown', { clientX: 300 }); bar.fire('pointerup');
            byId('dr-tb').children[0].fire('click'); out(clock());
            """);
        Assert.That(r, Is.EqualTo(new[] { "12:00:30", "12:01:00", "12:01:00", "12:00:00", "12:00:00" }));
    }

    // ---- worked out without the page

    [Test]
    public void The_cursor_is_on_the_last_row_before_it_and_a_heading_turns_the_short_way()
    {
        var r = Page("""
            const t = [0, 100, 200, 5000];
            out([-5, 0, 99, 100, 4999, 9999].map(ms => c.rowAt(t, ms)).join());
            out([c.between([10, 20], 0, 0.5), c.between([10, null], 0, 0.5), c.between([null, 20], 0, 0.5)].join('|'));
            out([c.headingBetween([3590, 10], 0, 0.5), c.headingBetween([10, 3590], 0, 0.5), c.headingBetween([900, 1100], 0, 0.5)].join());
            out([0, -1, 4, -16, null].map(c.passName).join('|'));
            out([c.clock(43200), c.clock(43265, true), c.clock(86400 + 61, true)].join());
            """);
        Assert.That(r, Is.EqualTo(new[] { "0,0,0,1,2,3", "15|10|", "0,0,1000", "1R|1L|5R|16L|", "12:00,12:01:05,0:01:01" }));
    }

    [Test]
    public void The_scales_are_round_and_hold_what_they_must()
    {
        var r = Page("""
            const many = [...Array(99).fill(4), 90];                // one value far out does not flatten the rest
            out([c.offScale([]), c.offScale([1, -4]), c.offScale([1, -12]), c.offScale([900]), c.offScale(many)].join());
            out([[0, 0], [-1.2, 3.4], [2, 9]].map(([lo, hi]) => { const s = c.rollScale(lo, hi); return s.lo + '..' + s.hi + '/' + s.step; }).join());
            out([c.timeStep(60, 330, 60), c.timeStep(300, 330, 60), c.timeStep(20000, 330, 60)].join());
            """);
        Assert.That(r, Is.EqualTo(new[] { "5,5,15,200,5", "0..0.5/0.5,-2..4/2,0..10/2", "15,60,7200" }));
    }

    [Test]
    public void The_charts_show_the_pass_the_cursor_is_on_five_minutes_or_everything()
    {
        var r = Page("""
            const passes = [{ from: 10, to: 100 }, { from: 130, to: 400 }], end = 600000;
            out([c.windowOf('pass', 20000, end, passes), c.windowOf('pass', 110000, end, passes), c.windowOf('pass', 590000, end, passes),
              c.windowOf('pass', 0, end, [])].join(' '));
            const w = c.windowOf('5', 100000, end, passes);
            out([w, c.windowOf('5', 300000, end, passes, w), c.windowOf('5', 400000, end, passes, w), c.windowOf('5', 0, 200000, passes)].join(' '));
            out(c.windowOf('all', 5, end, passes));
            """);
        Assert.That(r, Is.EqualTo(new[]
            { "5000,105000 110000,405000 125000,590000 0,600000", "70000,370000 70000,370000 300000,600000 0,200000", "0,600000" }));
    }

    [Test]
    public void A_charts_line_keeps_the_highest_and_lowest_of_each_pixel_and_breaks_where_nothing_was_recorded()
    {
        var r = Page("""
            const t = [0, 10, 20, 30, 1000, 2000, 9000, 9100], v = [1, 9, -9, 2, 3, null, 5, 6];
            out(JSON.stringify(c.trace(t, i => v[i], 0, 10000, ms => ms / 100)));       // a pixel is 100 ms
            const on = [1, 1, 0, 1, 1, 0, 1, 1];
            out(JSON.stringify(c.stretches(t, i => on[i] === 1)));
            out(JSON.stringify(c.stretches([0, 100, 5000, 5100], () => true)));         // recording stopped in between
            """);
        Assert.That(r, Is.EqualTo(new[]
            { "[[0,1,0,-9,0,9,0,2,10,3],[90,5,91,6]]", "[[0,10],[30,1000],[9000,9100]]", "[[0,100],[5000,5100]]" }));
    }

    [Test]
    public void The_page_has_every_element_draws_it_each_frame_and_sends_nothing()
    {
        string js = Script(), html = Html(), frame = File.ReadAllText(Path.Combine(WwwRoot(), "js", "frame.js"));
        var used = Regex.Matches(js, @"'((?:dr|fm)-[a-z0-9]+|dayreplay)'").Select(m => m.Groups[1].Value)
            .Where(id => !Regex.IsMatch(id, "^dr-(btn|row|sub|line|note|card|cardhead|dash|val|num|one|v[012]?)$")).Distinct().ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(used, Has.Length.GreaterThan(30));
            Assert.That(used.Where(id => !html.Contains($"id=\"{id}\"", StringComparison.Ordinal)), Is.Empty);
            Assert.That(html, Does.Contain("<script src=\"/js/day-replay.js\"></script>"));
            Assert.That(frame, Does.Contain("DayReplay.tick(_now);").And.Contain("!DayReplay.open"));
            Assert.That(js, Does.Not.Contain("transport"));
        });
    }

    // ---- made up here

    /// <summary>A minute on pass 2L at 7.2 km/h, north, a fix every tenth of a second: the pass at east 0, the line
    /// moved 3 cm right of it and the tractor 2 cm right of that, the implement 5 m behind and 4 cm left of the pass, its roll +1°, the tractor's -2°.</summary>
    private void WriteDay()
    {
        var sb = new StringBuilder("tablet_utc,pass,autosteer,xte_cm,line_shift_cm,pivot_e,pivot_n,tractor_heading,tractor_speed_kmh,"
            + "tractor_fix,tractor_roll,work_e,work_n,impl_heading,impl_roll_used,impl_work_input,impl_fix\n");
        for (int i = 0; i <= 600; i++)
        {
            double n = i * 0.2;
            string clock = TimeSpan.FromSeconds(43200 + i * 0.1).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
            sb.Append(CultureInfo.InvariantCulture, $"{Day}T{clock}Z,2L,1,2,3,0.05,{n:F2},0,7.2,4,-2,-0.04,{n - 5:F2},0,1,1,4\n");
        }
        Directory.CreateDirectory(Path.Combine(_folder, ImplementGpsLog.FolderName));
        File.WriteAllText(Path.Combine(_folder, ImplementGpsLog.FolderName, $"ImplementGps_{Day}.csv"), sb.ToString());
    }

    private RemoteServerHost Host()
    {
        var settings = Substitute.For<ISettingsService>();
        settings.Settings.Returns(new AppSettings { FieldsDirectory = Path.Combine(_folder, "Fields") });
        return new RemoteServerHost
        {
            DayReplay = new DayReplayService(_folder, Substitute.For<IFieldService>(), settings, () => _steering, null, TimeZoneInfo.Utc),
        };
    }

    private static JsonElement Json(SimpleWebServer.Response response)
    {
        Assert.That(response.Status, Is.EqualTo(200));
        return JsonDocument.Parse(response.Body).RootElement;
    }

    /// <summary>Runs <c>js/day-replay.js</c> on a page with index.html's elements, the host's own answers for the day made up
    /// here, then <paramref name="body"/>; the lines it gave to <c>out</c>.</summary>
    private string[] Page(string body)
    {
        WriteDay();
        var host = Host();
        byte[] day = host.ReplayPart("day/" + Day).Body;
        string id = JsonDocument.Parse(day).RootElement.GetProperty("runs")[0].GetProperty("id").GetString()!;
        string answers = JsonSerializer.Serialize(new System.Collections.Generic.Dictionary<string, string>
        {
            ["days"] = Encoding.UTF8.GetString(host.ReplayPart("days").Body),
            ["day/" + Day] = Encoding.UTF8.GetString(day),
            [$"run/{Day}/{id}"] = Encoding.UTF8.GetString(host.ReplayPart($"run/{Day}/{id}").Body),
        });
        string ids = JsonSerializer.Serialize(Regex.Matches(Html(), "id=\"([^\"]+)\"").Select(m => m.Groups[1].Value)
            .Where(i => i.StartsWith("dr-", StringComparison.Ordinal) || i is "dayreplay" or "fm-replay"));
        var script = new StringBuilder($$"""
            const byIds = new Map(), byId = id => { if (!byIds.has(id)) throw new Error('no element ' + id); return byIds.get(id); };
            const pen = new Proxy({}, { get: (_, k) => k === 'measureText' ? () => ({ width: 30 }) : () => {}, set: () => true });
            class El {
              constructor() { this.on = {}; this.children = []; this.text = ''; this.hidden = false; this.dataset = {}; this.classes = new Set(); this.clientWidth = 400; this.clientHeight = 200; }
              set id(v) { byIds.set(v, this); }
              set className(v) { this.classes = new Set(v.split(' ')); }
              get classList() { const c = this.classes; return { add: k => c.add(k), remove: k => c.delete(k), contains: k => c.has(k), toggle: (k, on) => on ? c.add(k) : c.delete(k) }; }
              get textContent() { return this.text + this.children.map(x => x.textContent).join(''); }
              set textContent(v) { this.text = String(v); this.children = []; }
              append(...x) { this.children.push(...x); }
              replaceChildren(...x) { this.text = ''; this.children = x; }
              setAttribute() {} setPointerCapture() {}
              getContext() { return pen; }
              getBoundingClientRect() { return { left: 0, width: 400 }; }
              addEventListener(type, f) { (this.on[type] ||= []).push(f); }
              fire(type, e = {}) { for (const f of this.on[type] || []) f({ stopPropagation() {}, preventDefault() {}, ...e }); }
            }
            for (const id of {{ids}}) new El().id = id;
            byId('dr-win').append(...['pass', '5', 'all'].map(w => { const b = new El(); b.dataset.w = w; return b; }));
            const document = { getElementById: byId, createElement: () => new El(), documentElement: { dataset: { theme: 'day' }, lang: 'en' } };
            const window = { devicePixelRatio: 1 }, getComputedStyle = () => ({ getPropertyValue: () => '' });
            class Path2D { moveTo() {} lineTo() {} closePath() {} }
            const keyed = [], addEventListener = (type, f) => keyed.push(f);
            const key = k => { let kept = false; for (const f of keyed) f({ key: k, stopImmediatePropagation() { kept = true; }, preventDefault() {} }); return kept ? 'kept' : 'reached'; };
            let iHoldControl = true, lastTick = { speed: 0 }, tick = { op: { autoSteer: false } }, statusBar = { simEnabled: false }, config = {};
            const tr = (s, v) => s.replace(/\{(\w+)\}/g, (_, k) => String(v[k]));
            const isMetric = () => true, toolWidthM = () => 3, lnCloseAll = () => {}, tractorImg = { complete: false };
            const toDisplayUnit = v => v, unitLabel = u => ({ kmh: 'km/h' })[u] || u, fmtUnit = (v, u, d) => v.toFixed(d) + ' ' + unitLabel(u);
            const toasts = [], showToast = t => toasts.push(t), sent = [], transport = { send: s => sent.push(s) };
            const lines = [], out = v => lines.push(String(v));
            const asked = []; let answers = {{answers}}, status = 200, offline = false;
            globalThis.fetch = async url => {
              asked.push(url);
              if (offline) throw new TypeError('Failed to fetch');
              const text = answers[url.replace('/replay/', '')], s = status !== 200 ? status : text ? 200 : 404;
              return { ok: s === 200, status: s, json: async () => JSON.parse(text) };
            };
            const settled = () => new Promise(done => setTimeout(done, 5));
            let clockMs = 1000; const frame = (ms = 16) => DayReplay.tick(clockMs += ms);
            const open = () => byId('fm-replay').fire('pointerdown'), shows = id => !byId(id).hidden;

            """);
        script.AppendLine(Script()).AppendLine("const c = DayReplay.calc;");
        script.AppendLine("(async () => {").AppendLine(body);
        script.AppendLine("process.stdout.write(JSON.stringify(lines));\n})().catch(e => { console.error(e); process.exit(1); });");
        return JsonSerializer.Deserialize<string[]>(Node(script.ToString()))!;
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-dayreplay-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script);
        try
        {
            var start = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true };
            start.StandardOutputEncoding = Encoding.UTF8;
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

    private static string Script() => File.ReadAllText(Path.Combine(WwwRoot(), "js", "day-replay.js"));
    private static string Html() => File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
