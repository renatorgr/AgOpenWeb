// AgOpenWeb
// Copyright (C) 2024-2025 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Track;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.Services.Track;

/// <summary>
/// Finds the closest guidance track to the vehicle position.
/// Matches legacy AgOpenGPS CTrack.FindClosestRefTrack() behavior.
/// </summary>
public static class AutoTrackSelectionService
{
    private const double MAX_HEADING_DIFF = 1.0; // ~57 degrees in radians
    private const double MIN_HEADING_DIFF = 2.14; // ~123 degrees (allows opposite direction)

    /// <summary>
    /// Find the closest visible, heading-aligned track to the vehicle.
    /// </summary>
    /// <param name="tracks">Available tracks</param>
    /// <param name="position">Vehicle position (easting, northing)</param>
    /// <param name="headingRadians">Vehicle heading in radians</param>
    /// <param name="zonesOn">Each line's zone counts (fork only; Fork Extras › <i>A zone for each line</i>,
    /// <see cref="TrackZone"/>): a line whose zone holds the vehicle comes first, the nearer line where two zones
    /// overlap; held by a zone whose line is not aligned, the vehicle keeps the line it has (null). In no zone, a line
    /// with a zone is as far as the vehicle is from its zone, the others as before.</param>
    /// <returns>The closest track, or null if none is aligned</returns>
    public static TrackModel? FindClosestTrack(
        IReadOnlyList<TrackModel> tracks,
        Vec2 position,
        double headingRadians,
        bool zonesOn = false)
    {
        if (tracks.Count == 0) return null;

        TrackModel? closest = null;
        double minDistance = double.MaxValue;
        TrackModel? inZone = null;
        double inZoneDistance = double.MaxValue;
        bool heldByAZone = false;

        for (int i = 0; i < tracks.Count; i++)
        {
            var track = tracks[i];
            if (!track.IsVisible || !track.IsGuidanceTrack || track.Points.Count < 2)
                continue;

            var zone = zonesOn ? TrackZone.Of(track, on: true) : null;
            var shape = zone == null ? null : new TrackZoneShape(track.Points, zone);
            bool holds = shape != null && shape.Contains(position.Easting, position.Northing);
            heldByAZone |= holds;

            // Heading alignment check for AB lines (curves skip this)
            if (track.IsABLine)
            {
                double trackHeading = Math.Atan2(
                    track.Points[1].Easting - track.Points[0].Easting,
                    track.Points[1].Northing - track.Points[0].Northing);

                double diff = Math.Abs(headingRadians - trackHeading);
                // Normalize to [0, PI]
                while (diff > Math.PI) diff -= Math.PI * 2;
                diff = Math.Abs(diff);

                // Must be within ~57 degrees or within ~57 degrees of opposite
                if (diff > MAX_HEADING_DIFF && diff < MIN_HEADING_DIFF)
                    continue;
            }

            double toLine = CalculateDistanceToTrack(track, position);
            if (holds && toLine < inZoneDistance)
            {
                inZoneDistance = toLine;
                inZone = track;
            }
            double distance = shape == null ? toLine : shape.DistanceOutside(position.Easting, position.Northing);
            if (distance < minDistance)
            {
                minDistance = distance;
                closest = track;
            }
        }

        if (heldByAZone) return inZone;
        return closest;
    }

    /// <summary>
    /// Calculate perpendicular distance from position to track.
    /// AB lines: distance to infinite line through A and B.
    /// Curves: minimum distance to any segment.
    /// </summary>
    private static double CalculateDistanceToTrack(TrackModel track, Vec2 position)
    {
        if (track.IsABLine && track.Points.Count == 2)
        {
            return PerpendicularDistanceToLine(
                position,
                track.Points[0].Easting, track.Points[0].Northing,
                track.Points[1].Easting, track.Points[1].Northing);
        }

        // Curve: find minimum distance to any segment
        double minDist = double.MaxValue;
        for (int i = 0; i < track.Points.Count - 1; i++)
        {
            double dist = DistanceToSegment(
                position,
                track.Points[i].Easting, track.Points[i].Northing,
                track.Points[i + 1].Easting, track.Points[i + 1].Northing);
            if (dist < minDist) minDist = dist;
        }
        return minDist;
    }

    private static double PerpendicularDistanceToLine(
        Vec2 point, double ax, double ay, double bx, double by)
    {
        double dx = bx - ax;
        double dy = by - ay;
        double lenSq = dx * dx + dy * dy;
        if (lenSq < 1e-10) return GeometryMath.Distance(point, new Vec2(ax, ay));

        // Perpendicular distance to infinite line
        return Math.Abs(dy * point.Easting - dx * point.Northing + bx * ay - by * ax) / Math.Sqrt(lenSq);
    }

    private static double DistanceToSegment(
        Vec2 point, double ax, double ay, double bx, double by)
    {
        double dx = bx - ax;
        double dy = by - ay;
        double lenSq = dx * dx + dy * dy;
        if (lenSq < 1e-10) return GeometryMath.Distance(point, new Vec2(ax, ay));

        double t = Math.Clamp(((point.Easting - ax) * dx + (point.Northing - ay) * dy) / lenSq, 0, 1);
        double closestX = ax + t * dx;
        double closestY = ay + t * dy;
        double ddx = point.Easting - closestX;
        double ddy = point.Northing - closestY;
        return Math.Sqrt(ddx * ddx + ddy * ddy);
    }
}
