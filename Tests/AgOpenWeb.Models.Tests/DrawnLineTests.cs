// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Guidance;
using NUnit.Framework;

namespace AgOpenWeb.Models.Tests;

/// <summary>
/// The line made of the points placed on the map (<see cref="DrawnLine"/>, fork only), the same for Finish and for the
/// passes shown before it: along the fence, a smooth curve, or a straight line from two points off the fence.
/// </summary>
[TestFixture]
public class DrawnLineTests
{
    private static readonly List<Vec2> Square = new() { new(0, 0), new(200, 0), new(200, 200), new(0, 200) };

    private static List<Vec3> Taps(params (double E, double N)[] at) => at.Select(p => new Vec3(p.E, p.N, 0)).ToList();

    [Test]
    public void Two_points_off_the_fence_make_a_straight_line_past_the_fence()
    {
        var (line, shape) = DrawnLine.FromTaps(Taps((50, 100), (150, 100)), Square);
        Assert.That(shape, Is.EqualTo(DrawnLine.Shape.Straight));
        Assert.That(line, Has.Count.EqualTo(2));
        Assert.That((line[0].Easting, line[1].Easting), Is.EqualTo((-DrawnLine.PastFence, 200 + DrawnLine.PastFence)));
    }

    [Test]
    public void Two_points_on_the_fence_follow_it_the_shorter_way()
    {
        var (line, shape) = DrawnLine.FromTaps(Taps((100, 0), (200, 100)), Square);
        Assert.That(shape, Is.EqualTo(DrawnLine.Shape.AlongFence));
        Assert.That(line.Min(p => Math.Abs(p.Easting - 200) + Math.Abs(p.Northing)), Is.LessThan(0.01), "through the corner between them");
        Assert.That(line.Max(p => p.Northing), Is.EqualTo(200 + DrawnLine.PastFence).Within(1.5), "straight on past B");
    }

    [Test]
    public void Three_points_off_the_fence_make_a_smooth_curve_through_them()
    {
        var taps = Taps((40, 40), (100, 80), (160, 60));
        var (line, shape) = DrawnLine.FromTaps(taps, Square);
        Assert.That(shape, Is.EqualTo(DrawnLine.Shape.Smooth));
        foreach (var t in taps)
            Assert.That(line.Min(p => Math.Sqrt(Math.Pow(p.Easting - t.Easting, 2) + Math.Pow(p.Northing - t.Northing, 2))), Is.LessThan(0.6), $"{t.Easting}, {t.Northing}");
        Assert.That(DrawnLine.FromTaps(taps, null).Shape, Is.EqualTo(DrawnLine.Shape.Smooth), "with no boundary too");
    }
}
