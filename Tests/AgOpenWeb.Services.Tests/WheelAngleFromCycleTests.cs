// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Pipeline;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services;
using AgOpenWeb.Services.AutoSteer;
using AgOpenWeb.Services.Coverage;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Pipeline;
using AgOpenWeb.Services.Section;
using AgOpenWeb.Services.Tool;
using AgOpenWeb.Services.Track;
using AgOpenWeb.Services.YouTurn;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The logs have the wheels' angle as the steer module read it beside the angle asked for (fork only): each GPS cycle
/// carries the last PGN 253's, while it is fresh and the wheels are those of the tractor that drives.
/// </summary>
[TestFixture]
[NonParallelizable]
public class WheelAngleFromCycleTests
{
    private IUdpCommunicationService _udp = null!;
    private GpsService _gps = null!;
    private AutoSteerService _autoSteer = null!;
    private GpsPipelineService _pipeline = null!;
    private GpsCycleResult _last = null!;
    private double _north;

    [SetUp]
    public void SetUp()
    {
        var config = new ConfigurationStore();
        ConfigurationStore.SetInstance(config);
        _north = 0;
        _udp = Substitute.For<IUdpCommunicationService>();
        _gps = new GpsService();
        _gps.Start();
        var toolPosition = new ToolPositionService(config);
        var coverage = new CoverageMapService(config);
        _autoSteer = new AutoSteerService(new TrackGuidanceService(), _udp, _gps, config);
        _autoSteer.Start();
        var headingFusion = Substitute.For<IGpsHeadingFusionService>();
        headingFusion.FuseHeading(Arg.Any<double>(), Arg.Any<double>(), Arg.Any<bool>(),
                Arg.Any<double>(), Arg.Any<double>(), Arg.Any<double>(), Arg.Any<bool>())
            .Returns(ci => ci.ArgAt<double>(0));
        _pipeline = new GpsPipelineService(
            _gps, toolPosition, new TrackGuidanceService(),
            new SectionControlService(toolPosition, coverage, config), coverage, _autoSteer,
            new YouTurnGuidanceService(),
            new YouTurnStateMachine(
                new YouTurnCreationService(NullLogger<YouTurnCreationService>.Instance,
                    Substitute.For<AgOpenWeb.Services.Geometry.IPolygonOffsetService>(), config),
                new YouTurnPathingService(NullLogger<YouTurnPathingService>.Instance, config),
                NullLogger<YouTurnStateMachine>.Instance, config),
            Substitute.For<IAudioService>(),
            new PipelineIntents(),
            headingFusion,
            NullLogger<GpsPipelineService>.Instance,
            config,
            new PositionEstimator());
        _pipeline.CycleCompleted += result => _last = result;
        _pipeline.SetLocalPlane(new LocalPlane(new Wgs84(43.7128, -74.006), new SharedFieldProperties()));
        _pipeline.SynchronousMode = true;
        _pipeline.Start();
    }

    [TearDown]
    public void TearDown()
    {
        _pipeline.Stop();
        _autoSteer.Stop();
        _gps.Stop();
    }

    // a fix 0.2 m further north
    private double WheelsOfTheNextFix()
    {
        _north += 0.2;
        _gps.UpdateGpsData(new GpsData
        {
            CurrentPosition = new Position { Latitude = 43.7128 + _north / 111_132.0, Longitude = -74.006, Heading = 0, Speed = 2 },
            FixQuality = 4, SatellitesInUse = 20, Hdop = 0.6,
        });
        return _last.WheelAngleDegrees;
    }

    // PGN 253 with the wheels at this angle, off its socket agoMs ago
    private void SteerModuleReads(double degrees, double agoMs = 0)
    {
        short angle = (short)Math.Round(degrees * 100);
        byte[] packet = { 0x80, 0x81, 0x7F, 0xFD, 8, (byte)(angle & 0xFF), (byte)((angle >> 8) & 0xFF), 0, 0, 0, 0, 1, 0, 0 };
        for (int i = 2; i <= 12; i++) packet[13] += packet[i];
        _udp.DataReceived += Raise.Event<EventHandler<UdpDataReceivedEventArgs>>(_udp, new UdpDataReceivedEventArgs
        {
            Data = packet, PGN = 0xFD, ReceivedTicks = Stopwatch.GetTimestamp() - (long)(agoMs / 1000 * Stopwatch.Frequency),
        });
    }

    [Test]
    public void Each_fix_carries_the_wheel_angle_the_steer_module_last_read()
    {
        Assert.That(WheelsOfTheNextFix(), Is.NaN, "no steer module heard: not 0, as if the wheels were straight");

        SteerModuleReads(-6.25);
        Assert.That(WheelsOfTheNextFix(), Is.EqualTo(-6.25).Within(0.001));
        SteerModuleReads(3.5);
        Assert.That(WheelsOfTheNextFix(), Is.EqualTo(3.5).Within(0.001));
    }

    [Test]
    public void A_reading_from_a_module_gone_silent_is_not_carried()
    {
        SteerModuleReads(4, agoMs: GpsPipelineService.WheelAngleFreshMs + 100);

        Assert.That(WheelsOfTheNextFix(), Is.NaN);
    }

    [Test]
    public void In_the_simulator_a_parked_tractors_wheels_are_not_carried_unless_it_steers_them()
    {
        _pipeline.SetSimulatorEnabled(true);
        SteerModuleReads(4);
        Assert.That(WheelsOfTheNextFix(), Is.NaN, "the simulator drives, the module's wheels stand still");

        _pipeline.SetSimulatorSteersModule(true);
        SteerModuleReads(4);
        Assert.That(WheelsOfTheNextFix(), Is.EqualTo(4).Within(0.001), "a bench test: the wheels follow AutoSteer");
    }
}
