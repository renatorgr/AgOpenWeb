// AgOpenWeb
// Copyright (C) 2024-2025 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Guidance;
using AgOpenWeb.Services.GeoJson;

namespace AgOpenWeb.Services;

/// <summary>
/// Implementation of field management service
/// Coordinates file I/O services to provide complete field management
/// </summary>
public class FieldService : IFieldService
{
    private readonly FieldPlaneFileService _fieldPlaneService;
    private readonly BoundaryFileService _boundaryService;
    private readonly Fields.FieldFileWriter _writer = new();

    public event EventHandler<Field?>? ActiveFieldChanged;
    public Field? ActiveField { get; private set; }

    public FieldService()
    {
        _fieldPlaneService = new FieldPlaneFileService();
        _boundaryService = new BoundaryFileService();
    }

    /// <summary>
    /// Get list of available field names in the Fields directory
    /// </summary>
    public void WriteInBackground(string? key, Action write) => _writer.Write(key, write);

    public bool FlushWrites(TimeSpan timeout)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew(); // one time for both waits
        return _writer.Flush(timeout) && (!WriteRefusedAgain(null) || _writer.Flush(timeout - waited.Elapsed));
    }

    public void WriteInBackground(GeoJsonFieldService.FieldWrite write, Action<Exception> failed) =>
        _writer.Write(write.Key, () => WriteNow(write, failed));

    private void WriteNow(GeoJsonFieldService.FieldWrite write, Action<Exception> failed)
    {
        try { write.Write(); Written(write.Key); }
        catch (Exception ex) { Refused(write, failed, ex); failed(ex); TellNotSaved(ex); }
    }

    // The flags, the headland line or the tracks the disk refused, the newest of each (its key), until one of them is
    // written: put in the queue again by a flush (a close, the app stopping) and by the field's whole save, which says so
    // when one is still refused. They were dropped, and the change was gone when the field was opened again. Forgotten as
    // another field, or none, is the open one (SetActiveField): the close has said what it could not save, and written later
    // it went over what had been written in that field since (tracks copied in, a headland line). Gate: the dictionary.
    private readonly Dictionary<string, (GeoJsonFieldService.FieldWrite Write, Action<Exception> Failed, Exception Why)> _refused = new();

    private void Written(string? key) { if (key != null) lock (_refused) _refused.Remove(key); }

    private void Refused(GeoJsonFieldService.FieldWrite write, Action<Exception> failed, Exception why)
    {
        if (write.Key == null) return; // given back by its owner
        lock (_refused)
        {
            if (why is not InvalidDataException) _refused[write.Key] = (write, failed, why);
            // not for the file as it is now, nor ever: refused before by the disk, it is not tried again
            else if (_refused.TryGetValue(write.Key, out var before) && ReferenceEquals(before.Write, write)) _refused.Remove(write.Key);
        }
    }

    /// <summary>Queue the refused saves again (one folder's, null for all); false when there is none.</summary>
    private bool WriteRefusedAgain(string? fieldDirectory)
    {
        // With no key, so it takes the place of no newer one waiting; and not written once it is no longer the one refused
        // (a newer one of its role written or refused meanwhile, the field closed or deleted).
        var again = RefusedOf(fieldDirectory);
        foreach (var r in again)
            _writer.Write(null, () =>
            {
                lock (_refused)
                    if (!_refused.TryGetValue(r.Write.Key!, out var now) || !ReferenceEquals(now.Write, r.Write)) return;
                WriteNow(r.Write, r.Failed);
            });
        return again.Count > 0;
    }

    private List<(GeoJsonFieldService.FieldWrite Write, Action<Exception> Failed, Exception Why)> RefusedOf(string? fieldDirectory)
    {
        lock (_refused)
            return _refused.Where(r => fieldDirectory == null // (a key is its file and "#" and its part: field.geojson, recorded-paths.geojson)
                    || Path.GetDirectoryName(r.Key) == Path.GetDirectoryName(Path.Combine(fieldDirectory, "field.geojson")))
                .Select(r => r.Value).ToList();
    }

    public event Action<string>? NotSaved;

    // One a minute: a disk that is full refuses every save. The writer's thread only.
    private long _toldNotSaved = -60_000;

    private void TellNotSaved(Exception ex)
    {
        if (Environment.TickCount64 - _toldNotSaved < 60_000) return;
        _toldNotSaved = Environment.TickCount64;
        NotSaved?.Invoke($"The field's last change was not saved: {ex.Message}. It is tried again with the next change and as the field closes");
    }

    // A field is read, saved whole or deleted only after the writes queued for it: else it is read without
    // them, or a queued write lands after the save or in a deleted folder (#1245). Nothing queued: no wait.
    // Still not written after 10 s (a disk that hangs): refused, to be tried again, never read or saved without them.
    private void Settle()
    {
        if (!_writer.Flush(SettleWait)) throw new IOException("the field's last saves are still being written, try again");
    }

    /// <summary>How long a read or a whole save waits for the saves queued before it. Shorter in a test.</summary>
    internal TimeSpan SettleWait { get; init; } = TimeSpan.FromSeconds(10);

    public List<string> GetAvailableFields(string fieldsRootDirectory)
    {
        if (!Directory.Exists(fieldsRootDirectory))
        {
            return new List<string>();
        }

        return Directory.GetDirectories(fieldsRootDirectory)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrEmpty(name))
            .Cast<string>()
            .OrderBy(name => name)
            .ToList();
    }

    // AgOpenGPS's field-definition files. A folder that has them is imported into field.geojson
    // once and they are deleted: one-way, AgOpenWeb never writes them back. Headland.Txt is
    // AgOpenGPS's headland polygon; Headlines.txt (the headland line) is imported with the
    // tracks and flags below.
    private static readonly string[] AgOpenGpsFieldFiles = { "Field.txt", "Boundary.txt", "Headland.Txt", "Headland.txt" };

    /// <summary>
    /// Load a complete field from field.geojson, first importing any AgOpenGPS files in the
    /// folder (field, boundary, headland, tracks, flags, headland lines) and deleting them. Throws <see cref="FileNotFoundException"/> when the
    /// folder holds neither.
    /// </summary>
    public Field LoadField(string fieldDirectory)
    {
        Settle();
        GeoJsonFieldService.FinishMove(fieldDirectory);
        // A newer build's field is read, never written: files copied beside it stay, as importing them would write
        // nothing and delete them.
        if (GeoJsonFieldService.IsNewerFormat(fieldDirectory)) return ReadGeoJsonField(fieldDirectory, setAside: true);
        int obstaclesNowUTurn = 0;
        if (HasAgOpenGpsFieldFiles(fieldDirectory))
        {
            var imported = ReadAgOpenGpsField(fieldDirectory);
            obstaclesNowUTurn = imported.Boundary?.ObstaclesNowUTurn ?? 0;
            GeoJsonFieldService.Save(imported, tracks: null);
            foreach (var name in AgOpenGpsFieldFiles)
                DeleteIfPresent(fieldDirectory, name);
        }
        var field = ReadGeoJsonField(fieldDirectory, setAside: true);
        // The AgOpenGPS obstacles that get a U-turn are only known from its files, now deleted.
        if (field.Boundary != null) field.Boundary.ObstaclesNowUTurn += obstaclesNowUTurn;

        // The field's other AgOpenGPS files, now that field.geojson exists to take them.
        if (File.Exists(Path.Combine(fieldDirectory, TrackFilesService.FileName)))
        {
            GeoJsonFieldService.SaveTracks(fieldDirectory, TrackFilesService.Load(fieldDirectory));
            DeleteIfPresent(fieldDirectory, TrackFilesService.FileName);
        }
        if (File.Exists(Path.Combine(fieldDirectory, TrackFilesService.AbLinesFileName)))
        {
            // AgOpenGPS's older AB-line file: added to whatever tracks the field has.
            var tracks = GeoJsonFieldService.LoadTracks(fieldDirectory);
            // One the field has already is a file that could not be deleted the last time: added once.
            tracks.AddRange(TrackFilesService.LoadAbLines(fieldDirectory).Where(a => !tracks.Any(t => SameLine(t, a))).ToList());
            GeoJsonFieldService.SaveTracks(fieldDirectory, tracks);
            DeleteIfPresent(fieldDirectory, TrackFilesService.AbLinesFileName);
        }
        if (File.Exists(Path.Combine(fieldDirectory, FlagFilesService.FileName)))
        {
            GeoJsonFieldService.SaveFlags(fieldDirectory, FlagFilesService.Load(fieldDirectory));
            DeleteIfPresent(fieldDirectory, FlagFilesService.FileName);
        }
        if (File.Exists(Path.Combine(fieldDirectory, HeadlandLineSerializer.FileName)))
        {
            GeoJsonFieldService.SaveHeadlandLine(fieldDirectory, HeadlandLineSerializer.Load(fieldDirectory));
            DeleteIfPresent(fieldDirectory, HeadlandLineSerializer.FileName);
        }
        ImportBackPic(fieldDirectory, field.Origin);
        ImportRecordedData(fieldDirectory);

        // Written at field close by older builds and never read: tram lines are generated on
        // demand from the field's tram settings.
        DeleteIfPresent(fieldDirectory, "TramLines.txt");
        return field;
    }

    // AgOpenGPS's contour strips, recorded paths (RecPath.txt in use, named *.rec) and elevation
    // log, into contours.geojson, recorded-paths.geojson and elevation.csv.
    private static void ImportRecordedData(string fieldDirectory)
    {
        if (File.Exists(Path.Combine(fieldDirectory, Contour.ContourFilesService.FileName)))
        {
            GeoJsonFieldService.AppendContours(fieldDirectory, Contour.ContourFilesService.Load(fieldDirectory));
            DeleteIfPresent(fieldDirectory, Contour.ContourFilesService.FileName);
        }
        if (RecPathFileService.LoadRecPathPoints(fieldDirectory) is { Count: > 0 } current)
            GeoJsonFieldService.SaveCurrentRecordedPath(fieldDirectory, current);
        DeleteIfPresent(fieldDirectory, RecPathFileService.FileName);
        foreach (var rec in Directory.EnumerateFiles(fieldDirectory, "*.rec").ToList())
        {
            if (RecPathFileService.LoadRecPathPointsFromFile(rec) is { Count: > 0 } points)
                GeoJsonFieldService.SaveRecordedPath(fieldDirectory, Path.GetFileNameWithoutExtension(rec), points);
            File.Delete(rec);
        }
        ElevationLogService.ImportAgOpenGpsFile(fieldDirectory);
    }

    // AgOpenGPS's background image: BackPic.png, placed by BackPic.txt (older builds: BackPic.Txt)
    // as "$BackPic", "True", then max E, min E, max N, min N in field-local metres.
    private static readonly string[] BackPicTextFiles = { "BackPic.txt", "BackPic.Txt" };
    private const string BackPicImageFile = "BackPic.png";

    private static FieldBackground? ReadBackPic(string fieldDirectory, Position origin)
    {
        foreach (var name in BackPicTextFiles)
        {
            var path = Path.Combine(fieldDirectory, name);
            if (!File.Exists(path) || !File.Exists(Path.Combine(fieldDirectory, BackPicImageFile)))
                continue;
            var lines = File.ReadAllLines(path);
            // Exactly AgOpenGPS's six lines; anything else isn't its layout.
            if (lines.Length < 6 || lines.Skip(6).Any(l => l.Trim().Length > 0) ||
                lines[0].Trim() != "$BackPic" ||
                !bool.TryParse(lines[1].Trim(), out bool geoMap) || !geoMap)
                return null;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var style = System.Globalization.NumberStyles.Float | System.Globalization.NumberStyles.AllowThousands; // written "N3"
            if (!double.TryParse(lines[2], style, inv, out double maxE) || !double.TryParse(lines[3], style, inv, out double minE) ||
                !double.TryParse(lines[4], style, inv, out double maxN) || !double.TryParse(lines[5], style, inv, out double minN))
                return null;
            var plane = new LocalPlane(new Wgs84(origin.Latitude, origin.Longitude), new SharedFieldProperties());
            var nw = plane.ConvertGeoCoordToWgs84(new GeoCoord(maxN, minE));
            var se = plane.ConvertGeoCoordToWgs84(new GeoCoord(minN, maxE));
            return new FieldBackground(BackPicImageFile, nw.Latitude, nw.Longitude, se.Latitude, se.Longitude, null);
        }
        return null;
    }

    private static void ImportBackPic(string fieldDirectory, Position origin)
    {
        if (!BackPicTextFiles.Any(n => File.Exists(Path.Combine(fieldDirectory, n))))
            return;
        var background = ReadBackPic(fieldDirectory, origin);
        if (background != null)
        {
            // Copied: its own file goes last, once its place is saved, so a save refused here is made the next time.
            Storage.AtomicJsonFile.CopyFile(Path.Combine(fieldDirectory, BackPicImageFile),
                                            Path.Combine(fieldDirectory, FieldBackground.DefaultImageFile));
            GeoJsonFieldService.SaveBackground(fieldDirectory, background with { ImageFile = FieldBackground.DefaultImageFile });
        }
        // Not AgOpenGPS's layout (or switched off): nothing to place the image with.
        foreach (var name in BackPicTextFiles)
            DeleteIfPresent(fieldDirectory, name);
        DeleteIfPresent(fieldDirectory, BackPicImageFile);
    }

    /// <summary>
    /// A field's background image placement, read like <see cref="PeekField"/> (either format,
    /// no changes). <see cref="FieldBackground.ImageFile"/> names the image in that folder.
    /// </summary>
    public FieldBackground? PeekBackground(string fieldDirectory)
    {
        Settle();
        try
        {
            if (BackPicTextFiles.Any(n => File.Exists(Path.Combine(fieldDirectory, n))))
                return ReadBackPic(fieldDirectory, PeekField(fieldDirectory).Origin);
            return GeoJsonFieldService.Exists(fieldDirectory) ? GeoJsonFieldService.LoadBackground(fieldDirectory) : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return null;
        }
    }

    private static void DeleteIfPresent(string fieldDirectory, string name)
    {
        var path = Path.Combine(fieldDirectory, name);
        if (!File.Exists(path)) return;
        // Copied from a stick or a disc it can be read only, which Windows does not delete: the field never opened.
        if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path);
    }

    private static bool SameLine(Models.Track.Track a, Models.Track.Track b) =>
        a.Name == b.Name && a.Type == b.Type && a.Points.Count == b.Points.Count
        && a.Points.Zip(b.Points).All(p => GeometryMath.Distance(p.First, p.Second) < 0.02);

    // Read-only views of a field's tracks, flags and headland lines in either format, like
    // PeekField: from its AgOpenGPS file while that hasn't been imported, else field.geojson.
    // Empty when the field has none (or isn't a field).
    public List<Models.Track.Track> PeekTracks(string fieldDirectory)
    {
        Settle();
        var tracks = File.Exists(Path.Combine(fieldDirectory, TrackFilesService.FileName))
            ? TrackFilesService.Load(fieldDirectory)
            : GeoJsonFieldService.Exists(fieldDirectory) ? GeoJsonFieldService.LoadTracks(fieldDirectory) : new();
        tracks.AddRange(TrackFilesService.LoadAbLines(fieldDirectory));
        return tracks;
    }

    public List<Flag> PeekFlags(string fieldDirectory)
    {
        Settle();
        return File.Exists(Path.Combine(fieldDirectory, FlagFilesService.FileName))
            ? FlagFilesService.Load(fieldDirectory)
            : GeoJsonFieldService.Exists(fieldDirectory) ? GeoJsonFieldService.LoadFlags(fieldDirectory) : new();
    }

    public HeadlandLine PeekHeadlandLine(string fieldDirectory)
    {
        Settle();
        return File.Exists(Path.Combine(fieldDirectory, HeadlandLineSerializer.FileName))
            ? HeadlandLineSerializer.Load(fieldDirectory)
            : GeoJsonFieldService.Exists(fieldDirectory) ? GeoJsonFieldService.LoadHeadlandLine(fieldDirectory) : new();
    }

    /// <summary>
    /// Read a field without changing its folder: field.geojson, or the AgOpenGPS files when
    /// they haven't been imported yet. For callers that only look at a field (lists, origins,
    /// copying from it), so browsing fields never converts them.
    /// </summary>
    public Field PeekField(string fieldDirectory)
    {
        Settle();
        return HasAgOpenGpsFieldFiles(fieldDirectory)
            ? ReadAgOpenGpsField(fieldDirectory)
            : ReadGeoJsonField(fieldDirectory, setAside: false);
    }

    private static bool HasAgOpenGpsFieldFiles(string fieldDirectory) =>
        File.Exists(Path.Combine(fieldDirectory, "Field.txt"));

    private Field ReadAgOpenGpsField(string fieldDirectory)
    {
        var field = _fieldPlaneService.LoadField(fieldDirectory);
        field.Boundary = _boundaryService.LoadBoundary(fieldDirectory);
        return field;
    }

    // setAside: only as the field is opened, which tells it, as is its copy put in its place. Set aside by a look at it (the field list), it opened as a
    // field with no file, empty and with nothing said.
    private static Field ReadGeoJsonField(string fieldDirectory, bool setAside)
    {
        if (!GeoJsonFieldService.Exists(fieldDirectory))
            throw new FileNotFoundException("No field.geojson (and no AgOpenGPS field to import)",
                Path.Combine(fieldDirectory, "field.geojson"));
        Field field;
        try
        {
            (field, _) = GeoJsonFieldService.Load(fieldDirectory, restore: setAside);
        }
        catch (Exception ex)
        {
            // Unreadable (truncated write, power loss): set it aside for inspection so the next
            // save starts a fresh one, and report it. One another program holds is not damaged:
            // it stays where it is, with the whole field in it.
            var path = Path.Combine(fieldDirectory, "field.geojson");
            try
            {
                if (setAside && ex is not (IOException or UnauthorizedAccessException))
                    File.Move(path, Storage.AtomicJsonFile.DamagedName(path));
            }
            catch
            {
                // Couldn't rename it; still report the failure.
            }
            throw new InvalidDataException($"field.geojson in '{fieldDirectory}' is unreadable: {ex.Message}", ex);
        }
        return field;
    }

    /// <summary>
    /// Save a complete field to field.geojson. Tracks are saved separately by the caller.
    /// </summary>
    public void SaveField(Field field)
    {
        Settle();
        if (string.IsNullOrWhiteSpace(field.DirectoryPath))
        {
            throw new ArgumentException("Field.DirectoryPath must be set", nameof(field));
        }

        // A null Boundary means "not loaded", not "no boundary" (that's an empty Boundary):
        // keep the one on disk rather than wiping it, which a close-save from a field object
        // that never had its boundary set once did.
        if (field.Boundary == null && GeoJsonFieldService.Exists(field.DirectoryPath))
        {
            try
            {
                field.Boundary = GeoJsonFieldService.Load(field.DirectoryPath).field.Boundary;
            }
            catch
            {
                // Unreadable: nothing to keep.
            }
        }

        // Only field.geojson. The background image's files (BackPic.png / BackPic.txt) are
        // written by whoever sets the image, not on every save of the field.
        GeoJsonFieldService.Save(field, tracks: null);
        if (WriteRefusedAgain(field.DirectoryPath)) Settle();
        if (RefusedOf(field.DirectoryPath) is { Count: > 0 } still) throw new IOException(still[0].Why.Message, still[0].Why);
    }

    /// <summary>
    /// Create a new empty field
    /// </summary>
    public Field CreateField(string fieldsRootDirectory, string fieldName, Position originPosition)
    {
        var fieldDirectory = Path.Combine(fieldsRootDirectory, fieldName);

        if (FieldNames.ExistingTwin(fieldsRootDirectory, fieldName) is { } twin)
        {
            throw new InvalidOperationException(FieldNames.ExistsMessage(fieldName, twin));
        }

        Directory.CreateDirectory(fieldDirectory);

        var field = new Field
        {
            Name = fieldName,
            DirectoryPath = fieldDirectory,
            Origin = originPosition,
            CreatedDate = DateTime.Now,
            LastModifiedDate = DateTime.Now
        };

        SaveField(field);

        return field;
    }

    /// <summary>
    /// Delete a field (removes entire directory)
    /// </summary>
    public void DeleteField(string fieldDirectory)
    {
        Settle();
        if (Directory.Exists(fieldDirectory))
        {
            Directory.Delete(fieldDirectory, true);
        }
        foreach (var r in RefusedOf(fieldDirectory)) Written(r.Write.Key); // gone with it, not before: a field that could not be deleted keeps them
    }

    /// <summary>
    /// Check if a field exists (GeoJSON or legacy)
    /// </summary>
    public bool FieldExists(string fieldDirectory)
    {
        return Directory.Exists(fieldDirectory) &&
               (GeoJsonFieldService.Exists(fieldDirectory) ||
                File.Exists(Path.Combine(fieldDirectory, "Field.txt")));
    }

    /// <summary>
    /// Set the active field
    /// </summary>
    public void SetActiveField(Field? field)
    {
        if (ActiveField != field)
        {
            ActiveField = field;
            lock (_refused) _refused.Clear(); // the last field's
            ActiveFieldChanged?.Invoke(this, field);
        }
    }

    public IReadOnlyList<NearbyField> FindFieldsNear(
        string fieldsRootDirectory, double latitude, double longitude, double maxKm)
    {
        if (!Directory.Exists(fieldsRootDirectory))
            return Array.Empty<NearbyField>();

        var query = new Wgs84(latitude, longitude);
        var results = new List<NearbyField>();

        foreach (var dir in Directory.GetDirectories(fieldsRootDirectory))
        {
            var origin = TryReadFieldOrigin(dir);
            if (origin == null) continue;

            // (0,0) origin = field never georeferenced. Including it would
            // distort the "near me" filter for every field that hasn't yet
            // been opened in the world.
            if (origin.Latitude == 0 && origin.Longitude == 0) continue;

            var distKm = query.DistanceInKiloMeters(new Wgs84(origin.Latitude, origin.Longitude));
            if (distKm > maxKm) continue;

            var areaHa = TryReadBoundaryAreaHectares(dir);
            results.Add(new NearbyField(
                Name: Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar)) ?? string.Empty,
                DirectoryPath: dir,
                DistanceKm: distKm,
                BoundaryAreaHectares: areaHa));
        }

        results.Sort((a, b) => a.DistanceKm.CompareTo(b.DistanceKm));
        return results;
    }

    private Position? TryReadFieldOrigin(string fieldDirectory)
    {
        try
        {
            return PeekField(fieldDirectory).Origin;
        }
        catch
        {
            return null;
        }
    }

    private double TryReadBoundaryAreaHectares(string fieldDirectory)
    {
        try
        {
            return PeekField(fieldDirectory).Boundary?.AreaHectares ?? 0;
        }
        catch
        {
            return 0;
        }
    }
}