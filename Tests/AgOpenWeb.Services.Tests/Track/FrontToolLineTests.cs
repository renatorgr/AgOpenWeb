// AgOpenWeb
// Copyright (C) 2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Services.Track;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests.Track;

/// <summary>
/// The line a front-mounted implement's pivot steers round a bend (<see cref="FrontToolLine"/>;
/// fork only): an implement 4.5 m ahead of the pivot runs outside the pivot's line by
/// √(R² + h²) − R, 0.5 m on a 20 m bend.
/// </summary>
[TestFixture]
public class FrontToolLineTests
{
    private const double Reach = 4.5;
    private const double MinRadius = 4.6;

    // A circle driven clockwise (right turn), a point a metre.
    private static List<Vec3> Circle(double r)
    {
        int n = (int)(2 * Math.PI * r);
        return Enumerable.Range(0, n).Select(i =>
        {
            double a = 2 * Math.PI * i / n;
            return new Vec3(-r * Math.Cos(a), r * Math.Sin(a), 0); // from the west point, going north
        }).ToList();
    }

    [TestCase(20)]
    [TestCase(8)]
    public void Round_a_circle_the_pivot_steers_the_circle_that_puts_the_implement_on_it(double r)
    {
        var line = FrontToolLine.Steered(Circle(r), closed: true, Reach, MinRadius);
        Assert.That(line, Is.Not.Null);
        double expected = Math.Sqrt(r * r - Reach * Reach);
        Assert.Multiple(() =>
        {
            foreach (var p in line!)
                Assert.That(Math.Sqrt(p.Easting * p.Easting + p.Northing * p.Northing), Is.EqualTo(expected).Within(0.03)); // (the chords of a point a metre lie 1.6 cm inside 8 m)
        });
        // The implement, 4.5 m ahead on the tangent of that circle, is on the pass.
        Assert.That(Math.Sqrt(expected * expected + Reach * Reach), Is.EqualTo(r).Within(1e-9));
    }

    [Test]
    public void A_left_turn_moves_the_line_to_the_left()
    {
        var anticlockwise = Circle(20);
        anticlockwise.Reverse();
        var line = FrontToolLine.Steered(anticlockwise, closed: true, Reach, MinRadius)!;
        Assert.That(line.All(p => Math.Sqrt(p.Easting * p.Easting + p.Northing * p.Northing) < 19.6), "towards the centre");
    }

    [Test]
    public void A_straight_line_is_steered_as_it_is()
    {
        var straight = Enumerable.Range(0, 100).Select(i => new Vec3(0, i, 0)).ToList();
        Assert.That(FrontToolLine.Steered(straight, closed: false, Reach, MinRadius), Is.Null);
    }

    [Test]
    public void Only_the_bend_moves_and_it_starts_as_the_implement_reaches_it()
    {
        // North 100 m, a quarter circle of 20 m to the right, then east 100 m.
        var pts = new List<Vec3>();
        for (int i = 0; i < 100; i++) pts.Add(new Vec3(0, i, 0));
        for (int i = 0; i <= 31; i++)
        {
            double a = Math.PI / 2 * i / 31;
            pts.Add(new Vec3(20 - 20 * Math.Cos(a), 100 + 20 * Math.Sin(a), 0));
        }
        for (int i = 1; i <= 100; i++) pts.Add(new Vec3(20 + i, 120, 0));

        var line = FrontToolLine.Steered(pts, closed: false, Reach, MinRadius)!;
        double Moved(int i) => GeometryMath.Distance(pts[i], line[i]);
        Assert.Multiple(() =>
        {
            Assert.That(Moved(50), Is.EqualTo(0).Within(1e-9), "the straight well before the bend");
            Assert.That(Moved(115), Is.EqualTo(20 - Math.Sqrt(400 - Reach * Reach)).Within(0.02), "on the bend");
            Assert.That(Moved(97), Is.GreaterThan(0), "just before it: the implement is on the bend already");
            Assert.That(Moved(200), Is.EqualTo(0).Within(1e-9), "the straight after it");
            Assert.That(line[115].Easting, Is.GreaterThan(pts[115].Easting), "towards the bend's centre");
        });
    }

    // The line's easting at a northing, between its points (a line running north).
    private static double EastingAt(IReadOnlyList<Vec3> line, double northing)
    {
        for (int i = 0; i + 1 < line.Count; i++)
        {
            var a = line[i];
            var b = line[i + 1];
            if ((a.Northing - northing) * (b.Northing - northing) > 0 || Math.Abs(b.Northing - a.Northing) < 1e-9) continue;
            double t = (northing - a.Northing) / (b.Northing - a.Northing);
            return a.Easting + (b.Easting - a.Easting) * t;
        }
        throw new ArgumentOutOfRangeException(nameof(northing));
    }

    [Test]
    public void After_a_bend_the_line_is_back_on_a_long_straight_stretch_within_a_few_metres()
    {
        // As a pass bent round a Go around tree: north on points a metre apart, a sideways bump of
        // 3 m over 30 m, then one straight stretch of 200 m, two points. The stretch's first point
        // moved with the bend and its far one did not: steered one for one, the line ran slanted
        // the whole 200 m (0.40 m beside the pass 100 m on, on a tester's field).
        var pts = new List<Vec3>();
        for (int i = 0; i < 50; i++) pts.Add(new Vec3(0, i, 0));
        for (int i = 0; i <= 30; i++) pts.Add(new Vec3(3 * (1 - Math.Cos(2 * Math.PI * i / 30)) / 2, 50 + i, 0));
        pts.Add(new Vec3(0, 280, 0));

        var line = FrontToolLine.Steered(pts, closed: false, Reach, MinRadius)!;
        Assert.That(line, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(Math.Abs(EastingAt(line, 65)), Is.GreaterThan(0.05), "the bend itself moves");
            // The pivot follows the implement as a trailer its hitch (FrontToolLine.TowedShifts):
            // back on the pass as e^(−s/4.5 m), 4 cm off 15 m past the bump.
            Assert.That(Math.Abs(EastingAt(line, 95)), Is.LessThan(0.05), "15 m past the bend, nearly back on the pass");
            Assert.That(Math.Abs(EastingAt(line, 120)), Is.LessThan(0.005), "40 m past it, back on the pass");
            Assert.That(Math.Abs(EastingAt(line, 180)), Is.LessThan(1e-9), "and on it along the stretch");
            Assert.That(line[^1].Northing, Is.EqualTo(280), "to the pass's end");
        });
    }

    // A pass north that steps right round a tree as a Go around bend does: out at 45° and back,
    // each bend an arc of the curve radius, the step 4 m. Points every 0.25 m.
    private static List<Vec3> GoAroundS(double radius, double step = 4.0, double q = Math.PI / 4, double middle = 10, bool sparse = false)
    {
        var pts = new List<Vec3>();
        double e = 0, n = 0, h = 0; // heading clockwise from north
        void Straight(double len)
        {
            // Sparse: a straight stretch is one segment, as a pass's straight is between its bends.
            for (double s = 0; s < len; s += sparse ? Math.Max(len, 0.25) : 0.25)
            {
                double ds = sparse ? Math.Max(len, 0.25) : 0.25;
                pts.Add(new Vec3(e, n, h));
                e += ds * Math.Sin(h);
                n += ds * Math.Cos(h);
            }
        }
        void Arc(double turn) // + right
        {
            double len = Math.Abs(turn) * radius;
            for (double s = 0; s < len; s += 0.25)
            {
                pts.Add(new Vec3(e, n, h));
                h += Math.Sign(turn) * 0.25 / radius;
                e += 0.25 * Math.Sin(h);
                n += 0.25 * Math.Cos(h);
            }
        }
        double slant = Math.Max(0, (step - 2 * radius * (1 - Math.Cos(q))) / Math.Sin(q));
        Straight(60); Arc(q); Straight(slant); Arc(-q); Straight(middle); Arc(-q); Straight(slant); Arc(q); Straight(120);
        pts.Add(new Vec3(e, n, h));
        return pts;
    }

    private static double DistanceToLine(IReadOnlyList<Vec3> line, double e, double n)
    {
        double best = double.MaxValue;
        for (int i = 0; i + 1 < line.Count; i++)
        {
            var a = line[i];
            var b = line[i + 1];
            double dx = b.Easting - a.Easting, dy = b.Northing - a.Northing, l2 = dx * dx + dy * dy;
            double t = l2 > 1e-12 ? Math.Clamp(((e - a.Easting) * dx + (n - a.Northing) * dy) / l2, 0, 1) : 0;
            best = Math.Min(best, Math.Sqrt(Math.Pow(a.Easting + dx * t - e, 2) + Math.Pow(a.Northing + dy * t - n, 2)));
        }
        return best;
    }

    // The implement, reach ahead of a pivot driven exactly along the line steered (on it, facing
    // along it): the furthest it gets from the pass, along the stretch from 10 m to 200 m.
    private static double ImplementOffPass(List<Vec3> pass, List<Vec3> steered, double reach, bool forward)
    {
        var line = forward ? steered : Enumerable.Reverse(steered).ToList();
        double worst = 0;
        for (int i = 0; i + 1 < line.Count; i++)
        {
            var a = line[i];
            var b = line[i + 1];
            double dx = b.Easting - a.Easting, dy = b.Northing - a.Northing, l = Math.Sqrt(dx * dx + dy * dy);
            if (l < 1e-9) continue;
            // The pivot half way along the stretch, where the stretch is the line's tangent.
            double ie = (a.Easting + b.Easting) / 2 + dx / l * reach, inn = (a.Northing + b.Northing) / 2 + dy / l * reach;
            if (inn < 10 || inn > 200) continue;
            worst = Math.Max(worst, DistanceToLine(pass, ie, inn));
        }
        return worst;
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Round_a_go_around_tree_the_implement_stays_on_the_bend(bool forward)
    {
        // The farm job harness on a tester's field: the Maxxum's boom 4.8 m ahead on a 6 m Go
        // around bend. Measured over a window either side, the S out of the pass and back
        // averaged to nearly straight and the line was hardly moved: the boom cut the first bend
        // by 1.5 m and ran 0.85 m over a 3 m tree. Steered as the boom's pull draws it, the boom
        // runs on the bend, whichever way the pass is driven.
        const double reach = 4.8, minRadius = 3.0, radius = 6.0;
        var pass = GoAroundS(radius);
        var steered = FrontToolLine.Steered(pass, closed: false, reach, minRadius, forward);
        Assert.That(steered, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(ImplementOffPass(pass, steered!, reach, forward), Is.LessThan(0.03), "the implement on the bend");
            Assert.That(ImplementOffPass(pass, pass, reach, forward), Is.GreaterThan(1.0), "steered on the pass itself, it cuts the bends");
        });
    }


    // A front boom 4.8 m ahead on a tractor that turns no tighter than 5 or 6 m, on S bends of a recorded
    // curve too tight to keep the boom on (a 6 m bend needs the pivot on 3.6 m): the line steered never
    // bends tighter than the tractor turns. The pull alone had the pivot turn on the spot there: down to
    // a 1.5 m bend on a 6 m S. A hairpin it can't follow at all is steered as it is.
    [TestCase(5.0, 6.0, 90.0, 0.0)]
    [TestCase(5.0, 6.0, 120.0, 10.0)]
    [TestCase(5.0, 5.0, 90.0, 0.0)]
    [TestCase(6.0, 6.0, 90.0, 0.0)]
    [TestCase(6.0, 5.0, 120.0, 10.0)]
    [TestCase(6.0, 6.0, 120.0, 0.0)]
    public void An_open_pass_is_never_steered_tighter_than_the_tractor_turns(double minRadius, double radius, double turnDeg, double middle)
    {
        const double reach = 4.8;
        var pass = GoAroundS(radius, step: 4.0, q: turnDeg * Math.PI / 180, middle: middle);
        foreach (bool forward in new[] { true, false })
        {
            var steered = FrontToolLine.Steered(pass, closed: false, reach, minRadius, forward);
            if (steered == null) continue; // steered as it is
            Assert.That(FrontToolLine.TightestBend(steered), Is.GreaterThan(minRadius * 0.95), $"forward {forward}");
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void A_short_straight_between_bends_follows_the_pull(bool forward)
    {
        // The straight beside the tree, 25 m, is one segment of the pass: shorter than the stretch the
        // points near a stretch's ends were added on, it was joined straight between its ends' shifts,
        // and the boom ran beside the pass along it while the pull died away.
        const double reach = 4.8, minRadius = 3.0;
        var pass = GoAroundS(6.0, middle: 25, sparse: true);
        var steered = FrontToolLine.Steered(pass, closed: false, reach, minRadius, forward);
        Assert.That(steered, Is.Not.Null);
        Assert.That(ImplementOffPass(pass, steered!, reach, forward), Is.LessThan(0.05));
    }

    [Test]
    public void A_go_around_bend_made_for_the_boom_is_not_held()
    {
        // Go around bends for a front implement are never tighter than √(r² + h²) (GoAroundPasses.Radius):
        // the boom stays on them, the pivot on a bend no tighter than the tractor turns.
        const double reach = 4.8, minRadius = 6.0;
        var pass = GoAroundS(Math.Sqrt(minRadius * minRadius + reach * reach));
        foreach (bool forward in new[] { true, false })
        {
            var steered = FrontToolLine.Steered(pass, closed: false, reach, minRadius, forward);
            Assert.That(steered, Is.Not.Null);
            Assert.That(ImplementOffPass(pass, steered!, reach, forward), Is.LessThan(0.03), $"forward {forward}");
            Assert.That(FrontToolLine.TightestBend(steered!), Is.GreaterThan(minRadius * 0.95), $"forward {forward}");
        }
    }

    // A lap of straight sides with its corners rounded, a point every quarter of a metre, clockwise.
    private static List<Vec3> Lap(double corner, params (double E, double N)[] c)
    {
        var lap = new List<Vec3>();
        for (int i = 0; i < c.Length; i++)
        {
            var (p, q, s) = (c[(i + c.Length - 1) % c.Length], c[i], c[(i + 1) % c.Length]);
            double al = Math.Sqrt(Math.Pow(q.E - p.E, 2) + Math.Pow(q.N - p.N, 2)), bl = Math.Sqrt(Math.Pow(s.E - q.E, 2) + Math.Pow(s.N - q.N, 2));
            var (ae, an) = ((q.E - p.E) / al, (q.N - p.N) / al);
            double turn = Math.Acos(ae * (s.E - q.E) / bl + an * (s.N - q.N) / bl), tangent = corner * Math.Tan(turn / 2);
            var (se, sn) = (q.E - ae * tangent, q.N - an * tangent);
            var from = i == 0 ? (E: q.E - ae * al / 2, N: q.N - an * al / 2) : (E: lap[^1].Easting, N: lap[^1].Northing);
            To(from.E, from.N, se, sn);
            var (ce, cn) = (se + an * corner, sn - ae * corner); // right of the way in
            int steps = Math.Max(1, (int)Math.Ceiling(corner * turn / 0.25));
            for (int k = 0; k <= steps; k++)
            {
                double a = -turn * k / steps;
                lap.Add(new Vec3(ce + (se - ce) * Math.Cos(a) - (sn - cn) * Math.Sin(a), cn + (se - ce) * Math.Sin(a) + (sn - cn) * Math.Cos(a), 0));
            }
        }
        To(lap[^1].Easting, lap[^1].Northing, lap[0].Easting, lap[0].Northing);
        return lap;

        void To(double e, double n, double te, double tn)
        {
            double l = Math.Sqrt((te - e) * (te - e) + (tn - n) * (tn - n));
            for (double d = 0.25; d < l - 0.1; d += 0.25) lap.Add(new Vec3(e + (te - e) * d / l, n + (tn - n) * d / l, 0));
        }
    }

    private static readonly (double, double)[] Rectangle = { (0, 0), (0, 60), (40, 60), (40, 0) };
    private static readonly (double, double)[] Triangle = { (0, 0), (0, 80), (50, 0) };

    // The implement, reach ahead of a pivot driven exactly along a loop: the furthest it gets from the lap.
    private static double OffLap(List<Vec3> lap, List<Vec3> line, bool forward)
    {
        var closed = lap.Append(lap[0]).ToList();
        double worst = 0;
        for (int i = 0; i < line.Count; i++)
        {
            var (a, b) = forward ? (line[i], line[(i + 1) % line.Count]) : (line[(i + 1) % line.Count], line[i]);
            double dx = b.Easting - a.Easting, dy = b.Northing - a.Northing, l = Math.Sqrt(dx * dx + dy * dy);
            if (l > 1e-9) worst = Math.Max(worst, DistanceToLine(closed, (a.Easting + b.Easting) / 2 + dx / l * Reach, (a.Northing + b.Northing) / 2 + dy / l * Reach));
        }
        return worst;
    }

    /// <summary>A boundary curve's lap with a front boom: by its bend measured over a few metres, the line round a corner
    /// of 6 m came out at 4.4 m (a sharper one at 2.6 m), tighter than the tractor turns, and took the boom 1.5 m off.</summary>
    [TestCase(6, true)]
    [TestCase(6, false)]
    [TestCase(8, true)]
    public void Round_a_laps_corners_the_line_is_one_the_tractor_turns_on_and_the_implement_stays_on_the_lap(double corner, bool forward)
    {
        foreach (var shape in new[] { Rectangle, Triangle })
        {
            var lap = Lap(corner, shape);
            var line = FrontToolLine.Steered(lap, closed: true, Reach, MinRadius, forward)!;
            Assert.Multiple(() =>
            {
                Assert.That(FrontToolLine.TightestBendRound(line), Is.GreaterThan(MinRadius * FrontToolLine.TightestBendShare));
                Assert.That(OffLap(lap, line, forward), Is.LessThan(0.15));
            });
        }
    }

    /// <summary>A corner sharper than any line of the pull: the lap as it is rather than one that bends at 1.4 m.</summary>
    [Test]
    public void A_lap_is_steered_as_it_is_where_moving_it_would_bend_it_tighter_than_the_tractor_turns()
    {
        var lap = Lap(3, Triangle);
        Assume.That(FrontToolLine.TightestBendRound(lap), Is.EqualTo(3).Within(0.1));
        Assert.That(FrontToolLine.Steered(lap, closed: true, Reach, MinRadius), Is.Null);
    }

    /// <summary>A bend that ends the pass (a curve whose ends face each other is not run on past them): its last metres
    /// had no pivot beside them, and the line went from 0.5 m inside the pass back onto it between two points.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void The_line_does_not_jump_where_a_bend_ends_the_pass(bool forward)
    {
        var arc = Enumerable.Range(0, 378).Select(i => // 270 degrees of 20 m, a point every quarter of a metre
        {
            double a = 1.5 * Math.PI * i / 377;
            return new Vec3(-20 * Math.Cos(a), 20 * Math.Sin(a), 0);
        }).ToList();
        var line = FrontToolLine.Steered(arc, closed: false, Reach, MinRadius, forward)!;
        var inside = line.Select(p => 20 - Math.Sqrt(p.Easting * p.Easting + p.Northing * p.Northing)).ToList();
        Assert.That(inside.Max(), Is.GreaterThan(0.45), "moved in round the bend");
        Assert.That(inside.Zip(inside.Skip(1), (a, b) => Math.Abs(a - b)).Max(), Is.LessThan(0.05));
    }

    [Test]
    public void Never_tighter_than_the_tractor_turns()
    {
        // A 5 m circle: the pivot would need 0.6 m (√(25 − 20.25) = 2.2 m); it is held at its 4.6 m.
        var line = FrontToolLine.Steered(Circle(5), closed: true, Reach, MinRadius)!;
        foreach (var p in line)
            Assert.That(Math.Sqrt(p.Easting * p.Easting + p.Northing * p.Northing), Is.EqualTo(MinRadius).Within(0.05));
    }

    // A wide turn's path as the generator binds it, before its legs: a quarter circle right at the
    // radius, a point every tenth of it, then the turn line walked from its end, its vertices only,
    // then the second arc. The walk leaves the first arc kinked 60° further right at its last point.
    private static (List<Vec3> Line, int ArcEnd, int SecondArc) KinkedWalk(double radius)
    {
        double step = radius * 0.1;
        var line = new List<Vec3>();
        double e = 0, n = 0, h = 0;
        line.Add(new Vec3(e, n, h));
        while (h < Math.PI / 2)
        {
            e += step * Math.Sin(h);
            n += step * Math.Cos(h);
            h += step / radius;
            line.Add(new Vec3(e, n, h));
        }
        int arcEnd = line.Count - 1;
        double walk = h + Math.PI / 3;
        foreach (double d in new[] { 5.0, 10.0 })
            line.Add(new Vec3(e + d * Math.Sin(walk), n + d * Math.Cos(walk), walk));
        e += 10 * Math.Sin(walk);
        n += 10 * Math.Cos(walk);
        int secondArc = line.Count;
        for (int i = 1; i <= 15; i++)
        {
            e += step * Math.Sin(walk);
            n += step * Math.Cos(walk);
            walk += step / radius;
            line.Add(new Vec3(e, n, walk));
        }
        return (line, arcEnd, secondArc);
    }

    /// <summary>
    /// A wide turn's walk is measured at its joins with the arcs, the arcs round them giving the
    /// chords (<see cref="FrontToolLine.TightestBendAt"/>). The slice of two arc points either side
    /// that was measured before left the joins out, their chords running off it, and read a 60° kink
    /// where the walk leaves the first arc as no bend (Sourcery on fork #454).
    /// </summary>
    [Test]
    public void A_kink_where_a_walk_leaves_an_arc_is_measured()
    {
        const double radius = 5.4;
        var (line, arcEnd, secondArc) = KinkedWalk(radius);
        double atJoins = FrontToolLine.TightestBendAt(line, arcEnd, secondArc);
        double slice = FrontToolLine.TightestBend(line.GetRange(arcEnd - 1, secondArc + 2 - (arcEnd - 1)));
        TestContext.Out.WriteLine($"at the joins {atJoins:F2} m, the old slice {slice:F2} m");
        Assert.Multiple(() =>
        {
            Assert.That(atJoins, Is.LessThan(0.5 * radius), "the kink is measured");
            Assert.That(slice, Is.GreaterThan(FrontToolLine.TightestBendShare * radius), "the old slice missed it");
        });
    }

    /// <summary>A point without a chord's length of the line either side can't be measured: NaN, not no bend.</summary>
    [Test]
    public void A_point_with_no_room_for_its_chords_is_not_measured()
    {
        var line = new List<Vec3> { new(0, 0, 0), new(0, 1.5, 0), new(1.5, 1.5, 0), new(1.5, 3, 0) };
        Assert.Multiple(() =>
        {
            Assert.That(FrontToolLine.TightestBend(line), Is.EqualTo(double.PositiveInfinity), "the whole line, as before");
            Assert.That(FrontToolLine.TightestBendAt(line, 1, 2), Is.NaN);
        });
    }

    // A 40 m square lap clockwise, a point a metre, its corners rounded at 10 m but the south-west
    // one, which is a sharp 90° corner, the lap's first point turned to start at point `start`.
    private static List<Vec3> LapWithOneSharpCorner(int start)
    {
        var pts = new List<Vec3> { new(0, 0, 0) };
        for (int i = 1; i < 30; i++) pts.Add(new Vec3(0, i, 0));                        // west side, going north
        foreach (var (ce, cn, a0, straight) in new[] { (10.0, 30.0, Math.PI, 20), (30.0, 30.0, Math.PI / 2, 20), (30.0, 10.0, 0.0, 30) })
        {
            // a rounded corner (a quarter circle of 10 m, clockwise), then a straight side
            for (int i = 0; i < 16; i++)
            {
                double a = a0 - Math.PI / 2 * i / 16;
                pts.Add(new Vec3(ce + 10 * Math.Cos(a), cn + 10 * Math.Sin(a), 0));
            }
            double ea = ce + 10 * Math.Cos(a0 - Math.PI / 2), na = cn + 10 * Math.Sin(a0 - Math.PI / 2);
            double de = Math.Round(Math.Cos(a0 - Math.PI), 6), dn = Math.Round(Math.Sin(a0 - Math.PI), 6);
            for (int i = 0; i < straight; i++) pts.Add(new Vec3(ea + de * i, na + dn * i, 0));
        }
        return pts.Skip(start).Concat(pts.Take(start)).ToList();
    }

    /// <summary>
    /// A loop's tightest bend is measured round its seam too: a lap bent round Go around obstacles
    /// is refused when its line bends tighter than the tractor turns anywhere, and the line closed
    /// at its first point left out the 2 m either side of it (Sourcery on fork #318).
    /// </summary>
    [Test]
    public void A_loop_is_measured_round_its_seam_too()
    {
        var atSeam = LapWithOneSharpCorner(0);
        var inMiddle = LapWithOneSharpCorner(atSeam.Count / 2);
        double round = FrontToolLine.TightestBendRound(atSeam);
        double closedAtFirstPoint = FrontToolLine.TightestBend(new List<Vec3>(atSeam) { atSeam[0] });
        TestContext.Out.WriteLine($"round {round:F2} m, the corner in the middle {FrontToolLine.TightestBendRound(inMiddle):F2} m, "
            + $"closed at the first point {closedAtFirstPoint:F2} m");
        Assert.Multiple(() =>
        {
            Assert.That(round, Is.EqualTo(Math.Sqrt(2)).Within(0.01), "the sharp corner at the seam: 2 m chords, a 1.41 m circle");
            Assert.That(FrontToolLine.TightestBendRound(inMiddle), Is.EqualTo(round).Within(1e-9), "wherever the seam is");
            Assert.That(closedAtFirstPoint, Is.GreaterThan(9), "closed at its first point, the corner was not measured");
            Assert.That(FrontToolLine.TightestBendRound(Circle(20)), Is.EqualTo(20).Within(0.2), "a circle all round");
        });
    }
}
