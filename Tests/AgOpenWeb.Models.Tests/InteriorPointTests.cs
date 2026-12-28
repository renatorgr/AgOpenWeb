// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using AgOpenWeb.Models.Base;

namespace AgOpenWeb.Models.Tests;

/// <summary>
/// A point inside a field's boundary and outside its obstacles (<see cref="InteriorPoint"/>), which the treatment record
/// gives as the place treated where no parcel number is known (Implementing Regulation (EU) 2023/564). Fork only.
/// </summary>
[TestFixture]
public class InteriorPointTests
{
    private static List<(double E, double N)> Ring(params double[] xy)
    {
        var r = new List<(double E, double N)>();
        for (int i = 0; i < xy.Length; i += 2) r.Add((xy[i], xy[i + 1]));
        return r;
    }

    private static bool Inside(IReadOnlyList<(double E, double N)> ring, double e, double n)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var (ei, ni) = ring[i];
            var (ej, nj) = ring[j];
            if ((ni > n) != (nj > n) && e < (ej - ei) * (n - ni) / (nj - ni) + ei) inside = !inside;
        }
        return inside;
    }

    [Test]
    public void A_square_gives_a_point_near_its_middle()
    {
        var p = InteriorPoint.Of(Ring(0, 0, 100, 0, 100, 100, 0, 100))!.Value;
        Assert.Multiple(() =>
        {
            Assert.That(p.Easting, Is.EqualTo(50).Within(1));
            Assert.That(p.Northing, Is.EqualTo(50).Within(1));
            Assert.That(p.Clearance, Is.EqualTo(50).Within(1));
        });
    }

    [Test]
    public void An_L_shaped_field_gives_a_point_in_the_field_not_in_the_corner_it_lacks()
    {
        // 200 m by 200 m with the north-east quarter missing: the middle of its box is on the corner, not in it.
        var l = Ring(0, 0, 200, 0, 200, 100, 100, 100, 100, 200, 0, 200);
        var p = InteriorPoint.Of(l)!.Value;
        Assert.Multiple(() =>
        {
            Assert.That(Inside(l, p.Easting, p.Northing), Is.True, $"{p.Easting:0.0}, {p.Northing:0.0}");
            Assert.That(p.Clearance, Is.GreaterThan(40), "well away from every edge");
        });
    }

    [Test]
    public void An_obstacle_in_the_middle_is_kept_out_of()
    {
        var outer = Ring(0, 0, 200, 0, 200, 200, 0, 200);
        var hole = Ring(40, 40, 160, 40, 160, 160, 40, 160);
        var p = InteriorPoint.Of(outer, new[] { hole })!.Value;
        Assert.Multiple(() =>
        {
            Assert.That(Inside(outer, p.Easting, p.Northing), Is.True);
            Assert.That(Inside(hole, p.Easting, p.Northing), Is.False, $"{p.Easting:0.0}, {p.Northing:0.0}");
            Assert.That(p.Clearance, Is.EqualTo(20).Within(1), "half the strip between the fence and the obstacle");
        });
    }

    [Test]
    public void A_thin_ring_or_one_that_is_no_number_gives_none()
    {
        Assert.Multiple(() =>
        {
            Assert.That(InteriorPoint.Of(Ring(0, 0, 10, 0)), Is.Null, "two points");
            Assert.That(InteriorPoint.Of(Ring(0, 0, 10, 0, 20, 0)), Is.Null, "no height");
            Assert.That(InteriorPoint.Of(Ring(0, 0, 10, 0, double.NaN, 10)), Is.Null);
            Assert.That(InteriorPoint.Of(Ring(0, 0, 10, 0, double.PositiveInfinity, 10)), Is.Null);
        });
    }
}
