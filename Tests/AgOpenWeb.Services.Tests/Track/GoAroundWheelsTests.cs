// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Geometry;
using AgOpenWeb.Services.Track;

namespace AgOpenWeb.Services.Tests.Track;

/// <summary>
/// Round an obstacle with a front implement the pivot runs inside the bend, on the obstacle's side: with a narrow implement
/// it is the tractor's wheels that come nearest, and they keep the safety margin too (CodeRabbit on fork #919; fork only).
/// </summary>
[TestFixture]
public class GoAroundWheelsTests
{
    private const double Track = 2.0, Tyre = 0.6;

    private static ConfigurationStore Rig(double width, double ahead, double margin, double steer)
    {
        var c = new ConfigurationStore();
        c.NumSections = 1;
        c.Tool.SetSectionWidth(0, width * 100);
        c.Tool.Width = width;
        c.Tool.IsToolTrailing = false;
        c.Tool.IsToolFrontFixed = true;
        c.Vehicle.FrontHitchLength = ahead;
        c.Tool.WorkingPointFromHitch = 0;
        c.Tool.IsToolRearFixed = false;
        c.Tool.IsToolTBT = false;
        c.Vehicle.TrackWidth = Track;
        c.Vehicle.Wheelbase = 2.8;
        c.Vehicle.MaxSteerAngle = steer;
        c.Guidance.GoAroundRadius = 6;
        c.Guidance.GoAroundMargin = margin;
        Assume.That(Math.Abs(Models.Tool.RigGeometry.AttachX(c.Vehicle, c.Tool)), Is.EqualTo(ahead).Within(1e-6));
        return c;
    }

    [Test]
    public void The_wheels_keep_the_margin_round_a_tree_with_a_narrow_front_implement([Values(2.0, 3.0)] double width,
        [Values(3.0, 4.5)] double ahead, [Values(0.3, 1.0)] double margin, [Values(25, 31, 43)] double steer)
    {
        var c = Rig(width, ahead, margin, steer);
        var passes = new GoAroundPasses(c, new PolygonOffsetService());
        var line = Models.Track.Track.FromABLine("North", new Vec3(0, 0, 0), new Vec3(0, 300, 0));
        double least = double.MaxValue;
        string where = "";
        foreach (double r in new[] { 0.5, 1, 2, 4, 10 })
            foreach (double beside in new[] { -0.5, 0, 0.9 })
            {
                var tree = new BoundaryPolygon { AtObstacle = ObstacleAction.GoRound, IsHard = true };
                tree.SetCircle(new ObstacleCircle(beside * r, 150, 2 * r));
                var field = new Boundary { OuterBoundary = new BoundaryPolygon() };
                foreach (var (e, n) in new[] { (-200, -50), (200, -50), (200, 400), (-200, 400) }) field.OuterBoundary.Points.Add(new BoundaryPoint(e, n, 0));
                field.InnerBoundaries.Add(tree);
                var bend = passes.For(line, 0, line.Points, field)!;
                Assert.That(bend.GoneRound, Is.EqualTo(new[] { 0 }));
                foreach (bool forward in new[] { true, false })
                {
                    var steered = FrontToolLine.Steered(bend.Points, false, ahead, c.Vehicle.MinTurningRadius, forward)!;
                    for (int i = 1; i < steered.Count - 1; i++)
                    {
                        var (a, b) = (steered[i - 1], steered[i + 1]);
                        double dx = b.Easting - a.Easting, dy = b.Northing - a.Northing, l = Math.Sqrt(dx * dx + dy * dy);
                        if (l < 1e-9) continue;
                        foreach (int side in new[] { -1, 1 })
                        {
                            double e = steered[i].Easting + side * dy / l * (Track + Tyre) / 2, n = steered[i].Northing - side * dx / l * (Track + Tyre) / 2;
                            double d = Math.Sqrt(Math.Pow(e - beside * r, 2) + Math.Pow(n - 150, 2)) - r;
                            if (d < least) (least, where) = (d, $"a tree of {2 * r} m, its middle {beside * r} m beside the pass");
                        }
                    }
                }
            }
        Assert.That(least, Is.GreaterThan(passes.SafetyMargin - 0.05), where);
    }
}
