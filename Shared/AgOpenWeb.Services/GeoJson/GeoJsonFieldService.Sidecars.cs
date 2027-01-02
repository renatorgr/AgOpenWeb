// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AgOpenWeb.Services.Storage;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.GeoJson;
using AgOpenWeb.Models.Track;

namespace AgOpenWeb.Services.GeoJson;

/// <summary>
/// A field's recorded data that grows as it's worked, kept in GeoJSON files next to
/// field.geojson so appending to them never rewrites the field: contour strips
/// (contours.geojson) and recorded paths (recorded-paths.geojson). Coordinates are WGS84,
/// converted with the field's origin from field.geojson.
/// </summary>
public partial class GeoJsonFieldService
{
    public const string ContoursFileName = "contours.geojson";
    public const string RecordedPathsFileName = "recorded-paths.geojson";

    // The file, or the copy of the save before with the new file still beside it: Windows replaces a file in two steps, and
    // cut off between them (the power) those two are all there is. Read as none, the next path or strip saved was the only
    // one left. The copy by itself is of paths or strips deleted on a build before 2027, which left it: none.
    private static bool IsThere(string path) => File.Exists(path)
        || (File.Exists(path + AtomicJsonFile.BackupSuffix) && File.Exists(path + AtomicJsonFile.TempSuffix));

    // What the file has, or its copy where that is all there is; nothing when that copy does not read. One another program
    // holds is refused, as a held file is (an IOException): taken for nothing, the next save went over what it has.
    private static GeoJsonFeatureCollection ReadSidecar(string path, bool restore = true)
    {
        if (File.Exists(path)) return ReadCollection(path, restore);
        lock (FileLock)
        {
            try { Parse(path, AtomicJsonFile.ReadAllText(path + AtomicJsonFile.BackupSuffix)); }
            catch (Exception ex) when (IsDamage(ex)) { return new(); }
            return ReadCollection(path, restore);
        }
    }

    // ---------- contours ----------

    /// <summary>The field's contour strips (empty when it has none).</summary>
    public static List<List<Vec3>> LoadContours(string fieldDirectory)
    {
        var path = Path.Combine(fieldDirectory, ContoursFileName);
        if (!IsThere(path))
            return new();
        var geo = ProjectionOfField(fieldDirectory);
        GeoJsonFeatureCollection contours;
        lock (FileLock) // strips are appended in place, off the host loop: never read half of them
            contours = ReadContours(path);
        return contours.Features
            .Where(f => GetStringProp(f, FieldPropertyKeys.Role) == FeatureRoles.Contour)
            .Select(f => ReadLineStringCoords(f.Geometry))
            .Where(c => c is { Count: > 0 })
            .Select(c => geo.FromGeoJsonCoordinatesVec3(c!))
            .ToList();
    }

    /// <summary>
    /// Add finished contour strips (as AgOpenGPS appends them as they finish). Called on the
    /// host loop at every headland, so it writes only the new strips: the file grows for
    /// seasons, and reading and rewriting all of it each time held a slow tablet's loop
    /// longer every pass.
    /// </summary>
    public static void AppendContours(string fieldDirectory, IEnumerable<IReadOnlyList<Vec3>> strips)
    {
        var list = strips.Where(s => s.Count > 0).ToList();
        if (list.Count == 0)
            return;
        var path = Path.Combine(fieldDirectory, ContoursFileName);
        var geo = CachedProjectionOfField(fieldDirectory);
        var features = list.Select(strip => new GeoJsonFeature
        {
            Geometry = new GeoJsonGeometry
            {
                Type = GeoJsonTypes.LineString,
                Coordinates = geo.ToGeoJsonCoordinates(strip).Select(c => (object)c).ToArray(),
            },
            Properties = new Dictionary<string, object?> { [FieldPropertyKeys.Role] = FeatureRoles.Contour },
        }).ToList();
        lock (FileLock)
            AppendFeatures(path, features);
    }

    /// <summary>
    /// Add features to a FeatureCollection file by writing them in place of its closing
    /// <c>]}</c>, as AgOpenGPS appends to Contour.txt: the cost is the new features, not the
    /// file. A missing file is created; one that doesn't end as <see cref="Write"/> leaves it
    /// is read and rewritten whole.
    /// </summary>
    internal static void AppendFeatures(string path, List<GeoJsonFeature> features)
    {
        if (File.Exists(path))
        {
            using var fs = AtomicJsonFile.OpenToWrite(path);
            if (FindFeaturesEnd(fs) is var (close, empty))
            {
                var sb = new System.Text.StringBuilder();
                foreach (var f in features)
                {
                    sb.Append(empty && sb.Length == 0 ? "\n" : ",\n");
                    sb.Append(JsonSerializer.Serialize(f, SerializerOptions));
                }
                sb.Append("\n]\n}");
                var bytes = System.Text.Encoding.UTF8.GetBytes(sb.ToString());
                AddAt(fs, close, bytes);
                return;
            }
        }
        var fc = new GeoJsonFeatureCollection();
        if (!File.Exists(path))
        {
            if (IsThere(path)) fc = ReadContours(path);
        }
        else
        {
            // Damaged at its end (a power cut as strips were added): kept beside, and the new ones go on from what reads.
            try { fc = Parse(path, AtomicJsonFile.ReadAllText(path)); }
            catch (Exception ex) when (IsDamage(ex))
            {
                File.Copy(path, AtomicJsonFile.DamagedName(path), overwrite: true);
                try { fc = ReadContours(path); }
                catch (Exception none) when (IsDamage(none)) { }
            }
        }
        fc.Features.AddRange(features);
        Write(path, fc);
    }

    // Written over the file's closing "]}", whole or not at all: a disk that fills up part way left the first of the new
    // strips in the file, and the next save, which has them all again, added them a second time.
    internal static void AddAt(Stream file, long close, byte[] bytes)
    {
        var end = new byte[file.Length - close];
        file.Position = close;
        file.ReadExactly(end);
        try
        {
            file.Position = close;
            file.Write(bytes);
            file.SetLength(close + bytes.Length);
        }
        catch
        {
            try
            {
                file.SetLength(close + end.Length);
                file.Position = close;
                file.Write(end);
            }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException) { } // (read up to its last whole strip)
            throw;
        }
    }

    // The strips of a file cut short as some were added (the power off at a headland): all up to the last whole one. They
    // are added over the file's closing "]}", so the whole file did not read and every strip of it was gone. Read from
    // its copy only when not one is whole: the copy is from before the first strips were added.
    private static GeoJsonFeatureCollection ReadContours(string path)
    {
        if (!File.Exists(path)) return ReadSidecar(path, restore: false);
        var text = AtomicJsonFile.ReadAllText(path);
        try { return Parse(path, text); }
        catch (Exception ex) when (IsDamage(ex))
        {
            // A feature has a few braces of its own, so the last whole one is found in a few looks.
            int end = text.Length;
            for (int looks = 0; looks < 12 && end > 0 && (end = text.LastIndexOf('}', end - 1)) > 0; looks++)
                try { return Parse(path, text[..(end + 1)] + "\n]\n}"); }
                catch (Exception cut) when (IsDamage(cut)) { }
            return ReadCollection(path, restore: false);
        }
    }

    /// <summary>
    /// Where the file's closing <c>]</c> of "features" is, read from its last bytes, and whether
    /// the array is empty; null unless the file ends <c>] }</c> (features is the collection's
    /// last property) with a feature's <c>}</c> or the array's <c>[</c> before it.
    /// </summary>
    private static (long Close, bool Empty)? FindFeaturesEnd(FileStream fs)
    {
        int n = (int)Math.Min(fs.Length, 256);
        if (n == 0) return null;
        var tail = new byte[n];
        fs.Position = fs.Length - n;
        fs.ReadExactly(tail);
        int i = n - 1;
        static bool Ws(byte b) => b is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t';
        while (i >= 0 && Ws(tail[i])) i--;
        if (i < 0 || tail[i] != (byte)'}') return null;
        i--;
        while (i >= 0 && Ws(tail[i])) i--;
        if (i < 0 || tail[i] != (byte)']') return null;
        int close = i;
        i--;
        while (i >= 0 && Ws(tail[i])) i--;
        if (i < 0 || tail[i] is not ((byte)'}' or (byte)'[')) return null;
        return (fs.Length - n + close, tail[i] == (byte)'[');
    }

    public static void DeleteContours(string fieldDirectory)
    {
        lock (FileLock)
        {
            // with its copy: left, it was read for the next file of this name when that one was damaged
            AtomicJsonFile.DeleteWithCopy(Path.Combine(fieldDirectory, ContoursFileName));
        }
    }

    // ---------- recorded paths ----------
    // One feature per path: the one in use (current: true, what playback follows) and the
    // named ones saved alongside it. Per-point speed and section-master auto state ride in
    // properties, one entry per vertex.

    /// <summary>The recorded path in use, or null.</summary>
    public static List<RecPathPoint>? LoadCurrentRecordedPath(string fieldDirectory) =>
        ReadRecordedPath(fieldDirectory, f => GetBoolProp(f, FieldPropertyKeys.Current));

    public static void SaveCurrentRecordedPath(string fieldDirectory, IReadOnlyList<RecPathPoint> points) =>
        ReplaceRecordedPath(fieldDirectory, f => GetBoolProp(f, FieldPropertyKeys.Current), "", true, points);

    public static void DeleteCurrentRecordedPath(string fieldDirectory) =>
        ReplaceRecordedPath(fieldDirectory, f => GetBoolProp(f, FieldPropertyKeys.Current), "", true, null);

    /// <summary>Names of the saved recorded paths, sorted.</summary>
    public static List<string> ListRecordedPaths(string fieldDirectory)
    {
        var path = Path.Combine(fieldDirectory, RecordedPathsFileName);
        if (!IsThere(path))
            return new();
        // The web projector asks every broadcast tick: re-read only when the file changes.
        var stamp = File.GetLastWriteTimeUtc(path);
        lock (RecordedPathNamesCache)
        {
            if (RecordedPathNamesCache.TryGetValue(path, out var cached) && cached.Stamp == stamp)
                return cached.Names.ToList();
        }
        // Never thrown to who asks: the broadcast that did was dropped whole at every tick, the tractor's place, the dialogs
        // and the sections with it, for as long as the field was open.
        List<string> names = new();
        try
        {
            names = ReadSidecar(path).Features
                .Where(f => GetStringProp(f, FieldPropertyKeys.Role) == FeatureRoles.RecordedPath && !GetBoolProp(f, FieldPropertyKeys.Current))
                .Select(f => GetStringProp(f, FieldPropertyKeys.Name) ?? "")
                .Where(n => n.Length > 0)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex) when (IsDamage(ex)) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) // held: the ones told before, asked again
        {
            lock (RecordedPathNamesCache)
                return RecordedPathNamesCache.TryGetValue(path, out var before) ? before.Names.ToList() : names;
        }
        lock (RecordedPathNamesCache)
            RecordedPathNamesCache[path] = (stamp, names);
        return names.ToList();
    }

    private static readonly Dictionary<string, (DateTime Stamp, List<string> Names)> RecordedPathNamesCache = new();

    public static List<RecPathPoint>? LoadRecordedPath(string fieldDirectory, string name) =>
        ReadRecordedPath(fieldDirectory, f => !GetBoolProp(f, FieldPropertyKeys.Current) && GetStringProp(f, FieldPropertyKeys.Name) == name);

    public static void SaveRecordedPath(string fieldDirectory, string name, IReadOnlyList<RecPathPoint> points) =>
        ReplaceRecordedPath(fieldDirectory,
            f => !GetBoolProp(f, FieldPropertyKeys.Current) && GetStringProp(f, FieldPropertyKeys.Name) == name, name, false, points);

    /// <summary>Remove a saved recorded path. False if there was none by that name.</summary>
    public static bool DeleteRecordedPath(string fieldDirectory, string name)
    {
        if (LoadRecordedPath(fieldDirectory, name) == null)
            return false;
        ReplaceRecordedPath(fieldDirectory,
            f => !GetBoolProp(f, FieldPropertyKeys.Current) && GetStringProp(f, FieldPropertyKeys.Name) == name, name, false, null);
        return true;
    }

    private static List<RecPathPoint>? ReadRecordedPath(string fieldDirectory, Func<GeoJsonFeature, bool> match)
    {
        var path = Path.Combine(fieldDirectory, RecordedPathsFileName);
        if (!IsThere(path))
            return null;
        var feature = ReadSidecar(path).Features
            .FirstOrDefault(f => GetStringProp(f, FieldPropertyKeys.Role) == FeatureRoles.RecordedPath && match(f));
        var coords = feature == null ? null : ReadLineStringCoords(feature.Geometry);
        if (feature == null || coords == null)
            return null;
        var geo = ProjectionOfField(fieldDirectory);
        var speeds = ReadNumberArray(feature, FieldPropertyKeys.Speeds);
        var auto = ReadBoolArray(feature, FieldPropertyKeys.AutoSteer);
        var points = new List<RecPathPoint>(coords.Count);
        for (int i = 0; i < coords.Count; i++)
        {
            var local = geo.ToLocal(coords[i][1], coords[i][0]);
            points.Add(new RecPathPoint(local.Easting, local.Northing, coords[i].Length > 2 ? coords[i][2] : 0,
                i < speeds.Count ? speeds[i] : 0, i < auto.Count && auto[i]));
        }
        return points;
    }

    // Replace the matching feature with (name, current, points), or remove it when points is null.
    private static void ReplaceRecordedPath(string fieldDirectory, Func<GeoJsonFeature, bool> match,
        string name, bool current, IReadOnlyList<RecPathPoint>? points)
    {
        var path = Path.Combine(fieldDirectory, RecordedPathsFileName);
        var geo = points == null ? null : ProjectionOfField(fieldDirectory);
        lock (FileLock)
        {
            var fc = new GeoJsonFeatureCollection();
            try { if (IsThere(path)) fc = ReadSidecar(path); }
            catch (Exception ex) when (points != null && IsDamage(ex)) // kept beside: the path just recorded was not saved
            {
                File.Copy(path, AtomicJsonFile.DamagedName(path), overwrite: true);
            }
            fc.Features.RemoveAll(f => GetStringProp(f, FieldPropertyKeys.Role) == FeatureRoles.RecordedPath && match(f));
            if (points != null && geo != null)
            {
                var props = new Dictionary<string, object?>
                {
                    [FieldPropertyKeys.Role] = FeatureRoles.RecordedPath,
                    [FieldPropertyKeys.Speeds] = points.Select(p => p.Speed).ToArray(),
                    [FieldPropertyKeys.AutoSteer] = points.Select(p => p.AutoBtnState).ToArray(),
                };
                if (current) props[FieldPropertyKeys.Current] = true;
                else props[FieldPropertyKeys.Name] = name;
                fc.Features.Add(new GeoJsonFeature
                {
                    Geometry = new GeoJsonGeometry
                    {
                        Type = GeoJsonTypes.LineString,
                        Coordinates = geo.ToGeoJsonCoordinates(points.Select(p => new Vec3(p.Easting, p.Northing, p.Heading)).ToList())
                            .Select(c => (object)c).ToArray(),
                    },
                    Properties = props,
                });
            }
            if (fc.Features.Count == 0)
            {
                AtomicJsonFile.DeleteWithCopy(path); // the copy has the paths deleted before this one
            }
            else
                Write(path, fc);
        }
    }

    private static List<double> ReadNumberArray(GeoJsonFeature f, string key) =>
        f.Properties.TryGetValue(key, out var v) && v is JsonElement { ValueKind: JsonValueKind.Array } je
            ? je.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : 0).ToList()
            : new();

    private static List<bool> ReadBoolArray(GeoJsonFeature f, string key) =>
        f.Properties.TryGetValue(key, out var v) && v is JsonElement { ValueKind: JsonValueKind.Array } je
            ? je.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.True).ToList()
            : new();

    // The field's origin, from field.geojson's metadata.
    private static Projection ProjectionOfField(string fieldDirectory) =>
        ProjectionOf(ReadCollection(Path.Combine(fieldDirectory, FileName)));

    // The projection is the field's origin, which field.geojson keeps; read it again only when
    // that file changes, not on every contour strip.
    // orLast: the last one read, when the file can't be now (another program holds it): without one the save could not even be
    // queued, to be tried again.
    private static Projection CachedProjectionOfField(string fieldDirectory, bool orLast = false)
    {
        var path = Path.Combine(fieldDirectory, FileName);
        var stamp = File.GetLastWriteTimeUtc(path);
        bool known;
        (DateTime Stamp, Projection Projection) cached;
        lock (ProjectionCache) known = ProjectionCache.TryGetValue(path, out cached);
        if (known && cached.Stamp == stamp) return cached.Projection;
        Projection projection;
        try { projection = ProjectionOfField(fieldDirectory); }
        catch (Exception ex) when (orLast && known && (ex is IOException or UnauthorizedAccessException)) { return cached.Projection; }
        lock (ProjectionCache)
            ProjectionCache[path] = (stamp, projection);
        return projection;
    }

    private static readonly Dictionary<string, (DateTime Stamp, Projection Projection)> ProjectionCache = new();
}
