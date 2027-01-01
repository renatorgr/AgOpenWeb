// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Base;
using AgOpenWeb.Services.Pipeline;
using AgOpenWeb.Services.Track;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.Services.Tests;

/// <summary>A closed line another program wrote without its first point again at the end is closed as it is read.</summary>
[TestFixture]
public class ClosedLineFromAFileTests
{
    private static TrackModel Loop(params Vec3[] points) =>
        new() { Name = "Loop", Type = Models.Track.TrackType.Curve, Points = points.ToList(), IsClosed = true };

    [Test]
    public void The_way_back_to_its_first_point_is_a_stretch_like_any_other()
    {
        var loop = Loop(new(0, 0, 0), new(10, 0, 0), new(10, 10, 0), new(0, 10, 0));
        TrackFile.MigrateCurveTrack(loop);

        Assert.That(loop.Points, Has.Count.EqualTo(5));
        Assert.That((loop.Points[^1].Easting, loop.Points[^1].Northing), Is.EqualTo((0.0, 0.0)));
        // Down the closing side, which runs south: it read as the side before it, to the west, and the line as followed backwards.
        Assert.That(GuidanceStep.IsHeadingSameWayOn(loop, 0, 6, Math.PI), Is.True);
        var output = new TrackGuidanceService().CalculateGuidance(new Models.Track.TrackGuidanceInput
        {
            Track = loop, PivotPosition = new Vec3(0, 6, Math.PI), SteerPosition = new Vec3(0, 3.5, Math.PI), Wheelbase = 2.5,
            MaxSteerAngle = 35, GoalPointDistance = 3, AvgSpeed = 5, IsHeadingSameWay = true, FindGlobalNearest = true,
        });
        Assert.That(output.GoalPoint.Northing, Is.EqualTo(3).Within(0.01), "ahead, not behind");

        TrackFile.MigrateCurveTrack(loop);
        Assert.That(loop.Points, Has.Count.EqualTo(5), "read again it is as it was");
    }

    [Test]
    public void One_whose_ends_meet_keeps_its_points()
    {
        var loop = Loop(new(0, 0, 0), new(10, 0, 0), new(10, 10, 0), new(0, 0.5, 0));
        TrackFile.MigrateCurveTrack(loop);
        Assert.That(loop.Points, Has.Count.EqualTo(4));
    }
}
