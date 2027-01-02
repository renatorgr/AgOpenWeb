// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Threading;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Guidance;
using AgOpenWeb.Models.Track;
using Clipper2Lib;

namespace AgOpenWeb.Services.Track;

/// <summary>
/// Every pass a line gives in the field (fork only), for the lines the map shows before Finish. Pure: the same
/// geometry the pass steered and the extra guidelines are made with (<see cref="PassGeometry"/>,
/// <see cref="CurveProcessing.CurvePass"/>, <see cref="CurveProcessing.ExtendPass"/>), cut at the outer boundary. What
/// belongs to a job is left out: the nudge, the tool offset, a line's zone and the bends round Go around obstacles.
/// </summary>
public static class LinePasses
{
    /// <summary>The most passes worked out; in a field with room for more, one in every so many (<see cref="Result.Every"/>).</summary>
    public const int Most = 400;

    /// <summary>With no boundary, the passes shown each side of the line.</summary>
    public const int EachSideWithNoFence = 10;

    /// <summary>How far the thinned line may be from the pass (metres): under a pixel with the field on the screen.</summary>
    private const double ThinTo = 0.1;

    private const double Scale = 1000; // Clipper2 works in integers: millimetres

    /// <summary>A piece of a pass inside the field: its number, counted from the line (0 the first to its right), and its points.</summary>
    public sealed record Piece(int Pass, IReadOnlyList<Vec2> Points);

    /// <summary>The passes found, the nearest to the line first. <c>Every</c>: only the passes that are a multiple of it are there.</summary>
    public sealed record Result(IReadOnlyList<Piece> Pieces, int Every, bool Whole);

    /// <summary>
    /// The passes of <paramref name="line"/> (its points as Finish makes them) with a pass every
    /// <paramref name="passWidth"/> metres. Stops where <paramref name="stop"/> says so, giving what it has
    /// (<c>Whole</c> false).
    /// </summary>
    public static Result Of(Models.Track.Track line, double passWidth, IReadOnlyList<Vec2>? fence, CancellationToken stop)
    {
        var pieces = new List<Piece>();
        if (line.Points.Count < 2 || !(passWidth > 0.05)) return new Result(pieces, 1, true);

        var ring = fence is { Count: >= 3 } ? new Path64(fence.Count) : null;
        // An AB line's pass goes right across the field, wherever A and B were put: how far before A and past B, m.
        double before = 0, after = 0;
        // The last pass looked at is the first past this: EachSideWithNoFence of them each side with no boundary.
        double furthestRight = (EachSideWithNoFence - 1) * passWidth, furthestLeft = furthestRight;
        if (ring != null)
        {
            var (a, b) = (line.Points[0], line.Points[^1]);
            double heading = Math.Atan2(b.Easting - a.Easting, b.Northing - a.Northing), sin = Math.Sin(heading), cos = Math.Cos(heading);
            foreach (var p in fence!)
            {
                ring.Add(P(p.Easting, p.Northing));
                before = Math.Max(before, (a.Easting - p.Easting) * sin + (a.Northing - p.Northing) * cos);
                after = Math.Max(after, (p.Easting - b.Easting) * sin + (p.Northing - b.Northing) * cos);
            }
            (furthestLeft, furthestRight) = FurthestCorners(line.Points, fence!);
        }
        int every = Math.Max(1, (int)Math.Ceiling((furthestLeft + furthestRight) / passWidth / Most));

        bool right = true, left = true;
        int made = 0; // passes with ground in the field
        for (int n = 0; right || left; n += every)
        {
            // A curve through all the field's corners has none further out to count its passes by.
            if (made > Most) return new Result(pieces, every, false);
            // 0 is the first pass on the right of the line, -1 the first on its left.
            if (right) right = Add(n, furthestRight);
            if (left && n > 0) left = Add(-n, furthestLeft);
            if (stop.IsCancellationRequested) return new Result(pieces, every, false);
        }
        return new Result(pieces, every, true);

        // One pass, cut at the fence. False once no pass further out on this side is in the field: this one is not, and it
        // is past the field's furthest corner on this side. The field is in one piece, so ground further from the line than
        // a pass always has that pass between it and the line.
        bool Add(int pass, double furthest)
        {
            double at = PassGeometry.Offset(line, pass, passWidth);
            var points = At(line, at, before, after);
            bool found = false;
            if (points.Count >= 2)
            {
                if (ring == null) { pieces.Add(new Piece(pass, Thinned(points))); found = true; }
                else
                {
                    var path = new Path64(points.Count);
                    foreach (var p in points) path.Add(P(p.Easting, p.Northing));
                    var cut = new Clipper64();
                    cut.AddOpenSubject(path);
                    cut.AddClip(ring);
                    var closed = new Paths64();
                    var inside = new Paths64();
                    cut.Execute(ClipType.Intersection, FillRule.NonZero, closed, inside);
                    foreach (var piece in inside)
                    {
                        if (piece.Count < 2) continue;
                        var pts = new List<Vec3>(piece.Count);
                        foreach (var q in piece) pts.Add(new Vec3(q.X / Scale, q.Y / Scale, 0));
                        pieces.Add(new Piece(pass, Thinned(pts)));
                        found = true;
                    }
                }
            }
            if (found) made++;
            return Math.Abs(at) <= furthest || (found && ring != null);
        }
    }

    /// <summary>The pass <paramref name="dist"/> metres to the right of the line, as the map draws one.</summary>
    private static List<Vec3> At(Models.Track.Track line, double dist, double before, double after)
    {
        if (line.Points.Count != 2)
            return CurveProcessing.ExtendPass(CurveProcessing.CurvePass(line.Points, dist));
        var (a, b) = (line.Points[0], line.Points[1]);
        double heading = Math.Atan2(b.Easting - a.Easting, b.Northing - a.Northing);
        double sin = Math.Sin(heading), cos = Math.Cos(heading);
        double de = cos * dist, dn = -sin * dist;
        return new List<Vec3>
        {
            new(a.Easting + de - sin * before, a.Northing + dn - cos * before, heading),
            new(b.Easting + de + sin * after, b.Northing + dn + cos * after, heading),
        };
    }

    /// <summary>How far the field's furthest corner lies from the line on its left and on its right.</summary>
    private static (double Left, double Right) FurthestCorners(IReadOnlyList<Vec3> line, IReadOnlyList<Vec2> fence)
    {
        double left = 0, right = 0;
        bool straight = line.Count == 2;
        foreach (var p in fence)
        {
            double best = double.MaxValue, side = 0;
            bool both = false;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                var (a, b) = (line[i], line[i + 1]);
                double dx = b.Easting - a.Easting, dy = b.Northing - a.Northing, l2 = dx * dx + dy * dy;
                if (l2 < 1e-12) continue;
                double px = p.Easting - a.Easting, py = p.Northing - a.Northing;
                double cross = dy * px - dx * py; // + = right of the line
                if (straight) { best = cross * cross / l2; side = cross; break; }
                double t = Math.Clamp((px * dx + py * dy) / l2, 0, 1);
                double qe = px - t * dx, qn = py - t * dy, d = qe * qe + qn * qn;
                // At a bend's corner both stretches are as near: on either side of the line for all this knows.
                if (d < best + 1e-9) { both = d > best - 1e-9 && Math.Sign(cross) != Math.Sign(side); best = Math.Min(best, d); side = cross; }
            }
            double far = Math.Sqrt(best);
            if (both || side >= 0) right = Math.Max(right, far);
            if (both || side <= 0) left = Math.Max(left, far);
        }
        return (left, right);
    }

    private static IReadOnlyList<Vec2> Thinned(IReadOnlyList<Vec3> points)
    {
        var flat = new List<Vec2>(points.Count);
        foreach (var p in points) flat.Add(new Vec2(p.Easting, p.Northing));
        return GeometryMath.SimplifyPolyline(flat, ThinTo);
    }

    private static Point64 P(double e, double n) => new((long)Math.Round(e * Scale), (long)Math.Round(n * Scale));
}
