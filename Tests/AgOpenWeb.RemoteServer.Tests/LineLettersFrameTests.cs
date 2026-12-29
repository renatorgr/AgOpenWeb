// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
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
/// The map's letters A and B are where the operator put them, not where the line was run on to (fork only): the Scene frame
/// ends with the two points of the line in use, <c>transport.js</c> reads them only when the frame has them, and the page
/// draws the letters there, or at the line's two ends without them.
/// </summary>
[TestFixture]
public class LineLettersFrameTests
{
    /// <summary>The Scene frame's last byte with nothing to say: no A and B put.</summary>
    public const int SceneTail = 1;

    private static (ApplicationState State, SceneProjector Projector, TrackModel Line) Field()
    {
        var config = new ConfigurationStore();
        config.NumSections = 1;
        config.Tool.SetSectionWidth(0, 300);
        var state = new ApplicationState();
        var other = new TrackModel
        {
            Name = "Other", Type = TrackType.ABLine, IsVisible = true,
            Points = new List<Vec3> { new(50, -20, 0), new(50, 120, 0) },
        }.PutFrom(new Vec3(50, 0, 0), new Vec3(50, 100, 0));
        var line = new TrackModel
        {
            Name = "A", Type = TrackType.ABLine, IsVisible = true, IsActive = true,
            Points = new List<Vec3> { new(0, -60, 0), new(0, 180, 0) },
        }.PutFrom(new Vec3(0, 10, 0), new Vec3(0, 90, 0));
        state.Field.Tracks.Add(other);
        state.Field.Tracks.Add(line);
        state.Guidance.ActiveTrack = line;
        return (state, TramPassFrameTests.Projector(config, state), line);
    }

    [Test]
    public void The_A_and_B_put_for_the_line_in_use_end_the_scene_and_the_letters_are_drawn_there()
    {
        var (_, p, line) = Field();
        byte[] frame = WireCodec.EncodeScene(p.BuildScene(1));
        long before = p.SceneFingerprint();
        line.RunOn = null;
        byte[] none = WireCodec.EncodeScene(p.BuildScene(2));
        Assert.Multiple(() =>
        {
            Assert.That(p.SceneFingerprint(), Is.Not.EqualTo(before), "sent again when only they change");
            Assert.That(none[^SceneTail..], Is.EqualTo(new byte[] { 0 }), "none put: the frame ends with a 0");
            Assert.That(Letters(frame), Is.EqualTo("0,10 0,90"), "where A and B were put, on the line in use");
            Assert.That(Letters(none), Is.EqualTo("0,-60 0,180"), "not known: at the line's two ends");
            Assert.That(Letters(none[..^SceneTail]), Is.EqualTo("0,-60 0,180"), "a host from before them: the same");
        });
    }

    [Test]
    public void They_are_last_in_the_scene_frame()
    {
        var codec = File.ReadAllText(Path.Combine(WwwRoot(), "..", "WireCodec.cs")).Replace("\r\n", "\n");
        var encode = codec[codec.IndexOf("public static byte[] EncodeScene(", StringComparison.Ordinal)..];
        encode = encode[..encode.IndexOf("return FrameIn(ms);", StringComparison.Ordinal)].TrimEnd();
        Assert.That(encode, Does.EndWith("WriteOptPts(w, s.AbPoints);"));
    }

    // The frame read by transport.js, and where the page's activeAbPoints puts the two letters.
    private static string Letters(byte[] frame)
    {
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.WebCards));
        var draw = File.ReadAllText(Path.Combine(WwwRoot(), "js", "map-draw.js")).Replace("\r\n", "\n");
        var function = Regex.Match(draw, @"^function activeAbPoints\(.*?^}", RegexOptions.Multiline | RegexOptions.Singleline).Value;
        Assert.That(function, Is.Not.Empty, "activeAbPoints in map-draw.js");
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

            """ + File.ReadAllText(Path.Combine(WwwRoot(), "transport.js")) + "\n" + $$"""
            let scene = null;
            const drawPts = [], abFlow = null;
            {{function}}
            const deliver = (s, b64) => { const b = Buffer.from(b64, 'base64'); s.onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
            window.RemoteTransport.create({ onScene: s => { scene = s; process.stdout.write(activeAbPoints().map(p => p.e + ',' + p.n).join(' ')); } }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(frame)}}');
            """);
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-letters-" + Guid.NewGuid().ToString("N") + ".js");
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
