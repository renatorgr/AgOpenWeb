// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The simulated tractor steered by the real wheels, on the page (fork only, <c>RealWheelsService</c>): the wheels drawn
/// and the sim bar's number are theirs, the roll shown is the real IMU's, the Status frame's tail has it (u8), read
/// by <c>transport.js</c> only when it is there, and the sim bar's <i>Wheel</i> shows with a steer module answering.
/// </summary>
[TestFixture]
public class SimulatorRealWheelsPageTests
{
    /// <summary>The Status frame's tail bytes this adds.</summary>
    public const int TailBytes = 1;

    /// <summary>The bytes after them: the battery of the device AgOpenWeb runs on.</summary>
    public const int After = BatterySignTests.TailBytes + BatterySignTests.After;

    private static (SceneProjector Projector, ApplicationState State) Make(double? roll = null)
    {
        var state = new ApplicationState();
        state.Simulator.IsEnabled = true;
        state.Simulator.SteerAngle = 4;     // what the slider or the guidance asks
        state.Simulator.WheelAngle = -11.5; // the wheels, as the simulator's last step had them
        state.Vehicle.Roll = 0;             // the simulated tractor never rolls
        var settings = Substitute.For<ISettingsService>();
        settings.Settings.Returns(new AppSettings { FieldsDirectory = "" });
        var autoSteer = Substitute.For<IAutoSteerService>();
        autoSteer.LastSteerData.Returns(new SteerModuleData(-11.5, 0, 0, false, false, false, false, 0));
        autoSteer.RollNowDeg.Returns(roll);
        var persist = Substitute.For<IPersistentStateService>();
        persist.State.Returns(new PersistentAppState());
        var udp = Substitute.For<IUdpCommunicationService>();
        udp.GetLocalIpAddresses().Returns(new[] { "192.168.5.10" });
        return (new SceneProjector(state, Substitute.For<ISectionControlService>(), Substitute.For<IToolPositionService>(),
            new ConfigurationStore(), Substitute.For<ICoverageMapService>(), Substitute.For<IJobService>(),
            Substitute.For<IConfigurationService>(), autoSteer, Substitute.For<ISmartWasCalibrationService>(), udp,
            Substitute.For<INtripProfileService>(), Substitute.For<IFieldService>(), settings,
            Substitute.For<IVehicleProfileService>(), persist), state);
    }

    [Test]
    public void It_is_in_the_Status_frame_s_tail_and_the_sim_bar_shows_the_real_wheels()
    {
        var (projector, state) = Make();
        byte[] off = WireCodec.EncodeStatus(projector.BuildStatus());
        state.Simulator.WheelsAreReal = true;
        byte[] on = WireCodec.EncodeStatus(projector.BuildStatus());
        Assert.Multiple(() =>
        {
            Assert.That(on, Has.Length.EqualTo(off.Length), "always written");
            Assert.That((off[^(TailBytes + After)], on[^(TailBytes + After)]), Is.EqualTo(((byte)0, (byte)1)));
            Assert.That(RunTransport(off), Is.EqualTo("false 4.0"), "the angle asked, as before");
            Assert.That(RunTransport(on), Is.EqualTo("true -11.5"), "the real wheels'");
            Assert.That(RunTransport(on[..^(TailBytes + After)]), Is.EqualTo("false -11.5"), "a host from before it");
        });
    }

    [Test]
    public void The_roll_shown_is_the_real_IMUs_only_while_the_real_wheels_steer()
    {
        var (projector, state) = Make(roll: 6.5);
        Assert.That(projector.BuildTick(1).Roll, Is.Zero, "the simulated tractor's");
        state.Simulator.WheelsAreReal = true;
        Assert.That(projector.BuildTick(1).Roll, Is.EqualTo(6.5));

        (projector, state) = Make(roll: null); // no IMU, or none heard in the last second
        state.Simulator.WheelsAreReal = true;
        Assert.That(projector.BuildTick(1).Roll, Is.Zero);
    }

    [Test]
    public void The_Wheel_button_shows_with_a_steer_module_answering_and_asks_for_the_other_choice()
    {
        string bar = File.ReadAllText(Path.Combine(WwwRoot(), "js", "sim-bar.js")),
            overlays = File.ReadAllText(Path.Combine(WwwRoot(), "js", "overlays.js")),
            html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        Assert.That(html, Does.Contain("<button id=\"sim-wheel\" class=\"sim-toggle sim-wheel\" data-fx=\"steerTests\""), "hidden with the steering tests off");
        var press = Regex.Match(bar, @"SIM\.wheel\.addEventListener.*?\n\}\);", RegexOptions.Singleline);
        var show = Regex.Matches(overlays, @"  SIM\.wheel\.classList\.toggle\([^\n]*\n");
        Assert.That(press.Success && show.Count == 2);
        string said = Node($$"""
            const cls = {}; let press;
            const SIM = { wheel: { classList: { toggle: (c, on) => { cls[c] = !!on; } }, addEventListener: (_, f) => { press = f; } } };
            const sent = [], transport = { send: c => sent.push(c) }, e = { preventDefault() {}, stopPropagation() {} };
            let statusBar = null;
            {{press.Value}}
            const look = s => { statusBar = s; {{string.Concat(show.Select(m => m.Value))}} press(e); return (cls.show ? 'shown' : 'hidden') + (cls.on ? ' on ' : ' off ') + sent.pop(); };
            process.stdout.write([
              look({ simEnabled: true, autoSteerOk: true, simRealWheels: false }),
              look({ simEnabled: true, autoSteerOk: true, simRealWheels: true }),
              look({ simEnabled: true, autoSteerOk: false, simRealWheels: true }),
              look({ simEnabled: true, autoSteerOk: false, simRealWheels: false }),
              look({ simEnabled: false, autoSteerOk: true, simRealWheels: false }),
            ].join(','));
            """);
        Assert.That(said.Split(','), Is.EqualTo(new[]
        {
            "shown off sim.realWheels|1", "shown on sim.realWheels|0",
            "shown on sim.realWheels|0", // the module just gone silent: still there to turn it off
            "hidden off sim.realWheels|1", "hidden off sim.realWheels|1",
        }));
    }

    private static string RunTransport(byte[] frame)
    {
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.WebCards));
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
        script.AppendLine(File.ReadAllText(Path.Combine(WwwRoot(), "transport.js")));
        script.AppendLine($$"""
            const deliver = (s, b64) => { const b = Buffer.from(b64, 'base64'); s.onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
            window.RemoteTransport.create({ onStatusBar: s => process.stdout.write(String(s.simRealWheels) + ' ' + s.simSteerAngle.toFixed(1)) }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(frame)}}');
            """);
        return Node(script.ToString());
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-realwheels-" + Guid.NewGuid().ToString("N") + ".js");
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
