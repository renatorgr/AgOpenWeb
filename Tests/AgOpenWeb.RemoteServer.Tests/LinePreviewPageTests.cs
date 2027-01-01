// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Services.Track;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The passes of the line being drawn, on the page (fork only): the LinePreview frame (108) read by <c>transport.js</c>,
/// what <c>js/line-preview.js</c> asks at each point placed and which passes it draws, and the places the page calls it from.
/// </summary>
[TestFixture]
public class LinePreviewPageTests
{
    [Test]
    public void The_frame_carries_the_passes_and_the_page_reads_them()
    {
        Assert.That(WireCodec.LinePreview, Is.EqualTo(108));
        byte[] frame = WireCodec.EncodeLinePreview(new LinePreviewService.Preview(9, 4, 5.5, 2, new LinePasses.Piece[]
        {
            new(-2, new[] { new Vec2(1.5, -2.5), new Vec2(3, 4) }),
            new(0, new[] { new Vec2(0, 0), new Vec2(10, 0), new Vec2(10, 20) }),
        }));
        Assert.That(Read(frame), Is.EqualTo(
            """{"request":4,"passWidth":5.5,"every":2,"pieces":[{"pass":-2,"pts":[{"e":1.5,"n":-2.5},{"e":3,"n":4}]},{"pass":0,"pts":[{"e":0,"n":0},{"e":10,"n":0},{"e":10,"n":20}]}]}"""));
        Assert.That(Read(WireCodec.EncodeLinePreview(new LinePreviewService.Preview(1, 0, 6, 1, Array.Empty<LinePasses.Piece>()))),
            Is.EqualTo("""{"request":0,"passWidth":6,"every":1,"pieces":[]}"""), "nothing to show");
    }

    [Test]
    public void Each_point_from_the_second_on_asks_for_the_passes_and_leaving_the_drawing_ends_them()
    {
        Assert.That(Page("""
            const a = { e: 1, n: 2 }, b = { e: 3.25, n: -4 }, c = { e: 5, n: 6.12345 };
            LinePreview.points([a]); LinePreview.points([a, b]); LinePreview.points([a, b, c]);
            LinePreview.points([a]);              // undone, down to one point
            LinePreview.onFence(a, b, c);
            LinePreview.off(); LinePreview.off(); // left; nothing asked since: nothing sent
            abFlow = 'straight'; LinePreview.points([a]); LinePreview.points([a, b]); LinePreview.points([a, c]); LinePreview.points([a]);
            abFlow = 'driveAB'; LinePreview.points([a, b]); // a driven line shows none
            out(sent.join(' '));
            """), Is.EqualTo("track.preview|1|points|1.000,2.000;3.250,-4.000 track.preview|2|points|1.000,2.000;3.250,-4.000;5.000,6.123 "
                + "track.preview|off track.preview|3|fence|1.000,2.000;3.250,-4.000;5.000,6.123 track.preview|off "
                + "track.preview|4|straight|1.000,2.000;3.250,-4.000 track.preview|5|straight|1.000,2.000;5.000,6.123 track.preview|off"));
    }

    [Test]
    public void Only_the_passes_of_the_drawing_on_the_screen_are_drawn()
    {
        Assert.That(Page("""
            const pts = [{ e: 0, n: 0 }, { e: 1, n: 1 }];
            LinePreview.onFrame(preview(7));       // another screen's
            out(drawn() + '/' + LinePreview.showing + ' ');
            LinePreview.points(pts); LinePreview.points(pts);
            LinePreview.onFrame(preview(1));       // the point before: shown until the last one's come
            out(drawn() + '/' + LinePreview.showing + ' ');
            LinePreview.onFrame(preview(2)); out(drawn() + ' ');
            LinePreview.off(); out(drawn() + '/' + LinePreview.showing + ' ');
            LinePreview.onFrame(preview(2)); out(drawn() + ' '); // late, after Finish
            LinePreview.points(pts); LinePreview.onFrame(preview(3)); out(drawn() + ' ');
            LinePreview.onFrame({ request: 3, passWidth: 6, every: 1, pieces: [] }); out(drawn());
            """), Is.EqualTo("none/false -2,-1,0,1,2/true -2,-1,0,1,2 none/false none -2,-1,0,1,2 none"));
    }

    [Test]
    public void A_line_being_made_ends_on_the_screen_with_its_field()
    {
        string own = Body(Js("tracks.js"), "function endDrawingOfAnotherField(was, now)") + "\n}";
        Assert.That(Page(own + """

            let ended = 0; const endAbFlow = () => { ended++; abFlow = null; };
            const go = (was, now, flow) => { abFlow = flow; ended = 0; endDrawingOfAnotherField(was, now); out(ended); };
            go({ fieldName: 'North' }, { fieldName: 'North' }, 'curve');   // the same field's next scene
            go({ fieldName: 'North' }, { fieldName: '' }, 'curve');        // closed
            go({ fieldName: 'North' }, { fieldName: 'South' }, 'driveAB'); // another
            go({ fieldName: 'North' }, { fieldName: 'South' }, null);      // nothing being made
            go(null, { fieldName: 'North' }, 'curve');                     // the page's first scene
            """), Is.EqualTo("01100"));
        Assert.That(Js("core.js"), Does.Match(@"endDrawingOfAnotherField\(scene, s\);\s+scene = s;"));
    }

    [Test]
    public void Two_screens_ask_with_numbers_of_their_own()
    {
        const string ask = "LinePreview.points([{ e: 0, n: 0 }, { e: 1, n: 1 }]); out(sent[0].split('|')[1]);";
        string one = Page(ask, "0.25"), other = Page(ask, "0.75");
        Assert.That((one, other), Is.EqualTo(("250000001", "750000001")));
        Assert.That(int.TryParse(Page(ask, "0.9999999"), out _), "the host reads them");
    }

    [Test]
    public void Passes_too_near_on_the_screen_are_drawn_one_in_so_many()
    {
        Assert.That(Page("""
            const at = (scale, width, every) => LinePreview.step({ passWidth: width, every }, scale);
            out([at(10, 6, 1), at(7 / 6, 6, 1), at(1, 6, 1), at(1, 2, 1), at(0.5, 2, 3), at(10, 6, 3), at(0, 6, 1)].join(' '));
            LinePreview.points([{ e: 0, n: 0 }, { e: 1, n: 1 }]); LinePreview.onFrame(preview(1));
            pxPerM = 0.6; out(' ' + drawn());
            """), Is.EqualTo("1 1 2 4 9 3 1 -2,0,2"), "7 px apart at least, in whole shares of what the host worked out");
    }

    [Test]
    public void The_page_asks_at_every_point_and_draws_them_in_place_of_the_extra_guidelines()
    {
        string tracks = Js("tracks.js");
        Assert.Multiple(() =>
        {
            Assert.That(Body(tracks, "function drawTap("), Does.Contain("LinePreview.points(drawPts)"));
            Assert.That(Body(tracks, "function abUndo("), Does.Contain("LinePreview.points(drawPts)"));
            Assert.That(Body(tracks, "function setBcDir("), Does.Contain("LinePreview.onFence(drawPts[0], drawPts[1], bcVia())"));
            Assert.That(Body(tracks, "function endAbFlow("), Does.Contain("LinePreview.off()"), "Finish, Cancel and leaving");
            Assert.That(Js("frame.js"), Does.Contain("if (!LinePreview.showing) drawExtraGuidelinesSk(canvas);"));
            Assert.That(Js("core.js"), Does.Contain("onLinePreview(msg) { LinePreview.onFrame(msg); }"));
            Assert.That(File.ReadAllText(Path.Combine(WwwRoot(), "index.html")), Does.Contain("js/line-preview.js"));
        });
    }

    private static string Body(string source, string head)
    {
        int at = source.IndexOf(head, StringComparison.Ordinal);
        Assert.That(at, Is.Not.Negative, head);
        int end = source.IndexOf("\n}", at, StringComparison.Ordinal);
        return source[at..(end < 0 ? source.Length : end)];
    }

    // The page's script with stand-ins for what it draws with: drawn() gives the numbers of the passes drawn.
    // Its numbers start where random says, a fraction of a million thousands.
    private static string Page(string script, string random = "0") => Node($"Math.random = () => {random};\n" + """
        const sent = [];
        const out = v => process.stdout.write(String(v));
        const transport = { send: s => sent.push(s) };
        let abFlow = 'curve', pxPerM = 10, cmdsDrawn = [];
        const SKP = { linePass: 1, linePassShadow: 2 };
        const drawnPts = pts => pts;
        const lineCmds = (pts, closed, cmds) => cmds.push(pts[0].e);
        const strokeCmdsSk = (canvas, cmds, paints) => { cmdsDrawn = cmds; };
        const preview = request => ({ request, passWidth: 6, every: 1, pieces: [-2, -1, 0, 1, 2].map(pass => ({ pass, pts: [{ e: pass, n: 0 }, { e: pass, n: 9 }] })) });

        """ + Js("line-preview.js") + """

        const drawn = () => { cmdsDrawn = []; LinePreview.draw({}); return cmdsDrawn.join(',') || 'none'; };

        """ + script);

    private static string Read(byte[] frame) => Node("""
        const sockets = [];
        globalThis.window = { addEventListener() {} };
        globalThis.document = { hidden: false, addEventListener() {} };
        globalThis.location = { protocol: 'http:', host: 'host', reload() {} };
        globalThis.setInterval = () => 0;
        globalThis.setTimeout = () => 0;
        class FakeSocket { constructor() { this.readyState = 0; sockets.push(this); } send() {} close() {} }
        FakeSocket.CONNECTING = 0; FakeSocket.OPEN = 1;
        globalThis.WebSocket = FakeSocket;

        """ + File.ReadAllText(Path.Combine(WwwRoot(), "transport.js")) + $$"""

        const deliver = b64 => { const b = Buffer.from(b64, 'base64'); sockets[0].onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
        window.RemoteTransport.create({ onLinePreview: m => process.stdout.write(JSON.stringify(m)) }).start();
        sockets[0].readyState = 1; sockets[0].onopen();
        deliver('{{Convert.ToBase64String(WireCodec.EncodeHello("c1", 0))}}');
        deliver('{{Convert.ToBase64String(frame)}}');
        """);

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-linepreview-" + Guid.NewGuid().ToString("N") + ".js");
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

    private static string Js(string file) => File.ReadAllText(Path.Combine(WwwRoot(), "js", file));

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
