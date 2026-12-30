// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using AgOpenWeb.Models.Base;

namespace AgOpenWeb.Models.Guidance;

/// <summary>
/// The guidance line made from points placed on the map: along the fence, straight, or a smooth curve through them, its
/// ends run on past the fence. Finish makes the field's track with it, and the lines shown before Finish are worked out
/// from the same (fork only: <c>LinePreviewService</c>), so what is seen before is what is made.
/// </summary>
public static class DrawnLine
{
    /// <summary>How far past the fence a line's ends run on (metres), so a pass always has a crossing to turn at.</summary>
    public const double PastFence = 20.0;

    /// <summary>What the points tapped make.</summary>
    public enum Shape
    {
        /// <summary>A curve that follows the fence where two taps in a row lie on it (<see cref="FencePath.Follow"/>).</summary>
        AlongFence,
        /// <summary>Two points: an AB line.</summary>
        Straight,
        /// <summary>Three or more: a smooth curve through them.</summary>
        Smooth,
    }

    /// <summary>The field's outer boundary as the ring these methods take, or null when it has none.</summary>
    public static List<Vec2>? Fence(BoundaryPolygon? outer)
    {
        if (outer is not { IsValid: true }) return null;
        var ring = new List<Vec2>(outer.Points.Count);
        foreach (var p in outer.Points) ring.Add(new Vec2(p.Easting, p.Northing));
        return ring;
    }

    /// <summary>
    /// The line Finish makes of the points tapped (two at least), its ends run on past the fence. Two taps in a row on the
    /// fence follow it between them, the shorter way round, as AgOpenGPS's FormABDraw makes a curve from two picks on the
    /// boundary (the map snaps a tap near the fence onto it).
    /// </summary>
    public static (List<Vec3> Points, Shape Shape) FromTaps(IReadOnlyList<Vec3> taps, IReadOnlyList<Vec2>? fence)
    {
        if (fence != null && FencePath.Follow(fence, taps) is { } along)
            return (ExtendCurve(CurveProcessing.CalculateHeadings(CurveProcessing.SmoothLongSegments(along)), fence), Shape.AlongFence);
        if (taps.Count == 2)
        {
            var (a, b) = ExtendStraight(taps[0], taps[1], fence);
            return (new List<Vec3> { a, b }, Shape.Straight);
        }
        var smooth = CurveProcessing.CalculateHeadings(CurveProcessing.SmoothWithCatmullRom(taps, pointsPerSegment: 10));
        return (ExtendCurve(smooth, fence), Shape.Smooth);
    }

    /// <summary>
    /// The curve along the fence between two points on it: the shorter way round, as AgOpenGPS's FormABDraw BtnMakeCurve
    /// does, or with <paramref name="via"/> the way that passes nearer that point (the operator's A → B / B → A pick,
    /// #450). Null when both points are at one place. <c>Fence</c> is the fence itself between A and B, <c>Points</c> the
    /// line with its ends run on.
    /// <para>The line lies on the fence itself: passes lie half a width either side of it (PassGeometry), so the first one
    /// inside has the tool's edge on the fence.</para>
    /// </summary>
    public static (List<Vec3> Fence, List<Vec3> Points)? BetweenOnFence(IReadOnlyList<Vec2> fence, double areaSquareMetres,
        Vec2 a, Vec2 b, Vec2? via)
    {
        var ring = new List<Vec2>(fence);
        if (ring.Count > 3 && ring[0].Easting == ring[^1].Easting && ring[0].Northing == ring[^1].Northing)
            ring.RemoveAt(ring.Count - 1); // a closing duplicate would be a zero-length side
        int n = ring.Count;

        // Where a tap lands on the ring: a tap anywhere along a side counts, not just at a corner, so a boundary with few
        // vertices (a rectangle) can still give a segment of one side.
        var pa = FencePath.Project(ring, a);
        var pb = FencePath.Project(ring, b);
        if (GeometryMath.Distance(pa.Point, pb.Point) < 1.0) return null;

        // A → B around the ring either way (mirrors FormABDraw's wrap check).
        List<Vec2> Walk(int dir)
        {
            var path = new List<Vec2> { pa.Point };
            bool sameSide = pa.Side == pb.Side && (dir > 0 ? pa.T <= pb.T : pb.T <= pa.T);
            if (!sameSide)
            {
                int k = dir > 0 ? (pa.Side + 1) % n : pa.Side;
                int last = dir > 0 ? pb.Side : (pb.Side + 1) % n;
                while (true)
                {
                    path.Add(ring[k]);
                    if (k == last) break;
                    k = (k + dir + n) % n;
                }
            }
            path.Add(pb.Point);
            return path;
        }
        static double Length(List<Vec2> path)
        {
            double len = 0;
            for (int i = 1; i < path.Count; i++) len += GeometryMath.Distance(path[i - 1], path[i]);
            return len;
        }
        static double Reach(List<Vec2> path, Vec2 p)
        {
            double best = double.MaxValue;
            for (int i = 1; i < path.Count; i++)
                best = Math.Min(best, GeometryMath.PointToSegmentDistance(p, path[i - 1], path[i]));
            return best;
        }
        var fwd = Walk(1);
        var back = Walk(-1);
        var arc = via is { } v
            ? (Reach(fwd, v) <= Reach(back, v) ? fwd : back)
            : (Length(fwd) <= Length(back) ? fwd : back);

        var seg = new List<Vec3>(arc.Count + 1);
        foreach (var p in arc)
        {
            // A tap on a boundary vertex projects onto it, repeating that vertex: a zero-length
            // end segment has no heading (atan2(0,0) = north), so the end ran on due north.
            if (seg.Count > 0 && Math.Abs(seg[^1].Easting - p.Easting) < 0.01 && Math.Abs(seg[^1].Northing - p.Northing) < 0.01)
                continue;
            seg.Add(new Vec3(p.Easting, p.Northing, 0));
        }
        if (seg.Count == 2) // both taps on one side: a straight run, still a curve track
            seg.Insert(1, new Vec3((seg[0].Easting + seg[1].Easting) / 2, (seg[0].Northing + seg[1].Northing) / 2, 0));

        // A point every metre or so, as the fence line has in AgOpenGPS, with a heading per point
        // (guidance's forward test keys off it): the inner passes are offset point by point, and
        // along a bare side they cut across the corner (#450).
        var headed = CurveProcessing.Densify(seg, CurveProcessing.FenceSpacing(areaSquareMetres));
        // Both ends run on past the field boundary along their tangents, like the hand-drawn curve's and an AB line's.
        // Without this the curve stops inside the field and the U-turn generator has no boundary crossing to anchor the
        // turn at each pass end. An end facing the other one (the curve the long way round) stays where it was tapped:
        // the line ends there, and AutoSteer stops at it (#694).
        return (headed, ExtendCurve(headed, fence, keepEndsApart: true));
    }

    /// <summary>An AB line's points moved out along it until they are <paramref name="margin"/> past the fence.</summary>
    public static (Vec3 A, Vec3 B) ExtendStraight(Vec3 a, Vec3 b, IReadOnlyList<Vec2>? fence, double margin = PastFence)
    {
        double heading = Math.Atan2(b.Easting - a.Easting, b.Northing - a.Northing);
        double sin = Math.Sin(heading), cos = Math.Cos(heading);
        double before = PastFenceAlong(a, -sin, -cos, fence, margin);
        double after = PastFenceAlong(b, sin, cos, fence, margin);
        return (new Vec3(a.Easting - sin * before, a.Northing - cos * before, heading),
            new Vec3(b.Easting + sin * after, b.Northing + cos * after, heading));
    }

    /// <summary>
    /// A curve with its two ends run on straight until they are <paramref name="margin"/> past the fence.
    /// </summary>
    /// <param name="points">The curve's points</param>
    /// <param name="fence">The field's outer boundary, or null: then the ends run on by the margin only</param>
    /// <param name="keepEndsApart">An end heading towards the other end is not extended: a boundary
    /// curve the long way round has both ends on the fence, facing each other across what it
    /// leaves out, and there A and B are the line's real ends (#450, #694).</param>
    /// <param name="margin">How far past the fence</param>
    public static List<Vec3> ExtendCurve(List<Vec3> points, IReadOnlyList<Vec2>? fence, bool keepEndsApart = false,
        double margin = PastFence)
    {
        if (points.Count < 2) return new List<Vec3>(points);

        var first = points[0];
        var last = points[^1];
        double startHeading = Math.Atan2(points[1].Easting - first.Easting, points[1].Northing - first.Northing);
        double endHeading = Math.Atan2(last.Easting - points[^2].Easting, last.Northing - points[^2].Northing);
        double sinStart = Math.Sin(startHeading), cosStart = Math.Cos(startHeading);
        double sinEnd = Math.Sin(endHeading), cosEnd = Math.Cos(endHeading);

        double before = PastFenceAlong(first, -sinStart, -cosStart, fence, margin);
        double after = PastFenceAlong(last, sinEnd, cosEnd, fence, margin);
        if (keepEndsApart)
        {
            // An end pointing at the other end is the line's real end: no extension (#694).
            var (startFaces, endFaces) = CurveProcessing.EndsFacingEachOther(points);
            if (startFaces) before = 0;
            if (endFaces) after = 0;
        }
        var tipStart = new Vec3(first.Easting - sinStart * before, first.Northing - cosStart * before, startHeading);
        var tipEnd = new Vec3(last.Easting + sinEnd * after, last.Northing + cosEnd * after, endHeading);

        // The run-ons get points of their own instead of one far point each. A boundary curve's end can run on a very long
        // way (its tangent runs along the fence, so it meets the OPPOSITE fence hundreds of metres away). Left as a lone
        // 2-point segment, a tractor on it finds the far end (index 0) as its nearest curve point, FindCurveTurnPoint's
        // walk (`j > 0`) can't advance from there, and the U-turn was plotted at the wrong fence ("U-turn in the wrong
        // corner"). With points on it the nearest index stays in the interior.
        const double spacing = 2.0;
        var line = new List<Vec3>(points.Count + 64);
        int lead = before > 0 ? Math.Max(1, (int)(before / spacing)) : 0;
        for (int i = 0; i < lead; i++)
        {
            double f = (double)i / lead; // 0 at the tip → 1 at the first point (exclusive)
            line.Add(new Vec3(tipStart.Easting + (first.Easting - tipStart.Easting) * f,
                tipStart.Northing + (first.Northing - tipStart.Northing) * f, startHeading));
        }
        line.AddRange(points); // the curve itself, its own first and last points kept
        int tail = after > 0 ? Math.Max(1, (int)(after / spacing)) : 0;
        for (int i = 1; i <= tail; i++)
        {
            double f = (double)i / tail;
            line.Add(new Vec3(last.Easting + (tipEnd.Easting - last.Easting) * f,
                last.Northing + (tipEnd.Northing - last.Northing) * f, endHeading));
        }
        return line;
    }

    /// <summary>How far to go from a point, the way (dx, dy) points, to be the margin past the furthest crossing of the fence.</summary>
    private static double PastFenceAlong(Vec3 from, double dx, double dy, IReadOnlyList<Vec2>? fence, double margin)
    {
        double far = margin;
        int count = fence is { Count: >= 3 } ? fence.Count : 0;
        for (int i = 0; i < count; i++)
        {
            var p1 = fence![i];
            var p2 = fence[(i + 1) % count];
            double ex = p2.Easting - p1.Easting, ey = p2.Northing - p1.Northing;
            double denom = dx * ey - dy * ex;
            if (Math.Abs(denom) < 0.0001) continue;
            double t = ((p1.Easting - from.Easting) * ey - (p1.Northing - from.Northing) * ex) / denom;
            double u = ((p1.Easting - from.Easting) * dy - (p1.Northing - from.Northing) * dx) / denom;
            if (t > 0 && u >= 0 && u <= 1) far = Math.Max(far, t + margin);
        }
        return far;
    }
}
