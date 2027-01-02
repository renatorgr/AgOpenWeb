// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Guidance;

namespace AgOpenWeb.Models.Track;

/// <summary>
/// The part of the field a line is worked in (fork only; Fork Extras › <i>A zone for each line</i>,
/// <see cref="ForkExtra.LineZones"/>): <see cref="PassesLeft"/> passes left and <see cref="PassesRight"/> passes right of
/// the line as driven from A to B, counted in passes of <see cref="PassWidthM"/> (the pass width when the zone was set,
/// so it stays the same ground with another implement), and <see cref="PastEndsM"/> metres past the line's two ends.
/// A field worked with several lines (a curve for each slope, an AB line for each block) has the map divided: each
/// line's passes are drawn only in its zone, the pass shown with AutoSteer off is one of its zone's, the other lines'
/// zones are drawn faintly, and Auto track takes the line whose zone the tractor is in. The line AutoSteer follows is
/// drawn whole wherever the tractor is, and the U-turns are as before. Kept in <c>field.geojson</c> with the line
/// (<c>zoneLeft</c>, <c>zoneRight</c>, <c>zonePastEnds</c>, <c>zoneWidth</c>). Renato, 26 Dec 2026: the lines of a test
/// field's slopes were drawn beside the tractor while it worked another slope.
/// </summary>
public sealed record TrackZone(int PassesLeft, int PassesRight, double PastEndsM, double PassWidthM)
{
    /// <summary>The most passes a zone holds on either side.</summary>
    public const int MostPasses = 200;

    /// <summary>The most metres a zone reaches past a line's end.</summary>
    public const double MostPastEndsM = 1000;

    /// <summary>How far past the ends a new zone reaches: room for the U-turns at the line's ends.</summary>
    public const double DefaultPastEndsM = 30;

    /// <summary>Whether the zone can be kept: whole passes on each side, at least one in all, metres past the ends from
    /// 0 to <see cref="MostPastEndsM"/>, and a pass width as a track keeps one (<see cref="TrackPassPosition.IsKeptWidth"/>).</summary>
    public bool IsValid => PassesLeft is >= 0 and <= MostPasses && PassesRight is >= 0 and <= MostPasses
        && PassesLeft + PassesRight >= 1
        && double.IsFinite(PastEndsM) && PastEndsM >= 0 && PastEndsM <= MostPastEndsM
        && TrackPassPosition.IsKeptWidth(PassWidthM);

    /// <summary>The same ground with A and B swapped: left and right change places.</summary>
    public TrackZone Mirrored() => this with { PassesLeft = PassesRight, PassesRight = PassesLeft };

    /// <summary>The zone's left edge across the line (m, + right of A to B): the left side of its leftmost pass.</summary>
    public double LeftM => -PassesLeft * PassWidthM;

    /// <summary>The zone's right edge across the line (m, + right of A to B): the right side of its rightmost pass.</summary>
    public double RightM => PassesRight * PassWidthM;

    /// <summary>
    /// Whether <paramref name="track"/> can have a zone: an open AB line or curve with passes either side. Not a closed
    /// track (its laps go round the field), a water pivot, a line with no passes beside it (a boundary-follow curve whose
    /// passes are laid on the line, <see cref="Track.NoPassOffset"/>), a recorded path or contour, nor a line whose points
    /// are all one place (a file's): it has no sides, and its zone held the tractor wherever it was.
    /// </summary>
    public static bool CanHave(Track? track) =>
        IsOpenLine(track) && track!.Points.Exists(p => GeometryMath.Distance(p, track.Points[0]) > 0.01);

    /// <summary>Whether <paramref name="track"/> is an open AB line or curve with passes either side, wherever its points
    /// are.</summary>
    public static bool IsOpenLine(Track? track) =>
        track is { IsClosed: false, IsPivot: false, IsGuidanceTrack: true, NoPassOffset: false } && track.Points.Count >= 2;

    /// <summary>The zone <paramref name="track"/> is worked in, or null: none set, one that can't be kept, a track that
    /// can have none, or the extra off (<paramref name="on"/> false).</summary>
    public static TrackZone? Of(Track? track, bool on) =>
        on && track?.Zone is { IsValid: true } zone && CanHave(track) ? zone : null;

    /// <summary>
    /// The passes of <paramref name="widthMinusOverlap"/> (the pass width in use) whose middles lie in the zone, as pass
    /// numbers (0 = 1R, -1 = 1L): with the width the zone was set in, -<see cref="PassesLeft"/> to
    /// <see cref="PassesRight"/> - 1. A zone narrower than one pass holds the pass its middle is on. The nudge is left
    /// out: a zone is ground, and the passes are counted by number.
    /// </summary>
    public (int First, int Last) Passes(double widthMinusOverlap)
    {
        double w = widthMinusOverlap < 0.1 ? 1.0 : widthMinusOverlap;
        double half = w / 2;
        int first = (int)Math.Clamp(Math.Ceiling((LeftM - half) / w - 1e-6), int.MinValue / 2, int.MaxValue / 2);
        int last = (int)Math.Clamp(Math.Floor((RightM - half) / w + 1e-6), int.MinValue / 2, int.MaxValue / 2);
        if (first <= last) return (first, last);
        int middle = (int)Math.Floor((LeftM + RightM) / 2 / w);
        return (middle, middle);
    }

    /// <summary>
    /// Reads a zone as the line's menu sends it, <c>left,right,pastEnds</c> (whole passes, metres), in passes of
    /// <paramref name="passWidthM"/>; <c>off</c> is no zone (<paramref name="zone"/> null, true). False for anything
    /// else, or a zone that can't be kept (<see cref="IsValid"/>).
    /// </summary>
    public static bool TryParse(string? text, double passWidthM, out TrackZone? zone)
    {
        zone = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (text.Trim() == "off") return true;
        var parts = text.Split(',');
        if (parts.Length != 3
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int left)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int right)
            || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double past))
            return false;
        var made = new TrackZone(left, right, past, passWidthM);
        if (!made.IsValid) return false;
        zone = made;
        return true;
    }
}

/// <summary>
/// A zone on the ground (fork only, <see cref="TrackZone"/>): where a point is along its line and across it, whether
/// the zone holds it, the zone's outline, its passes and a line cut to the zone's length. Along is measured from A on
/// the line run on straight past its ends (as its passes run on), across + right of A to B. Pure geometry, made from the
/// line's points as they are; a new one is made when the points or the zone change.
/// </summary>
public sealed class TrackZoneShape
{
    // How far the line is run on past each end beyond the zone, so a point just outside the zone is still measured
    // against a straight run-on and not against the run-on's last point.
    private const double RunOnBeyond = 10;

    private readonly double[] _e, _n, _along; // the line run on past its ends, and the distance along it
    private readonly double _start;           // how far the run-on reaches before A
    private readonly IReadOnlyList<Vec3> _points;

    /// <summary>The zone this shape is of.</summary>
    public TrackZone Zone { get; }

    /// <summary>The line's length from A to its end.</summary>
    public double Length { get; }

    /// <summary>The zone on the line of <paramref name="points"/> (at least 2).</summary>
    public TrackZoneShape(IReadOnlyList<Vec3> points, TrackZone zone)
    {
        if (points == null || points.Count < 2) throw new ArgumentException("A line has two points or more.", nameof(points));
        Zone = zone;
        _points = points;
        double reach = zone.PastEndsM + RunOnBeyond;
        var spine = points.Count == 2 ? new List<Vec3>(points) : CurveProcessing.ExtendCurveEnds(points, reach, reach, reach);
        _e = new double[spine.Count];
        _n = new double[spine.Count];
        _along = new double[spine.Count];
        for (int i = 0; i < spine.Count; i++)
        {
            _e[i] = spine[i].Easting;
            _n[i] = spine[i].Northing;
            if (i > 0) _along[i] = _along[i - 1] + GeometryMath.Distance(_e[i - 1], _n[i - 1], _e[i], _n[i]);
        }
        // Where A is on the run-on line: the run-on adds whole points before it, or none at an end it leaves as it is.
        _start = spine[0].Easting == points[0].Easting && spine[0].Northing == points[0].Northing ? 0
            : GeometryMath.Distance(spine[0].Easting, spine[0].Northing, points[0].Easting, points[0].Northing);
        int lastAt = IndexOf(spine, points[^1]);
        Length = (lastAt >= 0 ? _along[lastAt] : _along[^1]) - _start;
    }

    private static int IndexOf(List<Vec3> spine, Vec3 p)
    {
        for (int i = spine.Count - 1; i >= 0; i--)
            if (spine[i].Easting == p.Easting && spine[i].Northing == p.Northing) return i;
        return -1;
    }

    /// <summary>Where (<paramref name="e"/>, <paramref name="n"/>) is: along the line from A (before A below 0) and
    /// across it, + right of A to B. Past the run-on's ends the first and last stretch go on straight.</summary>
    public (double Along, double Across) Locate(double e, double n)
    {
        int count = _e.Length;
        int best = 0;
        double bestSq = double.MaxValue, bestT = 0;
        for (int i = 0; i + 1 < count; i++)
        {
            double dx = _e[i + 1] - _e[i], dy = _n[i + 1] - _n[i], lenSq = dx * dx + dy * dy;
            if (lenSq < 1e-12) continue;
            double t = ((e - _e[i]) * dx + (n - _n[i]) * dy) / lenSq;
            double tc = Math.Clamp(t, 0, 1);
            double px = _e[i] + tc * dx - e, py = _n[i] + tc * dy - n, d = px * px + py * py;
            if (d < bestSq) { bestSq = d; best = i; bestT = t; }
        }
        {
            double dx = _e[best + 1] - _e[best], dy = _n[best + 1] - _n[best];
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-6) return (0, 0);
            // The first stretch goes on straight before its start and the last past its end; the others are clamped.
            double t = best == 0 && bestT < 0 ? bestT : best == count - 2 && bestT > 1 ? bestT : Math.Clamp(bestT, 0, 1);
            double along = _along[best] + t * len - _start;
            double ux = dx / len, uy = dy / len;
            double rx = e - _e[best], ry = n - _n[best];
            double side = rx * uy - ry * ux; // + right of the stretch's way
            double across = t is >= 0 and <= 1
                ? Math.Sign(side) * Math.Sqrt(bestSq)
                : side;
            return (along, across);
        }
    }

    /// <summary>Whether the zone holds (<paramref name="e"/>, <paramref name="n"/>).</summary>
    public bool Contains(double e, double n)
    {
        var (along, across) = Locate(e, n);
        return along >= -Zone.PastEndsM && along <= Length + Zone.PastEndsM
            && across >= Zone.LeftM && across <= Zone.RightM;
    }

    /// <summary>How far (<paramref name="e"/>, <paramref name="n"/>) is outside the zone (0 inside it).</summary>
    public double DistanceOutside(double e, double n)
    {
        var (along, across) = Locate(e, n);
        double da = Math.Max(0, Math.Max(-Zone.PastEndsM - along, along - Length - Zone.PastEndsM));
        double dc = Math.Max(0, Math.Max(Zone.LeftM - across, across - Zone.RightM));
        return Math.Sqrt(da * da + dc * dc);
    }

    // The line run on past its ends as far as the zone reaches: the middle of the outline and of the passes drawn.
    private List<Vec3> ZoneSpine()
    {
        double past = Zone.PastEndsM;
        if (_points.Count == 2)
        {
            var a = _points[0];
            var b = _points[1];
            double len = GeometryMath.Distance(a.Easting, a.Northing, b.Easting, b.Northing);
            double ux = (b.Easting - a.Easting) / len, uy = (b.Northing - a.Northing) / len;
            double heading = Math.Atan2(ux, uy);
            return new List<Vec3>
            {
                new(a.Easting - ux * past, a.Northing - uy * past, heading),
                new(a.Easting + ux * len / 2, a.Northing + uy * len / 2, heading),
                new(b.Easting + ux * past, b.Northing + uy * past, heading),
            };
        }
        return past > 0 ? CurveProcessing.ExtendCurveEnds(_points, past, past, past) : new List<Vec3>(_points);
    }

    /// <summary>The line of the zone's spine moved <paramref name="offset"/> across (+ right of A to B), from the zone's
    /// start to its end: an edge of the zone, or a pass drawn in it. An AB line's has three points (one in the middle),
    /// so the map never runs it on across the field as it runs on a line of two.</summary>
    public List<Vec3> Offset(double offset)
    {
        var spine = ZoneSpine();
        if (Math.Abs(offset) < 0.01) return spine;
        if (spine.Count == 3 && _points.Count == 2)
        {
            double h = spine[0].Heading, de = Math.Cos(h) * offset, dn = -Math.Sin(h) * offset;
            for (int i = 0; i < spine.Count; i++)
                spine[i] = new Vec3(spine[i].Easting + de, spine[i].Northing + dn, h);
            return spine;
        }
        return CurveProcessing.CreateOffsetCurve(spine, offset);
    }

    /// <summary>The zone's outline, a ring: its left edge from start to end and its right edge back.</summary>
    public List<Vec2> Outline()
    {
        var left = Offset(Zone.LeftM);
        var right = Offset(Zone.RightM);
        var ring = new List<Vec2>(left.Count + right.Count);
        foreach (var p in left) ring.Add(new Vec2(p.Easting, p.Northing));
        for (int i = right.Count - 1; i >= 0; i--) ring.Add(new Vec2(right[i].Easting, right[i].Northing));
        return ring;
    }

    /// <summary>
    /// <paramref name="line"/> cut to the zone's length (along it from its start to its end, any distance across): the
    /// pieces inside, in order, each cut where it crosses the zone's end. A line of two points is a line across the
    /// field, as the map draws one: it is cut to the zone's length on its own straight, and given a third point so the
    /// map draws it as it is.
    /// </summary>
    public List<List<Vec3>> ClipAlong(IReadOnlyList<Vec3> line)
    {
        var pieces = new List<List<Vec3>>();
        if (line == null || line.Count < 2) return pieces;
        double lo = -Zone.PastEndsM, hi = Length + Zone.PastEndsM;
        if (line.Count == 2)
        {
            var a = line[0];
            var b = line[1];
            double a0 = Locate(a.Easting, a.Northing).Along, a1 = Locate(b.Easting, b.Northing).Along;
            if (Math.Abs(a1 - a0) < 1e-6)
            {
                // Square to the line: inside or not.
                if (a0 >= lo && a0 <= hi) pieces.Add(new List<Vec3>(line));
                return pieces;
            }
            double t1 = (lo - a0) / (a1 - a0), t2 = (hi - a0) / (a1 - a0);
            if (t1 > t2) (t1, t2) = (t2, t1);
            Vec3 At(double t) => new(a.Easting + (b.Easting - a.Easting) * t, a.Northing + (b.Northing - a.Northing) * t, a.Heading);
            pieces.Add(new List<Vec3> { At(t1), At((t1 + t2) / 2), At(t2) });
            return pieces;
        }

        List<Vec3>? piece = null;
        double prevAlong = 0;
        Vec3 prev = default;
        for (int i = 0; i < line.Count; i++)
        {
            var p = line[i];
            double along = Locate(p.Easting, p.Northing).Along;
            if (i > 0)
            {
                // Where the stretch crosses the zone's start or end, in the order it meets them (both, when it jumps
                // across the whole zone): each crossing goes into the zone or out of it.
                double tLo = (prevAlong < lo) != (along < lo) ? (lo - prevAlong) / (along - prevAlong) : double.NaN;
                double tHi = (prevAlong > hi) != (along > hi) ? (hi - prevAlong) / (along - prevAlong) : double.NaN;
                bool hiFirst = !double.IsNaN(tHi) && (double.IsNaN(tLo) || tHi < tLo);
                Cross(hiFirst ? tHi : tLo);
                Cross(hiFirst ? tLo : tHi);
                void Cross(double t)
                {
                    if (double.IsNaN(t)) return;
                    var cut = new Vec3(prev.Easting + (p.Easting - prev.Easting) * t,
                        prev.Northing + (p.Northing - prev.Northing) * t, p.Heading);
                    if (piece == null) piece = new List<Vec3> { cut };
                    else { piece.Add(cut); Close(pieces, piece); piece = null; }
                }
            }
            if (along >= lo && along <= hi) (piece ??= new List<Vec3>()).Add(p);
            prev = p;
            prevAlong = along;
        }
        if (piece != null) Close(pieces, piece);
        return pieces;
    }

    // A piece kept: one of two points is given its middle, so the map draws it as it is (a line of two runs on).
    private static void Close(List<List<Vec3>> pieces, List<Vec3> piece)
    {
        if (piece.Count < 2) return;
        if (piece.Count == 2)
            piece.Insert(1, new Vec3((piece[0].Easting + piece[1].Easting) / 2, (piece[0].Northing + piece[1].Northing) / 2, piece[1].Heading));
        pieces.Add(piece);
    }
}
