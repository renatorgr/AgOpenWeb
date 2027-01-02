// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Headland;
using AgOpenWeb.Services.Headland;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgOpenWeb.Services.Tests;

/// <summary>The headland made from the segments' offset lines: CodeRabbit's reading of 2 Jan 2027.</summary>
[TestFixture]
public class HeadlandSegmentBuilderTests
{
    private static BoundaryPolygon Ring(params (double E, double N)[] corners)
    {
        var ring = new BoundaryPolygon { Points = corners.Select(c => new BoundaryPoint(c.E, c.N, 0)).ToList() };
        ring.UpdateBounds();
        return ring;
    }

    // A straight line of 11 points: which end reaches the fence is looked for over half its points each.
    private static HeadlandSegment Line(string name, (double E, double N) a, (double E, double N) b)
    {
        List<Vec3> Points() => Enumerable.Range(0, 11).Select(i => new Vec3(a.E + (b.E - a.E) * i / 10, a.N + (b.N - a.N) * i / 10, 0)).ToList();
        return new() { Name = name, Type = HeadlandSegmentType.Line, StartExtension = 0, EndExtension = 0, BoundaryPoints = Points(), OffsetPoints = Points() };
    }

    /// <summary>Its offset of three points was taken for an open line.</summary>
    [Test]
    public void A_field_of_three_corners_gets_its_headland_all_round()
    {
        var field = Ring((0, 0), (200, 0), (100, 180));
        var whole = new HeadlandSegment
        {
            Name = "Whole", Type = HeadlandSegmentType.Boundary, Offset = 15,
            BoundaryPoints = field.Points.Append(field.Points[0]).Select(p => new Vec3(p.Easting, p.Northing, 0)).ToList(),
        };
        HeadlandSegmentBuilder.ComputeSegmentOffset(whole, field);
        Assume.That(whole.OffsetPoints, Has.Count.EqualTo(3));

        var (headland, cuts) = HeadlandSegmentBuilder.Build([whole], field, NullLogger.Instance);

        Assert.That(cuts, Is.EqualTo(1));
        Assert.That(whole.IsEffective, Is.True);
        Assert.That(headland, Has.Count.EqualTo(4), "the offset, closed");
        Assert.That(GeometryMath.IsPointInPolygon(headland, 100, 60), Is.True);
        Assert.That(GeometryMath.IsPointInPolygon(headland, 100, 10), Is.False, "10 m from the bottom");
        Assert.That(GeometryMath.IsPointInPolygon(headland, 40, 60), Is.False, "along the left side");
    }

    /// <summary>A line from fence to fence is a cut of its own. Two lines before it in the list made one, it was then taken for
    /// another by its place in the list, cut, and half of it lost.</summary>
    [Test]
    public void A_line_from_fence_to_fence_stays_whole_when_two_before_it_are_joined()
    {
        var field = Ring((0, 0), (200, 0), (200, 200), (0, 200));
        var up = Line("Up", (150, -5), (150, 60));         // these two meet at (150, 50): the lower right corner
        var right = Line("Right", (140, 50), (205, 50));
        var across = Line("Across", (-5, 25), (205, 25));  // 25 m along the whole bottom

        var (headland, _) = HeadlandSegmentBuilder.Build([up, right, across], field, NullLogger.Instance);

        bool In(double e, double n) => GeometryMath.IsPointInPolygon(headland, e, n);
        Assert.Multiple(() =>
        {
            Assert.That(In(100, 100), Is.True);
            Assert.That(In(100, 35), Is.True, "left of the corner, above the bottom line");
            Assert.That(In(100, 10), Is.False, "below the bottom line");
            Assert.That(In(175, 35), Is.False, "in the corner");
        });
    }

    [Test]
    public void A_segment_no_longer_used_says_so()
    {
        var field = Ring((0, 0), (200, 0), (200, 200), (0, 200));
        var across = Line("Across", (-5, 25), (205, 25));
        HeadlandSegmentBuilder.Build([across], field, NullLogger.Instance);
        Assume.That(across.IsEffective, Is.True);

        across.OffsetPoints = [];
        HeadlandSegmentBuilder.Build([across], field, NullLogger.Instance);

        Assert.That(across.IsEffective, Is.False);
    }
}
