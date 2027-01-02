// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Headland;
using NUnit.Framework;

namespace AgOpenWeb.Models.Tests;

/// <summary>
/// A section's line near the field's edge: only a boundary crossing on the section itself
/// changes how much of it is inside. Crossings up to 1 m beyond its ends were counted, and the
/// walk along the section starts at its left end, so an edge just past that end turned a section
/// wholly in the field to 0 % inside: with "Off outside boundary" on, the outer section stayed
/// shut along the boundary on the first lap (path job scenarios P1, EDGE-NOT-SPRAYED).
/// </summary>
[TestFixture]
public class SectionNearBoundaryEdgeTests
{
    // A 100 m square field, E 0..100, N 0..100.
    private static BoundaryPolygon Field()
    {
        var p = new BoundaryPolygon();
        foreach (var (e, n) in new[] { (0.0, 0.0), (100.0, 0.0), (100.0, 100.0), (0.0, 100.0) })
            p.Points.Add(new BoundaryPoint(e, n, 0));
        p.UpdateBounds();
        return p;
    }

    // Heading north: the section's left end is west.
    [TestCase(1.0, 1.0, TestName = "Its left end on the boundary: all in")]
    [TestCase(1.5, 1.0, TestName = "Its left end 0.5 m in: all in")]
    [TestCase(2.0, 1.0, TestName = "Its left end 1 m in: all in")]
    [TestCase(0.5, 0.75, TestName = "Its left end 0.5 m out: three quarters in")]
    public void Heading_north_along_the_west_edge(double centreE, double expectedInside)
    {
        var r = Field().GetSegmentBoundaryStatus(new Vec2(centreE, 50), 0, 1.0);
        Assert.That(r.InsidePercent, Is.EqualTo(expectedInside).Within(1e-6));
    }

    [Test]
    public void Heading_south_along_the_west_edge_its_right_end_1_m_in()
    {
        var r = Field().GetSegmentBoundaryStatus(new Vec2(2.0, 50), System.Math.PI, 1.0);
        Assert.That(r.InsidePercent, Is.EqualTo(1.0).Within(1e-6));
    }

    // Driving along an edge of the field whichever way it lies: the section a quarter out.
    // Heading south, east or west, or on a slant, the section was looked at as its mirror image.
    [Test]
    public void Driving_along_an_edge_a_quarter_of_the_section_out([Range(0, 345, 15)] int headingDeg, [Values(true, false)] bool edgeOnTheLeft)
    {
        double h = headingDeg * System.Math.PI / 180, rightE = System.Math.Cos(h), rightN = -System.Math.Sin(h);
        double aheadE = System.Math.Sin(h), aheadN = System.Math.Cos(h), side = edgeOnTheLeft ? 1 : -1;
        // a field 200 m long and 100 m wide beside the line through (0, 0) along the heading
        var field = new BoundaryPolygon();
        foreach (var (along, across) in new[] { (-100.0, 0.0), (100.0, 0.0), (100.0, 100.0), (-100.0, 100.0) })
            field.Points.Add(new BoundaryPoint(aheadE * along + rightE * across * side, aheadN * along + rightN * across * side, 0));
        field.UpdateBounds();

        // 6 m wide, its middle 1.5 m in
        var r = field.GetSegmentBoundaryStatus(new Vec2(rightE * 1.5 * side, rightN * 1.5 * side), h, 3.0);
        Assert.That(r.InsidePercent, Is.EqualTo(0.75).Within(1e-6));
    }

    /// <summary>Anywhere over a field that bends in and out, facing any way: the share is the one of 2000 points along it.</summary>
    [Test]
    public void The_share_is_the_sections_own_wherever_it_is_and_faces()
    {
        var field = new BoundaryPolygon();
        foreach (var (e, n) in new[] { (0.0, 0.0), (60.0, 20.0), (120.0, 0.0), (140.0, 70.0), (95.0, 60.0), (80.0, 130.0), (50.0, 75.0), (-10.0, 110.0), (20.0, 50.0) })
            field.Points.Add(new BoundaryPoint(e, n, 0));
        field.UpdateBounds();
        var rng = new System.Random(20270102);
        for (int k = 0; k < 4000; k++)
        {
            double e = -20 + rng.NextDouble() * 170, n = -20 + rng.NextDouble() * 160, h = rng.NextDouble() * 2 * System.Math.PI, half = 0.5 + rng.NextDouble() * 7;
            int inside = 0;
            for (int i = 0; i < 2000; i++)
            {
                double x = ((i + 0.5) / 1000 - 1) * half;
                if (field.IsPointInside(e + System.Math.Cos(h) * x, n - System.Math.Sin(h) * x)) inside++;
            }
            var r = field.GetSegmentBoundaryStatus(new Vec2(e, n), h, half);
            Assert.That(r.InsidePercent, Is.EqualTo(inside / 2000.0).Within(0.005), $"({e:0.0}, {n:0.0}) facing {h * 180 / System.Math.PI:0} half {half:0.0}");
        }
    }

    [Test]
    public void A_corner_or_an_end_right_on_the_line_counts_once()
    {
        var diamond = new BoundaryPolygon();
        foreach (var (e, n) in new[] { (0.0, 0.0), (10.0, 10.0), (20.0, 0.0), (10.0, -10.0) }) diamond.Points.Add(new BoundaryPoint(e, n, 0));
        diamond.UpdateBounds();
        Assert.That(diamond.GetSegmentBoundaryStatus(new Vec2(10, 0), 0, 15).InsidePercent, Is.EqualTo(2.0 / 3).Within(1e-6), "through two corners");

        Assert.That(Field().GetSegmentBoundaryStatus(new Vec2(70, 50), 0, 70).InsidePercent, Is.EqualTo(100.0 / 140).Within(1e-6), "its left end on the west edge");
    }
}
