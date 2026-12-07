// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The implement's roll on the roll gauge (fork only; a tester's seed drill with its own GPS, 7 Dec 2026: "how do I see
/// the drill's tilt on the screen?"). While its GPS is heard the Tick ends with its roll as used (after its zero), pose
/// or not, NaN while it is not heard; the page draws it on the tractor's gauge as a thinner orange bar with its value
/// under it, smaller and orange, and hides both with NaN. A field added to the Tick goes last and is read only when the
/// frame has it, so a page and a host from before it go on as they were (the rule of fork #380, <c>FieldCardFrameTests</c>).
/// <c>transport.js</c> and <c>renderRoll</c> (<c>js/hud-tools.js</c>) are run in node on the frames <see cref="WireCodec"/> writes.
/// </summary>
[TestFixture]
public class ImplementRollGaugeTests
{
    private static SceneProjector Make()
    {
        var settings = Substitute.For<ISettingsService>();
        settings.Settings.Returns(new AppSettings { FieldsDirectory = "" });
        var autoSteer = Substitute.For<IAutoSteerService>();
        autoSteer.LastSteerData.Returns(new SteerModuleData(0, 0, 0, false, false, false, false, 0));
        return new SceneProjector(new ApplicationState(), Substitute.For<ISectionControlService>(),
            Substitute.For<IToolPositionService>(), new ConfigurationStore(), Substitute.For<ICoverageMapService>(),
            Substitute.For<IJobService>(), Substitute.For<IConfigurationService>(), autoSteer,
            Substitute.For<ISmartWasCalibrationService>(), Substitute.For<IUdpCommunicationService>(),
            Substitute.For<INtripProfileService>(), Substitute.For<IFieldService>(), settings,
            Substitute.For<IVehicleProfileService>(), Substitute.For<IPersistentStateService>());
    }

    private static TickDto Tick(double implementRoll, ImplementPoseDto? pose = null)
    {
        var p = Make();
        p.ImplementRollProvider = () => implementRoll;
        if (pose != null) p.ImplementPoseProvider = () => pose;
        return p.BuildTick(1);
    }

    private static readonly ImplementPoseDto Pose = new(1, 0.12, -0.3, 1.5, 0.4, -1.2, 0.1);

    [Test]
    public void The_Tick_ends_with_the_implements_roll_after_its_pose()
    {
        byte[] f = WireCodec.EncodeTick(Tick(-2.34, Pose));
        Assert.Multiple(() =>
        {
            Assert.That(BitConverter.ToSingle(f, f.Length - 4), Is.EqualTo(-2.34f), "the roll, last");
            Assert.That(BitConverter.ToSingle(f, f.Length - 8), Is.EqualTo(0.1f), "the pose's age just before it");
            Assert.That(f[f.Length - 4 - 25], Is.EqualTo(1), "the pose's ready byte where it was");
        });
    }

    [Test]
    public void With_no_implement_GPS_heard_the_roll_is_no_number_and_the_rest_is_as_before()
    {
        var p = Make();
        TickDto none = p.BuildTick(1);
        Assert.That(none.ImplementRollDeg, Is.NaN, "no provider: a head with no implement GPS");
        byte[] f = WireCodec.EncodeTick(none), heard = WireCodec.EncodeTick(none with { ImplementRollDeg = 3.5 });
        Assert.Multiple(() =>
        {
            Assert.That(float.IsNaN(BitConverter.ToSingle(f, f.Length - 4)), Is.True);
            Assert.That(f.Length, Is.EqualTo(heard.Length), "always written");
            Assert.That(f[..^4], Is.EqualTo(heard[..^4]), "every byte before it the same");
        });
    }

    [Test]
    public void The_roll_is_sent_with_no_pose_too()
    {
        TickDto t = Tick(1.25);
        byte[] f = WireCodec.EncodeTick(t);
        Assert.Multiple(() =>
        {
            Assert.That(t.ImplementPose, Is.Null);
            Assert.That(t.ImplementRollDeg, Is.EqualTo(1.25));
            Assert.That(BitConverter.ToSingle(f, f.Length - 4), Is.EqualTo(1.25f), "in the frame, with no pose before it");
            Assert.That(RunTransport(f), Is.EqualTo("roll=1.25 pose=none"), "and read so by the page");
        });
    }

    [Test]
    public void The_page_reads_the_roll_and_the_pose_before_it()
    {
        string r = RunTransport(WireCodec.EncodeTick(Tick(-2.34, Pose)));
        Assert.That(r, Is.EqualTo("roll=-2.34 pose=1,0.12"));
    }

    [Test]
    public void The_page_reads_a_tick_from_a_host_from_before_it_with_no_roll()
    {
        byte[] f = WireCodec.EncodeTick(Tick(-2.34, Pose));
        string r = RunTransport(f[..^4]);
        Assert.That(r, Is.EqualTo("roll=NaN pose=1,0.12"), "the frame ending with the pose: no roll, the pose as before");
    }

    [Test]
    public void The_gauge_shows_the_implements_bar_and_value_while_heard_and_hides_them_after()
    {
        string r = RunGauge("""
            tick = { roll: 1.5, implementRoll: NaN }; renderRoll(); show();
            tick = { roll: 1.5, implementRoll: -2.34 }; renderRoll(); show();
            tick = { roll: -0.5, implementRoll: 4.06 }; renderRoll(); show();
            tick = { roll: -0.5, implementRoll: NaN }; renderRoll(); show();
            tick = { roll: -0.5 }; renderRoll(); show();
            """);
        Assert.That(r, Is.EqualTo(string.Join("|",
            "tractor 1.5 rotate(1.50 100 40) implement none corner laid out 1",
            "tractor 1.5 rotate(1.50 100 40) implement inline -2.3 rotate(-2.34 100 40) corner laid out 2",
            "tractor -0.5 rotate(-0.50 100 40) implement inline 4.1 rotate(4.06 100 40) corner laid out 2",
            "tractor -0.5 rotate(-0.50 100 40) implement none corner laid out 3",
            "tractor -0.5 rotate(-0.50 100 40) implement none corner laid out 3") + "|"),
            "the corner laid out again each time the implement's parts show or hide (a side card over them), not every tick");
    }

    [Test]
    public void The_implements_bar_and_value_start_hidden_on_the_gauge_in_orange()
    {
        string html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        int gauge = html.IndexOf("<svg id=\"rollgauge\"", StringComparison.Ordinal);
        int end = html.IndexOf("</svg>", gauge, StringComparison.Ordinal);
        string svg = html[gauge..end];
        Assert.Multiple(() =>
        {
            Assert.That(svg, Does.Contain("id=\"roll-bar-impl\""));
            Assert.That(svg, Does.Contain("id=\"roll-deg-impl\""));
            foreach (var id in new[] { "roll-bar-impl", "roll-deg-impl" })
            {
                int at = svg.IndexOf($"id=\"{id}\"", StringComparison.Ordinal);
                string tag = svg[svg.LastIndexOf('<', at)..svg.IndexOf('>', at)];
                Assert.That(tag, Does.Contain("display=\"none\""), id + " hidden until heard");
                Assert.That(tag, Does.Contain("#FF9800"), id + " orange");
            }
            Assert.That(svg.IndexOf("roll-bar-impl", StringComparison.Ordinal),
                Is.GreaterThan(svg.IndexOf("id=\"roll-bar\"", StringComparison.Ordinal)), "drawn over the tractor's bar");
        });
    }

    // transport.js in node: a Hello, then the Tick; prints the roll and the pose's ready byte and across.
    private static string RunTransport(byte[] tick)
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
            const out = v => process.stdout.write(String(v));
            const deliver = (s, b64) => { const b = Buffer.from(b64, 'base64'); s.onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
            window.RemoteTransport.create({
              onTick: t => out('roll=' + (Number.isNaN(t.implementRoll) ? 'NaN' : t.implementRoll.toFixed(2))
                + ' pose=' + (t.implementPose ? t.implementPose.ready + ',' + t.implementPose.across.toFixed(2) : 'none')),
            }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(tick)}}');
            """);
        return Node(script.ToString());
    }

    // The gauge's part of js/hud-tools.js (from its first line to the end of renderRoll) in node, its elements stood in for.
    private static string RunGauge(string body)
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "hud-tools.js"));
        int from = js.IndexOf("const rollBar = ", StringComparison.Ordinal);
        int fn = js.IndexOf("function renderRoll()", from, StringComparison.Ordinal);
        Assert.That(from, Is.GreaterThanOrEqualTo(0), "hud-tools.js has no rollBar");
        Assert.That(fn, Is.GreaterThan(from), "hud-tools.js has no renderRoll");
        int i = js.IndexOf('{', fn), depth = 0;
        for (; i < js.Length; i++)
        {
            if (js[i] == '{') depth++;
            else if (js[i] == '}' && --depth == 0) break;
        }
        var script = new StringBuilder("""
            let tick = null;
            const els = new Map();
            const document = { getElementById: id => {
              if (!els.has(id)) {
                const a = new Map();
                els.set(id, { textContent: '', setAttribute: (k, v) => a.set(k, String(v)), getAttribute: k => a.has(k) ? a.get(k) : null });
              }
              return els.get(id);
            } };
            const out = v => process.stdout.write(String(v));
            let corners = 0;
            function placeCorner() { corners++; }
            const show = () => {
              const b = document.getElementById('roll-bar'), d = document.getElementById('roll-deg');
              const bi = document.getElementById('roll-bar-impl'), di = document.getElementById('roll-deg-impl');
              // the display attribute as written (inline or none), never inferred: a hidden part is display="none"
              const shown = bi.getAttribute('display');
              if (shown !== di.getAttribute('display')) out('the bar and the value differ ');
              out('tractor ' + d.textContent + ' ' + b.getAttribute('transform') + ' implement '
                + (shown === 'inline' ? 'inline ' + di.textContent + ' ' + bi.getAttribute('transform') : shown) + ' corner laid out ' + corners + '|');
            };

            """);
        script.AppendLine(js[from..(i + 1)]);
        script.AppendLine(body);
        return Node(script.ToString());
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-implroll-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script);
        try
        {
            // The path as one argument, so a temporary folder with spaces in its name is one too (Sourcery on fork #648).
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
