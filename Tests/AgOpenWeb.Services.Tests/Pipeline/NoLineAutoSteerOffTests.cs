// AgOpenWeb
// Copyright (C) 2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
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
using NUnit.Framework;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// AutoSteer on a pass with no line (the offset left nothing of it) goes off with the alarm and
/// the reason. It used to stay on, hold the wheels straight and say nothing, and the hard fence
/// guard, which needs a line, never fired: on Couto da Ribeira (the beta robot) an AB line from
/// AgOpenGPS with A and B 0.96 m apart had no passes, and the tractor drove straight through the
/// hard fence 24 times. Fork only.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton.
public class NoLineAutoSteerOffTests
{
    private const double SpeedKmh = 8;

    private readonly Wgs84 _origin = new(39.4194605, -7.529441833);
    private LocalPlane _plane = null!;
    private IAudioService _audio = null!;
    private GpsService _gpsService = null!;
    private GpsPipelineService _pipeline = null!;
    private List<GpsCycleResult> _results = null!;

    [SetUp]
    public void SetUp()
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        var config = ConfigurationStore.Instance;
        config.Vehicle.AntennaPivot = 0;
        config.Vehicle.AntennaOffset = 0;
        config.Vehicle.AntennaHeight = 0;
        config.Vehicle.Wheelbase = 2.5;
        config.Tool.Width = 8;
        config.NumSections = 1;
        config.Tool.SetSectionWidth(0, 800);
        config.Tool.Overlap = 0;

        _gpsService = new GpsService();
        _gpsService.Start();
        var toolPosition = new ToolPositionService(config);
        var coverage = new CoverageMapService(config);
        var sectionControl = new SectionControlService(toolPosition, coverage, config);
        var autoSteer = new AutoSteerService(new TrackGuidanceService(),
            Substitute.For<IUdpCommunicationService>(), _gpsService, config);
        var headingFusion = Substitute.For<IGpsHeadingFusionService>();
        headingFusion.FuseHeading(Arg.Any<double>(), Arg.Any<double>(), Arg.Any<bool>(),
                Arg.Any<double>(), Arg.Any<double>(), Arg.Any<double>(), Arg.Any<bool>())
            .Returns(ci => ci.ArgAt<double>(0));
        _audio = Substitute.For<IAudioService>();
        _pipeline = new GpsPipelineService(
            _gpsService, toolPosition, new TrackGuidanceService(),
            sectionControl, coverage, autoSteer,
            new YouTurnGuidanceService(),
            new YouTurnStateMachine(
                new YouTurnCreationService(NullLogger<YouTurnCreationService>.Instance,
                    new Geometry.PolygonOffsetService(), config),
                new YouTurnPathingService(NullLogger<YouTurnPathingService>.Instance, config),
                NullLogger<YouTurnStateMachine>.Instance, config),
            _audio,
            new PipelineIntents(),
            headingFusion,
            NullLogger<GpsPipelineService>.Instance,
            config,
            new PositionEstimator());

        _plane = new LocalPlane(_origin, new SharedFieldProperties());
        _pipeline.SetLocalPlane(_plane);
        _pipeline.SynchronousMode = true;
        _pipeline.Start();
        _results = new List<GpsCycleResult>();
        _pipeline.CycleCompleted += r => _results.Add(r);
    }

    [TearDown]
    public void TearDown()
    {
        _pipeline.Stop();
        _gpsService.Stop();
    }

    // A line running north through (0, 0), A and B 0.96 m apart as AgOpenGPS's A+ line keeps them.
    private static TrackModel OneMetreLine() => new()
    {
        Name = "A+0°",
        Type = AgOpenWeb.Models.Track.TrackType.ABLine,
        Points = new List<Vec3> { new(0, 0, 0), new(0, 0.96, 0) },
    };

    private GpsCycleResult Cycle(double e, double n)
    {
        var w = _plane.ConvertGeoCoordToWgs84(new GeoCoord(n, e));
        _gpsService.UpdateGpsData(new GpsData
        {
            CurrentPosition = new Position
            {
                Latitude = w.Latitude, Longitude = w.Longitude, Heading = 0, Speed = SpeedKmh / 3.6,
            },
            FixQuality = 4,
            IsValid = true,
        });
        return _results[^1];
    }

    [Test]
    public void AutoSteer_on_a_pass_with_no_line_goes_off_with_the_alarm()
    {
        // Pass 5 (44 m east): the offset keeps A and drops B, 0.96 m on, so it has no line.
        _pipeline.SetActiveTrack(OneMetreLine(), passNumber: 5, nudgeOffset: 0);
        _pipeline.SetAutoSteerEngaged(true);

        var r = Cycle(44, 50);

        Assert.Multiple(() =>
        {
            Assert.That(r.AutoSteerDisengagedThisCycle, Is.True, "AutoSteer off");
            Assert.That(r.DisengageReason, Is.EqualTo(GpsPipelineService.NoLineReason));
            _audio.Received().Play(SoundEffect.UTurnTooClose);
        });

        // Put back on there: off again.
        _pipeline.SetAutoSteerEngaged(true);
        Assert.That(Cycle(44, 50.2).DisengageReason, Is.EqualTo(GpsPipelineService.NoLineReason));
    }

    [Test]
    public void AutoSteer_off_on_such_a_pass_says_nothing()
    {
        _pipeline.SetActiveTrack(OneMetreLine(), passNumber: 5, nudgeOffset: 0);
        var r = Cycle(44, 50);
        Assert.Multiple(() =>
        {
            Assert.That(r.AutoSteerDisengagedThisCycle, Is.False);
            _audio.DidNotReceive().Play(SoundEffect.UTurnTooClose);
        });
    }

    [Test]
    public void The_same_line_read_from_a_file_has_its_pass_and_AutoSteer_stays_on()
    {
        var line = OneMetreLine();
        line.Points = TrackModel.LengthenShortABLine(line.Points, 0);
        _pipeline.SetActiveTrack(line, passNumber: 5, nudgeOffset: 0);
        _pipeline.SetAutoSteerEngaged(true);

        var results = Enumerable.Range(0, 20).Select(i => Cycle(44, 50 + i * 0.2)).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(results.Any(r => r.AutoSteerDisengagedThisCycle), Is.False, "AutoSteer stays on");
            Assert.That(results[^1].Guidance!.CrossTrackError, Is.EqualTo(0).Within(0.5), "on pass 5, 44 m east");
        });
    }

    [Test]
    public void AutoSteer_on_a_line_with_all_its_points_at_one_place_goes_off()
    {
        // Another program's file: the guidance finds no line on it, and the wheels were held straight with the distance told as 0.
        _pipeline.SetActiveTrack(new TrackModel
        {
            Name = "One place", Type = AgOpenWeb.Models.Track.TrackType.Curve, IsClosed = true, NoPassOffset = true,
            Points = new List<Vec3> { new(0, 50, 0), new(0, 50, 0), new(0, 50, 0) },
        }, passNumber: 0, nudgeOffset: 0);
        _pipeline.SetAutoSteerEngaged(true);

        Assert.That(Cycle(0, 49).DisengageReason, Is.EqualTo(GpsPipelineService.NoLineReason));
    }

    [Test]
    public void Points_put_in_the_line_while_a_cycle_works_out_its_pass_are_the_next_cycles()
    {
        // A nudge of the reference line, or an edit, on the host loop: the pass made from the points before was kept for the
        // new ones, and shown until something else changed.
        static List<Vec3> Wavy(double e) => Enumerable.Range(0, 1500)
            .Select(i => new Vec3(e + 3 * Math.Sin(i / 40.0), i, Math.Atan(3 / 40.0 * Math.Cos(i / 40.0)))).ToList();
        var (west, east) = (Wavy(0), Wavy(2));
        var line = new TrackModel { Name = "Curve", Type = AgOpenWeb.Models.Track.TrackType.Curve, Points = west };
        _pipeline.SetActiveTrack(line, passNumber: 0, nudgeOffset: 0);

        for (int i = 0; i < 60; i++)
        {
            line.Points = new List<Vec3>(west);
            var cycle = System.Threading.Tasks.Task.Run(() => Cycle(30, 700 + i * 0.2));
            System.Threading.Thread.Sleep(TimeSpan.FromMilliseconds(0.5 + i % 12));
            line.Points = new List<Vec3>(east);
            cycle.Wait();

            var shown = Cycle(30, 700.1 + i * 0.2).Guidance!.DisplayTrack!;
            double mean = shown.Points.Where(p => p.Northing is > 100 and < 1300).Average(p => p.Easting);
            double off = mean / 8 - Math.Round(mean / 8 - 2 / 8.0 - 0.5) - 0.5 - 2 / 8.0; // passes 8 m apart, half a pass beside the line
            Assert.That(Math.Abs(off) * 8, Is.LessThan(0.5), $"round {i}: the pass shown is that of the points the line has now, mean {mean:F2}");
        }
    }

    [Test]
    public void A_nudge_of_the_line_undone_while_a_cycle_works_out_its_pass_leaves_nothing_of_it()
    {
        // Undo puts the same list back: a pass made from the nudged one and kept for the first was shown again.
        static List<Vec3> Straight(double e) => Enumerable.Range(0, 40).Select(i => new Vec3(e, i * 10, 0)).ToList();
        var (first, nudged) = (Straight(0), Straight(2));
        var line = new TrackModel { Name = "Curve", Type = AgOpenWeb.Models.Track.TrackType.Curve, Points = first };
        _pipeline.SetActiveTrack(line, passNumber: 0, nudgeOffset: 0);
        int wrong = 0;
        for (int i = 0; i < 400; i++)
        {
            bool done = false;
            var undoing = System.Threading.Tasks.Task.Run(() => { while (!Volatile.Read(ref done)) { line.Points = nudged; line.Points = first; } });
            for (int k = 0; k < 3; k++) Cycle(30, 200 + k);
            Volatile.Write(ref done, true);
            undoing.Wait();
            line.Points = first;
            double e = Cycle(30, 200 + i % 3).Guidance!.DisplayTrack!.Points.Average(p => p.Easting);
            if (Math.Abs(e / 8 - Math.Round(e / 8 - 0.5) - 0.5) > 0.05) wrong++; // passes 8 m apart, half a pass beside the line
        }
        Assert.That(wrong, Is.Zero);
    }
}
