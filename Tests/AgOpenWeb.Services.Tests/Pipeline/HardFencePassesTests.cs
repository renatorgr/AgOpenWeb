// AgOpenWeb
// Copyright (C) 2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Guidance;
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

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// Passes lying wholly outside a hard outer boundary are never shown or moved onto (fork only,
/// <see cref="HardFencePasses"/>). On a tester's field the simulator drove on straight out of the
/// field after AutoSteer went off, and with AutoSteer off the lap outside the fence of the boundary
/// curve was shown, the one nearest the tractor.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton.
public class HardFencePassesTests
{
    private static BoundaryPolygon Polygon(IEnumerable<(double E, double N)> pts, bool hard = true) => new()
    {
        Points = pts.Select(p => new BoundaryPoint(p.E, p.N, 0)).ToList(),
        IsHard = hard,
    };

    // A square field 100 m across round the origin.
    private static readonly BoundaryPolygon Square = Polygon(new[] { (-50.0, -50.0), (50.0, -50.0), (50.0, 50.0), (-50.0, 50.0) });

    // A round field, its fence clockwise from the west point: the field is on the right going along it.
    private static List<Vec3> Round(double radius, int n = 180) => Enumerable.Range(0, n).Select(i =>
    {
        double a = 2 * Math.PI * i / n;
        return new Vec3(-radius * Math.Cos(a), radius * Math.Sin(a), 0);
    }).ToList();

    /// <summary>A line any way across an L-shaped field, as an AB line and as a curve of three points, short and somewhere
    /// about the field: a pass is outside when no half metre of it, run on 200 m past the ends, is in the field.</summary>
    [Test]
    public void A_pass_any_way_across_the_field_is_outside_as_its_own_ground_says()
    {
        var field = Polygon(new[] { (-60.0, -40.0), (70.0, -55.0), (80.0, 10.0), (15.0, 20.0), (10.0, 90.0), (-50.0, 70.0) });
        var random = new Random(3);
        int outside = 0, lines = 0;
        for (int line = 0; line < 60; line++)
        {
            double heading = random.NextDouble() * 2 * Math.PI, u = Math.Sin(heading), v = Math.Cos(heading);
            double e = random.Next(-110, 110), n = random.Next(-110, 110), length = 12 + random.Next(30);
            Vec3 At(double along) => new(e + u * along, n + v * along, heading);
            var ab = Models.Track.Track.FromABLine("AB", At(0), At(length));
            var curve = new Models.Track.Track { Name = "Curve", Points = new List<Vec3> { At(0), At(length * 0.4), At(length) } };
            for (double away = -160; away <= 160; away += 8)
            {
                bool In(double from, double to, double step = 0.5)
                {
                    for (double s = from; s <= to; s += step)
                        if (field.IsPointInside(e + u * s + v * away, n + v * s - u * away)) return true;
                    return false;
                }
                bool abOut = !In(-400, 400), curveOut = !In(-200, length + 200);
                bool said = HardFencePasses.WhollyOutside(ab, away, field);
                if (abOut && !said) abOut = !In(-400, 400, 0.01); // a corner cut by less than half a metre
                Assert.That(said, Is.EqualTo(abOut), $"AB line {line}, {away} m");
                // (a curve is looked at every 2 m: a corner cut by less may be missed)
                if (curveOut || In(-198, length + 198) && InBy(1.5)) Assert.That(HardFencePasses.WhollyOutside(curve, away, field), Is.EqualTo(curveOut), $"curve {line}, {away} m");
                lines++;
                if (abOut) outside++;

                bool InBy(double metres)
                {
                    double run = 0;
                    for (double s = -198; s <= length + 198; s += 0.25)
                    {
                        run = field.IsPointInside(e + u * s + v * away, n + v * s - u * away) ? run + 0.25 : 0;
                        if (run > 2 * metres) return true;
                    }
                    return false;
                }
            }
        }
        Assert.That(outside, Is.InRange(lines / 10, lines * 9 / 10), "both kinds were looked at");
    }

    [Test]
    public void The_pass_shown_is_the_nearest_one_inside()
    {
        var random = new Random(5);
        for (int i = 0; i < 300; i++)
        {
            var inside = Enumerable.Range(-20, 41).Where(_ => random.Next(6) == 0).ToHashSet();
            double reference = random.NextDouble() * 60 - 30;       // the tractor, m from the line; passes 3 m apart
            int nearest = (int)Math.Round(reference / 3);
            int shown = HardFencePasses.NearestInside(nearest, reference, p => !inside.Contains(p), p => 3.0 * p);
            int expected = inside.Count == 0 ? nearest : inside.OrderBy(p => Math.Abs(p - nearest)).ThenBy(p => Math.Abs(3.0 * p - reference)).First();
            Assert.That(shown, Is.EqualTo(expected), $"{string.Join(",", inside.Order())} at {reference:F2} m");
        }
    }

    [Test]
    public void An_AB_line_pass_is_outside_when_the_whole_field_is_on_one_side_of_it()
    {
        // Along the west fence, northwards: + is east, into the field.
        var line = Models.Track.Track.FromABLine("AB", new Vec3(-50, -10, 0), new Vec3(-50, 10, 0));
        Assert.Multiple(() =>
        {
            Assert.That(HardFencePasses.WhollyOutside(line, 4, Square), Is.False, "inside");
            Assert.That(HardFencePasses.WhollyOutside(line, 99, Square), Is.False, "by the east fence");
            Assert.That(HardFencePasses.WhollyOutside(line, -4, Square), Is.True, "west of the fence");
            Assert.That(HardFencePasses.WhollyOutside(line, 104, Square), Is.True, "east of the field");
        });
    }

    [Test]
    public void The_ends_of_a_curve_that_face_each_other_do_not_run_into_the_field()
    {
        // A curve round the outside of the square with its ends facing each other across an opening: guidance does not run
        // them on. Run on here, the opening's straight went through the field and the curve was taken for one inside.
        var corners = new[] { (10.0, -60.0), (10.0, -80.0), (-52.0, -80.0), (-52.0, 80.0), (10.0, 80.0), (10.0, 60.0) };
        var track = Models.Track.Track.FromCurve("Curve", CurveProcessing.CalculateHeadings(
            CurveProcessing.DensifyLoop(corners.Select(c => new Vec3(c.Item1, c.Item2, 0)).ToList()).TakeWhile(p => !(Math.Abs(p.Easting - 10) < 0.01 && p.Northing < 60 && p.Northing > -60)).ToList()));
        Assume.That(CurveProcessing.EndsFacingEachOther(track.Points), Is.EqualTo((true, true)));
        Assert.That(HardFencePasses.WhollyOutside(track, 0, Square), Is.True);
    }

    [Test]
    public void A_lap_of_a_boundary_curve_outside_the_fence_is_outside()
    {
        var fence = Round(30);
        var lap = new Models.Track.Track
        {
            Name = "Boundary Curve", Points = CurveProcessing.DensifyLoop(fence),
            Type = Models.Track.TrackType.Curve, IsClosed = true,
        };
        var polygon = Polygon(fence.Select(p => (p.Easting, p.Northing)));
        Assert.Multiple(() =>
        {
            Assert.That(HardFencePasses.WhollyOutside(lap, 4, polygon), Is.False, "the first lap, 4 m in");
            Assert.That(HardFencePasses.WhollyOutside(lap, 20, polygon), Is.False);
            Assert.That(HardFencePasses.WhollyOutside(lap, -4, polygon), Is.True, "4 m out");
            Assert.That(HardFencePasses.WhollyOutside(lap, -12, polygon), Is.True);
        });
    }

    [Test]
    public void An_open_curve_that_runs_on_into_the_field_is_not_outside()
    {
        // A curve south of the field, heading north at its end: the pass runs on straight past it,
        // into the field.
        var curve = new Models.Track.Track
        {
            Name = "Curve",
            Points = Enumerable.Range(0, 21).Select(i => new Vec3(10 + 0.02 * (i - 20) * (i - 20), -120 + i, 0)).ToList(),
            Type = Models.Track.TrackType.Curve,
        };
        Assert.That(HardFencePasses.WhollyOutside(curve, 0, Square), Is.False);
        Assert.That(HardFencePasses.WhollyOutside(curve, -70, Square), Is.True, "70 m to the west of it, it runs past the field");
    }

    [Test]
    public void A_drawn_curve_whose_long_stretch_crosses_the_field_is_not_outside()
    {
        // Four points, all outside the field, the stretch between the middle two across it through
        // its centre: looked at only at its points, the pass was taken for wholly outside.
        var curve = new Models.Track.Track
        {
            Name = "Drawn",
            Points = new List<Vec3> { new(-60, 260, 0), new(-60, 60, 0), new(60, -60, 0), new(260, -60, 0) },
            Type = Models.Track.TrackType.Curve,
        };
        Assert.That(HardFencePasses.WhollyOutside(curve, 0, Square), Is.False);
    }

    [Test]
    public void A_closed_track_whose_last_stretch_back_to_its_first_point_crosses_the_field_is_not_outside()
    {
        // A loop of four points, all outside the field, its last point not repeating its first: only
        // the stretch from the last point back to the first runs across the field.
        var loop = new Models.Track.Track
        {
            Name = "Loop",
            Points = new List<Vec3> { new(-60, 60, 0), new(-60, 260, 0), new(260, 260, 0), new(260, -60, 0), new(60, -60, 0) },
            Type = Models.Track.TrackType.Curve,
            IsClosed = true,
        };
        Assert.That(HardFencePasses.WhollyOutside(loop, 0, Square), Is.False);
    }

    [Test]
    public void The_nearest_pass_inside_is_taken()
    {
        // Passes -3 and below are outside; 6 m passes, the reference at 0.
        Func<int, bool> outside = p => p <= -3;
        Func<int, double> offset = p => 6 * p + 3;
        Assert.Multiple(() =>
        {
            Assert.That(HardFencePasses.NearestInside(1, 9, outside, offset), Is.EqualTo(1), "inside: kept");
            Assert.That(HardFencePasses.NearestInside(-5, -27, outside, offset), Is.EqualTo(-2));
            Assert.That(HardFencePasses.NearestInside(-3, -15, p => p == -3, offset), Is.EqualTo(-4), "both as near: the one nearer the tractor");
            Assert.That(HardFencePasses.NearestInside(-3, -15, _ => true, offset), Is.EqualTo(-3), "none inside: as before");
        });
    }

    // ── Through the whole cycle ──────────────────────────────────────────

    private readonly PipelineIntents _intents = new();
    private LocalPlane _plane = null!;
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
        config.Vehicle.Wheelbase = 2.9;
        config.Tool.Width = 8;
        config.NumSections = 1;
        config.Tool.SetSectionWidth(0, 800);
        config.Tool.Overlap = 0;
        config.Guidance.UTurnRadius = 8;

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
        _pipeline = new GpsPipelineService(
            _gpsService, toolPosition, new TrackGuidanceService(),
            sectionControl, coverage, autoSteer,
            new YouTurnGuidanceService(),
            new YouTurnStateMachine(
                new YouTurnCreationService(NullLogger<YouTurnCreationService>.Instance,
                    new Geometry.PolygonOffsetService(), config),
                new YouTurnPathingService(NullLogger<YouTurnPathingService>.Instance, config),
                NullLogger<YouTurnStateMachine>.Instance, config),
            Substitute.For<IAudioService>(),
            _intents,
            headingFusion,
            NullLogger<GpsPipelineService>.Instance,
            config,
            new PositionEstimator());

        _plane = new LocalPlane(new Wgs84(43.7128, -74.006), new SharedFieldProperties());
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

    // A round field of 30 m radius and its boundary curve: pass 0 is the first lap, 4 m in; pass -1
    // runs 4 m outside the fence.
    private void Open(bool hard, int pass)
    {
        var fence = Round(30);
        _pipeline.SetBoundary(new Boundary { OuterBoundary = Polygon(fence.Select(p => (p.Easting, p.Northing)), hard) });
        _pipeline.SetActiveTrack(new Models.Track.Track
        {
            Name = "Boundary Curve", Points = CurveProcessing.DensifyLoop(fence),
            Type = Models.Track.TrackType.Curve, IsClosed = true,
        }, passNumber: pass, nudgeOffset: 0);
    }

    private GpsCycleResult Cycle(double e, double n, double headingRad)
    {
        var w = _plane.ConvertGeoCoordToWgs84(new GeoCoord(n, e));
        _gpsService.UpdateGpsData(new GpsData
        {
            CurrentPosition = new Position
            {
                Latitude = w.Latitude, Longitude = w.Longitude,
                Heading = headingRad * 180.0 / Math.PI, Speed = 2,
            },
            FixQuality = 4,
            IsValid = true,
        });
        return _results[^1];
    }

    [Test]
    public void With_AutoSteer_off_outside_a_hard_fence_the_first_lap_is_shown([Values] bool hard)
    {
        // The tractor 12 m outside the west fence, heading north: the lap nearest it is 2 out
        // (pass -2). With a soft fence that one is shown, as before.
        Open(hard, pass: 0);
        var r = Cycle(-42, 0, 0);
        Assert.That(r.Guidance!.HowManyPathsAway, Is.EqualTo(hard ? 0 : -2));
    }

    [Test]
    public void A_lateral_move_out_across_a_hard_fence_is_refused()
    {
        // On the first lap, heading north from the west point (the field on the right), driven along it: a move to the
        // left is out across the fence.
        GpsCycleResult On(double s) => Cycle(-26 * Math.Cos(s / 26), 26 * Math.Sin(s / 26), s / 26);
        Open(hard: true, pass: 0);
        _pipeline.SetAutoSteerEngaged(true);
        On(0);
        _intents.RequestGuidanceSnap(left: true);
        var refused = On(0.2);
        _intents.RequestGuidanceSnap(left: false);
        var moved = On(0.4);
        Assert.Multiple(() =>
        {
            Assert.That(refused.Guidance!.HowManyPathsAway, Is.EqualTo(0));
            Assert.That(refused.PassNotice, Is.EqualTo("Pass 1L is outside the hard boundary: the line stays on pass 1R"));
            Assert.That(moved.Guidance!.HowManyPathsAway, Is.EqualTo(1), "into the field");
            Assert.That(moved.PassNotice, Is.EqualTo("Line moved one pass right: now on pass 2R"), "a move made is told too");
        });
    }
}
