// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.GPS;
using AgOpenWeb.Models.Pipeline;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services;
using AgOpenWeb.Services.AutoSteer;
using AgOpenWeb.Services.Coverage;
using AgOpenWeb.Services.Gps;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Pipeline;
using AgOpenWeb.Services.Section;
using AgOpenWeb.Services.Tool;
using AgOpenWeb.Services.Track;
using AgOpenWeb.Services.YouTurn;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// A self-propelled sprayer steering with all four wheels on the real GPS cycle (fork only). The machine here is its own
/// model, not the app's: two axles a wheelbase apart, the front wheels at the angle asked, the rear ones the same the
/// other way, each axle going where its wheels point, its receiver ahead of the rear axle. With Vehicle › Steering set to
/// how the machine steers it keeps to a line and to a bend; set to the other way AutoSteer corrects twice as hard, or half.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton.
public class AllWheelSteeringPipelineTests
{
    private const double Wheelbase = 3.3, AntennaAhead = 2.9, AntennaRight = 0.5, Boom = 2.4, Kmh = 8;

    private GpsService _gps = null!;
    private GpsPipelineService _pipeline = null!;
    private ToolPositionService _tool = null!;
    private List<GpsCycleResult> _results = null!;
    private LocalPlane _plane = null!;

    private void Open(bool setToAllWheels, bool stanley = false)
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        var c = ConfigurationStore.Instance;
        c.Vehicle.Type = VehicleType.Sprayer;
        c.Vehicle.AllWheelSteering = setToAllWheels;
        c.Vehicle.Wheelbase = Wheelbase;
        c.Vehicle.MaxSteerAngle = 25;
        c.Vehicle.AntennaPivot = AntennaAhead;
        c.Vehicle.AntennaOffset = AntennaRight;
        c.Vehicle.AntennaHeight = 3.5; // plays no part: no roll
        c.Tool.SetToolType("rear");
        OwnImplement.SetBoomBehindAxle(c, Boom);
        c.Tool.Width = 24;
        c.NumSections = 1;
        c.Tool.SetSectionWidth(0, 2400);
        c.Connections.IsDualGps = true;
        c.Connections.DualHeadingOffset = 0;
        c.Guidance.IsPurePursuit = !stanley;

        _gps = new GpsService();
        _gps.Start();
        _tool = new ToolPositionService(c);
        var coverage = new CoverageMapService(c);
        var sections = new SectionControlService(_tool, coverage, c);
        _pipeline = new GpsPipelineService(
            _gps, _tool, new TrackGuidanceService(), sections, coverage,
            new AutoSteerService(new TrackGuidanceService(), Substitute.For<IUdpCommunicationService>(), _gps, c),
            new YouTurnGuidanceService(),
            new YouTurnStateMachine(
                new YouTurnCreationService(NullLogger<YouTurnCreationService>.Instance,
                    Substitute.For<AgOpenWeb.Services.Geometry.IPolygonOffsetService>(), c),
                new YouTurnPathingService(NullLogger<YouTurnPathingService>.Instance, c),
                NullLogger<YouTurnStateMachine>.Instance, c),
            Substitute.For<IAudioService>(), new PipelineIntents(), new GpsHeadingFusionService(c),
            NullLogger<GpsPipelineService>.Instance, c, new PositionEstimator());
        _plane = new LocalPlane(new Wgs84(39.5, -8.2), new SharedFieldProperties());
        _pipeline.SetLocalPlane(_plane);
        _pipeline.SynchronousMode = true;
        _pipeline.Start();
        _results = [];
        _pipeline.CycleCompleted += r => _results.Add(r);
    }

    [TearDown]
    public void TearDown()
    {
        _pipeline.Stop();
        _gps.Stop();
    }

    /// <summary>The machine: its two axles' middles, which the heading goes through.</summary>
    private sealed class Machine(double rearE, double rearN, double heading, bool allWheels)
    {
        private double _re = rearE, _rn = rearN, _h = heading;
        public double Heading => _h;
        public (double E, double N) Ahead(double m, double right = 0) =>
            (_re + Math.Sin(_h) * m + Math.Cos(_h) * right, _rn + Math.Cos(_h) * m - Math.Sin(_h) * right);

        /// <summary>Each axle goes where its wheels point, the distance between them kept: the speed along the machine is
        /// the same at both, across it each one's own, and the difference turns it.</summary>
        public void Drive(double metres, double steerDeg)
        {
            const int parts = 20;
            double front = Math.Tan(steerDeg * Math.PI / 180), rear = allWheels ? -front : 0;
            for (int i = 0; i < parts; i++)
            {
                double along = metres / parts;
                _re += Math.Sin(_h) * along + Math.Cos(_h) * along * rear;
                _rn += Math.Cos(_h) * along - Math.Sin(_h) * along * rear;
                _h += along * (front - rear) / Wheelbase;
            }
        }
    }

    private GpsCycleResult Cycle(Machine m)
    {
        var (e, n) = m.Ahead(AntennaAhead, AntennaRight);
        var w = _plane.ConvertGeoCoordToWgs84(new GeoCoord(n, e));
        double deg = m.Heading * 180 / Math.PI;
        _gps.UpdateGpsData(new GpsData
        {
            CurrentPosition = new Position { Latitude = w.Latitude, Longitude = w.Longitude, Heading = deg, Speed = Kmh / 3.6 },
            FixQuality = 4, SatellitesInUse = 20, Hdop = 0.6, HasDualHeading = true, ImuHeading = deg, ImuValid = true, IsValid = true,
        });
        return _results[^1];
    }

    // Steered by the app for a number of seconds: how far the middle between the axles is from the path, by off(), in the
    // last ten, and the steer angles asked in them.
    private (double Worst, double MeanSteer, double WorstBoom) Steer(Machine m, double seconds, Func<(double E, double N), double> off)
    {
        double worst = 0, boom = 0, steer = 0;
        int cycles = (int)(seconds * 10), last = 0;
        for (int i = 0; i < cycles; i++)
        {
            var r = Cycle(m);
            Assert.That(r.AutoSteerDisengagedThisCycle, Is.False, r.DisengageReason);
            double asked = r.Guidance!.SteerAngle;
            m.Drive(Kmh / 3.6 * 0.1, asked);
            if (i < cycles - 100) continue;
            last++;
            steer += asked;
            worst = Math.Max(worst, Math.Abs(off(m.Ahead(Wheelbase / 2))));
            boom = Math.Max(boom, Math.Abs(off(m.Ahead(-Boom))));
        }
        return (worst, steer / last, boom);
    }

    private void Track(params Vec3[] points)
    {
        _pipeline.SetActiveTrack(new Models.Track.Track
        {
            Name = "Line",
            Points = [.. points],
            Type = points.Length == 2 ? Models.Track.TrackType.ABLine : Models.Track.TrackType.Curve,
            NoPassOffset = true, // the pass is the line itself
        }, passNumber: 0, nudgeOffset: 0);
        _pipeline.SetAutoSteerEngaged(true);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void The_cycle_places_the_pivot_in_the_middle_of_a_machine_that_turns_about_it_and_the_boom_where_it_is(bool allWheels)
    {
        Open(allWheels);
        foreach (double heading in new[] { 0, 0.7, 2.5, 4.4 })
        {
            var m = new Machine(3, 40, heading, allWheels);
            var r = Cycle(m);
            var pivot = m.Ahead(allWheels ? Wheelbase / 2 : 0);
            Assert.That(Far((r.Easting, r.Northing), pivot), Is.LessThan(0.01), $"the pivot, heading {heading}");
            _tool.Update(new Vec3(r.Easting, r.Northing, heading), heading);
            Assert.That(Far((_tool.ToolPosition.Easting, _tool.ToolPosition.Northing), m.Ahead(-Boom)), Is.LessThan(0.01), $"the boom, heading {heading}");
        }
    }

    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    [TestCase(false, true)]
    public void It_comes_onto_a_line_and_stays_on_it_with_the_steering_it_is_set_to(bool allWheels, bool stanley)
    {
        Open(allWheels, stanley);
        Track(new Vec3(0, -50, 0), new Vec3(0, 400, 0));
        var (worst, _, boom) = Steer(new Machine(1.0, 0, 0, allWheels), 40, p => p.E);
        TestContext.Out.WriteLine($"off the line: middle {worst:F3} m, boom {boom:F3} m");
        Assert.That(worst, Is.LessThan(0.03));
        Assert.That(boom, Is.LessThan(0.03));
    }

    [Test]
    public void The_same_way_off_the_line_it_asks_for_half_the_angle_of_front_wheel_steering()
    {
        var asked = new double[2];
        foreach (bool all in new[] { false, true })
        {
            if (all) TearDown();
            Open(all);
            Track(new Vec3(0, -50, 0), new Vec3(0, 400, 0));
            asked[all ? 1 : 0] = Cycle(new Machine(1.0, 0, 0, all)).Guidance!.SteerAngle;
        }
        Assert.That(asked[0], Is.LessThan(-3), "to the left, back to the line");
        Assert.That(Math.Tan(asked[1] * Math.PI / 180) / Math.Tan(asked[0] * Math.PI / 180), Is.EqualTo(0.5).Within(0.02),
            $"front wheels {asked[0]:F2} deg, all four {asked[1]:F2} deg");
    }

    [TestCase(3.3)]
    [TestCase(1.6)] // under 2 m: steered along a route as one of 2 m, with either steering
    public void Along_a_recorded_path_too_it_asks_for_half_the_angle_of_front_wheel_steering(double wheelbase)
    {
        // Half of a 3.3 m wheelbase is under the 2 m a route takes a machine to have at least: held to 2 m after the
        // halving, it asked for 0.61 of the angle, not 0.5.
        var asked = new double[2];
        foreach (bool all in new[] { false, true })
        {
            if (all) TearDown();
            Open(all);
            ConfigurationStore.Instance.Vehicle.Wheelbase = wheelbase;
            _pipeline.SetRecordedPathGuidance(null, Enumerable.Range(0, 60).Select(i => new Vec3(0, i, 0)).ToArray(), 0);
            _pipeline.SetAutoSteerEngaged(true);
            // Half a metre off: the route's goal is only 3 m ahead, and further off the front wheels ask for the lock.
            asked[all ? 1 : 0] = Cycle(new Machine(0.5, 5 - (all ? wheelbase / 2 : 0), 0, all)).Guidance!.SteerAngle;
        }
        Assert.That(asked[0], Is.LessThan(-3), "to the left, back to the path");
        Assert.That(Math.Tan(asked[1] * Math.PI / 180) / Math.Tan(asked[0] * Math.PI / 180), Is.EqualTo(0.5).Within(0.02),
            $"front wheels {asked[0]:F2} deg, all four {asked[1]:F2} deg");
    }

    [Test]
    public void It_keeps_its_middle_on_a_bend_at_the_angle_half_the_wheelbase_takes()
    {
        const double radius = 25;
        var bend = Enumerable.Range(0, 330).Select(i => i / 180.0 * Math.PI)
            .Select(a => new Vec3(radius - radius * Math.Cos(a), radius * Math.Sin(a), a)).ToArray();
        double Off((double E, double N) p) => Math.Sqrt((p.E - radius) * (p.E - radius) + p.N * p.N) - radius;

        Open(setToAllWheels: true);
        Track(bend);
        // Its middle on the bend's start, where the bend runs north.
        var four = Steer(new Machine(0, -Wheelbase / 2, 0, allWheels: true), 35, Off);
        TearDown();
        Open(setToAllWheels: false);
        Track(bend);
        var wrong = Steer(new Machine(0, -Wheelbase / 2, 0, allWheels: true), 35, Off);

        TestContext.Out.WriteLine($"all four: {four.Worst:F3} m, {four.MeanSteer:F2} deg; set to the front wheels: {wrong.Worst:F3} m, {wrong.MeanSteer:F2} deg");
        double needed = Math.Atan(Wheelbase / 2 / radius) * 180 / Math.PI;
        Assert.That(four.MeanSteer, Is.EqualTo(needed).Within(0.2), "half the wheelbase over the radius");
        Assert.That(four.Worst, Is.LessThan(0.01));
        Assert.That(wrong.Worst, Is.GreaterThan(0.02), "set to the front wheels it holds the rear axle on the bend, not the middle");
    }

    private static double Far((double E, double N) a, (double E, double N) b) => Math.Sqrt((a.E - b.E) * (a.E - b.E) + (a.N - b.N) * (a.N - b.N));
}
