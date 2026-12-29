// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Models.Track;
using NUnit.Framework;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// Each line's zone on the map (fork only; Fork Extras › A zone for each line): every line that can have a zone is listed
/// at the Scene frame's end with its zone, the outline and the line within it, and a line not in use its passes in the
/// zone; the line in use is cut to its zone while AutoSteer is off and drawn whole while it steers; <c>transport.js</c>
/// reads them only when the frame has them; the line's menu (the Tracks manager's Zone) runs in node.
/// </summary>
[TestFixture]
public class LineZoneFrameTests
{
    /// <summary>The Scene frame's last bytes with no line listed: the count.</summary>
    public const int SceneTail = 4;

    private static TrackModel North(string name, double e, TrackZone? zone = null) => new()
    {
        Name = name, Type = TrackType.ABLine, IsVisible = true,
        Points = new List<Vec3> { new(e, 0, 0), new(e, 100, 0) },
        Zone = zone,
    };

    // A 3 m implement; line A (in use, its zone 1 pass left and 2 right, 10 m past its ends), B (a zone of 2 and 3), C (no
    // zone) and a closed lap, which can have none.
    private static (ConfigurationStore Config, ApplicationState State, SceneProjector Projector, TrackModel A) Field()
    {
        var config = new ConfigurationStore();
        config.NumSections = 1;
        config.Tool.SetSectionWidth(0, 300);
        config.Tool.Overlap = 0;
        var state = new ApplicationState();
        var a = North("A", 0, new TrackZone(1, 2, 10, 3));
        a.IsActive = true;
        var lap = new TrackModel
        {
            Name = "Lap", Type = TrackType.Curve, IsClosed = true, IsVisible = true,
            Points = new List<Vec3> { new(100, 0, 0), new(120, 50, 0), new(100, 100, 0), new(100, 0, 0) },
        };
        foreach (var t in new[] { a, North("B", 30, new TrackZone(2, 3, 20, 3)), North("C", 60), lap })
            state.Field.Tracks.Add(t);
        state.Guidance.ActiveTrack = a;
        return (config, state, TramPassFrameTests.Projector(config, state), a);
    }

    [Test]
    public void Every_line_that_can_have_a_zone_is_listed_with_its_zone_and_a_line_not_in_use_with_its_passes()
    {
        var (_, _, p, _) = Field();
        var zones = p.BuildScene(1).TrackZones!;
        Assert.That(zones.Select(z => (z.Index, z.Set, z.Active)), Is.EqualTo(new[] { (0, true, true), (1, true, false), (2, false, false) }),
            "A, B and C; not the lap");
        var a = zones[0];
        var b = zones[1];
        Assert.Multiple(() =>
        {
            Assert.That((a.PassesLeft, a.PassesRight, a.PastEndsM, a.ZoneWidthM, a.WidthNowM), Is.EqualTo((1, 2, 10.0, 3.0, 3.0)));
            Assert.That(a.Outline!.Min(v => v.E), Is.EqualTo(-3).Within(1e-9), "one 3 m pass left");
            Assert.That(a.Outline!.Max(v => v.E), Is.EqualTo(6).Within(1e-9), "two right");
            Assert.That(a.Outline!.Min(v => v.N), Is.EqualTo(-10).Within(1e-9), "10 m past A");
            Assert.That(a.Outline!.Max(v => v.N), Is.EqualTo(110).Within(1e-9), "10 m past B");
            Assert.That(a.Passes, Is.Null, "the line in use draws its own passes");
            Assert.That(b.Passes!.Select(l => Math.Round(l.Average(v => v.E), 2)),
                Is.EqualTo(new[] { 25.5, 28.5, 31.5, 34.5, 37.5 }), "B's five passes, faint");
            Assert.That(b.Passes!.All(l => l.Min(v => v.N) == -20 && l.Max(v => v.N) == 120), Is.True, "each its zone's length");
            Assert.That(zones[2].Outline, Is.Null, "nothing drawn for a line with no zone");
        });
    }

    [Test]
    public void With_the_extra_off_nothing_is_listed_and_a_zone_set_sends_the_scene_again()
    {
        var (config, state, p, _) = Field();
        long before = p.SceneFingerprint();
        state.Field.Tracks[2].Zone = new TrackZone(0, 4, 0, 3);
        Assert.That(p.SceneFingerprint(), Is.Not.EqualTo(before), "C's zone set");
        before = p.SceneFingerprint();
        config.Tool.SetSectionWidth(0, 600);
        Assert.That(p.SceneFingerprint(), Is.Not.EqualTo(before), "another pass width: the faint passes change");

        config.ForkExtras.Off |= ForkExtra.LineZones;
        Assert.That(p.BuildScene(2).TrackZones, Is.Null);
    }

    [Test]
    public void The_line_in_use_is_cut_to_its_zone_with_AutoSteer_off_and_drawn_whole_while_it_steers()
    {
        var (_, state, p, _) = Field();
        state.Guidance.DisplayLine = new List<Vec3> { new(1.5, -3000, 0), new(1.5, 3000, 0) }; // the pass shown, run on
        state.Guidance.GuideLines = new IReadOnlyList<Vec3>[] { new List<Vec3> { new(4.5, -3000, 0), new(4.5, 3000, 0) } };
        var off = p.BuildScene(1);
        state.Operation.IsAutoSteerEngaged = true;
        var on = p.BuildScene(2);
        Assert.Multiple(() =>
        {
            Assert.That(off.GuidanceLine!.Min(v => v.N), Is.EqualTo(-10).Within(1e-9));
            Assert.That(off.GuidanceLine!.Max(v => v.N), Is.EqualTo(110).Within(1e-9));
            Assert.That(on.GuidanceLine!.Max(v => v.N), Is.EqualTo(3000), "the line AutoSteer follows is drawn whole");
            Assert.That(on.GuideLines![0].Max(v => v.N), Is.EqualTo(110).Within(1e-9), "its other passes always to the zone");
        });
    }

    [Test]
    public void The_zones_end_the_scene_frame_and_a_page_reads_them_only_when_the_frame_has_them()
    {
        var (_, state, p, _) = Field();
        byte[] frame = WireCodec.EncodeScene(p.BuildScene(1));
        state.Field.Tracks.Clear();
        state.Guidance.ActiveTrack = null;
        byte[] none = WireCodec.EncodeScene(p.BuildScene(2));
        Assert.Multiple(() =>
        {
            Assert.That(none[^SceneTail..], Is.EqualTo(new byte[] { 0, 0, 0, 0 }), "no line: none listed");
            Assert.That(RunTransport(frame), Is.EqualTo("3 | 0 true true 1 2 10 3 6 0 | 1 true false 2 3 20 3 6 5 | 2 false false"));
            Assert.That(RunTransport(none[..^SceneTail]), Is.EqualTo("0"), "a host from before them: no zone");
        });

        var codec = File.ReadAllText(Path.Combine(WwwRoot(), "..", "WireCodec.cs")).Replace("\r\n", "\n");
        var encode = codec[codec.IndexOf("public static byte[] EncodeScene(", StringComparison.Ordinal)..];
        encode = encode[..encode.IndexOf("return FrameIn(ms);", StringComparison.Ordinal)].TrimEnd();
        Assert.That(encode, Does.EndWith("foreach (var line in passes) WritePts(w, line);\n        }"), "last in the frame");
    }

    private static string RunTransport(byte[] frame)
    {
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.WebCards));
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "transport.js"));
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
        script.AppendLine(js);
        script.AppendLine($$"""
            const deliver = (s, b64) => { const b = Buffer.from(b64, 'base64'); s.onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
            window.RemoteTransport.create({
              onScene: s => process.stdout.write([String(s.trackZones.length)].concat(s.trackZones.map(z => [z.index, z.set, z.active]
                .concat(z.set ? [z.left, z.right, z.pastEnds, z.zoneWidth, (z.outline || []).length, (z.passes || []).length] : []).join(' '))).join(' | ')),
            }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(frame)}}');
            """);
        return Node(script.ToString());
    }

    // ---- The line's menu ----

    [Test]
    public void The_zone_editor_shows_a_zone_in_the_pass_width_in_use_and_sends_what_is_set()
    {
        var r = RunEditor("""
            scene = { trackZones: [
              { index: 0, set: true, left: 2, right: 3, pastEnds: 20, zoneWidth: 8, widthNow: 3 },
              { index: 1, set: false, left: 0, right: 0, pastEnds: 30, zoneWidth: 3, widthNow: 3 } ] };
            const a = zoneFromScene({ index: 0, name: 'A' });
            out(a.left + ' ' + a.right + ' ' + a.past + ' ' + zoneCommand(a));
            out(zoneHint(a));
            const b = zoneFromScene({ index: 1, name: 'B' });
            out(b.on + ' ' + zoneCommand(b) + ' | ' + zoneHint(b));
            out(zoneFromScene({ index: 2, name: 'Lap' }));
            let e = { index: 0, on: true, left: 0, right: 1, past: 0, widthNow: 3 };
            out(zoneStep(e, 'right', -1) === e);
            out(zoneStep(e, 'past', -1).past + ' ' + zoneStep(e, 'past', 1).past + ' ' + zoneStep({ ...e, past: 995 }, 'past', 1).past);
            out(zoneStep({ ...e, left: 200 }, 'left', 1).left);
            """);
        Assert.That(r, Is.EqualTo(new[]
        {
            "5 8 20 track.zone|0,5,8,20",
            "From 15.0 m left to 24.0 m right of the line, 20 m past its ends.",
            "false track.zone|1,off | No zone: the passes are drawn across the whole field, as without zones.",
            "null",
            "true",
            "0 10 1000",
            "200",
        }), "an 8 m sprayer's 2 and 3 passes are a 3 m drill's 5 and 8 (the same ground); never both sides at 0");
    }

    [Test]
    public void The_menu_button_its_editor_and_the_map_are_on_the_page_and_switched_with_the_extra()
    {
        var page = MoveLockPageTests.WithoutMarks(File.ReadAllText(Path.Combine(WwwRoot(), "index.html")));
        Assert.Multiple(() =>
        {
            Assert.That(page, Does.Contain("<button class=\"trk-tool\" id=\"trk-zone\" data-t2 data-fx=\"lineZones\""));
            Assert.That(page, Does.Contain("<div id=\"trk-zone-ed\" class=\"trk-zone-ed\" data-fx=\"lineZones\" hidden>"));
            Assert.That(File.Exists(Path.Combine(WwwRoot(), "icons", "TrackZone.png")), Is.True);
            var css = File.ReadAllText(Path.Combine(WwwRoot(), "css", "fork-extras.css"));
            Assert.That(css, Does.Contain("body.fx-off-lineZones [data-fx=\"lineZones\"]"));

            var frame = Js("frame.js");
            Assert.That(frame.IndexOf("drawTrackZonesSk(canvas)", StringComparison.Ordinal),
                Is.LessThan(frame.IndexOf("drawExtraGuidelinesSk(canvas)", StringComparison.Ordinal)), "under the lines of the line in use");
            var draw = Js("map-draw.js");
            Assert.That(draw, Does.Contain("if (!zones || !zones.length || !extraOn(FX.LINE_ZONES)) return;"));
            var extras = Js("fork-extras.js");
            Assert.That(extras, Does.Contain("LINE_ZONES"));
        });
    }

    // The zone editor's functions of tracks.js, run in node with tr and fmtUnit as the page fills them in.
    private static string[] RunEditor(string body)
    {
        var js = Js("tracks.js");
        var script = new StringBuilder("""
            let scene = null;
            const lines = [], out = s => lines.push(String(s));
            const tr = (s, v) => s.replace(/\{(\w+)\}/g, (m, k) => v && k in v ? v[k] : m);
            const fmtUnit = (v, u, dec) => Number(v).toFixed(dec) + ' ' + u;

            """);
        script.AppendLine(Regex.Match(js, @"^const ZONE_MOST_PASSES = [^\n]*;$", RegexOptions.Multiline).Value);
        foreach (var name in new[] { "zoneEntry", "zoneFromScene", "zoneCommand", "zoneHint", "zoneStep" })
            script.AppendLine(Definition(js, name));
        script.AppendLine(body);
        script.AppendLine("process.stdout.write(lines.join('\\n'));");
        return Node(script.ToString()).Split('\n');
    }

    private static string Js(string name) => File.ReadAllText(Path.Combine(WwwRoot(), "js", name)).Replace("\r\n", "\n");

    // A top-level `function name(...) { ... }` of the page, as written.
    private static string Definition(string js, string name)
    {
        var f = Regex.Match(js, @"^function " + Regex.Escape(name) + @"\(", RegexOptions.Multiline);
        Assert.That(f.Success, Is.True, $"tracks.js has no {name}");
        int i = js.IndexOf('{', f.Index), depth = 0;
        for (; i < js.Length; i++)
        {
            if (js[i] == '{') depth++;
            else if (js[i] == '}' && --depth == 0) break;
        }
        return js[f.Index..(i + 1)];
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-zone-" + Guid.NewGuid().ToString("N") + ".js");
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
