// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The vehicle's tyres on the map (fork only; Sourcery on fork #606): the same tyres whether Rolling Wheels is on or off
/// (it only says whether they turn), still with it off and no jump when it goes on again, a seed drill's wheel not
/// rolled by the way driven while it was off, and Vehicle › Wheels › Tyres drawn on each vehicle type's own axles (a
/// tractor's front and rear, a combine's drive and steering wheels, an articulated tractor's halves). The page's own
/// drawing code (<c>js/map-draw.js</c>: <c>vehicleSk</c> and what it calls) is run in node with a canvas that draws
/// nothing and a <c>rollingTyreSk</c> that writes down each tyre, as the CI runner checks the client scripts with it.
/// </summary>
[TestFixture]
public class MapTyresPageTests
{
    // Each vehicle type with each of its dual wheel choices: 0 tractor (single, rear, front and rear), 1 combine, 2
    // articulated. With the tyre sizes set and without.
    [Test]
    public void Rolling_Wheels_on_or_off_draws_the_same_tyres()
    {
        var r = Run("""
            const seen = [], differ = [];
            for (const [type, duals] of [[0, 0], [0, 1], [0, 2], [1, 0], [1, 1], [2, 0], [2, 1]])
              for (const sized of [false, true]) {
                const name = `${type}/${duals}/${sized ? 'sized' : '-'}`;
                const on = boxes(frame({ type, duals, sized, rolling: true }, P(0)));
                const off = boxes(frame({ type, duals, sized, rolling: false }, P(0)));
                seen.push(`${name}:${on.length}`);
                if (on.join(' ') !== off.join(' ')) differ.push(`${name} on ${on.join(' ')} off ${off.join(' ')}`);
              }
            out(seen.join(' ') + (differ.length ? '\n' + differ.join('\n') : ''));
            """);
        Assert.That(r, Is.EqualTo(
            "0/0/-:4 0/0/sized:4 0/1/-:6 0/1/sized:6 0/2/-:8 0/2/sized:8 1/0/-:2 1/0/sized:2 1/1/-:4 1/1/sized:4 " +
            "2/0/-:4 2/0/sized:4 2/1/-:8 2/1/sized:8"));
    }

    // Driven 1 m a frame: two frames rolling, two with Rolling Wheels off, then on again 7 m further on. How far each
    // tyre turned in each frame, in metres.
    [Test]
    public void Rolling_Wheels_off_the_tyres_stand_still_and_on_again_they_do_not_jump()
    {
        var r = Run("""
            const lines = [];
            for (const type of [0, 1, 2]) {
              rollLast = null; rollMove = ROLL_STILL;
              const steps = [[0, true], [1, true], [2, false], [3, false], [10, true], [11, true]];
              const drawn = steps.map(([n, rolling]) => frame({ type, duals: 0, sized: false, rolling }, P(n)).map(t => t.dist));
              const turned = [];
              for (let i = 1; i < drawn.length; i++)
                turned.push([...new Set(drawn[i].map((d, k) => (d - drawn[i - 1][k]).toFixed(2)))].join('/'));
              lines.push(`${type}: ${turned.join(' ')}`);
            }
            out(lines.join('\n'));
            """);
        Assert.That(r, Is.EqualTo(
            "0: 1.00 0.00 0.00 0.00 1.00\n" +
            "1: 1.00 0.00 0.00 0.00 1.00\n" +
            "2: 1.00 0.00 0.00 0.00 1.00"));
    }

    // The seed drill's wheel (implWheelRoll): five frames driven 1 m each with Rolling Wheels off (the wheel drawn, not
    // on the ground), then a frame with it on, 1 m further. Only that last metre is rolled.
    [Test]
    public void A_seed_drill_wheel_is_not_rolled_by_the_way_driven_while_Rolling_Wheels_was_off()
    {
        var r = Run("""
            const rolled = [];
            for (let n = 0; n <= 6; n++) { rollFrame++; rolled.push(implWheelRoll('drill1', 0, n, 0, n >= 6).toFixed(2)); }
            out(rolled.join(' '));
            """);
        Assert.That(r, Is.EqualTo("0.00 0.00 0.00 0.00 0.00 0.00 1.00"));
    }

    // Front 440/65R28 (0.440 m wide, 1.283 m tall), rear 540/65R38 (0.540 m, 1.667 m) on a 1.8 m track. Each tyre drawn
    // as a cylinder: its tread (l and r the big tyres, f a tractor's front wheel), size and where its middle is across
    // (a front wheel's is drawn in the wheel's own frame, turned with it).
    [Test]
    public void The_tyre_sizes_are_drawn_on_each_vehicle_types_own_wheels()
    {
        var r = Run("""
            const say = ts => ts.map(t => `${t.tread} ${(t.x1 - t.x0).toFixed(3)}x${(t.yFront - t.yBack).toFixed(3)}${t.tread === 'f' ? '' : '@' + ((t.x0 + t.x1) / 2).toFixed(2)}`).join(', ');
            const lines = [];
            lines.push('tractor: ' + say(frame({ type: 0, duals: 0, sized: true, rolling: true }, P(0))));
            lines.push('combine: ' + say(frame({ type: 1, duals: 0, sized: true, rolling: true }, P(0))));
            const steering = sprites.filter(s => s.cy === -2.7)
              .map(s => `${(s.hx * 62 / 128).toFixed(3)}x${(s.hy * 78 / 128).toFixed(3)}@${s.cx.toFixed(2)}`).join(', ');
            lines.push('combine steering: ' + steering);
            lines.push('articulated: ' + say(frame({ type: 2, duals: 0, sized: true, rolling: true }, P(0))));
            mapDrawings = false;
            lines.push('off: ' + [0, 1, 2].map(type => frame({ type, duals: 0, sized: true, rolling: true }, P(0)).length).join(' '));
            out(lines.join('\n'));
            """);
        Assert.That(r, Is.EqualTo(
            "tractor: l 0.540x1.667@-0.90, r 0.540x1.667@0.90, f 0.440x1.283, f 0.440x1.283\n" +
            "combine: l 0.440x1.283@-0.90, r 0.440x1.283@0.90\n" +
            "combine steering: 0.540x1.667@0.90, 0.540x1.667@-0.90\n" +
            "articulated: l 0.540x1.667@-0.90, r 0.540x1.667@0.90, l 0.440x1.283@-0.90, r 0.440x1.283@0.90\n" +
            "off: 0 0 0"));
    }

    // What the drawing needs from the rest of the page, drawing nothing; rollingTyreSk and drawVehSprite write down what
    // they are asked to draw. frame() draws the vehicle once at pose p with the settings given.
    private const string Setup = """
        let config = null, tick = null, implOwnLinks = false, mapDrawings = true;
        let tractorReady = true, skTractor = null, frontWheelReady = true, skFrontWheel = null;
        const tractorImg = {}, frontWheelImg = {}, harvesterSpr = { img: {} }, artFrontSpr = { img: {} }, artRearSpr = { img: {} };
        const FX = { MAP_DRAWINGS: 1 };
        const extraOn = () => mapDrawings;
        const TREADS = { l: { n: 'l' }, r: { n: 'r' }, f: { n: 'f' } };
        const treadPaint = () => true;
        const pic = { width: () => 256, height: () => 256 };
        const CK = { LTRBRect: (...a) => a, MakeImageFromCanvasImageSource: () => pic, FilterMode: {}, MipmapMode: {}, ClipOp: {},
          Paint: class { setColorFilter() {} }, ColorFilter: { MakeBlend: () => ({}) }, Color: () => 0, BlendMode: {} };
        const SKP = {};
        const skSprite = () => pic, vehicleTinted = () => pic, cabRoof = () => null, brakeLightsLit = () => false;
        function tailLightsSk() {} function gpsAntennasSk() {} function dualSpacerSk() {} function drawVehSpriteCols() {}
        function beginVehicleFrame() {}
        const canvas = { save() {}, restore() {}, translate() {}, rotate() {}, scale() {}, concat() {}, clipRect() {}, drawImageRectOptions() {} };
        let tyres = [], sprites = [];
        function rollingTyreSk(c, x0, x1, yBack, yFront, dist, tread) { tyres.push({ x0, x1, yBack, yFront, dist, tread: tread.n }); }
        function drawVehSprite(c, sk, cx, cy, hx, hy) { sprites.push({ cx, cy, hx, hy }); }
        const P = n => ({ e: 0, n, heading: 0 });
        function frame(o, p) {
          config = { display: { rollingWheels: o.rolling }, gps: {},
            vehicle: { type: o.type, trackWidth: 1.8, wheelbase: 2.7, dualWheels: o.duals, antennaPivot: 0,
              frontTyre: o.sized ? '440/65R28' : '', rearTyre: o.sized ? '540/65R38' : '' } };
          tyres = []; sprites = [];
          vehicleSk(canvas, p);
          return tyres;
        }
        const boxes = ts => ts.map(t => `${t.tread}[${[t.x0, t.x1, t.yBack, t.yFront].map(v => v.toFixed(3))}]`);
        """;

    private static readonly string[] Names =
    [
        "SPR_REAR", "FW_W", "VEH_TYRES", "vehTyresDrawn", "vehRolling", "ROLL_STILL", "rollLast", "rollDistance",
        "rollMotion", "rollDist", "rollAt", "bodyTyresSk", "VEH_DUAL", "DUAL_GAP", "vehDualWheels", "bodyDualsSk",
        "tyreSizes", "tyreMetres", "NO_TYRE_SIZES", "vehTyreSizes", "sizedAxleTyresSk", "artHalfSk", "vehicleBodySk",
        "vehicleSk", "implWheelAt", "implWheelRoll",
    ];

    private static string Run(string body)
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "map-draw.js"));
        var script = new StringBuilder(Setup);
        foreach (var name in Names) script.AppendLine(Definition(js, name));
        script.AppendLine("const out = v => process.stdout.write(String(v));");
        script.AppendLine(body);
        var path = Path.Combine(Path.GetTempPath(), "aow-map-tyres-" + Guid.NewGuid().ToString("N") + ".js");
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

    // A top-level `function name(...) { ... }`, or `const` / `let` declaration naming it first, as written: a function to
    // the brace that closes its body, a declaration to its first `;` outside brackets (it may run over several lines).
    private static string Definition(string js, string name)
    {
        var m = Regex.Match(js, @"^(?:function " + Regex.Escape(name) + @"\(|(?:const|let) " + Regex.Escape(name) + @"\b)",
            RegexOptions.Multiline);
        Assert.That(m.Success, Is.True, $"map-draw.js has no {name}");
        int i = m.Index, depth = 0;
        if (m.Value.StartsWith("function"))
        {
            for (i = js.IndexOf('{', m.Index); i < js.Length; i++)
            {
                if (js[i] == '{') depth++;
                else if (js[i] == '}' && --depth == 0) break;
            }
        }
        else
        {
            for (; i < js.Length; i++)
            {
                if ("({[".Contains(js[i])) depth++;
                else if (")}]".Contains(js[i])) depth--;
                else if (js[i] == ';' && depth == 0) break;
            }
        }
        return js[m.Index..(i + 1)];
    }

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
