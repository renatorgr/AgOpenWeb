// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.GPS;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services.AutoSteer;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Simulation;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The simulated tractor steered by the real wheels (fork only): the angle the steer module sends drives the real
/// simulator, held to the tractor's lock, until the simulator goes off, 10x goes on or the module goes silent; and the
/// roll of a tractor's IMU is known with the simulator as the GPS source and a receiver with no fix, as at an indoor show.
/// </summary>
[TestFixture]
public class RealWheelsServiceTests
{
    private const double Dt = 1.0 / 30.0;

    private ConfigurationStore _config = null!;
    private GpsSimulationService _simulator = null!;
    private IAutoSteerService _autoSteer = null!;
    private SimulatorState _state = null!;
    private ManualUiTimer _timer = null!;
    private RealWheelsService _service = null!;
    private readonly List<string> _said = new();
    private double _wheels;
    private long _heardAt;

    private sealed class OneTimerFactory(ManualUiTimer timer) : IUiTimerFactory
    {
        public IUiTimer Create() => timer;
    }

    [SetUp]
    public void SetUp()
    {
        _config = new ConfigurationStore();
        _config.Vehicle.MaxSteerAngle = 30;
        _simulator = new GpsSimulationService(_config);
        _simulator.Initialize(new Wgs84(39.5, -8.2));
        _simulator.StepDistance = 6 / 40.0; // 6 km/h
        _wheels = 0;
        _heardAt = Stopwatch.GetTimestamp();
        _autoSteer = Substitute.For<IAutoSteerService>();
        _autoSteer.LastSteerReading.Returns(_ =>
            (new SteerModuleData(_wheels, 0, 0, false, false, false, false, 0), DateTime.UtcNow, _heardAt));
        _state = new SimulatorState { IsEnabled = true };
        _timer = new ManualUiTimer();
        _said.Clear();
        _service = new RealWheelsService(_simulator, _autoSteer, _state, new OneTimerFactory(_timer), new InlineUiDispatcher(),
            NullLogger<RealWheelsService>.Instance);
        _service.Notice += _said.Add;
    }

    private void Silent() => _heardAt = Stopwatch.GetTimestamp() - (long)((RealWheelsService.SilentSeconds + 0.5) * Stopwatch.Frequency);

    // A second of the simulator with the slider (or the guidance) asking for 20 degrees; its wheels after it.
    private double Drive()
    {
        for (int i = 0; i < 30; i++) _simulator.Tick(20, Dt);
        return _simulator.SteerAngleAverage;
    }

    [Test]
    public void The_real_wheels_steer_the_simulated_tractor_in_place_of_the_angle_asked()
    {
        Assert.That(_service.Request(true), Is.Null);
        Assert.That(_state.WheelsAreReal, Is.True);

        _wheels = -12;
        Assert.That(Drive(), Is.EqualTo(-12), "where the wheels are, at once");
        Assert.That(_simulator.HeadingRadians, Is.GreaterThan(Math.PI), "and it turns left");

        _wheels = 0;
        double heading = _simulator.HeadingRadians;
        Assert.That(Drive(), Is.Zero);
        Assert.That(_simulator.HeadingRadians, Is.EqualTo(heading).Within(1e-12), "straight");

        _wheels = 48; // past the tractor's lock: a motor on a stand turns as far as it likes
        Assert.That(Drive(), Is.EqualTo(30));
    }

    [Test]
    public void Turned_off_the_simulators_own_wheels_go_on_from_there()
    {
        _service.Request(true);
        _wheels = -12;
        Drive();
        Assert.That(_service.Request(false), Is.Null);
        Assert.That(_state.WheelsAreReal, Is.False);
        _simulator.Tick(20, Dt);
        Assert.That(_simulator.SteerAngleAverage, Is.EqualTo(-12 + 15 * Dt).Within(1e-9), "at the tractor's wheel speed");
        Assert.That(_said, Is.Empty, "the operator's own choice is not told");
    }

    [Test]
    public void It_is_refused_with_the_reason_where_it_can_do_nothing()
    {
        _state.IsEnabled = false;
        Assert.That(_service.Request(true), Does.Contain("simulator on"));
        _state.IsEnabled = true;
        _state.Is10x = true;
        Assert.That(_service.Request(true), Does.Contain("10x"));
        _state.Is10x = false;
        Silent();
        Assert.That(_service.Request(true), Does.Contain("No steer module"));
        _heardAt = long.MinValue; // none since the app started
        Assert.That(_service.Request(true), Does.Contain("No steer module"));
        Assert.That(_state.WheelsAreReal, Is.False);
        Assert.That(_simulator.RealWheels, Is.Null);
    }

    [TestCase("silent", "stopped answering")]
    [TestCase("10x", "ten times")]
    [TestCase("off", null)]
    public void It_ends_by_itself(string what, string? said)
    {
        _service.Request(true);
        _timer.Fire();
        Assert.That(_state.WheelsAreReal, Is.True, "nothing changed");

        if (what == "silent") Silent();
        else if (what == "10x") _state.Is10x = true;
        else _state.IsEnabled = false;
        _timer.Fire();

        Assert.Multiple(() =>
        {
            Assert.That(_state.WheelsAreReal, Is.False);
            Assert.That(_simulator.RealWheels, Is.Null);
            if (said == null) Assert.That(_said, Is.Empty, "the simulator turned off says it");
            else Assert.That(_said, Has.Exactly(1).Contains(said));
        });
        _heardAt = Stopwatch.GetTimestamp();
        _state.Is10x = false;
        _state.IsEnabled = true;
        _timer.Fire();
        Assert.That(_state.WheelsAreReal, Is.False, "it does not come back by itself");
    }

    [Test]
    public void The_backend_stopping_ends_it_and_nothing_is_taken_after()
    {
        _service.Request(true);
        _service.Stop();
        Assert.That(_state.WheelsAreReal, Is.False);
        _service.Request(true);
        Assert.That(_state.WheelsAreReal, Is.False);
        Assert.That(_simulator.RealWheels, Is.Null);
    }

    [Test]
    public void The_roll_of_a_receiver_with_no_fix_is_known_with_the_simulator_as_the_source()
    {
        var gps = Substitute.For<IGpsService>();
        var steer = new AutoSteerService(Substitute.For<ITrackGuidanceService>(), Substitute.For<IUdpCommunicationService>(), gps, _config);
        long now = 100_000;
        steer.RollClock = () => now;
        steer.Start();
        try
        {
            _config.Ahrs.RollZero = 0.5;
            steer.SetSimulatorIsSource(true);
            Assert.That(steer.RollNowDeg, Is.Null, "none heard");

            steer.ProcessGpsDatagram(Panda("1234,65"), GpsSource.ModulePort);
            Assert.That(steer.RollNowDeg, Is.EqualTo(6.0).Within(1e-9), "6.5 as sent, less the roll zero");
            gps.DidNotReceive().UpdateGpsData(Arg.Any<GpsData>()); // no place: the simulator's stays

            now += AutoSteerService.ImuRollStaleMs + 1;
            Assert.That(steer.RollNowDeg, Is.Null, "a second without one");

            steer.ProcessGpsDatagram(Panda("65535,65"), GpsSource.ModulePort); // 65535: no IMU
            Assert.That(steer.RollNowDeg, Is.Null);
        }
        finally { steer.Stop(); }
    }

    // $PANDA of a receiver that sees no satellites: no position, fix 0, with the IMU's heading and roll (× 10).
    private static byte[] Panda(string headingAndRoll)
    {
        string body = "PANDA,123456.00,,,,,0,00,99.9,,,0.0," + headingAndRoll + ",0,0.00";
        byte checksum = 0;
        foreach (char c in body) checksum ^= (byte)c;
        return Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"${body}*{checksum:X2}"));
    }
}
