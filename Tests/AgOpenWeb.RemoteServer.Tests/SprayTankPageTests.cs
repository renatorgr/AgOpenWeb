// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The sprayer's tank on the page (fork only): the SprayTank frame (104, one JSON object) read by <c>transport.js</c>,
/// where <c>js/spray-tank.js</c> puts the bar the tank runs out at, and the strip and the panel's elements.
/// </summary>
[TestFixture]
public class SprayTankPageTests
{
    [Test]
    public void The_frame_carries_the_tank_and_the_page_reads_it()
    {
        var said = RunTransport(WireCodec.EncodeSprayTank("{\"tool\":\"Sprayer\",\"leftL\":412,\"by\":\"module\"}"));
        Assert.That(said, Is.EqualTo("Sprayer|412|module"));
    }

    // A line north along e = 0 with a point at every 100 m, in a field 400 m long; the tool at (0, 50).
    [TestCase(0, 120, "0.0,170.0", TestName = "Driven_north_it_is_that_far_ahead")]
    [TestCase(Math.PI, 30, "0.0,20.0", TestName = "Driven_the_other_way_it_is_behind_the_lines_way")]
    [TestCase(0, 360, "none", TestName = "Past_the_end_of_the_field_the_tank_does_the_pass")]
    [TestCase(0, 0, "0.0,50.0", TestName = "An_empty_tank_is_at_the_tool")]
    public void The_place_the_tank_runs_out_is_walked_along_the_line(double heading, double metres, string at)
    {
        var line = "[0,100,200,300,400,500].map(n => ({ e: 0, n }))";
        Assert.That(RunOut(line, "0.4", "50", heading, metres), Is.EqualTo(at));
    }

    [Test]
    public void On_a_bend_it_is_measured_along_the_line_and_off_the_line_there_is_none()
    {
        const string corner = "[{ e: 0, n: 0 }, { e: 0, n: 100 }, { e: 50, n: 100 }]";
        Assert.Multiple(() =>
        {
            Assert.That(RunOut(corner, "0", "80", 0, 50), Is.EqualTo("30.0,100.0"));
            Assert.That(RunOut(corner, "20", "50", 0, 10), Is.EqualTo("none"), "20 m off the line, 8 m wide");
            Assert.That(RunOut(corner, "0", "80", 0, 200), Is.EqualTo("none"), "the line ends first");
            Assert.That(RunOut(corner, "0", "80", 0, double.NaN), Is.EqualTo("none"));
        });
    }

    // Tool › Type shows Sprayer Tank… unless the tool's picture is an implement that does not spray (Renato, 26 Dec 2026:
    // his manure spreader showed it). The picture's row: its work, or none (Sections only).
    [TestCase("{ work: 'manure' }", true, 0, false, TestName = "A_manure_spreader_has_no_tank")]
    [TestCase("{ work: 'seeded' }", true, 0, false, TestName = "A_seed_drill_has_no_tank")]
    [TestCase("{ work: null }", true, 0, false, TestName = "A_combines_header_has_no_tank")]
    [TestCase("{ work: 'sprayed' }", true, 0, true, TestName = "A_sprayer_has_its_tank")]
    [TestCase("undefined", true, 0, true, TestName = "With_no_picture_nothing_says_it_is_not_a_sprayer")]
    [TestCase("{ work: 'manure' }", false, 0, true, TestName = "With_the_pictures_switched_off_it_is_shown_as_before")]
    [TestCase("{ work: 'manure' }", true, 600, true, TestName = "A_tank_size_given_can_still_be_taken_away")]
    public void Sprayer_Tank_is_shown_for_a_tool_that_may_spray(string row, bool drawingsOn, double sizeL, bool shown)
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "spray-tank.js"));
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var said = Node(js[..js.IndexOf("const SprayTank", StringComparison.Ordinal)]
            + $"process.stdout.write(String(tankRowShown({row}, {(drawingsOn ? "true" : "false")}, {sizeL.ToString("R", c)})));");
        Assert.That(said, Is.EqualTo(shown ? "true" : "false"));
    }

    [Test]
    public void Every_sprayer_picture_and_no_other_does_the_work_sprayed()
    {
        var draw = File.ReadAllText(Path.Combine(WwwRoot(), "js", "map-draw.js"));
        var rows = Regex.Matches(draw, @"\{ id: (\d+), type: \d, vehicles: \[[\d, ]*\], work: (null|'(\w+)')")
            .ToDictionary(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), m => m.Groups[3].Value);
        var pictures = Enum.GetValues<AgOpenWeb.Models.Configuration.ToolPicture>()
            .Where(p => p != AgOpenWeb.Models.Configuration.ToolPicture.None).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(pictures.Where(p => p.ToString().Contains("Sprayer")), Is.Not.Empty);
            foreach (var p in pictures)
            {
                Assert.That(rows.ContainsKey((int)p), Is.True, $"{p} has a row in IMPLEMENT_PICTURES");
                Assert.That(rows.GetValueOrDefault((int)p) == "sprayed", Is.EqualTo(p.ToString().Contains("Sprayer")),
                    $"{p}: Tool › Type shows Sprayer Tank… for a sprayer only");
            }
            Assert.That(File.ReadAllText(Path.Combine(WwwRoot(), "js", "config-panels.js")), Does.Contain("SprayTank.syncToolRow();"),
                "the Tool page asks at each refresh");
            Assert.That(Regex.IsMatch(File.ReadAllText(Path.Combine(WwwRoot(), "index.html")),
                "<div id=\"tc-tankrow\">\\s*<div class=\"cfg-label\">Sprayer tank</div>\\s*<div class=\"fo-grid\"><button class=\"fo-btn\" id=\"tc-tank\">"),
                Is.True, "the label and the button are hidden together");
        });
    }

    [Test]
    public void The_page_has_the_strip_the_panel_and_the_commands()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "spray-tank.js"));
        Assert.Multiple(() =>
        {
            foreach (Match m in Regex.Matches(js, @"\$\('([a-z-]+)'\)"))
                Assert.That(html, Does.Contain("id=\"" + m.Groups[1].Value + "\""), m.Groups[1].Value);
            Assert.That(html.IndexOf("/js/spray-tank.js", StringComparison.Ordinal),
                Is.LessThan(html.IndexOf("/js/frame.js", StringComparison.Ordinal)), "before the frame loop that draws it");
            foreach (var cmd in new[] { "'tank.fill|'", "'tank.fill|' + n", "'tank.setup|' + v.join(',')", "'tank.forgetStop'" })
                Assert.That(js, Does.Contain("transport.send(" + cmd + ")"));
            Assert.That(File.ReadAllText(Path.Combine(WwwRoot(), "js", "frame.js")), Does.Contain("SprayTank.draw(canvas)"));
        });
    }

    [Test]
    public void The_readout_and_the_tank_are_one_box()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        var box = Regex.Match(html, "<div id=\"sprayerbox\">(.*?)</button>\\s*</div>", RegexOptions.Singleline).Groups[1].Value;
        Assert.Multiple(() =>
        {
            Assert.That(box, Does.Contain("id=\"sprayerbar\"").And.Contain("id=\"tankbar\""));
            // the module's readout, the tank's part, the module's alarm => open, alarm
            Assert.That(Box(readout: true, tank: true, alarm: false), Is.EqualTo("open"));
            Assert.That(Box(readout: true, tank: false, alarm: true), Is.EqualTo("open alarm"));
            Assert.That(Box(readout: false, tank: true, alarm: true), Is.EqualTo("open"), "a module gone quiet leaves no red box");
            Assert.That(Box(readout: false, tank: false, alarm: false), Is.EqualTo(""));
        });
    }

    [Test]
    public void The_readout_is_short_enough_for_one_line()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Readout(tankFilled: false), Is.EqualTo("204| / 200|set 3.1 bar · 123 L sprayed"));
            Assert.That(Readout(tankFilled: true), Is.EqualTo("204| / 200|set 3.1 bar"), "the litres left stand beside it");
        });
    }

    // SprayerAlarms' bits: 1 and 2 the pressure, 4, 8 and 16 the flow, 32 no data (every reading old).
    [TestCase(0, "", "", "", "")]
    [TestCase(1, "bad: Low pressure", "", "", "alarm")]
    [TestCase(2, "bad: High pressure", "", "", "alarm")]
    [TestCase(4, "", "bad: Flow too low", "", "alarm")]
    [TestCase(8, "", "bad: Flow too high", "", "alarm")]
    [TestCase(16, "", "bad: Flow with the sections off", "", "alarm")]
    [TestCase(1 | 4, "bad: Low pressure", "bad: Flow too low", "", "alarm")]
    [TestCase(8 | 16, "", "bad: Flow too high · Flow with the sections off", "", "alarm")]
    [TestCase(32, "", "", "No data from the sprayer", "silent alarm")]
    public void An_alarm_marks_the_reading_it_is_about(int alarms, string pressure, string flow, string words, string bar)
    {
        var marked = Alarmed(alarms).Split('|');
        Assert.Multiple(() =>
        {
            Assert.That(marked[0], Is.EqualTo(pressure), "pressure");
            Assert.That(marked[1], Is.EqualTo(flow), "flow");
            Assert.That(marked[2], Is.EqualTo(words), "before the readings");
            Assert.That(marked[3], Is.EqualTo(bar), "the readout");
            Assert.That(marked[4], Is.Empty, "nothing left once the alarm is over");
        });
    }

    [Test]
    public void An_alarm_fills_only_its_reading_red()
    {
        var css = File.ReadAllText(Path.Combine(WwwRoot(), "css", "map-hud.css"));
        var box = Regex.Match(css, @"#sprayerbox\.alarm \{([^}]*)\}").Groups[1].Value;
        Assert.Multiple(() =>
        {
            Assert.That(box, Does.Contain("border-color: #ff3b3b"), "the box is framed");
            Assert.That(box, Does.Not.Contain("background"), "the readings that are right keep their colours");
            Assert.That(css, Does.Match(@"#sprayerbar \.spr-item\.bad[^{]*\{[^}]*background: #d32f2f; color: #fff"));
        });
    }

    private static string OverlaysPart(string from, string to)
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "overlays.js"));
        int start = js.IndexOf(from, StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThan(0), from);
        return js[start..js.IndexOf(to, start, StringComparison.Ordinal)];
    }

    // Elements with only what the readout uses: classes, text and children found by class.
    private const string FakePage = """
        const tr = (s, v) => s.replace(/\{(\w+)\}/g, (_, k) => v[k]);
        function el(...cls) {
          const set = new Set(cls), found = {};
          return {
            dataset: {}, textContent: '', className: '', appendChild() {}, children: found,
            classList: { toggle(c, on) { on ? set.add(c) : set.delete(c); }, get list() { return [...set].join(' '); } },
            matches: s => s.split('.').filter(Boolean).every(c => set.has(c)),
            querySelector: s => found[s] || (found[s] = el()), querySelectorAll: () => [],
          };
        }
        const ids = {};
        const document = { getElementById: id => ids[id] || (ids[id] = el()), createElement: () => el(), createTextNode: () => null };

        """;

    private static string Box(bool readout, bool tank, bool alarm) => Node(FakePage
        + OverlaysPart("const sprayerBar = ", "const SPRAYER_ALARMS")
        + $"sprayerBar.classList.toggle('open', {(readout ? "true" : "false")}); sprayerBar.classList.toggle('alarm', {(alarm ? "true" : "false")});\n"
        + $"sprayerBox.querySelector = () => {(readout || tank ? "sprayerBar" : "null")};\n"
        + "syncSprayerBox(); process.stdout.write(sprayerBox.classList.list);");

    private static string ReadoutPage(bool tankFilled) => FakePage
        + OverlaysPart("const sprayerBar = ", "// Bottom nav. Swap icons")
        + $$"""
          const SprayTank = { filled: () => {{(tankFilled ? "true" : "false")}} };
          const config = null, tick = null, lastTick = { speed: 2 };
          const statusBar = { sprayer: { pressureBar: 3.2, flowLpm: 12.4, totalLitres: 123.2, masterOn: true, sections: 31, moduleChecks: true,
            rateLha: 204, targetLha: 200, pressureNeededBar: 3.1, minPressureBar: 1.5, maxPressureBar: 5, alarms: 0 } };

          """;

    // What the readout marks with these alarms, then what is left of it with none.
    private static string Alarmed(int alarms) => Node(ReadoutPage(tankFilled: true)
        + $$"""
          const marks = () => {
            const item = s => { const e = sprayerBar.querySelector(s), why = e.querySelector('.spr-why').textContent; return e.classList.list + (why && ': ' + why); };
            return [item('.spr-ip'), item('.spr-if'), sprayerBar.querySelector('.spr-msg').textContent,
              sprayerBar.classList.list.replace('open', '').trim()];
          };
          statusBar.sprayer.alarms = {{alarms}}; renderSprayerBar();
          const on = marks();
          statusBar.sprayer.alarms = 0; renderSprayerBar();
          process.stdout.write(on.join('|') + '|' + marks().join(''));
          """);

    private static string Readout(bool tankFilled) => Node(ReadoutPage(tankFilled)
        + """
          renderSprayerBar();
          process.stdout.write(['.spr-r', '.spr-target', '.spr-note'].map(s => sprayerBar.querySelector(s).textContent).join('|'));
          """);

    private static string RunOut(string line, string e, string n, double heading, double metres)
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "spray-tank.js"));
        var draw = File.ReadAllText(Path.Combine(WwwRoot(), "js", "map-draw.js"));
        var c = System.Globalization.CultureInfo.InvariantCulture;
        return Node(Regex.Match(draw, @"function insideRing\(.*?\n\}", RegexOptions.Singleline).Value + "\n"
            + js[..js.IndexOf("const SprayTank", StringComparison.Ordinal)]
            + $"const ring = [{{ e: -50, n: 0 }}, {{ e: 100, n: 0 }}, {{ e: 100, n: 400 }}, {{ e: -50, n: 400 }}];\n"
            + $"const p = tankRunOut({line}, {{ e: {e}, n: {n}, heading: {heading.ToString("R", c)} }}, {metres.ToString("R", c)}, ring, 8);\n"
            + "process.stdout.write(p ? p.e.toFixed(1) + ',' + p.n.toFixed(1) : 'none');");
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
            window.RemoteTransport.create({ onSprayTank: v => process.stdout.write([v.tool, v.leftL, v.by].join('|')) }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(frame)}}');
            """);
        return Node(script.ToString());
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-tank-" + Guid.NewGuid().ToString("N") + ".js");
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
