// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Track;

namespace AgOpenWeb.RemoteServer;

/// <summary>
/// Each line's zone on the map (fork only; Fork Extras › <i>A zone for each line</i>, <see cref="TrackZone"/>). The GPS
/// cycle already keeps the pass shown, the extra guidelines and the tram passes to the zone's passes across the line
/// (<c>GuidanceStep</c>); here they are cut to the zone's length, the line in use and its band too while AutoSteer is
/// off (the line AutoSteer follows is drawn whole, wherever the tractor is), and every line that can have a zone is
/// listed in the Scene's <see cref="SceneDto.TrackZones"/>: its zone for the line's menu, the outline and the line within
/// its zone, and for a line not in use its passes, drawn faintly. Built on the broadcaster's thread only, as every Scene.
/// </summary>
public sealed partial class SceneProjector
{
    /// <summary>The most passes of a line not in use drawn faintly in its zone; a zone with more shows its outline and
    /// its line only.</summary>
    internal const int MostFaintPasses = 120;

    private bool LineZonesOn => _config.ForkExtras.IsOn(ForkExtra.LineZones);

    // The pass width in use, as the GPS cycle counts the passes (GuidanceStep: 1 m under 0.1 m).
    private double PassWidthNow
    {
        get
        {
            double w = _config.ActualToolWidth - _config.Tool.Overlap;
            return double.IsFinite(w) && w >= 0.1 ? w : 1.0;
        }
    }

    // A zone's shape and what is drawn of it, made again only when the line's points or its zone change, and its passes
    // only when the pass width changes too: a curve's offsets are made once, not at every Scene.
    private sealed class ZoneDrawn(long pointsStamp, TrackZone zone, TrackZoneShape shape,
        IReadOnlyList<Vec2Dto> outline, IReadOnlyList<Vec2Dto> line)
    {
        public long PointsStamp { get; } = pointsStamp;
        public TrackZone Zone { get; } = zone;
        public TrackZoneShape Shape { get; } = shape;
        public IReadOnlyList<Vec2Dto> Outline { get; } = outline;
        public IReadOnlyList<Vec2Dto> Line { get; } = line;
        public double PassesWidth { get; set; } = double.NaN;
        public IReadOnlyList<IReadOnlyList<Vec2Dto>>? Passes { get; set; }
    }

    private readonly Dictionary<Track, ZoneDrawn> _zonesDrawn = new(ReferenceEqualityComparer.Instance);

    private static long PointsStamp(Vec3[] points)
    {
        long h = points.Length;
        foreach (var p in points)
        {
            h = (h * 1099511628211L) ^ BitConverter.DoubleToInt64Bits(p.Easting);
            h = (h * 1099511628211L) ^ BitConverter.DoubleToInt64Bits(p.Northing);
        }
        return h;
    }

    private ZoneDrawn DrawnZoneOf(Track track, TrackZone zone, Vec3[] points)
    {
        long stamp = PointsStamp(points);
        if (_zonesDrawn.TryGetValue(track, out var drawn) && drawn.PointsStamp == stamp && drawn.Zone == zone)
            return drawn;
        var shape = new TrackZoneShape(points, zone);
        drawn = new ZoneDrawn(stamp, zone, shape,
            shape.Outline().Select(p => new Vec2Dto(p.Easting, p.Northing)).ToList(), Dto(shape.Offset(0)));
        _zonesDrawn[track] = drawn;
        return drawn;
    }

    private static IReadOnlyList<Vec2Dto> Dto(IReadOnlyList<Vec3> line) => line.Select(p => new Vec2Dto(p.Easting, p.Northing)).ToList();

    // A line not in use: its passes in the zone, in the pass width in use, each the zone's length (none past
    // MostFaintPasses).
    private static IReadOnlyList<IReadOnlyList<Vec2Dto>> FaintPasses(ZoneDrawn drawn, double width)
    {
        if (drawn.Passes != null && drawn.PassesWidth == width) return drawn.Passes;
        var (first, last) = drawn.Zone.Passes(width);
        var passes = new List<IReadOnlyList<Vec2Dto>>();
        if ((long)last - first + 1 <= MostFaintPasses)
            for (int pass = first; pass <= last; pass++)
                passes.Add(Dto(drawn.Shape.Offset(width * pass + width / 2)));
        drawn.Passes = passes;
        drawn.PassesWidth = width;
        return passes;
    }

    /// <summary>The zone of the line the GPS cycle steers by, or null: none set, the extra off, no line.</summary>
    private TrackZoneShape? ZoneOfTheLineInUse()
    {
        if (!LineZonesOn) return null;
        var track = _state.Guidance.ActiveTrack;
        var zone = TrackZone.Of(track, on: true);
        if (track == null || zone == null) return null;
        var points = track.Points.ToArray();
        return points.Length >= 2 ? DrawnZoneOf(track, zone, points).Shape : null;
    }

    // Lines of the line in use cut to its zone's length: each piece a line of its own.
    private static List<IReadOnlyList<Vec2Dto>> CutToZone(TrackZoneShape zone, IEnumerable<IReadOnlyList<Vec3>> lines)
    {
        var cut = new List<IReadOnlyList<Vec2Dto>>();
        foreach (var line in lines)
            foreach (var piece in zone.ClipAlong(line))
                cut.Add(Dto(piece));
        return cut;
    }

    // The line in use (or its band) cut to its zone's length: its longest piece, or none when no piece is in the zone.
    private static IReadOnlyList<Vec2Dto>? LongestPieceInZone(TrackZoneShape zone, IReadOnlyList<Vec3> line)
    {
        List<Vec3>? best = null;
        double bestLength = -1;
        foreach (var piece in zone.ClipAlong(line))
        {
            double length = 0;
            for (int i = 1; i < piece.Count; i++)
                length += GeometryMath.Distance(piece[i - 1].Easting, piece[i - 1].Northing, piece[i].Easting, piece[i].Northing);
            if (length > bestLength) { bestLength = length; best = piece; }
        }
        return best == null ? null : Dto(best);
    }

    /// <summary>Every line that can have a zone, with its zone, while the extra is on; null with it off. A hidden line
    /// not in use keeps its zone for its menu and has nothing drawn.</summary>
    private List<TrackZoneDto>? BuildTrackZones(Track[] tracks)
    {
        if (!LineZonesOn)
        {
            _zonesDrawn.Clear();
            return null;
        }
        double width = PassWidthNow;
        var zones = new List<TrackZoneDto>();
        var kept = new HashSet<Track>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            if (!TrackZone.CanHave(track)) continue;
            var zone = TrackZone.Of(track, on: true);
            var points = zone == null ? null : track.Points.ToArray();
            if (zone == null || points == null || points.Length < 2)
            {
                zones.Add(new TrackZoneDto(i, false, track.IsActive, 0, 0, TrackZone.DefaultPastEndsM, width, width, null, null, null));
                continue;
            }
            var drawn = DrawnZoneOf(track, zone, points);
            kept.Add(track);
            bool shown = track.IsActive || (track.IsVisible && !track.LeftOut);
            zones.Add(new TrackZoneDto(i, true, track.IsActive, zone.PassesLeft, zone.PassesRight, zone.PastEndsM,
                zone.PassWidthM, width,
                shown ? drawn.Outline : null,
                shown ? drawn.Line : null,
                shown && !track.IsActive ? FaintPasses(drawn, width) : null));
        }
        // The line steered by is kept too: it may be another object than the list's for a moment.
        if (_state.Guidance.ActiveTrack is { } inUse) kept.Add(inUse);
        foreach (var gone in _zonesDrawn.Keys.Where(t => !kept.Contains(t)).ToList()) _zonesDrawn.Remove(gone);
        return zones;
    }

    /// <summary>What the zones drawn depend on, for the Scene's fingerprint: each line's zone, the pass width, AutoSteer
    /// (the line in use is cut to its zone only with it off) and the line steered by.</summary>
    private long FoldLineZones(long h)
    {
        if (!LineZonesOn) return h;
        h = h * 31 + 7;
        bool any = false;
        foreach (var track in _state.Field.Tracks.ToArray())
        {
            var zone = track.Zone;
            h = h * 31 + (zone?.GetHashCode() ?? 0);
            any |= zone != null;
        }
        if (!any) return h;
        h = h * 31 + (long)Math.Round(PassWidthNow * 1000);
        h = h * 31 + (_state.Operation.IsAutoSteerEngaged ? 1 : 0);
        var steered = _state.Guidance.ActiveTrack;
        h = h * 31 + (steered is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(steered));
        h = h * 31 + (steered?.Zone?.GetHashCode() ?? 0);
        return h;
    }
}
