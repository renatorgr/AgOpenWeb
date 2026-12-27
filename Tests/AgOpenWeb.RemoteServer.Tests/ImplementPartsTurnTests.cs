// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The implements' parts turn while they work (fork only; asked by an installer who uses the beta, 27 Dec 2026): rake and
/// tedder rotors, spreader discs, mower knives and power harrow tines by the clock, rollers, finger wheels and a combine's
/// reel with the way driven. Every picture of the page's list is drawn by the page's own code (<c>js/map-draw.js</c>, the
/// whole file) in node, on a canvas that writes down what it is asked to draw; names the file takes from the other scripts
/// are stand-ins that do nothing.
/// </summary>
[TestFixture]
public class ImplementPartsTurnTests
{
    // Twenty frames of work at 2 m/s, then the same picture 0.2 s later: which ones changed. Lifted, standing with a section
    // on and with Rolling Wheels off, none does (once the rotors have run out). The seed drill (1) is left out: its wheels
    // turn when it is lifted, as before (MapTyresPageTests).
    [Test]
    public void The_pictures_with_parts_that_turn_move_only_while_they_work()
    {
        var r = Run("""
            const turns = { working: [], lifted: [], standing: [], off: [] };
            for (const pic of IMPLEMENT_PICTURES) {
              if (pic.id === 1) continue;
              const look = (name, o) => { const a = go(pic, 30, o), b = go(pic, 2, o); if (a !== b) turns[name].push(pic.id); };
              look('working', { on: true, step: 0.2, rolling: true });
              look('lifted', { on: false, step: 0.2, rolling: true });
              look('standing', { on: true, step: 0, rolling: true });
              look('off', { on: true, step: 0.2, rolling: false });
            }
            out(Object.entries(turns).map(([k, v]) => `${k}: ${v.sort((a, b) => a - b).join(' ')}`).join('\n'));
            """);
        Assert.That(r, Is.EqualTo("working: 3 5 6 7 8 13 16 17 18 19 20 25 26 28 29 30 31\nlifted: \nstanding: \noff: "));
    }

    // The clock's angle (degrees) and the rollers' way (m) after a second of work at 2 m/s, a second lifted, a frame after a
    // gap of 1.5 s and one after a jump of 20 m; the rotors run up and down gradually, never backwards.
    [Test]
    public void The_rotors_run_up_and_down_gradually_and_nothing_jumps_over_a_gap_or_a_new_position()
    {
        var r = Run("""
            const pic = IMPLEMENT_PICTURES.find(p => p.id === 16), on = { on: true, step: 0.2, rolling: true };
            const at = () => [implSpin * 180 / Math.PI, implRoll], says = [];
            let before = at();
            const say = name => { const a = at(); says.push(`${name} ${((a[0] - before[0] + 360) % 360).toFixed(1)} ${(a[1] - before[1]).toFixed(3)}`); before = a; };
            go(pic, 1, on); say('first');
            go(pic, 10, on); say('starting');
            go(pic, 30, on); before = at(); go(pic, 10, on); say('working');
            go(pic, 10, { ...on, on: false }); say('lifted');
            go(pic, 30, { ...on, on: false }); before = at(); go(pic, 10, { ...on, on: false }); say('still');
            go(pic, 40, on); before = at(); clock += 1500; go(pic, 1, on); say('gap');
            go(pic, 40, on); before = at(); north += 20; go(pic, 1, on); say('jump');
            go(pic, 40, on); before = at(); go(pic, 10, { ...on, step: -0.2 }); say('backwards');
            out(says.join('\n'));
            """);
        var lines = r.Split('\n').ToDictionary(l => l.Split(' ')[0], l => l.Split(' ')[1..].Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray());
        Assert.Multiple(() =>
        {
            Assert.That(lines["first"], Is.EqualTo(new[] { 0.0, 0.0 }), r);
            Assert.That(lines["starting"][0], Is.InRange(40, 75), "running up: " + r);
            Assert.That(lines["starting"][1], Is.EqualTo(0.5).Within(0.001), "a quarter of the 2 m driven: " + r);
            Assert.That(lines["working"][0], Is.EqualTo(90).Within(1), "a quarter of a turn in a second: " + r);
            Assert.That(lines["lifted"][0], Is.InRange(20, 50), "running out: " + r);
            Assert.That(lines["lifted"][1], Is.Zero, "a roller lifted stands still: " + r);
            Assert.That(lines["still"], Is.EqualTo(new[] { 0.0, 0.0 }), r);
            Assert.That(lines["gap"], Is.EqualTo(new[] { 0.0, 0.0 }), r);
            Assert.That(lines["jump"], Is.EqualTo(new[] { 0.0, 0.0 }), r);
            Assert.That(lines["backwards"][1], Is.EqualTo(-0.5).Within(0.001), "rolled back the way driven: " + r);
        });
    }

    // A roller's bars on top go forward as it rolls (the frame has y backwards) and there is always one to see; the tedder's
    // neighbours turn against each other, so their arms stay between one another; the two rotors of the twin rake too.
    [Test]
    public void A_roller_rolls_forward_and_rotors_beside_each_other_turn_against_each_other()
    {
        var r = Run("""
            implRoll = 0;
            const bars = [], counts = new Set();
            for (let k = 0; k < 40; k++) { const b = iRollBars(0.26, 10).sort((a, c) => a - c); counts.add(b.length); bars.push(b); implRoll += 0.01; }
            const middle = b => b.reduce((m, y) => Math.abs(y) < Math.abs(m) ? y : m, 9);
            const forward = bars.slice(1).filter((b, i) => b.some(y => Math.abs(y - (middle(bars[i]) - 0.01)) < 0.001)).length;
            const arms = () => { const a = []; const keep = hdrStroke; hdrStroke = (c, segs) => a.push(segs[0]); iTyre = () => {};
              iTedderRotor(canvas, 0, 0, 0.8, 1); iTedderRotor(canvas, 1.5, 0, 0.8, -1); hdrStroke = keep; return a; };
            const angle = (g, x) => Math.atan2(g[3], g[2] - x) * 180 / Math.PI;
            implSpin = 0; const a = arms(); implSpin = 0.2; const b = arms();
            const second = a.findIndex((g, i) => i > 0 && g[0] > 0.8);
            out(JSON.stringify({ forward, fewest: Math.min(...counts), most: Math.max(...counts),
              left: +(angle(b[0], 0) - angle(a[0], 0)).toFixed(2), right: +(angle(b[second], 1.5) - angle(a[second], 1.5)).toFixed(2) }));
            """);
        Assert.That(r, Is.EqualTo("{\"forward\":39,\"fewest\":4,\"most\":5,\"left\":11.46,\"right\":-11.46}"));
    }

    // Skia's GPU drawing leaves dots of many short lines in one path on the map's plane (a 9 m rake's tines, 27 Dec 2026):
    // the straight ones go as pairs of points, and the bent ones a few in each path.
    [Test]
    public void Many_lines_are_never_drawn_in_one_path()
    {
        var r = Run("""
            const segs = [];
            for (let k = 0; k < 50; k++) segs.push([k, 0, k, 1]);
            for (let k = 0; k < 45; k++) segs.push([k, 2, k, 3, k + 0.5, 4]);
            drew.length = 0; hdrStroke(canvas, segs, null);
            const numbers = d => d.split(' ')[1].split(',').filter(Boolean).length;
            const points = drew.filter(d => d.startsWith('drawPoints ')), paths = drew.filter(d => d.startsWith('drawPath '));
            out(JSON.stringify({ calls: drew.length, lines: points.map(numbers).map(n => n / 4), bent: paths.map(numbers).map(n => n / 9) }));
            """);
        Assert.That(r, Is.EqualTo("{\"calls\":4,\"lines\":[50],\"bent\":[20,20,5]}"));
    }

    // What the file takes from the other scripts, and a run of frames 0.1 s apart. go draws the picture n times and gives
    // what the last frame drew, without where on the map it was.
    private const string Setup = """
        const drew = [];
        const num = a => a.flat(9).map(v => typeof v === 'number' ? v.toFixed(4) : '').join(',');
        const canvas = new Proxy({}, { get: (t, k) => k === 'getSaveCount' || k === 'save' ? () => 1
          : /^draw/.test(k) ? (...a) => { drew.push(k + ' ' + num(a)); } : () => {} });
        const nothing = new Proxy(function () {}, { get: (t, k) => k === Symbol.toPrimitive ? () => 0 : k === 'then' ? undefined : nothing,
          apply: () => nothing, construct: () => nothing, set: () => true });
        const CK = new Proxy({ LTRBRect: (...a) => a, RRectXY: (r, x, y) => [...r, x, y], MOVE_VERB: 0, LINE_VERB: 1, QUAD_VERB: 2,
          CONIC_VERB: 3, CUBIC_VERB: 4, CLOSE_VERB: 5,
          Path: { MakeFromCmds: c => Object.assign([...c], { delete() {} }) } }, { get: (t, k) => k in t ? t[k] : nothing });
        const own = { CK, FX: { MAP_DRAWINGS: 1 }, extraOn: () => true, performance: { now: () => own.clock }, canvas, drew,
          clock: 1000, north: 100, speed: 0,
          config: null, tick: null, scene: { sections: [] }, statusBar: null, perspM: null, camE: 0, camN: 0, vw: 1000, vh: 800,
          renderPose: () => ({ e: 0, n: own.north, heading: 0, speed: own.speed }), renderTool: () => ({ e: 0, n: own.north - 3, heading: 0 }) };
        const scope = new Proxy(own, { has: (t, k) => typeof k === 'string' && (k in t || !(k in globalThis)),
          get: (t, k) => k === Symbol.unscopables ? undefined : k in t ? t[k] : nothing });
        """;

    private const string Body = """
        treadPaint = () => true;
        const out = v => process.stdout.write(String(v));
        function go(pic, n, o) {
          for (let k = 0; k < n; k++) {
            clock += 100; north += o.step; speed = Math.abs(o.step) * 10;
            config = { display: { rollingWheels: o.rolling }, gps: {},
              vehicle: { type: pic.vehicles[0], trackWidth: 1.8, wheelbase: 2.7, threePointHitchLength: -1.2, hitchLength: -1.7, frontHitchLength: 3.4 },
              tool: { type: pic.type, picture: pic.id, totalWidth: 6, workingPointFromHitch: 1.2, trailingHitchLength: 4,
                trailingToolToPivotLength: 0.5, tankTrailingHitchLength: 3, pictureColor: 0xC0392B } };
            tick = { sections: [o.on ? 2 : 0, 0], pose: { e: 0, n: north, heading: 0, speed }, op: {}, crossTrackError: 0 };
            drew.length = 0;
            implPartsTurn(); pic.draw(canvas, config.tool, config.vehicle);
          }
          return drew.join('\n');
        }

        """;

    private static string Run(string body)
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "map-draw.js"));
        var script = Setup + "\nwith (scope) {\n" + js + "\n" + Body + body + "\n}\n";
        var path = Path.Combine(Path.GetTempPath(), "aow-parts-turn-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script, new UTF8Encoding(false));
        try
        {
            var start = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(path);
            Process p;
            try { p = Process.Start(start)!; }
            catch (System.ComponentModel.Win32Exception) { Assert.Ignore("node is not installed"); throw; }
            using (p)
            {
                var stdout = p.StandardOutput.ReadToEndAsync();
                var stderr = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(30_000)) { p.Kill(entireProcessTree: true); Assert.Fail("node did not finish in 30 s"); }
                p.WaitForExit(); // the streams to their end
                Assert.That(p.ExitCode, Is.Zero, stderr.Result);
                return stdout.Result;
            }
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
