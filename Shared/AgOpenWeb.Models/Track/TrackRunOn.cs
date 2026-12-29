// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using AgOpenWeb.Models.Base;

namespace AgOpenWeb.Models.Track;

/// <summary>
/// How far a line was run on, straight, past the A and the B the operator put (metres along the line from its first point
/// and from its last; fork only). A line made in AgOpenWeb is run on past the fence at both ends, so that the U-turns find
/// where each pass leaves the field, and its first and last points are those of the run-on: the map's letters A and B
/// stood there, 20 to 180 m from where the operator had tapped, where AgOpenGPS keeps the two points picked beside the
/// curve (<c>CTrk.ptA</c>, <c>ptB</c>) and draws the letters on them. Only the letters read this: the line steered, its
/// passes and its U-turns are the points'. Kept in <c>field.geojson</c> with the line (<c>runOnA</c>, <c>runOnB</c>). A
/// line with none (saved before it, an import) has its letters at its first and last points.
/// </summary>
public sealed record TrackRunOn(double A, double B)
{
    /// <summary>The most metres kept for an end.</summary>
    public const double MostM = 10_000;

    // Two points this near are the same place: a line's points come back from the file to the millimetre.
    private const double SamePlaceM = 0.01;

    /// <summary>Whether it can be kept: 0 to <see cref="MostM"/> at each end, and more than nothing at one.</summary>
    public bool IsValid => A is >= 0 and <= MostM && B is >= 0 and <= MostM && A + B > 0;

    /// <summary>A line made from <paramref name="a"/> to <paramref name="b"/> and run on straight past them: from the
    /// line's own two ends as they are now. Null when neither end was run on.</summary>
    public static TrackRunOn? Between(IReadOnlyList<Vec3> points, Vec3 a, Vec3 b)
    {
        if (points.Count < 2) return null;
        var made = new TrackRunOn(GeometryMath.Distance(points[0], a), GeometryMath.Distance(points[^1], b));
        return made.IsValid && (made.A > SamePlaceM || made.B > SamePlaceM) ? made : null;
    }

    /// <summary>The same line driven the other way: A and B change places.</summary>
    public TrackRunOn Swapped() => new(B, A);

    /// <summary>The line made longer (+) or shorter (-) at one end by <paramref name="meters"/>: the letters stay where
    /// they are, or at the line's end once it is cut back past one.</summary>
    public TrackRunOn Moved(bool atStart, double meters) =>
        atStart ? this with { A = Math.Max(0, A + meters) } : this with { B = Math.Max(0, B + meters) };

    /// <summary>The line's points put by hand (the map's editor): an end whose last stretch was moved is where the operator
    /// put it, with no run-on; the other keeps its own.</summary>
    public TrackRunOn Reshaped(IReadOnlyList<Vec3> before, IReadOnlyList<Vec3> after)
    {
        if (before.Count < 2 || after.Count < 2) return new(0, 0);
        bool sameA = Same(before[0], after[0]) && Same(before[1], after[1]);
        bool sameB = Same(before[^1], after[^1]) && Same(before[^2], after[^2]);
        return new(sameA ? A : 0, sameB ? B : 0);
    }

    /// <summary>Where <paramref name="track"/>'s A and B were put: as far along it from its two ends as it was run on. Null
    /// with no run-on kept, on a closed line, or on one too short for it.</summary>
    public static (Vec2 A, Vec2 B)? Ends(Track track)
    {
        if (track.RunOn is not { IsValid: true } on || track.IsClosed || track.Points.Count < 2) return null;
        var points = track.Points;
        double length = 0;
        for (int i = 1; i < points.Count; i++) length += GeometryMath.Distance(points[i - 1], points[i]);
        if (!(on.A + on.B < length)) return null;
        return (Along(points, on.A), Along(points, length - on.B));
    }

    private static Vec2 Along(IReadOnlyList<Vec3> points, double metres)
    {
        for (int i = 1; i < points.Count; i++)
        {
            double step = GeometryMath.Distance(points[i - 1], points[i]);
            if (metres <= step && step > 0)
            {
                double f = metres / step;
                return new Vec2(points[i - 1].Easting + (points[i].Easting - points[i - 1].Easting) * f,
                    points[i - 1].Northing + (points[i].Northing - points[i - 1].Northing) * f);
            }
            metres -= step;
        }
        return new Vec2(points[^1].Easting, points[^1].Northing);
    }

    private static bool Same(Vec3 a, Vec3 b) => GeometryMath.Distance(a, b) <= SamePlaceM;
}
