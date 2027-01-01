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
    public void The_bars_at_the_bottom_make_room_while_the_tractor_stands_still_with_nothing_on()
    {
        var r = RunView(Still + """
            const at = () => [Math.round(vh / 2 - (1600 - camN) * pxPerM), Math.round(vh / 2 - (1200 - camN) * pxPerM)].join();
            still(); FieldView.show(); out.push(barsShown(), at()); FieldView.watch(); out.push(barsShown());
            FieldView.back(); view(); out.push(barsShown());
            // A receiver's noise standing still, and a section off or in Auto off (codes 0 and 5).
            still({ speed: -0.4 }); tick.sections = [0, 5, 0]; FieldView.show(); out.push(barsShown()); FieldView.back();
            // A line made by driving, and a field with no boundary, leave them.
            still(); FieldView.placeButtons(); out.push(barsShown()); scene = {}; FieldView.show(); out.push(barsShown());
            """);
        // 139..800 down with the bars away: 613 px for 400 m, where they left 433.
        Assert.That(r, Is.EqualTo(new[] { "false", "163,776", "false", "1,150,1300,20,1,0.5", "true", "false", "true", "true" }));
        var css = Read("css", "fork-extras.css");
        Assert.That(css, Does.Contain("body.field-view-room #bottomstack { display: none; }"));
        // What starts and stops the machine is in the right bar, never in the one put aside.
        var html = Read("index.html");
        int right = html.IndexOf("id=\"rightnav\"", StringComparison.Ordinal), bottom = html.IndexOf("id=\"bottomstack\"", StringComparison.Ordinal);
        Assert.That(right, Is.InRange(1, bottom));
        foreach (var id in new[] { "rn-steer", "rn-manual", "rn-auto", "rn-youturn", "rn-isobus" })
            Assert.That(html.IndexOf($"<button id=\"{id}\"", StringComparison.Ordinal), Is.InRange(right, bottom), id);
    }

    [TestCase("lastTick = null", TestName = "The_bars_stay_with_no_Tick_yet")]
    [TestCase("lastTick.speed = 0.6", TestName = "The_bars_stay_while_the_tractor_drives")]
    [TestCase("lastTick.speed = -0.6", TestName = "The_bars_stay_while_it_backs_up")]
    [TestCase("lastTick.speed = NaN", TestName = "The_bars_stay_with_a_speed_that_is_no_number")]
    [TestCase("lastTick.op.autoSteer = true", TestName = "The_bars_stay_with_AutoSteer_on")]
    [TestCase("tick.sections = [0, 1, 0]", TestName = "The_bars_stay_with_a_section_on_by_hand")]
    [TestCase("tick.sections = [5, 5, 2]", TestName = "The_bars_stay_with_a_section_on_in_Auto")]
    [TestCase("tick.sections = [4]", TestName = "The_bars_stay_with_a_section_turning_on")]
    public void The_bars_stay_and_come_back_while_the_machine_works(string works)
    {
        var r = RunView(Still + $$"""
            const bottom = () => Math.round(vh / 2 - (1200 - camN) * pxPerM);
            still(); {{works}}; FieldView.show(); out.push(barsShown(), bottom()); FieldView.back();
            // It starts in the middle of a drawing: they are back at once, the field in what they leave, until the line is made.
            still(); FieldView.show(); out.push(barsShown(), bottom());
            {{works}}; FieldView.watch(); out.push(barsShown(), bottom());
            still(); FieldView.watch(); out.push(barsShown(), bottom()); FieldView.back(); view();
            // The map moved by the operator meanwhile stays where it was put.
            FieldView.show(); pxPerM = 5; camE = 120; {{works}}; FieldView.watch(); out.push(barsShown(), [camE, pxPerM].join());
            """);
        Assert.That(r, Is.EqualTo(new[] { "true", "596", "false", "776", "true", "596", "true", "596", "1,150,1300,20,1,0.5", "true", "120,5" }));
    }

    [Test]
    public void Every_Tick_asks_whether_the_bars_must_come_back()
    {
        var core = Read("js", "core.js");
        var tick = Regex.Match(core, @"\n  onTick\(t\) \{.*?\n  \},", RegexOptions.Singleline).Value;
        Assert.That(tick, Does.Contain("FieldView.watch();"));
        Assert.That(tick.IndexOf("lastTick = {", StringComparison.Ordinal), Is.LessThan(tick.IndexOf("FieldView.watch();", StringComparison.Ordinal)), "judged by this Tick");
    }

    // The tractor standing still, AutoSteer off and no section on.
    private const string Still = """
        const still = t => { lastTick = { speed: 0, op: { autoSteer: false }, ...t }; tick = { sections: [0, 0, 0] }; };

        """;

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
            startQuickTrack('drawStraight', 'right'); drawTap(1, 2); drawTap(3, 4); abFinish(); step();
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

    // transport.send drops what it is given with no link: Finish then took the drawing off the screen and no line was made.
    [Test]
    public void With_no_link_Finish_keeps_the_drawing_until_it_can_be_sent()
    {
        var r = RunDrawing("""
            const look = () => out.push([abFlow, ...drawPts.map(p => p.e + ',' + p.n)].join(' '));
            for (const kind of ['drawStraight', 'drawCurve', 'boundaryCurve']) {
              startQuickTrack(kind, 'right');
              if (kind === 'boundaryCurve') drawPts.push({ e: 1, n: 2 }, { e: 3, n: 4 }); else { drawTap(1, 2); drawTap(3, 4); }
              said.length = 0;
              for (const s of ['quiet', 'disconnected', 'connected']) { connState = s; abFinish(); step(); look(); }
            }
            """);
        const string none = "! No connection to AgOpenWeb";
        Assert.That(r, Is.EqualTo(new[]
        {
            none, "straight 1,2 3,4", none, "straight 1,2 3,4", "track.drawPoint|1.000,2.000 track.drawPoint|3.000,4.000 back", "",
            none, "curve 1,2 3,4", none, "curve 1,2 3,4", "track.drawFinish back", "",
            none, "boundaryCurve 1,2 3,4", none, "boundaryCurve 1,2 3,4", "track.boundaryCurveSeg|1.000,2.000,3.000,4.000 back", "",
        }));
    }

    // An installer, 1 Jan 2027: a straight line was made by its second tap, with no passes to look at first and no Finish,
    // where a curve has both.
    [Test]
    public void A_straight_line_waits_for_Finish_as_a_curve_does_and_B_can_be_moved_meanwhile()
    {
        var r = RunDrawing("""
            const look = () => out.push(hintEl.textContent + ' ' + drawPts.map(p => p.e + ',' + p.n).join(' ') + ' | ' + asked.splice(0).join(' '));
            const shown = id => el(id).style.display === 'none' ? '' : id;
            startQuickTrack('drawStraight', 'right'); out.push([shown('draw-undo'), shown('draw-finish')].join(' ')); look();
            abFinish(); drawTap(1, 2); abFinish(); look();      // nothing to finish with no B
            drawTap(3, 4); look();
            drawTap(5, 6); look();                              // B moved
            abUndo(); look(); abUndo(); look(); abUndo(); look();
            drawTap(1, 2); drawTap(1.5, 2.5); look(); step();   // too near: said so, and the drawing goes on
            abFinish(); step(); out.push(abFlow);
            drawTap(7, 8); look(); abFinish(); step(); out.push(abFlow);
            startQuickTrack('drawStraight', 'right'); drawTap(1, 2); drawTap(3, 4); abCancel(); step();
            """);
        Assert.That(r, Is.EqualTo(new[]
        {
            "draw-undo draw-finish",
            "Tap Point A  | ",
            "Tap Point B 1,2 | 1",
            "Tap to move B, or Finish 1,2 3,4 | 2",
            "Tap to move B, or Finish 1,2 5,6 | 2",
            "Tap Point B 1,2 | 1", "Tap Point A  | 0", "Tap Point A  | ",
            "Tap to move B, or Finish 1,2 1.5,2.5 | 1 2",
            "track.drawStraight whole", // nothing of the points on the host until now
            "! A and B must be at least 1 m apart", "straight",
            "Tap to move B, or Finish 1,2 7,8 | 2",
            "track.drawPoint|1.000,2.000 track.drawPoint|7.000,8.000 back", "",
            "track.drawStraight whole track.drawCancel back",
        }));
    }

    [Test]
    public void The_letter_on_the_crosshair_stays_B_once_a_straight_line_has_both_its_points()
    {
        string tracks = Read("js", "tracks.js");
        string script = """
            const AB_A_COLOR = 'orange', AB_B_COLOR = 'blue', mapTap = {};
            const abLabelEl = { style: {}, classList: { add() {}, remove() {} } };
            let abFlow = '', drawPts = [];

            """ + string.Join('\n', new[] { "abLetter", "abLabelColor", "updateAbCursorLabel" }.Select(f => Definition(tracks, f))) + """

            const letters = flow => { abFlow = flow; return [0, 1, 2, 3].map(n => { drawPts = Array(n); updateAbCursorLabel(); return abLabelEl.textContent + ' ' + abLabelEl.style.color; }).join(', '); };
            process.stdout.write(letters('straight') + '\n' + letters('curve'));
            """;
        Assert.That(Node(script).Split('\n'), Is.EqualTo(new[] { "A orange, B blue, B blue, B blue", "A orange, B blue, C #FFFFFF, D #FFFFFF" }));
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
            let lastTick = null, tick = null;
            const out = [], root = {}, classes = new Set(), rects = { leftnav: [0, 56, 65, 688], rightnav: [1207, 56, 1280, 396], statusbar: [0, 0, 1280, 46],
              'maptap-hint': [578, 60, 702, 95], 'draw-toolbar': [525, 100, 755, 139], bottomstack: [100, 620, 1180, 800] };
            const document = {
              getElementById: id => rects[id] ? { hidden: false, r: rects[id] } : null,
              documentElement: { style: { setProperty: (k, v) => { root[k] = v; onSet(k, v); } } },
              body: { classList: { toggle: (c, on) => { on ? classes.add(c) : classes.delete(c); }, contains: c => classes.has(c) } },
            };
            // The bars at the bottom put aside, as css/fork-extras.css does.
            const barsShown = () => !classes.has('field-view-room');
            const zoomRect = el => el.r === rects.bottomstack && !barsShown() ? { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 } : ({ left: el.r[0], top: el.r[1], right: el.r[2], bottom: el.r[3], width: el.r[2] - el.r[0], height: el.r[3] - el.r[1] });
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
            const asked = [], LinePreview = { points: p => asked.push(p.length), off() {} }; // the passes before Finish: LinePreviewPageTests
            const showToast = m => said.push('! ' + m);
            const startMapTap = o => { hintEl.textContent = o.hint; }, endMapTap = () => {}, boundaryCurveTap = () => {}, snapToFence = (e, n) => ({ e, n });
            const setTimeout = () => 0, toolWidthM = () => 3, openLatLonLine = () => {}, qabHeading = { value: '' };
            const qabSetSide = s => { said.push('side ' + s); qabSide = s; };
            const tick = { pose: { e: 5, n: 6, heading: 0 } }, config = null;
            let abFlow = null, drawMode = null, drawPts = [], driveRaw = [], driveStep = 0, curveMarks = [], _lastCurveMark = null;
            let recPivot = false, bcArcs = null, bcSel = 0, qabSide = 'left';
            let connState = 'connected';
            const step = () => out.push(said.splice(0).join(' '));
            const button = () => { const b = el('draw-setpoint'); out.push('[' + (b.style.display === 'none' ? '' : b.textContent) + ']'); };

            """);
        foreach (var f in new[] { "abHint", "setAbHint", "showAbBar", "startDrawTrack", "showTractorPoint", "drawFromTractor", "startDriveAB",
                     "startRecordCurve", "startBoundaryCurve", "drawTap", "sendDrawPoint", "refEdgePt", "poseEdgePt", "abSetPoint", "abUndo", "abFinish", "abCancel",
                     "endAbFlow", "startQuickTrack" })
            script.AppendLine(Definition(js, f));
        script.AppendLine(Regex.Match(js, @"^const LEAST_AB_M = .*$", RegexOptions.Multiline).Value);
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
