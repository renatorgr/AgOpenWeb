// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// Buttons locked while the tractor moves or steers (fork only; Renato, 29 Dec 2026: the buttons that must not be pressed
/// while the tractor drives or works, locked against touches by mistake; he chose the list). <c>js/move-lock.js</c> reads
/// the marks in <c>index.html</c> (<c>data-mv="stop"</c>: only standing still with AutoSteer off; <c>"steer"</c>: not with
/// AutoSteer on; <c>"free"</c>: never inside a marked element), greys them by the body's classes and refuses a press on
/// them on the window's capture, before any handler of the page; the hotkeys and a tap on the tractor ask the same.
/// Screen &amp; Alerts › Lock Buttons While Moving (<c>display.lockWhileMoving</c>, on by definition) is the Config frame's
/// last byte. Nothing that stops or corrects the machine is ever locked.
/// </summary>
[TestFixture]
public class MoveLockPageTests
{
    /// <summary>The Config frame's tail bytes this adds, last of all.</summary>
    public const int ConfigTail = 1;

    /// <summary>The page without the lock's marks, for a test that looks for an element as it is written.</summary>
    public static string WithoutMarks(string html) => Regex.Replace(html, " data-mv(-onlyon)?(=\"[a-z]*\")?(?=[ >])", "");

    // ---- The setting in the Config frame ----

    [Test]
    public void The_setting_ends_the_config_frame_and_a_page_reads_it_only_when_the_frame_has_it()
    {
        var config = new ConfigurationStore();
        var p = TramPassFrameTests.Projector(config, new ApplicationState());
        byte[] byDefinition = WireCodec.EncodeConfig(p.BuildConfig());
        long before = p.ConfigFingerprint();
        config.Display.LockWhileMoving = false;
        byte[] off = WireCodec.EncodeConfig(p.BuildConfig());
        Assert.Multiple(() =>
        {
            Assert.That(p.ConfigFingerprint(), Is.Not.EqualTo(before), "the change sends the frame again");
            Assert.That(byDefinition[^ConfigTail..], Is.EqualTo(new byte[] { 1 }), "on, by definition");
            Assert.That(off[^ConfigTail..], Is.EqualTo(new byte[] { 0 }));
            Assert.That(off[..^ConfigTail], Is.EqualTo(byDefinition[..^ConfigTail]), "every byte before it as before");
            Assert.That(ReadLock(byDefinition), Is.EqualTo("true"));
            Assert.That(ReadLock(off), Is.EqualTo("false"));
            Assert.That(ReadLock(off[..^ConfigTail]), Is.EqualTo("true"), "a host from before it: on");
        });

        var codec = File.ReadAllText(Path.Combine(WwwRoot(), "..", "WireCodec.cs")).Replace("\r\n", "\n");
        var encode = codec[codec.IndexOf("public static byte[] EncodeConfig(", StringComparison.Ordinal)..];
        encode = encode[..encode.IndexOf("return ms.ToArray();", StringComparison.Ordinal)].TrimEnd();
        Assert.That(encode, Does.EndWith("w.Write((byte)(d.LockWhileMoving ? 1 : 0));"),
            "last of the frame's tail: a setting added later goes after it, and its test makes room for it here");
    }

    [Test]
    public void The_switch_is_in_Screen_and_Alerts_and_in_View_All_Settings()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        var views = File.ReadAllText(Path.Combine(WwwRoot(), "js", "view-settings.js"));
        var page = Page.Parse(html);
        var toggle = page.Elements.SingleOrDefault(e => e.Attr("data-key") == "display.lockWhileMoving");
        Assert.Multiple(() =>
        {
            Assert.That(toggle, Is.Not.Null, "Screen & Alerts › Lock Buttons While Moving");
            Assert.That(toggle!.Classes, Does.Contain("sa-tgl"), "a toggle as the others in the Display grid");
            Assert.That(toggle.Ancestors().Any(a => a.Attr("id") == "screenalerts"), Is.True, "in Screen & Alerts");
            Assert.That(toggle.Level(), Is.EqualTo("stop"), "switched off only standing still with AutoSteer off");
            Assert.That(views, Does.Contain("['lockWhileMoving', 'Lock Buttons While Moving']"));
        });
    }

    // ---- The marks: what Renato chose (29 Dec 2026), and nothing that stops or corrects the machine ----

    private static readonly string[] Stop =
    {
        "#fc-reset", "#fc-area", "#ap-redraw", "#ap-strip", "#ap-paint", "#ap-erase", "#ap-undo", "#sm-save", "#rf-save",
        "#ln-vehicle", "#ln-fieldops", "key:display.lockWhileMoving", "#vehtoolhub", "#vehiclecfg", "#toolcfg",
        "#as-fd-toggle+onlyon", "#as-reset", "#as-reset-yes", "#as-wizard", "#nio-subnet", "#nio-ntset", ".nio-bcrow",
        "#nio-impl-h", "#nio-impl-r", ".nio-bcrow", ".nio-bcrow", ".nio-bcrow", ".nio-bcrow", "#ntripsettings",
        "#ntripprofiles", "#ntripeditor", "#fieldops", "#fieldsandjobs", "#newfield", "#fromexisting", "#isoimport",
        "#kmlimport", "#resumejob", "#agsettings", "#agupload", "#agdownload", "#fm-language", "#fm-reset",
        "#fm-appsettings", "#fm-hotkeys", "#fm-forkextras", "#fm-barbuttons", "#fm-installerlock", "#fm-restore",
        "#fm-simulator", "#tl-wizard", "#ft-fieldbuilder", "#ft-deleteapplied", "#ft-importtracks", "#fieldbuilder",
        "#importtracks", "#bm-delete", "#bm-importkml", "#bm-drawmap", "#bm-imagery", "#bm-buildtracks", "#bm-drawinner",
        ".bm-lhdr", "#bm-list", ".bm-circ", "#bm-tickbar", "#kmlboundary", "#appsettings", "#forkextras", "#barbuttons",
        "#installerlock", "#tkp-full", "#tkp-set", "#tkp-save", "#restore", "#language", "#hotkeys", "#bn-refnudge",
        "cmd:track.smoothBegin", "#bn-delcontours", "cmd:map.cycleColor", "cmd:tool.resetHeading", "#trk-delete",
        "#trk-rename", "#trk-zone", "#trk-import", "#trk-zone-ed", "#flag-deleteall",
    };

    private static readonly string[] Steer =
    {
        "#rn-contour", "#rn-contourlock", "#rn-cycle", "#rn-cycleback", "#rn-autotrack", "#bn-tracks", "#bn-quickab",
        "cmd:track.extendA", "cmd:track.extendB", "cmd:track.shrinkA", "cmd:track.shrinkB", "#bn-secheadland",
        "#bn-headland", "qb:driveAB", "qb:recordCurve", "qb:boundaryCurve", "qb:boundaryLoop", "qb:boundaryEdge",
        "qb:drawStraight", "qb:drawCurve", "qb:tracks", "qb:tramHere", "#dlg-quickab", "#trk-new", "#trk-swap",
        "#trk-activate", "#trk-list",
    };

    private static readonly string[] Free =
    {
        "ownfw:implementGps", "#fb-hl-addback", "#fb-tram-back", "#fb-tram-done", "#fb-add-back",
    };

    [Test]
    public void The_marks_are_the_list_Renato_chose()
    {
        var page = Page.Parse(File.ReadAllText(Path.Combine(WwwRoot(), "index.html")));
        string[] Marked(string level) => page.Elements.Where(e => e.Attr("data-mv") == level).Select(e => e.Key)
            .OrderBy(k => k, StringComparer.Ordinal).ToArray();
        string[] Sorted(string[] keys) => keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(Marked("stop"), Is.EqualTo(Sorted(Stop)), "only standing still with AutoSteer off");
            Assert.That(Marked("steer"), Is.EqualTo(Sorted(Steer)), "not with AutoSteer on");
            Assert.That(Marked("free"), Is.EqualTo(Sorted(Free)), "never, inside a marked element");
            Assert.That(page.Elements.Where(e => e.Attr("data-mv") is { } v && v is not ("stop" or "steer" or "free")),
                Is.Empty, "no other level");
            Assert.That(page.Elements.Where(e => e.Attr("data-mv-onlyon") != null && e.Attr("data-mv") == null),
                Is.Empty, "data-mv-onlyon goes with a mark");
        });
    }

    /// <summary>What stops or corrects the machine, and what a driver uses while working (Renato's green list).</summary>
    private static readonly string[] NeverLockedIds =
    {
        "rn-steer", "rn-manual", "rn-auto", "rn-isobus", "rn-youturn", "uturn-indicator", "osb-uturn", "osb-lateral",
        "bn-nudge", "bn-skipcycle", "bn-skiptoggle", "sectionbar", "campad", "simbar", "ln-autosteer", "autosteercfg",
        "ln-screenalerts", "screenalerts", "bugreport", "bp-section",
    };

    private static readonly string[] NeverLockedCommands =
    {
        "track.nudgeLeft", "track.nudgeRight", "track.halfNudgeLeft", "track.halfNudgeRight", "track.snapPivot",
        "track.snapLeft", "track.snapRight", "track.resetNudge", "youturn.manualLeft", "youturn.manualRight",
        "youturn.skipCycle", "youturn.skipToggle", "flag.placeHere",
    };

    [Test]
    public void Nothing_that_stops_or_corrects_the_machine_is_locked()
    {
        var page = Page.Parse(File.ReadAllText(Path.Combine(WwwRoot(), "index.html")));
        Assert.Multiple(() =>
        {
            foreach (var id in NeverLockedIds)
            {
                var e = page.Elements.SingleOrDefault(x => x.Attr("id") == id);
                Assert.That(e, Is.Not.Null, id + " is on the page");
                Assert.That(e!.Level(), Is.Null, id);
                Assert.That(e.Descendants().Where(d => d.Attr("data-mv") == null && d.Level() != null && d.Tag == "button"),
                    Is.Empty, id + ": no button in it locked by a mark above it");
            }
            foreach (var cmd in NeverLockedCommands)
            {
                var all = page.Elements.Where(x => x.Attr("data-cmd") == cmd).ToList();
                Assert.That(all, Is.Not.Empty, cmd + " is on the page");
                Assert.That(all.Where(x => x.Level() != null).Select(x => x.Key), Is.Empty, cmd);
            }
        });
    }

    [Test]
    public void A_locked_panel_can_still_be_closed()
    {
        // A panel locked while moving is greyed but its header (back, close), its tabs and its dialog's buttons answer:
        // the operator can always leave it.
        var page = Page.Parse(File.ReadAllText(Path.Combine(WwwRoot(), "index.html")));
        var closers = page.Elements.Where(e => e.Tag == "button" && (e.Classes.Overlaps(new[] { "ln-x", "ln-closex", "ln-back",
            "sim-closebtn" }) || e.Attr("data-mv") == null && e.Ancestors().Any(a => a.Classes.Overlaps(new[] { "ln-hdr", "dlg-buttons" }))))
            .ToList();   // a button of a dialog's row marked itself is an action (Delete All), not its way out
        Assert.That(closers, Has.Count.GreaterThan(40), "the panels' close and back buttons are found");
        Assert.That(closers.Where(e => e.Level() != null).Select(e => e.Key), Is.Empty);
        Assert.That(page.Elements.Single(e => e.Attr("id") == "flag-close").Level(), Is.Null, "the flags' Close, beside Delete All");
    }

    [Test]
    public void The_script_loads_before_the_frame_loop_which_refreshes_it_and_its_greying_is_in_the_fork_css()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        var frame = File.ReadAllText(Path.Combine(WwwRoot(), "js", "frame.js"));
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "move-lock.js"));
        var css = File.ReadAllText(Path.Combine(WwwRoot(), "css", "fork-extras.css"));
        int at = html.IndexOf("<script src=\"/js/move-lock.js\"></script>", StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(at, Is.GreaterThan(0));
            Assert.That(at, Is.LessThan(html.IndexOf("<script src=\"/js/frame.js\"></script>", StringComparison.Ordinal)));
            Assert.That(at, Is.GreaterThan(html.IndexOf("<script src=\"/js/map-input.js\"></script>", StringComparison.Ordinal)));
            Assert.That(frame, Does.Contain("setInterval(MoveLock.refresh, 250);"), "anything asynchronous starts in js/frame.js");
            Assert.That(js, Does.Not.Contain("setInterval").And.Not.Contain("setTimeout"));
            Assert.That(css, Does.Contain("body:is(.mv-moving, .mv-steering) [data-mv=\"stop\"]"));
            Assert.That(css, Does.Contain("body.mv-steering [data-mv=\"steer\"]"));
        });
    }

    // ---- js/move-lock.js in node ----

    [Test]
    public void A_stop_button_answers_only_standing_still_with_AutoSteer_off_and_a_steer_button_only_with_AutoSteer_off()
    {
        Assert.That(RunLock("""
            const stop = el({ 'data-mv': 'stop' }), steer = el({ 'data-mv': 'steer' }), plain = el();
            const row = name => out(name + ': ' + [stop, steer, plain].map(b => fire('pointerdown', b)).join(' ') + '\n');
            parked(); row('parked');
            tick(0.55, false); row('1.98 km/h');
            tick(3, false); row('10.8 km/h by hand');
            tick(-1, false); row('backing at 3.6 km/h');
            tick(0, true); row('AutoSteer on, standing');
            tick(3, true); row('AutoSteer on, 10.8 km/h');
            lastTick = null; row('before the first Tick');
            """), Is.EqualTo("""
            parked: passed passed passed
            1.98 km/h: passed passed passed
            10.8 km/h by hand: refused passed passed
            backing at 3.6 km/h: refused passed passed
            AutoSteer on, standing: refused refused passed
            AutoSteer on, 10.8 km/h: refused refused passed
            before the first Tick: passed passed passed

            """.Replace("\r\n", "\n")));
    }

    [Test]
    public void The_nearest_mark_wins_and_a_header_tabs_or_a_dialogs_buttons_always_answer()
    {
        Assert.That(RunLock("""
            const panel = el({ 'data-mv': 'stop' }, ['ln-panel']);
            const inPanel = el({}, [], panel), hdr = el({}, ['ln-hdr'], panel), close = el({}, ['ln-x'], hdr);
            const tabs = el({}, ['cfg-tabs'], panel), tab = el({}, [], tabs);
            const dlg = el({ 'data-mv': 'steer' }, ['dlg-card']), cancel = el({}, [], el({}, ['dlg-buttons'], dlg));
            const del = el({ 'data-mv': 'stop' }, [], dlg), pick = el({}, [], dlg);
            const back = el({ 'data-mv': 'free' }, [], panel), fbTab = el({}, [], el({}, ['fb-tabs'], panel));
            const onlyOn = el({ 'data-mv': 'stop', 'data-mv-onlyon': '' }), on = el({ 'data-mv': 'stop', 'data-mv-onlyon': '' }, ['on']);
            const active = el({ 'data-mv': 'stop', 'data-mv-onlyon': '' }, ['active']), flagDel = el({}, ['flg-del']);
            const all = { inPanel, close, tab, cancel, del, pick, back, fbTab, onlyOn, on, active, flagDel };
            const row = name => out(name + ': ' + Object.entries(all).map(([k, b]) => k + '=' + fire('click', b)).join(' ') + '\n');
            tick(3, false); row('by hand');
            tick(0, true); row('steering');
            """), Is.EqualTo("""
            by hand: inPanel=refused close=passed tab=passed cancel=passed del=refused pick=passed back=passed fbTab=passed onlyOn=refused on=passed active=passed flagDel=refused
            steering: inPanel=refused close=passed tab=passed cancel=passed del=refused pick=refused back=passed fbTab=passed onlyOn=refused on=passed active=passed flagDel=refused

            """.Replace("\r\n", "\n")));
    }

    [Test]
    public void Every_kind_of_press_and_a_value_changed_are_refused_and_nothing_reaches_the_page()
    {
        Assert.That(RunLock("""
            const b = el({ 'data-mv': 'stop' });
            tick(3, false);
            for (const type of ['pointerdown', 'pointerup', 'mousedown', 'mouseup', 'click', 'dblclick', 'contextmenu', 'change', 'input']) {
              const e = event(type, b);
              for (const l of listeners[type] || []) if (l.capture) l.fn(e);
              out(type + '=' + (e.stopped ? 'stopped' : 'went on') + (e.prevented ? ',prevented' : '') + ' ');
            }
            """), Is.EqualTo("pointerdown=stopped,prevented pointerup=stopped,prevented mousedown=stopped,prevented "
                + "mouseup=stopped,prevented click=stopped,prevented dblclick=stopped,prevented contextmenu=stopped,prevented "
                + "change=stopped,prevented input=stopped,prevented "));
    }

    [Test]
    public void A_press_says_why_once_in_a_second_and_a_half()
    {
        // A bumpy field presses again and again: one toast, then the next after 1.5 s; the release and the click say nothing.
        Assert.That(RunLock("""
            const stop = el({ 'data-mv': 'stop' }), steer = el({ 'data-mv': 'steer' });
            tick(3, false);
            fire('pointerdown', stop); fire('pointerup', stop); fire('click', stop);
            now += 500; fire('pointerdown', stop);
            now += 1100; fire('pointerdown', stop);
            tick(3, true); now += 100; fire('pointerdown', stop);
            tick(0, true); now += 100; fire('pointerdown', steer);
            tick(0, false); now += 100; fire('pointerdown', steer); fire('pointerdown', stop);
            out(toasts.join(' | '));
            """), Is.EqualTo("Stop to use this | Stop to use this | Stop, and take AutoSteer off, to use this"
                + " | Take AutoSteer off to use this"));
    }

    [Test]
    public void Switched_off_nothing_is_locked_or_greyed()
    {
        Assert.That(RunLock("""
            config.display.lockWhileMoving = false;
            const b = el({ 'data-mv': 'stop' }), s = el({ 'data-mv': 'steer' });
            tick(3, true); MoveLock.refresh();
            out([fire('pointerdown', b), fire('click', s), document.body.classList.contains('mv-moving'),
              document.body.classList.contains('mv-steering'), toasts.length].join(' '));
            """), Is.EqualTo("passed passed false false 0"));
    }

    [Test]
    public void The_greying_follows_the_tick_and_a_box_it_locks_lets_go_of_the_focus()
    {
        Assert.That(RunLock("""
            const panel = el({ 'data-mv': 'stop' }, ['ln-panel']), box = el({}, [], panel), free = el();
            const state = () => [document.body.classList.contains('mv-moving'), document.body.classList.contains('mv-steering'),
              box.blurred, free.blurred].join(',');
            document.activeElement = box; parked(); MoveLock.refresh(); out('parked ' + state() + '\n');
            tick(3, false); MoveLock.refresh(); out('by hand ' + state() + '\n');
            document.activeElement = free; tick(0, true); MoveLock.refresh(); out('steering ' + state() + '\n');
            parked(); MoveLock.refresh(); out('parked ' + state() + '\n');
            """), Is.EqualTo("""
            parked false,false,0,0
            by hand true,false,1,0
            steering false,true,1,0
            parked false,false,1,0

            """.Replace("\r\n", "\n")));
    }

    [Test]
    public void A_locked_box_focused_anyway_lets_go_at_once()
    {
        // A pen Chromium does not take for the primary pointer, or the Tab key, focuses a box without a press it saw.
        Assert.That(RunLock("""
            const box = el({}, [], el({ 'data-mv': 'stop' }, ['ln-panel']));
            const focus = () => { for (const l of listeners.focusin || []) l.fn(event('focusin', box)); return box.blurred; };
            parked(); out(focus() + ' ');
            tick(3, false); out(focus() + ' ' + toasts.join('|'));
            """), Is.EqualTo("0 1 Stop to use this"));
    }

    // ---- The hotkeys and a tap on the tractor ----

    [Test]
    public void The_hotkeys_ask_as_their_buttons_and_the_ones_that_stop_or_correct_always_act()
    {
        // C (Cycle Lines) changes the line AutoSteer follows: not with AutoSteer on, but driving by hand it goes. F, V and
        // W open a screen: standing still with AutoSteer off only. A, the sections and the nudges always act.
        string Keys(string tick) => RunHotkeys(tick + """
            key('c', 1000); key('f', 1000); key('v', 1000); key('w', 1000);
            key('a', 1000); key('1', 1000); key('t', 1000); advance(1000);
            report();
            """);
        Assert.Multiple(() =>
        {
            Assert.That(Keys("lastTick = { speed: 0, op: { autoSteer: true } };"),
                Is.EqualTo("sent=[autosteer.toggle,section.toggle|0,track.nudgeLeft] screens=[]"), "AutoSteer on, standing");
            Assert.That(Keys("lastTick = { speed: 3, op: { autoSteer: false } };"),
                Is.EqualTo("sent=[track.cycle,autosteer.toggle,section.toggle|0,track.nudgeLeft] screens=[]"), "by hand");
            Assert.That(Keys("lastTick = { speed: 0, op: { autoSteer: false } };"), Is.EqualTo(
                "sent=[track.cycle,autosteer.toggle,section.toggle|0,track.nudgeLeft] screens=[ln-fieldops,ln-vehicle,SteerWizard]"),
                "parked: everything");
        });
    }

    [Test]
    public void A_tap_on_the_tractor_does_not_turn_its_direction_round_with_AutoSteer_on()
    {
        var input = File.ReadAllText(Path.Combine(WwwRoot(), "js", "map-input.js")).Replace("\r\n", "\n");
        var tap = Regex.Match(input, @"\nfunction vehicleTap\(px, py\) \{.*?\n\}", RegexOptions.Singleline);
        Assert.That(tap.Success, Is.True, "vehicleTap is in js/map-input.js");
        string Tap(string tick) => RunLock("""
            globalThis.renderPose = () => ({ e: 0, n: 0 });
            globalThis.w2s = () => [100, 100];
            globalThis.VEHICLE_TAP_RADIUS = 40;
            globalThis.statusBar = null;
            globalThis.iHoldControl = true;
            const sent = [];
            globalThis.transport = { send: c => sent.push(c) };
            """ + tap.Value + "\n" + tick + """
            vehicleTap(100, 100);
            out(sent.join(',') + ' | ' + toasts[0]);
            """);
        Assert.Multiple(() =>
        {
            Assert.That(Tap("tick(0, true);"), Is.EqualTo(" | Take AutoSteer off to use this"));
            Assert.That(Tap("tick(3, false);"), Is.EqualTo("heading.resetDirection | Direction reset. Drive forward above 1.5 km/h."));
        });
    }

    [Test]
    public void A_map_tool_begun_standing_still_takes_no_tap_while_the_tractor_moves_or_steers()
    {
        // its button is locked then, but the tool was open already: each touch of the map added an obstacle (Sourcery on
        // fork #831). A flag or a line's taps go on; an edited line's points are not taken hold of.
        var input = File.ReadAllText(Path.Combine(WwwRoot(), "js", "map-input.js")).Replace("\r\n", "\n");
        var press = Regex.Match(input, @"\nconst TAP_SLOP = 5.*?(?=\naddEventListener\('pointermove')", RegexOptions.Singleline);
        var locked = Regex.Match(input, @"\nconst mapToolLocked = .*?;\n");
        Assert.That(press.Success && locked.Success, Is.True, "the map's press and its lock are in js/map-input.js");
        Assert.That(RunLock("""
            globalThis.mapL = 0;
            globalThis.s2w = () => ({ e: 1, n: 2 });
            globalThis.boundaryMenuTap = () => false; globalThis.vehicleTap = () => {};
            globalThis.editHitTest = () => 3;
            let editSession = null, editDragIdx = -1, mapTap = null, taps = 0;
            """ + locked.Value + press.Value + """

            const on = (type, e) => { for (const l of listeners[type]) if (!l.capture) l.fn(e); };
            const touch = () => { const e = { clientX: 5, clientY: 5, pointerType: 'touch', timeStamp: 1 }; on('pointerdown', e); const held = editDragIdx; on('pointerup', e); return held; };
            const row = name => {
              taps = 0; mapTap = { standing: true, onTap: () => taps++ }; touch(); const tool = taps;
              taps = 0; mapTap = { onTap: () => taps++ }; touch(); const flag = taps;
              mapTap = null; editSession = {}; const held = touch(); editSession = null; editDragIdx = -1;
              out(name + ': obstacle ' + tool + ', flag ' + flag + ', handle ' + held + '\n');
            };
            parked(); row('parked');
            tick(3, false); row('by hand');
            tick(0, true); row('steering');
            """), Is.EqualTo("""
            parked: obstacle 1, flag 1, handle 3
            by hand: obstacle 0, flag 1, handle -1
            steering: obstacle 0, flag 1, handle -1

            """.Replace("\r\n", "\n")));

        // the tools whose buttons are locked say so, and Finish of a boundary, an obstacle or an edit waits as well
        string Js(string file) => File.ReadAllText(Path.Combine(WwwRoot(), "js", file));
        Assert.Multiple(() =>
        {
            Assert.That(Regex.Matches(Js("hud-tools.js"), @"standing: true").Count, Is.EqualTo(3), "+ Circles, Move, + Polygon");
            Assert.That(Regex.Matches(Js("tracks.js"), @"standing: true").Count, Is.EqualTo(2), "a boundary or an obstacle on the imagery, a headland line");
            Assert.That(Js("tracks.js"), Does.Contain("if ((editSession || satBnd || (polyDraw && polyPts.length)) && mapToolLocked()) return;"));
        });
    }

    // ---- Harness ----

    private static string ReadLock(byte[] frame)
    {
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.WebCards));
        return Node("""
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

            """ + File.ReadAllText(Path.Combine(WwwRoot(), "transport.js")) + $$"""

            const deliver = (s, b64) => { const b = Buffer.from(b64, 'base64'); s.onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
            window.RemoteTransport.create({ onConfig: c => process.stdout.write(String(c.display.lockWhileMoving)) }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(frame)}}');
            """);
    }

    /// <summary>js/move-lock.js on a pretend page: elements with marks and classes, the window's listeners kept by type,
    /// the Tick set by <c>tick(m/s, autoSteer)</c>, the clock moved by hand, the toasts kept.</summary>
    private static string RunLock(string body) => Node("""
        const listeners = {};
        globalThis.addEventListener = (type, fn, capture) => { (listeners[type] = listeners[type] || []).push({ fn, capture: !!capture }); };
        globalThis.now = 0;
        globalThis.performance = { now: () => globalThis.now };
        const toasts = [];
        globalThis.showToast = text => toasts.push(text);
        globalThis.tr = s => s;
        globalThis.config = { display: {} };
        globalThis.lastTick = null;
        function el(attrs = {}, classes = [], parent = null) {
          const cls = new Set(classes);
          return {
            parentElement: parent, blurred: 0,
            getAttribute: n => (n in attrs ? attrs[n] : null),
            hasAttribute: n => n in attrs,
            classList: {
              contains: c => cls.has(c),
              toggle: (c, on) => { if (on === undefined ? !cls.has(c) : on) cls.add(c); else cls.delete(c); },
            },
            blur() { this.blurred++; if (document.activeElement === this) document.activeElement = document.body; },
          };
        }
        globalThis.document = { body: el() };
        document.activeElement = document.body;
        function event(type, target) {
          return { type, target, cancelable: true, stopped: false, prevented: false,
            stopImmediatePropagation() { this.stopped = true; }, preventDefault() { this.prevented = true; } };
        }
        // An event as the browser sends it: the window's capture listeners first; refused when one stops it.
        function fire(type, target) {
          const e = event(type, target);
          for (const l of listeners[type] || []) if (l.capture) { l.fn(e); if (e.stopped) break; }
          return e.stopped ? 'refused' : 'passed';
        }
        function tick(speed, autoSteer) { lastTick = { speed, op: { autoSteer } }; }
        function parked() { tick(0, false); }
        const out = v => process.stdout.write(String(v));

        """ + File.ReadAllText(Path.Combine(WwwRoot(), "js", "move-lock.js")) + "\n" + body.Replace("now +=", "globalThis.now +="));

    /// <summary>The page's hotkeys (js/map-input.js from its "map-tap capture mode" section, as HotkeyTypingPageTests
    /// reads them) with js/move-lock.js before them.</summary>
    private static string RunHotkeys(string body)
    {
        var input = File.ReadAllText(Path.Combine(WwwRoot(), "js", "map-input.js"));
        int at = input.IndexOf("// ---- map-tap capture mode", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThan(0), "the keyboard sections are in js/map-input.js");
        var script = new StringBuilder("""
            let now = 0; const timers = [];
            globalThis.performance = { now: () => now };
            globalThis.setTimeout = (fn, ms) => { const t = { at: now + ms, fn, live: true }; timers.push(t); return t; };
            globalThis.clearTimeout = t => { if (t) t.live = false; };
            function advance(ms) {
              const until = now + ms;
              for (;;) {
                const due = timers.filter(t => t.live && t.at <= until).sort((a, b) => a.at - b.at)[0];
                if (!due) break;
                now = due.at; due.live = false; due.fn();
              }
              now = until;
            }
            const sent = [], hints = [], screens = [], toasts = [];
            globalThis.transport = { send: c => sent.push(c) };
            globalThis.tr = s => s;
            globalThis.flashHint = h => hints.push(h);
            globalThis.showToast = t => toasts.push(t);
            globalThis.config = { display: {} };
            globalThis.lastTick = null;
            globalThis.iHoldControl = true;
            globalThis.cameraMode = 0; globalThis.pitch = 0;
            globalThis.DEFAULT_PITCH = 1, globalThis.PITCH_STEP = 0.1, globalThis.MAX_PITCH = 1.2;
            globalThis.satBnd = null; globalThis.abFlow = null; globalThis.hlFlow = null; globalThis.editSession = null;
            globalThis.openSteerWizard = () => screens.push('SteerWizard');
            globalThis.PointerEvent = class { constructor(type) { this.type = type; } };
            globalThis.document = {
              activeElement: null,
              getElementById: id => ({ classList: { contains: () => false }, dispatchEvent: () => screens.push(id) }),
              querySelector: () => null,
            };
            const listeners = [];
            globalThis.addEventListener = (type, fn, capture) => { if (type === 'keydown') listeners.push({ fn, capture: !!capture }); };
            globalThis.appInfo = { hotkeys: [
              ['AutoSteer', 'A'], ['CycleLines', 'C'], ['FieldMenu', 'F'], ['Flag', 'G'], ['ManualSection', 'M'],
              ['AutoSection', 'N'], ['SnapPivot', 'P'], ['NudgeLeft', 'T'], ['NudgeRight', 'Y'],
              ['VehicleSettings', 'V'], ['SteerWizard', 'W'],
              ['Section1', '1'], ['Section2', '2'], ['Section3', '3'], ['Section4', '4'],
              ['Section5', '5'], ['Section6', '6'], ['Section7', '7'], ['Section8', '8'],
            ].map(([action, key]) => ({ action, key })) };

            """);
        script.AppendLine(File.ReadAllText(Path.Combine(WwwRoot(), "js", "move-lock.js")));
        script.AppendLine(input[at..]);
        script.AppendLine("""
            function press(k, repeat) {
              const e = { key: k, repeat, ctrlKey: false, metaKey: false, altKey: false, preventDefault() {} };
              for (const l of [...listeners.filter(l => l.capture), ...listeners.filter(l => !l.capture)]) l.fn(e);
            }
            function key(k, gapMs) { advance(gapMs); press(k, false); }
            const report = () => process.stdout.write(`sent=[${sent.join(',')}] screens=[${screens.join(',')}]`);
            """);
        script.AppendLine(body);
        return Node(script.ToString());
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-movelock-" + Guid.NewGuid().ToString("N") + ".js");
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
            var stderr = p.StandardError.ReadToEndAsync();
            Assert.That(p.WaitForExit(30_000), Is.True, "node did not finish");
            Assert.That(p.ExitCode, Is.EqualTo(0), stderr.Result);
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

    /// <summary>index.html as a tree of elements, enough to read the marks as js/move-lock.js reads them.</summary>
    private sealed class Page
    {
        private static readonly HashSet<string> Void = new(StringComparer.OrdinalIgnoreCase)
        { "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr" };

        private static readonly Regex Token = new(
            @"<!--.*?-->|<(script|style)\b[^>]*>.*?</\1\s*>|<(/?)([a-zA-Z][a-zA-Z0-9-]*)((?:[^>""']|""[^""]*""|'[^']*')*)>",
            RegexOptions.Singleline);

        private static readonly Regex Attribute = new(@"([\w:-]+)(?:\s*=\s*""([^""]*)"")?");

        public List<Element> Elements { get; } = new();

        public static Page Parse(string html)
        {
            var page = new Page();
            var stack = new Stack<Element>();
            foreach (Match m in Token.Matches(html))
            {
                if (!m.Groups[3].Success) continue;
                string tag = m.Groups[3].Value.ToLowerInvariant();
                if (m.Groups[2].Value == "/")
                {
                    while (stack.Count > 0 && stack.Pop().Tag != tag) { }
                    continue;
                }
                var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match a in Attribute.Matches(m.Groups[4].Value.TrimEnd('/')))
                    attrs[a.Groups[1].Value] = a.Groups[2].Success ? System.Net.WebUtility.HtmlDecode(a.Groups[2].Value) : "";
                var e = new Element(tag, attrs, stack.Count > 0 ? stack.Peek() : null);
                page.Elements.Add(e);
                e.Parent?.Children.Add(e);
                if (!Void.Contains(tag) && !m.Value.EndsWith("/>", StringComparison.Ordinal)) stack.Push(e);
            }
            return page;
        }
    }

    private sealed class Element(string tag, Dictionary<string, string> attrs, Element? parent)
    {
        private static readonly string[] FreeClasses = { "ln-hdr", "cfg-tabs", "fb-tabs", "dlg-buttons" };

        public string Tag { get; } = tag;
        public Element? Parent { get; } = parent;
        public List<Element> Children { get; } = new();
        public HashSet<string> Classes { get; } = new((attrs.GetValueOrDefault("class") ?? "")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

        public string? Attr(string name) => attrs.GetValueOrDefault(name);

        /// <summary>Named as the test's lists name it: its id, else its command, quick button, (i) or setting, else its class.</summary>
        public string Key => (Attr("id") is { } id ? "#" + id
            : Attr("data-cmd") is { } cmd ? "cmd:" + cmd
            : Attr("data-qb") is { } qb ? "qb:" + qb
            : Attr("data-ownfw") is { } fw ? "ownfw:" + fw
            : Attr("data-key") is { } key ? "key:" + key
            : "." + Attr("class")) + (Attr("data-mv-onlyon") != null ? "+onlyon" : "");

        public IEnumerable<Element> Ancestors()
        {
            for (var a = Parent; a != null; a = a.Parent) yield return a;
        }

        public IEnumerable<Element> Descendants() => Children.SelectMany(c => c.Descendants().Prepend(c));

        /// <summary>The level js/move-lock.js's levelOf gives it, its toggles shown off: "stop", "steer" or null.</summary>
        public string? Level()
        {
            for (var n = this; n != null; n = n.Parent)
            {
                if (FreeClasses.Any(n.Classes.Contains)) return null;
                var mv = n.Attr("data-mv") ?? (n.Classes.Contains("flg-del") ? "stop" : null);
                if (mv == null) continue;
                return mv is "stop" or "steer" ? mv : null;
            }
            return null;
        }
    }
}
