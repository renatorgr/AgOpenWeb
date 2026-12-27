// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AgOpenWeb.Models;
using AgOpenWeb.Services.Coverage;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The work's pattern along the way the implement went, on the page (fork only): the WorkTrail frame (107) read by
/// <c>transport.js</c>, and the strips <c>js/work-trail.js</c> makes of it, run in node over a stand-in for CanvasKit that
/// keeps the meshes it is given. The pattern was one tile laid straight over the field: on a curve an installer's rake
/// left straight swaths across the way it had gone (27 Dec 2026).
/// </summary>
[TestFixture]
public class WorkTrailPageTests
{
    private static readonly WorkTrailSpan[] Whole = { new(-4.5, 4.5) };

    // An S, north from -40 to 40: the place and the heading at a northing.
    private static (double E, double H) Curve(double n) => (20 * Math.Sin(n / 20), Math.Atan2(Math.Cos(n / 20), 1));

    private static WorkTrail DrivenCurve(WorkTrailKind kind = WorkTrailKind.None)
    {
        var trail = new WorkTrail();
        for (double n = -40; n <= 40; n += 0.05)
        {
            var (e, h) = Curve(n);
            trail.Step(e, n, h, Whole, kind);
        }
        return trail;
    }

    [Test]
    public void The_frame_carries_the_strips_and_the_page_reads_them()
    {
        Assert.That(WireCodec.WorkTrail, Is.EqualTo(107));
        var points = new[] { new WorkTrailPoint(1.5f, -2.5f, 0.25f, 0), new WorkTrailPoint(3f, 4f, 0.5f, 6.5f) };
        var frame = WireCodec.EncodeWorkTrail(new WorkTrailUpdate(7, true, new[]
        {
            new WorkTrailPart(0, -4.5f, 4.5f, WorkTrailKind.DrivenBtoA, 0, points, null),
            new WorkTrailPart(1, 0f, 3f, WorkTrailKind.WorksLeft, 2, points[..1], points[1]),
        }));
        var said = Node(Transport(frame, """
            onWorkTrail: m => out([m.startsOver, m.generation, m.parts.map(p => [p.run, p.left, p.right, p.kind, p.from, p.count,
              Array.from(p.points).join(' '), p.now ? Array.from(p.now).join(' ') : 'none'].join(',')).join(';')].join('|'))
            """));
        Assert.That(said, Is.EqualTo("true|7|0,-4.5,4.5,1,0,2,1.5 -2.5 0.25 0 3 4 0.5 6.5,none;1,0,3,130,2,1,1.5 -2.5 0.25 0,3 4 0.5 6.5"));
    }

    [Test]
    public void On_a_curve_the_pattern_lies_along_the_way_the_implement_went()
    {
        // Each row of the mesh: its middle's place, and the tile's place there, across (m from the tile's middle) and along.
        var rows = Rows(DrivenCurve(), "take(); draw(); out(JSON.stringify(rows()));");
        Assert.That(rows, Has.Count.GreaterThan(20));
        double way = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            var (e, n, across, along, dirE, dirN) = (rows[i][0], rows[i][1], rows[i][2], rows[i][3], rows[i][4], rows[i][5]);
            var (ce, ch) = Curve(n);
            Assert.That(e, Is.EqualTo(ce).Within(0.05), "on the way driven");
            Assert.That(across, Is.EqualTo(0).Within(0.01), "the swath in the middle of the implement, all along the curve");
            Assert.That(dirE * Math.Cos(ch) - dirN * Math.Sin(ch), Is.EqualTo(1).Within(1e-3), "across the way it went there");
            if (i > 0)
            {
                way += Math.Sqrt(Math.Pow(e - rows[i - 1][0], 2) + Math.Pow(n - rows[i - 1][1], 2));
                // By whole tiles of 4 m: each mesh starts again at one.
                double off = along - way;
                Assert.That(off - 4 * Math.Round(off / 4), Is.EqualTo(0).Within(0.1), "the pattern goes on by the way driven");
            }
        }
    }

    [Test]
    public void What_comes_after_goes_on_from_the_strip_there_and_the_same_again_changes_nothing()
    {
        var trail = new WorkTrail();
        var reader = new WorkTrailReader();
        void Drive(double from, double to) { for (double n = from; n < to; n += 0.05) trail.Step(0, n, 0, Whole, WorkTrailKind.None); }
        Drive(0, 21);
        var first = WireCodec.EncodeWorkTrail(trail.Read(reader)!);
        Drive(21, 42);
        var second = WireCodec.EncodeWorkTrail(trail.Read(reader)!);
        var said = Node(Page(new[] { first, second, second }, """
            take(); draw();
            out([WorkTrails.size.runs, WorkTrails.size.points, WorkTrails.size.chunks, WorkTrails.size.open, rows().map(r => Math.round(r[1])).join(' ')].join('|'));
            """));
        Assert.That(said, Is.EqualTo("1|9|1|1|0 5 10 15 20 25 30 35 40 40 42"), "nine points, and the tail to where the implement is");
    }

    [Test]
    public void Frames_of_a_trail_the_page_does_not_have_wait_for_its_start_and_a_new_one_lets_the_old_go()
    {
        var points = new[] { new WorkTrailPoint(0, 0, 0, 0), new WorkTrailPoint(0, 5, 0, 5) };
        byte[] Frame(int generation, bool startsOver, params WorkTrailPart[] parts) =>
            WireCodec.EncodeWorkTrail(new WorkTrailUpdate(generation, startsOver, parts));
        var part = new WorkTrailPart(0, -1, 1, WorkTrailKind.None, 0, points, null);
        var said = Node(Page(new[] { Frame(3, false, part), Frame(3, true, part), Frame(4, true) }, """
            const seen = [];
            for (const m of messages) { WorkTrails.onFrame(m); WorkTrails.advance(performance.now()); draw(); seen.push(WorkTrails.any + ' ' + WorkTrails.size.points + ' ' + live); }
            WorkTrails.onFrame(messages[1]); WorkTrails.clear(); WorkTrails.advance(performance.now()); seen.push(WorkTrails.any);
            out(seen.join('|'));
            """));
        Assert.That(said, Is.EqualTo("false 0 0|true 2 1|false 0 0|false"), "whether any is there, its points, the meshes held");
    }

    [Test]
    public void The_painted_area_under_the_strips_has_their_mean_colour_and_without_a_trail_it_is_drawn_as_before()
    {
        var said = Node(Page(new[] { WireCodec.EncodeWorkTrail(DrivenCurve().Read(new WorkTrailReader())!) }, """
            const none = WorkTrails.look(work(0));
            take();
            out([none, WorkTrails.look(work(0)).under.map(v => v.toFixed(2)).join(' '), WorkTrails.look(work(1)).under, WorkTrails.look(null)].join('|'));
            """));
        Assert.That(said, Is.EqualTo("|0.40 0.60 0.20||"), "null with no trail (the straight tile), and in the colour with the pattern the coverage's own");
        var layers = File.ReadAllText(Path.Combine(WwwRoot(), "js", "map-layers.js"));
        Assert.That(layers, Does.Contain("drawCoverageSharpSk(canvas, minE, minN, maxE, maxN, trail.under)"));
    }

    [Test]
    public void Zoomed_out_until_a_pass_is_a_few_pixels_wide_no_strip_is_drawn()
    {
        var frames = new[] { WireCodec.EncodeWorkTrail(DrivenCurve().Read(new WorkTrailReader())!) };
        Assert.That(Node(Page(frames, "take(); pxPerM = 1; draw(); const near = drawn; pxPerM = 0.8; draw(); out(near + '|' + (drawn - near));")),
            Does.Match(@"^[1-9]\d*\|0$"), "9 px a pass, then 7");
    }

    [Test]
    public void A_piece_off_the_screen_is_not_drawn()
    {
        var frames = new[] { WireCodec.EncodeWorkTrail(DrivenCurve().Read(new WorkTrailReader())!) };
        Assert.That(Node(Page(frames, "take(); camE = 5000; draw(); out(drawn);")), Is.EqualTo("0"));
    }

    [Test]
    public void The_script_is_loaded_before_the_layers_that_draw_it()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        int trail = html.IndexOf("src=\"/js/work-trail.js\"", StringComparison.Ordinal);
        Assert.That(trail, Is.Positive);
        Assert.That(trail, Is.LessThan(html.IndexOf("src=\"/js/map-layers.js\"", StringComparison.Ordinal)));
    }

    // ---- the page in node ----

    // Rows of the first mesh drawn, as the test reads them: [e, n, across, along, dirE, dirN].
    private static List<double[]> Rows(WorkTrail trail, string body) =>
        JsonSerializer.Deserialize<List<double[]>>(Node(Page(new[] { WireCodec.EncodeWorkTrail(trail.Read(new WorkTrailReader())!) }, body)))!;

    // work-trail.js with the frames as transport.js reads them (`messages`), a CanvasKit that keeps what it is given and
    // a flat map 100 px a side, 10 px/m, over the origin: `rows()` gives the meshes' rows, in metres on the ground.
    private static string Page(byte[][] frames, string body)
    {
        var script = new StringBuilder("const messages = [];\n");
        script.AppendLine(Transport(frames, "onWorkTrail: m => messages.push(m)"));
        script.AppendLine("""
            let pxPerM = 10, dpr = 1, camE = 0, camN = 0, vw = 1000, vh = 1000, covEdgeRgb = 0x00C800, live = 0, drawn = 0;
            const WORK_TILE_M = 4;
            const perspM = [10, 0, 0, 500,  0, -10, 0, 500,  0, 0, 1, 0,  0, 0, 0, 1];
            const meshes = [];
            const shader = { delete() {} };
            const CK = {
              VertexMode: { Triangles: 0 }, TileMode: { Repeat: 1 }, FilterMode: { Linear: 1 }, MipmapMode: { Linear: 2 },
              BlendMode: { Modulate: 13 }, ColorSpace: { SRGB: 0 }, Color: (...c) => c, Shader: { MakeColor: () => shader },
              Paint: class { setAntiAlias() {} setShader() {} },
              MakeVertices(mode, pos, tex, col, idx) { live++; return { pos, tex, col, idx, delete() { live--; } }; },
            };
            const covWorkFx = { makeShaderWithChildren: () => shader };
            // The tile: a 9 m pass, 20 px a metre.
            const tex = { canvas: { width: 180 }, width: 9, mean: [102, 153, 51], luma: 0.5, skImg: { makeShaderOptions: () => shader } };
            const work = mode => ({ tex, mode, way: null });
            let at = [0, 0];
            const canvas = { getSaveCount: () => 1, save() {}, concat() {}, restore() {}, restoreToCount() {},
              translate(e, n) { at = [e + camE, n + camN]; }, drawVertices(v) { drawn++; meshes.push({ v, at }); } };
            const take = () => { for (const m of messages) WorkTrails.onFrame(m); WorkTrails.advance(performance.now()); };
            const draw = () => WorkTrails.draw(canvas, WorkTrails.look(work(0)));
            // The rows in the order the strip goes, a mesh after the other.
            const rows = () => meshes.flatMap(({ v, at }) => {
              const all = [];
              for (let i = 0; i < v.pos.length; i += 8) {
                const e0 = v.pos[i], n0 = v.pos[i + 1], e1 = v.pos[i + 6], n1 = v.pos[i + 7], w = Math.hypot(e1 - e0, n1 - n0);
                all.push([at[0] + (e0 + e1) / 2, at[1] + (n0 + n1) / 2, (v.tex[i] + v.tex[i + 6]) / 2 / 20 - 4.5, v.tex[i + 1] / 20, (e1 - e0) / w, (n1 - n0) / w]);
              }
              return all;
            });
            """);
        script.AppendLine(File.ReadAllText(Path.Combine(WwwRoot(), "js", "work-trail.js")));
        script.AppendLine(body);
        return script.ToString();
    }

    private static string Transport(byte[] frame, string handler) => Transport(new[] { frame }, handler);

    private static string Transport(byte[][] frames, string handler)
    {
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.WebCards));
        var script = new StringBuilder("""
            const sockets = [];
            const out = v => process.stdout.write(String(v));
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
            window.RemoteTransport.create({ {{handler}} }).start();
            const s = sockets[0]; s.readyState = 1; s.onopen();
            deliver(s, '{{hello}}');
            """);
        foreach (var frame in frames) script.AppendLine($"deliver(s, '{Convert.ToBase64String(frame)}');");
        return script.ToString();
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-worktrail-" + Guid.NewGuid().ToString("N") + ".js");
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
