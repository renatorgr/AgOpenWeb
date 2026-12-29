// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// Drawing a line on the map (fork only; an installer's two ideas and a tester's field, 28 and 29 Dec 2026): the whole
/// field is shown while it is drawn and the operator's own view comes back however the drawing ends (js/field-view.js);
/// *A at Tractor* in the drawing goes on as a line made by driving; and the Field Builder's Add Track offers the driven
/// lines too, with other pictures than the drawn ones. The page's own functions run in node.
/// </summary>
[TestFixture]
public class FieldViewPageTests
{
    // ---- The whole field ----

    [Test]
    public void The_whole_field_is_centred_in_the_part_of_the_map_no_bar_covers()
    {
        // A 200 x 400 m field on a 1280 x 800 map with the side bars, the status bar, the drawing's buttons and the bottom bar.
        var r = RunView("""
            FieldView.show();
            const at = (e, n) => [Math.round(vw / 2 + (e - camE) * pxPerM), Math.round(vh / 2 - (n - camN) * pxPerM)].join();
            out.push(at(100, 1200), at(300, 1600), [cameraMode, pitch, mapRotation].join());
            """);
        // Free: 65..1207 across, 139..620 down. 24 px kept round it: 433 px for 400 m.
        Assert.That(r, Is.EqualTo(new[] { "528,596", "744,163", "2,0,0" }));
    }

    [Test]
    public void The_view_before_comes_back_whatever_the_map_was_moved_to_meanwhile()
    {
        var r = RunView("""
            view(); FieldView.show(); FieldView.show();
            pxPerM = 50; camE = -9; camN = 7; cameraMode = 0; pitch = 0.3; mapRotation = 2;
            out.push(FieldView.shown()); FieldView.back(); view(); out.push(FieldView.shown());
            camE = 5; FieldView.back(); view();
            """);
        Assert.That(r, Is.EqualTo(new[] { "1,150,1300,20,1,0.5", "true", "1,150,1300,20,1,0.5", "false", "1,5,1300,20,1,0.5" }),
            "and a second end changes nothing");
    }

    [Test]
    public void With_no_boundary_there_is_no_whole_field_and_the_view_stays()
    {
        var r = RunView("""
            for (const s of [null, {}, { boundaries: [] }, { boundaries: [[{ e: 0, n: 0 }, { e: 9, n: 9 }]] }]) {
              scene = s; FieldView.show(); view(); out.push(FieldView.shown());
            }
            """);
        Assert.That(r, Is.EqualTo(Enumerable.Repeat(new[] { "1,150,1300,20,1,0.5", "false" }, 4).SelectMany(x => x)));
    }

    [Test]
    public void Beside_an_open_Field_Builder_the_field_and_the_drawing_s_buttons_go_in_what_it_leaves()
    {
        var r = RunView("""
            const middle = () => { const ring = scene.boundaries[0]; return Math.round(vw / 2 + ((ring[0].e + ring[2].e) / 2 - camE) * pxPerM); };
            const placed = () => root['--draw-dx'] + ' ' + root['--draw-w'];
            rects.fieldbuilder = [80, 56, 470, 361]; FieldView.show(); out.push(middle(), placed()); FieldView.back(); out.push(placed());
            rects.fieldbuilder = [800, 56, 1190, 361]; FieldView.show(); out.push(middle(), placed()); FieldView.back();
            uiZoom = 1.3; rects.fieldbuilder = [80, 56, 470, 361]; FieldView.show(); out.push(placed()); FieldView.back();
            // A line made by driving has no whole field, and its buttons go there too.
            uiZoom = 1; FieldView.placeButtons(); out.push(placed(), FieldView.shown()); uiZoom = 1.3;
            // A panel that leaves next to nothing is not kept clear of.
            rects.fieldbuilder = [80, 56, 1000, 361]; FieldView.show(); out.push(middle(), placed());
            """);
        Assert.That(r, Is.EqualTo(new[] { "839", "199px 721px", "0px ", "433", "-207px 719px", "153px 550px", "199px 721px", "false", "640", "0px 968px" }));
        var css = Read("css", "map-hud.css");
        foreach (var id in new[] { "maptap-hint", "draw-toolbar" })
            Assert.That(Regex.IsMatch(css, @"#" + id + @" \{\s+position: fixed;[^}]*left: calc\(50% \+ var\(--map-dx\) \+ var\(--draw-dx, 0px\)\)[^}]*max-width: var\(--draw-w, "), Is.True, id);
    }

    [Test]
    public void The_drawing_s_buttons_that_do_not_fit_on_one_row_take_two_and_the_field_goes_under_them()
    {
        // At UI Size 150 % beside an open Field Builder, in Portuguese, Cancel ran off a 1280 x 800 screen. What the browser
        // does with the width given: the hint on two lines, the buttons on two rows.
        var r = RunView("""
            const top = () => Math.round(vh / 2 - (1600 - camN) * pxPerM);
            FieldView.show(); out.push(top(), root['--hint-h']); FieldView.back();
            onSet = (k, v) => { if (k === '--draw-w' && v) { rects['maptap-hint'][3] = 118; rects['draw-toolbar'][1] = 124; rects['draw-toolbar'][3] = 220; } };
            FieldView.show(); out.push(top(), root['--hint-h']); FieldView.back();
            // The bars leave 279 px down the screen there: the whole field still goes in them, not under them.
            rects.bottomstack[1] = 499; FieldView.show(); out.push(top());
            """);
        Assert.That(r, Is.EqualTo(new[] { "163", "35px", "244", "58px", "244" }), "24 px under the last row, measured once they are placed");
        var css = Read("css", "map-hud.css");
        var bar = Regex.Match(css, @"#draw-toolbar \{[^}]*\}").Value;
        Assert.That(bar, Does.Contain("flex-wrap: wrap").And.Contain("top: calc(var(--bar-bottom) + 19px + var(--hint-h, 35px))"));
        Assert.That(Regex.Match(css, @"#draw-toolbar button \{[^}]*\}").Value, Does.Contain("min-height: 40px"));
    }

    [Test]
    public void The_whole_field_s_zoom_is_never_kept_as_the_operator_s_view()
    {
        var core = Read("js", "core.js");
        var script = new StringBuilder("""
            const out = [], MAX_PITCH = 1.2; let whole = true;
            const FieldView = { shown: () => whole };
            const transport = { send: m => out.push(m) };
            const performance = { now: () => 5000 };
            let pitch = 0, pxPerM = 1.5, cameraMode = 2, _savedPitch = 1, _savedZoom = 20, _savedMode = 1, _viewSaveT = 0;

            """);
        script.AppendLine(Definition(core, "applyViewPrefs")).AppendLine(Definition(core, "maybeSaveView"));
        script.AppendLine("""
            maybeSaveView(); applyViewPrefs(1, 20, 1); out.push([pitch, pxPerM, cameraMode].join());
            whole = false; pitch = 1; pxPerM = 20; cameraMode = 1; maybeSaveView(); out.push('back');
            pxPerM = 25; maybeSaveView();
            process.stdout.write(out.join('\n'));
            """);
        Assert.That(Node(script.ToString()).Split('\n'), Is.EqualTo(new[] { "0,1.5,2", "back", "view.save|1|25|1" }));
    }

    // ---- The drawing ----

    [Test]
    public void The_whole_field_shows_from_the_start_of_a_drawing_to_its_end_made_or_cancelled()
    {
        var r = RunDrawing("""
            startQuickTrack('drawStraight', 'right'); drawTap(1, 2); drawTap(3, 4); step();
            startQuickTrack('drawCurve', 'right'); drawTap(1, 2); drawTap(3, 4); abFinish(); step();
            startQuickTrack('drawCurve', 'right'); abCancel(); step();
            startQuickTrack('boundaryCurve', 'right'); abCancel(); step();
            startQuickTrack('drawStraight', 'right'); startQuickTrack('drawCurve', 'right'); step();
            """);
        Assert.That(r, Is.EqualTo(new[]
        {
            "track.drawStraight whole track.drawPoint|1.000,2.000 track.drawPoint|3.000,4.000 back",
            "track.drawCurve whole track.drawPoint|1.000,2.000 track.drawPoint|3.000,4.000 track.drawFinish back",
            "track.drawCurve whole track.drawCancel back",
            "whole track.drawCancel back",
            "track.drawStraight whole track.drawCancel back track.drawCurve whole", // another line begun ends the one before
        }));
    }

    [Test]
    public void A_at_Tractor_goes_on_as_a_line_made_by_driving_with_A_where_the_tractor_is()
    {
        var r = RunDrawing("""
            startQuickTrack('drawStraight', 'right'); button(); abSetPoint(); step(); button(); out.push(abFlow);
            abSetPoint(); step(); abCancel(); step();
            startQuickTrack('drawCurve', 'right'); button(); abSetPoint(); step(); button(); out.push(abFlow);
            """);
        Assert.That(r, Is.EqualTo(new[]
        {
            "[A at Tractor]",
            "track.drawStraight whole track.drawCancel back side right track.refSide|right track.driveAB track.setABGps",
            "[Set Point B]", "driveAB",
            "track.setABGps", "track.drawCancel back",
            "[A at Tractor]",
            "track.drawCurve whole track.drawCancel back side right track.refSide|right track.recordCurve",
            "[Set Point B]", "recordCurve",
        }));
    }

    [Test]
    public void A_at_Tractor_is_offered_only_until_the_first_point_is_on_the_map()
    {
        var r = RunDrawing("""
            startQuickTrack('drawCurve', 'right'); button(); drawTap(1, 2); button(); abUndo(); button();
            """);
        Assert.That(r, Is.EqualTo(new[] { "[A at Tractor]", "[]", "[A at Tractor]" }));
    }

    // ---- The Field Builder ----

    [Test]
    public void The_Field_Builder_adds_the_driven_lines_too_and_no_drawn_line_has_a_driven_one_s_picture()
    {
        // A tester pressed Straight and Curve in the Field Builder, with the pictures of Drive AB and the driven curve, and
        // had to tap points on the map: nothing there made a line by driving but A+ (28 Dec 2026).
        var html = Read("index.html");
        var add = html[html.IndexOf("id=\"fb-addtrack\"", StringComparison.Ordinal)..];
        add = add[..add.IndexOf("All Edges", StringComparison.Ordinal)];
        var dialog = html[html.IndexOf("id=\"dlg-quickab\"", StringComparison.Ordinal)..];
        dialog = dialog[..dialog.IndexOf("dlg-cancel", StringComparison.Ordinal)];
        string Icon(string text, string attribute, string key)
        {
            var m = Regex.Match(text, $@"data-{attribute}=""{key}""[^>]*>\s*<img src=""/icons/([A-Za-z]+\.png)""");
            Assert.That(m.Success, Is.True, $"no button {key} with a picture");
            return m.Groups[1].Value;
        }
        var driven = new[] { Icon(add, "fbadd", "driveAB"), Icon(add, "fbadd", "recordCurve") };
        var drawn = new[] { Icon(add, "fbadd", "ab"), Icon(add, "fbadd", "curve") };
        Assert.Multiple(() =>
        {
            Assert.That(driven.Concat(drawn), Is.Unique);
            Assert.That(driven, Is.EqualTo(new[] { Icon(dialog, "qab", "driveAB"), Icon(dialog, "qab", "recordCurve") }), "as in the Quick AB dialog");
            Assert.That(drawn, Is.EqualTo(new[] { Icon(dialog, "qab", "drawStraight"), Icon(dialog, "qab", "drawCurve") }));
            Assert.That(Icon(add, "fbadd", "bcurve"), Is.EqualTo(Icon(dialog, "qab", "boundaryLoop")), "the whole boundary, the same in both");
            var js = Read("js", "field-builder.js");
            Assert.That(js, Does.Contain("if (m === 'ab') startQuickTrack('drawStraight', 'right');"));
            Assert.That(js, Does.Contain("else if (m === 'curve') startQuickTrack('drawCurve', 'right');"));
            Assert.That(js, Does.Contain("else if (m === 'driveAB' || m === 'recordCurve') startQuickTrack(m, 'right');"));
        });
    }

    // js/field-view.js as written, on a 1280 x 800 map with the bars where a 10 inch tablet has them.
    private static string[] RunView(string body)
    {
        var script = new StringBuilder("""
            let onSet = () => {};
            const out = [], root = {}, rects = { leftnav: [0, 56, 65, 688], rightnav: [1207, 56, 1280, 396], statusbar: [0, 0, 1280, 46],
              'maptap-hint': [578, 60, 702, 95], 'draw-toolbar': [525, 100, 755, 139], bottomstack: [100, 620, 1180, 800] };
            const document = {
              getElementById: id => rects[id] ? { hidden: false, r: rects[id] } : null,
              documentElement: { style: { setProperty: (k, v) => { root[k] = v; onSet(k, v); } } },
            };
            const zoomRect = el => ({ left: el.r[0], top: el.r[1], right: el.r[2], bottom: el.r[3], width: el.r[2] - el.r[0], height: el.r[3] - el.r[1] });
            const mapL = 0, vw = 1280, vh = 800; let uiZoom = 1;
            let cameraMode = 1, camE = 150, camN = 1300, pxPerM = 20, pitch = 1, mapRotation = 0.5;
            let scene = { boundaries: [[{ e: 100, n: 1200 }, { e: 300, n: 1200 }, { e: 300, n: 1600 }, { e: 100, n: 1600 }]] };
            const view = () => out.push([cameraMode, camE, camN, pxPerM, pitch, mapRotation].join());

            """);
        script.AppendLine(Read("js", "field-view.js"));
        script.AppendLine(body);
        script.AppendLine("process.stdout.write(out.join('\\n'));");
        return Node(script.ToString()).Split('\n');
    }

    // The drawing of js/tracks.js as written: what it sends and when the whole field shows, one line per step(), and the
    // set-point button's words while it shows (button()).
    private static string[] RunDrawing(string body)
    {
        var js = Read("js", "tracks.js");
        var script = new StringBuilder("""
            const out = [], said = [], els = {};
            const el = id => els[id] ??= { style: {}, textContent: '', classList: { add() {}, remove() {} }, querySelector: q => el(q.slice(1)) };
            const document = { getElementById: el };
            const drawBar = el('draw-toolbar'), hintEl = el('maptap-hint'), bcDirBtns = [];
            const tr = s => s, transport = { send: m => said.push(m) }, FieldView = { show: () => said.push('whole'), back: () => said.push('back'), placeButtons: () => {} };
            const startMapTap = () => {}, endMapTap = () => {}, boundaryCurveTap = () => {}, snapToFence = (e, n) => ({ e, n });
            const setTimeout = () => 0, toolWidthM = () => 3, openLatLonLine = () => {}, qabHeading = { value: '' };
            const qabSetSide = s => { said.push('side ' + s); qabSide = s; };
            const tick = { pose: { e: 5, n: 6, heading: 0 } }, config = null;
            let abFlow = null, drawMode = null, drawPts = [], driveRaw = [], driveStep = 0, curveMarks = [], _lastCurveMark = null;
            let recPivot = false, bcArcs = null, bcSel = 0, qabSide = 'left';
            const step = () => out.push(said.splice(0).join(' '));
            const button = () => { const b = el('draw-setpoint'); out.push('[' + (b.style.display === 'none' ? '' : b.textContent) + ']'); };

            """);
        foreach (var f in new[] { "abHint", "setAbHint", "showAbBar", "startDrawTrack", "showTractorPoint", "drawFromTractor", "startDriveAB",
                     "startRecordCurve", "startBoundaryCurve", "drawTap", "refEdgePt", "poseEdgePt", "abSetPoint", "abUndo", "abFinish", "abCancel",
                     "endAbFlow", "startQuickTrack" })
            script.AppendLine(Definition(js, f));
        script.AppendLine(body);
        script.AppendLine("process.stdout.write(out.join('\\n'));");
        return Node(script.ToString()).Split('\n');
    }

    // A `function name(...) { ... }` of the page as written.
    private static string Definition(string js, string name)
    {
        var f = Regex.Match(js, @"^function " + Regex.Escape(name) + @"\(", RegexOptions.Multiline);
        Assert.That(f.Success, Is.True, $"no function {name}");
        int i = js.IndexOf('{', f.Index), depth = 0;
        for (; i < js.Length; i++)
        {
            if (js[i] == '{') depth++;
            else if (js[i] == '}' && --depth == 0) break;
        }
        return js[f.Index..(i + 1)];
    }

    private static string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { WwwRoot() }.Concat(parts).ToArray())).Replace("\r\n", "\n");

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-fieldview-" + Guid.NewGuid().ToString("N") + ".js");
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
