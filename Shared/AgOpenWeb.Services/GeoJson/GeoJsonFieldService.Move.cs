// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.GeoJson;
using AgOpenWeb.Models.Track;
using AgOpenWeb.Services.Headland;
using AgOpenWeb.Services.Storage;

namespace AgOpenWeb.Services.GeoJson;

/// <summary>
/// Moving a field's drawing (fork only). A field drawn on an aerial photo is often a metre or
/// two off the ground the GPS sees, the same way over the whole field. Moving it puts what was
/// drawn where it really is, and keeps everything the GPS recorded where it was recorded.
/// </summary>
public partial class GeoJsonFieldService
{
    /// <summary>How many of each part <see cref="MoveField"/> moved.</summary>
    public readonly record struct FieldMoveResult(int Boundaries, int Obstacles, int HeadlandParts, int Tracks, bool Photo);

    /// <summary>
    /// Move everything drawn in the field in <paramref name="fieldDirectory"/> by
    /// (<paramref name="dEasting"/>, <paramref name="dNorthing"/>) metres on the field's plane:
    /// the outer boundary, every obstacle (a round one's centre too), the headland polygon, the
    /// headland lines and segments, the background photo and, with <paramref name="moveTracks"/>,
    /// the tracks (not recorded paths or contours). Flags, recorded paths, contours, coverage and
    /// elevation were put there by the GPS and stay. The origin never changes (coverage tiles
    /// are anchored to it). All or nothing: each file is written aside first and put in place
    /// last (<see cref="PutInPlace"/>), so a move that fails leaves the field as it was.
    /// </summary>
    public static FieldMoveResult MoveField(string fieldDirectory, double dEasting, double dNorthing, bool moveTracks)
    {
        if (!double.IsFinite(dEasting) || !double.IsFinite(dNorthing))
            throw new ArgumentException("The move must be a number of metres");

        var path = Path.Combine(fieldDirectory, FileName);
        int boundaries = 0, obstacles = 0, headland = 0, tracks = 0;
        bool photo = false;
        var files = new List<(string Path, string Text)>(3);
        lock (FileLock)
        {
            FinishMove(fieldDirectory); // one cut short before, should the field not have been opened since
            var fc = ReadCollection(path);
            if (FormatVersionOf(fc) > CurrentFormatVersion) throw new IOException("the field was written by a newer version of the app");
            var geo = ProjectionOf(fc);
            double[] Move(double[] c) => MovedCoordinate(geo, c, dEasting, dNorthing);

            foreach (var f in fc.Features)
            {
                switch (GetStringProp(f, FieldPropertyKeys.Role))
                {
                    case FeatureRoles.OuterBoundary:
                        if (MovePolygon(f, Move)) boundaries++;
                        break;
                    case FeatureRoles.InnerBoundary:
                        if (MovePolygon(f, Move)) obstacles++;
                        MovePlace(f, FieldPropertyKeys.CircleCenter, Move);
                        break;
                    case FeatureRoles.Headland:
                        if (MovePolygon(f, Move)) headland++;
                        break;
                    case FeatureRoles.HeadlandLine:
                        if (MoveLine(f, Move)) headland++;
                        break;
                    case FeatureRoles.Track:
                        var type = (TrackType)GetIntProp(f, FieldPropertyKeys.TrackType);
                        if (moveTracks && type is not (TrackType.RecordedPath or TrackType.Contour) && MoveLine(f, Move))
                        {
                            tracks++;
                            MovePlace(f, FieldPropertyKeys.PlacedA, Move); // its letters go with it
                            MovePlace(f, FieldPropertyKeys.PlacedB, Move);
                        }
                        break;
                    case FeatureRoles.BackgroundImage:
                        photo = MoveBackground(f, Move) || photo;
                        break;
                }
            }
            files.Add((path, JsonSerializer.Serialize(fc, SerializerOptions)));

            // The Field Builder's headland segments keep their own copy of the boundary stretch
            // they were built from and of their offset line, in plane metres.
            var segments = HeadlandSegmentFileService.Look(fieldDirectory);
            if (segments.Count > 0)
            {
                foreach (var s in segments)
                {
                    s.BoundaryPoints = s.BoundaryPoints.Select(p => new Vec3(p.Easting + dEasting, p.Northing + dNorthing, p.Heading)).ToList();
                    s.OffsetPoints = s.OffsetPoints.Select(p => new Vec3(p.Easting + dEasting, p.Northing + dNorthing, p.Heading)).ToList();
                }
                files.Add((Path.Combine(fieldDirectory, HeadlandSegmentFileService.FileName), HeadlandSegmentFileService.Serialize(segments)));
            }
            // And each implement's own copy of them (fork only).
            if (PerImplementFile.Exists(fieldDirectory) && PerImplementFile.Load(fieldDirectory) is null)
                throw new IOException($"{PerImplementFile.FileName} does not read: the headlands in it could not be moved");
            if (PerImplementFile.MovedText(fieldDirectory, dEasting, dNorthing) is { } perImplement)
                files.Add((Path.Combine(fieldDirectory, PerImplementFile.FileName), perImplement));
            PutInPlace(files);
        }
        return new FieldMoveResult(boundaries, obstacles, headland, tracks, photo);
    }

    /// <summary>
    /// The files of a move put in place together: each written beside its own first (<c>.moving</c>), then put in its
    /// place, the one before kept (<c>.before-move</c>) until all are; when one can't be, those already put in place
    /// are put back, so the field is as it was and the error goes on to the caller. The boundary moved and its headland
    /// segments not, or the other way round, drew the field's headland off its boundary (Sourcery on fork #192).
    /// </summary>
    /// <param name="replace">A test's own way of putting one in place; null for the real one.</param>
    internal static void PutInPlace(IReadOnlyList<(string Path, string Text)> files, Action<string, string, string>? replace = null)
    {
        replace ??= AtomicJsonFile.ReplaceKeeping;
        // A copy an earlier move could not delete is not this one's: put back by FinishMove it took one file to where it
        // was before both moves. One that still can't be deleted: no move.
        foreach (var f in files) File.Delete(f.Path + BeforeMoveSuffix);
        var placed = new List<string>(files.Count);
        try
        {
            foreach (var f in files) AtomicJsonFile.WriteScratch(f.Path + MovingSuffix, f.Text);
            foreach (var f in files)
            {
                replace(f.Path + MovingSuffix, f.Path, f.Path + BeforeMoveSuffix);
                placed.Add(f.Path);
            }
        }
        catch
        {
            bool back = true;
            // The one refused too, when it is gone from its place: Windows can move it aside and then not put the new one
            // there (ERROR_UNABLE_TO_MOVE_REPLACEMENT_2), and its copy was then deleted as a made move's.
            placed.AddRange(files.Select(f => f.Path).Where(p => !File.Exists(p) && File.Exists(p + BeforeMoveSuffix) && !placed.Contains(p)).ToList());
            foreach (var p in placed)
                try { AtomicJsonFile.MoveIntoPlace(p + BeforeMoveSuffix, p); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { back = false; }
            // One that could not go back: what still waits stays, and FinishMove puts them back as the field opens.
            if (back) foreach (var f in files) TryDelete(f.Path + MovingSuffix);
            throw;
        }
        foreach (var p in placed) MoveMade(p);
    }

    // The copy of the save before is where the field was before the move, and goes with it.
    private static void MoveMade(string path)
    {
        TryDelete(path + AtomicJsonFile.BackupSuffix);
        TryDelete(path + BeforeMoveSuffix);
    }

    /// <summary>
    /// A move the power cut short, looked for as the field opens: with a file still waiting to be put in place
    /// (<c>.moving</c>) those already put in place go back, else the move was made and only its leftovers go. Left so,
    /// the boundary was moved and its headland not.
    /// </summary>
    internal static void FinishMove(string fieldDirectory)
    {
        var files = new[] { FileName, HeadlandSegmentFileService.FileName, PerImplementFile.FileName }
            .Select(n => Path.Combine(fieldDirectory, n)).ToList();
        lock (FileLock)
        {
            var before = files.Where(p => File.Exists(p + BeforeMoveSuffix)).ToList();
            var waiting = files.Where(p => File.Exists(p + MovingSuffix)).ToList();
            if (waiting.Count == 0) foreach (var p in before) MoveMade(p);
            else
            {
                foreach (var p in before) AtomicJsonFile.MoveIntoPlace(p + BeforeMoveSuffix, p);
                foreach (var p in waiting) TryDelete(p + MovingSuffix);
            }
        }
    }

    internal const string MovingSuffix = ".moving", BeforeMoveSuffix = ".before-move";

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // [lon, lat, rest...] moved on the plane; the rest (a heading) is kept as it is.
    private static double[] MovedCoordinate(Projection geo, double[] c, double dEasting, double dNorthing)
    {
        var local = geo.ToLocal(c[1], c[0]);
        var (lat, lon) = geo.ToWgs84(new Vec2(local.Easting + dEasting, local.Northing + dNorthing));
        var moved = (double[])c.Clone();
        moved[0] = lon;
        moved[1] = lat;
        return moved;
    }

    private static bool MovePolygon(GeoJsonFeature f, Func<double[], double[]> move)
    {
        if (f.Geometry.Coordinates is not JsonElement je || je.ValueKind != JsonValueKind.Array) return false;
        var rings = je.EnumerateArray().Select(r => ParseCoordArray(r).Select(move).ToArray()).ToArray();
        if (rings.Length == 0) return false;
        f.Geometry.Coordinates = rings;
        return true;
    }

    private static bool MoveLine(GeoJsonFeature f, Func<double[], double[]> move)
    {
        if (ReadLineStringCoords(f.Geometry) is not { Count: > 0 } coords) return false;
        f.Geometry.Coordinates = coords.Select(move).ToArray();
        return true;
    }

    // A property that is one place, [lon, lat]: a round obstacle's centre, where a line's A or B was put.
    private static void MovePlace(GeoJsonFeature f, string key, Func<double[], double[]> move)
    {
        if (!f.Properties.TryGetValue(key, out var val)
            || val is not JsonElement je || je.ValueKind != JsonValueKind.Array || je.GetArrayLength() < 2
            || je[0].ValueKind != JsonValueKind.Number || je[1].ValueKind != JsonValueKind.Number)
            return;
        f.Properties[key] = move(new[] { je[0].GetDouble(), je[1].GetDouble() });
    }

    // The photo's corners, and its Web-Mercator bounds by as much as its corners moved in them.
    private static bool MoveBackground(GeoJsonFeature f, Func<double[], double[]> move)
    {
        if (ReadPolygonRing(f.Geometry, 0) is not { Count: >= 4 } ring) return false;
        double n = ring.Max(c => c[1]), w = ring.Min(c => c[0]), s = ring.Min(c => c[1]), e = ring.Max(c => c[0]);
        var nw = move(new[] { w, n });
        var se = move(new[] { e, s });
        f.Geometry.Coordinates = new[] { new[] { new[] { nw[0], nw[1] }, new[] { se[0], nw[1] }, new[] { se[0], se[1] }, new[] { nw[0], se[1] }, new[] { nw[0], nw[1] } } };
        if (HasProp(f, FieldPropertyKeys.MercatorMinX))
        {
            Shift(FieldPropertyKeys.MercatorMinX, MercatorX(nw[0]) - MercatorX(w));
            Shift(FieldPropertyKeys.MercatorMaxX, MercatorX(se[0]) - MercatorX(e));
            Shift(FieldPropertyKeys.MercatorMaxY, MercatorY(nw[1]) - MercatorY(n));
            Shift(FieldPropertyKeys.MercatorMinY, MercatorY(se[1]) - MercatorY(s));
        }
        return true;

        void Shift(string key, double by) => f.Properties[key] = GetDoubleProp(f, key) + by;
    }

    private const double MercatorRadius = 6378137.0; // EPSG:3857
    private static double MercatorX(double lon) => MercatorRadius * lon * Math.PI / 180.0;
    private static double MercatorY(double lat) => MercatorRadius * Math.Log(Math.Tan(Math.PI / 4 + lat * Math.PI / 360.0));
}
