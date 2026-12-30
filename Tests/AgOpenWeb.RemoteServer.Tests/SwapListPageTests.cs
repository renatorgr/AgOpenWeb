// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Models.Track;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;
using NUnit.Framework;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The list of lines a swap button opens when held (<c>js/swap-list.js</c>, fork only): the lines off in it end the Scene
/// frame, a short press still swaps, a held one opens the list, and each line's button sends what it asks.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class SwapListPageTests
{
    /// <summary>What it adds to the Scene frame's end with no line off: their count (i32).</summary>
    public const int SceneTail = 4;

    // ---- The Scene frame ----

    [Test]
    public void The_lines_off_end_the_Scene_frame_and_an_older_host_sends_none()
    {
        var state = new ApplicationState();
        var settings = Substitute.For<ISettingsService>();
        settings.Settings.Returns(new AppSettings { FieldsDirectory = "" });
        var projector = new SceneProjector(state, Substitute.For<ISectionControlService>(),
            Substitute.For<IToolPositionService>(), new ConfigurationStore(), Substitute.For<ICoverageMapService>(),
            Substitute.For<IJobService>(), Substitute.For<IConfigurationService>(), Substitute.For<IAutoSteerService>(),
            Substitute.For<ISmartWasCalibrationService>(), Substitute.For<IUdpCommunicationService>(),
            Substitute.For<INtripProfileService>(), Substitute.For<IFieldService>(), settings,
            Substitute.For<IVehicleProfileService>(), Substitute.For<IPersistentStateService>());
        foreach (var name in new[] { "North", "East", "South" })
            state.Field.Tracks.Add(new TrackModel
            {
                Name = name, Type = TrackType.ABLine, IsVisible = true,
                Points = new List<Vec3> { new(0, 0, 0), new(0, 100, 0) },
            });
        byte[] none = WireCodec.EncodeScene(projector.BuildScene(1));
        long before = projector.SceneFingerprint();
        state.Field.Tracks[0].LeftOut = state.Field.Tracks[2].LeftOut = true;
        byte[] two = WireCodec.EncodeScene(projector.BuildScene(1));

        Assert.Multiple(() =>
        {
            Assert.That(projector.SceneFingerprint(), Is.Not.EqualTo(before), "the Scene is sent again when only they change");
            Assert.That(two, Has.Length.EqualTo(none.Length + 8));
            Assert.That(two[..^(SceneTail + 8)], Is.EqualTo(none[..^SceneTail]), "nothing before them changes");
            Assert.That(LeftOut(two), Is.EqualTo("North:true East:false South:true"));
            Assert.That(LeftOut(none), Is.EqualTo("North:false East:false South:false"));
            Assert.That(LeftOut(none[..^SceneTail]), Is.EqualTo("North:false East:false South:false"), "a host from before them");
        });
    }

    private static string LeftOut(byte[] frame) => Node("""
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

        """ + Page("transport.js") + "\n" + $$"""
        const b = Buffer.from('{{Convert.ToBase64String(frame)}}', 'base64');
        window.RemoteTransport.create({ onScene: s => process.stdout.write(s.trackList.map(t => t.name + ':' + !!t.leftOut).join(' ')) }).start();
        sockets[0].readyState = 1; sockets[0].onopen();
        sockets[0].onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) });
        """);

    // ---- The swap buttons ----

    [Test]
    public void A_press_and_release_swaps_as_before_once_the_finger_is_up()
    {
        Assert.That(Run("""
            const next = el('rn-cycle'), back = el('rn-cycleback');
            next.fire('pointerdown'); out(sent()); pass(300); next.fire('pointerup'); out(sent());
            back.fire('pointerdown'); back.fire('pointerup'); out(sent(), rnCycleAt > 0, panel());
            pass(5000); out(sent(), panel());
            """), Is.EqualTo(" / track.cycle / track.cycle track.cycleBack,true,closed / track.cycle track.cycleBack,closed"));
    }

    [Test]
    public void Held_it_opens_the_list_and_letting_go_swaps_nothing()
    {
        Assert.That(Run("""
            const next = el('rn-cycle');
            next.fire('pointerdown'); pass(SwapList.HOLD_MS - 1); out(panel()); pass(1); out(panel());
            next.fire('pointerup'); out(sent(), panel(), rows());
            """), Is.EqualTo("closed / open / ,open,North=In use East=On South=On"));
    }

    [Test]
    public void A_finger_that_slips_off_or_a_press_the_system_takes_does_nothing()
    {
        Assert.That(Run("""
            const next = el('rn-cycle');
            next.fire('pointerdown', { clientX: 100, clientY: 100 }); next.fire('pointermove', { clientX: 130, clientY: 110 });
            next.fire('pointerup'); out(sent());
            next.fire('pointerdown', { clientX: 100, clientY: 100 }); next.fire('pointermove', { clientX: 100, clientY: 141 });
            pass(5000); next.fire('pointerup'); out(sent(), panel());
            next.fire('pointerdown'); next.fire('pointercancel'); pass(5000); out(sent(), panel());
            """), Is.EqualTo("track.cycle / track.cycle,closed / track.cycle,closed"));
    }

    [Test]
    public void Without_control_or_with_the_buttons_locked_while_steering_it_does_not_open()
    {
        Assert.That(Run("""
            const next = el('rn-cycle');
            iHoldControl = false; next.fire('pointerdown'); pass(700); next.fire('pointerup'); out(sent(), panel());
            iHoldControl = true; locked = true; next.fire('pointerdown'); pass(700); next.fire('pointerup'); out(sent(), panel());
            """), Is.EqualTo(",closed / ,closed"));
    }

    // ---- The list ----

    [Test]
    public void Each_line_goes_off_and_on_and_shows_it_at_once()
    {
        Assert.That(Run("""
            hold();
            press('East'); out(sent(), rows());                                     // shown before the host answers
            scene.trackList[1].leftOut = true; SwapList.frame(true); out(rows());   // the host's answer
            press('East'); out(sent(), rows());
            scene.trackList[1].leftOut = false; SwapList.frame(true); out(rows());
            press('South'); pass(3001); SwapList.frame(true); out(rows());          // no answer in 3 s: what the host says
            """), Is.EqualTo("track.inSwap|1,0,North=In use East=Off South=On / North=In use East=Off South=On"
                + " / track.inSwap|1,0 track.inSwap|1,1,North=In use East=On South=On / North=In use East=On South=On"
                + " / North=In use East=On South=On"));
    }

    [Test]
    public void All_On_puts_every_line_on_and_is_greyed_when_they_are()
    {
        Assert.That(Run("""
            hold();
            const all = el('sl-all');
            out(all.disabled); all.fire('pointerdown'); out(sent());
            scene.trackList[1].leftOut = scene.trackList[2].leftOut = true; SwapList.frame(true); out(all.disabled);
            all.fire('pointerdown'); out(sent(), rows(), all.disabled);
            """), Is.EqualTo("true /  / false / track.inSwap|all,North=In use East=On South=On,true"));
    }

    [Test]
    public void It_lists_the_lines_the_swap_buttons_can_take()
    {
        Assert.That(Run("""
            scene.trackList = [
              { index: 0, name: 'Hidden', visible: false, type: 'AB' },
              { index: 1, name: 'In use, unticked', visible: false, active: true, type: 'AB' },
              { index: 2, name: 'Path', visible: true, type: 'Path' },
              { index: 3, name: 'Contour', visible: true, type: 'Contour' },
              { index: 4, name: '<b>Curve</b>', visible: true, type: 'Curve', leftOut: true },
            ];
            hold(); out(rows());
            press('<b>Curve</b>'); out(sent());
            """), Is.EqualTo("In use, unticked=In use <b>Curve</b>=Off / track.inSwap|4,1"));
    }

    [Test]
    public void It_goes_with_the_swap_buttons_with_control_and_at_a_press_elsewhere()
    {
        Assert.That(Run("""
            hold(); SwapList.frame(false); out(panel());
            hold(); iHoldControl = false; SwapList.frame(true); out(panel()); iHoldControl = true;
            hold(); el('sl-close').fire('pointerdown'); out(panel());
            hold(); pageFire('keydown', { key: 'Escape' }); out(panel());
            hold(); pageFire('pointerdown', { target: el('map') }); out(panel());
            hold(); pageFire('pointerdown', { target: el('sl-rows') }); out(panel());
            pageFire('pointerdown', { target: el('rn-cycle') }); el('rn-cycle').fire('pointerdown'); el('rn-cycle').fire('pointerup');
            scene.trackList[0].active = false; scene.trackList[1].active = true; SwapList.frame(true);
            out(panel(), sent(), rows());
            """), Is.EqualTo("closed / closed / closed / closed / closed / open"
                + " / open,track.cycle,North=On East=In use South=On"));
    }

    [Test]
    public void Offline_nothing_is_sent_and_nothing_changes()
    {
        Assert.That(Run("""
            hold(); connState = 'reconnecting'; press('East'); out(sent(), rows());
            """), Is.EqualTo(",North=In use East=On South=On"));
    }

    [Test]
    public void The_page_has_the_list_and_loads_its_script_in_its_place()
    {
        var html = Page("index.html");
        var css = Page("css", "fork-extras.css");
        int Script(string file) => html.IndexOf("src=\"/js/" + file + "\"", StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            foreach (var id in new[] { "swaplist", "sl-close", "sl-rows", "sl-all", "rn-cycle", "rn-cycleback" })
                Assert.That(Regex.Matches(html, $"id=\"{id}\""), Has.Count.EqualTo(1), id);
            Assert.That(Script("swap-list.js"), Is.GreaterThan(Script("control.js")));
            Assert.That(Script("swap-list.js"), Is.LessThan(Script("frame.js")), "loaded before the first frame draws the right bar");
            Assert.That(css, Does.Contain("#rn-cycle, #rn-cycleback { touch-action: none;"), "a finger held on one is no scroll");
            Assert.That(Page("js", "control.js"), Does.Not.Contain("'track.cycle'"), "the press alone no longer swaps");
        });
    }

    // js/swap-list.js over stand-in elements and a clock moved by hand, then the body. hold() opens the list by the first
    // button, press(name) presses that line's button, rows() is what the list shows.
    private static string Run(string body) => Node("""
        let now = 1000; Date.now = () => now;
        const timers = new Map(); let nextTimer = 1;
        globalThis.setTimeout = (f, ms) => { timers.set(nextTimer, { f, at: now + ms }); return nextTimer++; };
        globalThis.clearTimeout = id => timers.delete(id);
        const pass = ms => { now += ms; for (const [id, t] of [...timers]) if (t.at <= now) { timers.delete(id); t.f(); } };
        class El {
          constructor(id) { this.id = id; this.on = {}; this.kids = []; this.hidden = id === 'swaplist'; this.className = this.textContent = ''; }
          addEventListener(type, f) { (this.on[type] = this.on[type] || []).push(f); }
          fire(type, more) {
            const e = Object.assign({ pointerId: 1, clientX: 0, clientY: 0, currentTarget: this, target: this, preventDefault() {}, stopPropagation() {} }, more);
            for (const f of this.on[type] || []) f(e);
          }
          setAttribute() {}
          append(...k) { this.kids.push(...k); }
          replaceChildren(...k) { this.kids = k; }
          contains(o) { return this === o || (this.id === 'swaplist' && /^sl-/.test(o.id || '')); }
          closest(s) { return s.split(', ').includes('#' + this.id) ? this : null; }
        }
        const els = {}, el = id => els[id] || (els[id] = new El(id));
        const document = { getElementById: el, createElement: () => new El('') };
        const page = {};
        const addEventListener = (type, f) => { (page[type] = page[type] || []).push(f); };
        const pageFire = (type, e) => { for (const f of page[type]) f(e); };
        let iHoldControl = true, connState = 'connected', rnCycleAt = 0, locked = false;
        const MoveLock = { refuses: () => locked }, tr = s => s;
        const log = [], transport = { send: m => log.push(m) }, sent = () => log.join(' ');
        let scene = { trackList: [
          { index: 0, name: 'North', visible: true, active: true, type: 'AB' },
          { index: 1, name: 'East', visible: true, type: 'AB' },
          { index: 2, name: 'South', visible: true, type: 'Curve' },
        ] };
        const said = [], out = (...v) => said.push(v.join(','));
        const panel = () => el('swaplist').hidden ? 'closed' : 'open';
        const rows = () => el('sl-rows').kids.map(r => r.kids[0].textContent + '=' + r.kids[1].textContent).join(' ');
        const press = name => el('sl-rows').kids.find(r => r.kids[0].textContent === name).kids[1].fire('pointerdown');
        const hold = () => { el('rn-cycle').fire('pointerdown'); pass(600); el('rn-cycle').fire('pointerup'); };

        """ + Page("js", "swap-list.js") + "\n" + body + "\nprocess.stdout.write(said.join(' / '));\n");

    private static string Page(params string[] file) =>
        File.ReadAllText(Path.Combine(WwwRoot(), Path.Combine(file))).Replace("\r\n", "\n");

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-swaplist-" + Guid.NewGuid().ToString("N") + ".js");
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
