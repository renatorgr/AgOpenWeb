// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.IO;
using System.Text.Json;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Services.Implement;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Logging;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Replay;

/// <summary>
/// The days recorded on this computer, for the page's Replay a Day (fork only): which days there are, the pieces each was
/// driven in, and one piece's rows with what each pass came to. It reads the two records the app already keeps, the whole
/// day's GPS log (<see cref="DayLogService"/>, Fork Extras › Whole day's logs) and the implement's GPS
/// (<see cref="ImplementGpsLog"/>), and the day's log lines for the field that was open and what the screen said. It only
/// reads files: nothing here steers, switches or changes a setting, and the live state is not touched.
/// <para>
/// Threads: called by the web server's threads (<c>/replay/...</c>), one read at a time under <see cref="_gate"/>, as a day
/// is some 100 MB and a second look at the same one uses the first one's answer. Nothing else calls it, and it calls nothing
/// that belongs to the host loop or the GPS cycle; whether AutoSteer is on is asked of the pipeline, which any thread may.
/// </para>
/// </summary>
public sealed class DayReplayService
{
    /// <summary>The most rows a piece is sent with: 40 minutes at 10 Hz. A longer one is sent with every second, third ...
    /// row; its passes are worked out from them all.</summary>
    public const int MostRows = 24_000;
    private const int MostMessages = 2000;

    /// <summary>A place on the field's plane this near the one worked out from the field's own origin is that field's: the
    /// Offset Fix moves the plane's places by up to some metres.</summary>
    private const double SameOriginM = 10;
    private const double FieldWithinKm = 20;

    private readonly string _dataFolder;
    private readonly IFieldService _fields;
    private readonly ISettingsService _settings;
    private readonly Func<bool> _steering;
    private readonly TimeZoneInfo _zone;
    private readonly ILogger? _log;
    private readonly object _gate = new();
    private DayIndex? _last;

    public DayReplayService(string dataFolder, IFieldService fields, ISettingsService settings, Func<bool> steering,
        ILoggerFactory? loggers = null, TimeZoneInfo? zone = null)
    {
        _dataFolder = dataFolder;
        _fields = fields;
        _settings = settings;
        _steering = steering;
        _zone = zone ?? TimeZoneInfo.Local;
        _log = loggers?.CreateLogger("DayReplay");
    }

    /// <summary>True while AutoSteer is on: no day is read then, as reading one keeps a processor busy for a second or more.</summary>
    public bool Refused => _steering();

    private sealed record DayIndex(string Day, string Stamp, List<string>[] Files, List<Stretch> Stretches, DayLines Lines);
    private sealed record Stretch(ReplayStretch At, bool HasImplement, string? Field, bool FieldMayBeCopy, string? FieldFolder);
    private sealed record DayLines(List<(double T, string Name)> Opened, List<(double T, string Text)> Told);

    /// <summary>The days there are, the newest first, as JSON.</summary>
    public byte[] Days()
    {
        var days = new SortedDictionary<string, bool[]>(StringComparer.Ordinal);
        foreach (var source in Sources)
            foreach (var path in FilesIn(source.Folder, source.Prefix, ".csv"))
                if (DayLogService.DayOf(Path.GetFileName(path), source.Prefix, ".csv") is { } day)
                {
                    if (!days.TryGetValue(day, out var has)) days[day] = has = new bool[2];
                    has[(int)source.Source] = true;
                }
        return Json(w =>
        {
            w.WriteStartArray("days");
            foreach (var (day, has) in days.Reverse())
            {
                w.WriteStartObject();
                w.WriteString("day", day);
                w.WriteBoolean("gps", has[0]);
                w.WriteBoolean("implement", has[1]);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        });
    }

    /// <summary>The pieces a day was driven in, as JSON; null when there is no such day.</summary>
    public byte[]? Day(string day)
    {
        lock (_gate)
        {
            if (Index(day, reuse: false) is not { } index) return null;
            return Json(w =>
            {
                w.WriteString("day", day);
                w.WriteStartArray("runs");
                foreach (var s in index.Stretches)
                {
                    w.WriteStartObject();
                    w.WriteString("id", s.At.Id);
                    Number(w, "start", s.At.StartS, 1);
                    Number(w, "end", s.At.EndS, 1);
                    Number(w, "metres", s.At.Metres, 0);
                    Number(w, "steered", s.At.SteeredMetres, 0);
                    w.WriteBoolean("implement", s.HasImplement);
                    w.WriteBoolean("simulator", s.At.Simulator);
                    WriteField(w, s);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            });
        }
    }

    /// <summary>One piece of a day, as JSON: a column of numbers for each thing, places in centimetres from its first one
    /// (never where on the earth); null when there is no such piece.</summary>
    public byte[]? Run(string day, string id)
    {
        lock (_gate)
        {
            // The files are only added to: a piece found before is where it was.
            if (Index(day, reuse: true) is not { } index) return null;
            var run = index.Stretches.Find(s => s.At.Id == id);
            if (run is null && Index(day, reuse: false) is { } again)
            {
                index = again;
                run = index.Stretches.Find(s => s.At.Id == id);
            }
            if (run is null) return null;
            var offset = UtcOffset(day);
            var rows = Read(index, run.At, offset);
            if (rows.Count == 0) return null;
            bool hasImplement = run.At.Source == ReplaySource.Implement;
            var all = rows.ToArray();
            if (hasImplement)
                ReplayAnalysis.FillImplementOffLine(all);
            else if (run.HasImplement)
            {
                var beside = Implement(index, run.At, offset);
                ReplayAnalysis.FillImplementOffLine(beside);
                ReplayAnalysis.AttachImplement(all, beside);
                hasImplement = beside.Length > 0;
            }
            return Json(w => WriteRun(w, day, run, all, hasImplement, index.Lines.Told));
        }
    }

    private static readonly (ReplaySource Source, string Folder, string Prefix)[] Sources =
        [(ReplaySource.Gps, DayLogService.FolderName, DayLogService.GpsPrefix),
         (ReplaySource.Implement, ImplementGpsLog.FolderName, ImplementGpsLog.FilePrefix)];

    // ---- a day's pieces

    private DayIndex? Index(string day, bool reuse)
    {
        if (!DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return null;
        if (reuse && _last?.Day == day) return _last;
        var files = Array.ConvertAll(Sources, s => FilesOf(day, s.Folder, s.Prefix, ".csv"));
        var logs = FilesOf(day, DayLogService.FolderName, DayLogService.LogPrefix, ".txt");
        if (files.All(f => f.Count == 0)) return null;
        string stamp = string.Join("|", files.SelectMany(f => f).Concat(logs)
            .Select(p => p + ":" + new FileInfo(p).Length.ToString(CultureInfo.InvariantCulture)));
        if (_last is { } last && last.Day == day && last.Stamp == stamp) return last;

        var offset = UtcOffset(day);
        var found = new List<ReplayStretch>[] { [], [] };
        var places = new List<(double T, (double Lat, double Lon, double E, double N) At)>();
        foreach (var source in Sources)
        {
            int s = (int)source.Source;
            for (int i = 0; i < files[s].Count; i++)
            {
                try
                {
                    var finder = new ReplayStretchFinder(source.Source, i);
                    using var rows = new ReplayRows(files[s][i], source.Source, offset);
                    double looked = double.NegativeInfinity;
                    while (rows.Next())
                    {
                        finder.Add(rows.Row, rows.RowAt, rows.NextAt);
                        if (source.Source != ReplaySource.Implement || Math.Abs(rows.Row.T - looked) < 10) continue;
                        if (rows.AntennaPlace() is not { } at) continue;
                        places.Add((rows.Row.T, at));
                        looked = rows.Row.T;
                    }
                    found[s].AddRange(finder.Finish());
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _log?.LogWarning("[Replay] {File} could not be read: {Why}", Path.GetFileName(files[s][i]), ex.Message);
                }
            }
        }
        var lines = ReadLines(logs);
        var stretches = new List<Stretch>();
        foreach (var run in found[0])
            stretches.Add(WithField(run, found[1].Exists(i => Together(run, i) > 0), lines, places));
        // The implement's record has the tractor in it too: where the day's GPS log was not kept, it is what there is.
        foreach (var run in found[1])
            if (found[0].Sum(g => Together(run, g)) < (run.EndS - run.StartS) / 2)
                stretches.Add(WithField(run, true, lines, places));
        stretches.Sort((a, b) => a.At.StartS.CompareTo(b.At.StartS));
        return _last = new DayIndex(day, stamp, files, stretches, lines);
    }

    private static double Together(ReplayStretch a, ReplayStretch b) =>
        Math.Max(0, Math.Min(a.EndS, b.EndS) - Math.Max(a.StartS, b.StartS));

    private List<ReplayRow> Read(DayIndex index, ReplayStretch at, TimeSpan offset)
    {
        var list = new List<ReplayRow>();
        using var rows = new ReplayRows(index.Files[(int)at.Source][at.File], at.Source, offset, at.From, at.To);
        double last = double.NegativeInfinity;
        while (rows.Next())
        {
            var row = rows.Row;
            // The clock put right by a moment: time never runs back in a piece.
            row.T = last = Math.Max(last, row.T);
            list.Add(row);
        }
        return list;
    }

    private ReplayRow[] Implement(DayIndex index, ReplayStretch run, TimeSpan offset)
    {
        var rows = new List<ReplayRow>();
        int s = (int)ReplaySource.Implement;
        for (int i = 0; i < index.Files[s].Count; i++)
        {
            using var file = new ReplayRows(index.Files[s][i], ReplaySource.Implement, offset);
            while (file.Next())
                if (file.Row.T >= run.StartS - 1 && file.Row.T <= run.EndS + 1) rows.Add(file.Row);
        }
        return [.. rows];
    }

    private TimeSpan UtcOffset(string day) =>
        _zone.GetUtcOffset(DateTime.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddHours(12));

    private IEnumerable<string> FilesIn(string folder, string prefix, string extension)
    {
        try
        {
            string path = Path.Combine(_dataFolder, folder);
            return Directory.Exists(path) ? Directory.GetFiles(path, prefix + "*" + extension) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.LogWarning("[Replay] {Folder} could not be read: {Why}", folder, ex.Message);
            return [];
        }
    }

    // The day's files in the order they were written: gps_2026-12-24.csv, _2, _3 ...
    private List<string> FilesOf(string day, string folder, string prefix, string extension) =>
        [.. FilesIn(folder, prefix, extension)
            .Where(p => DayLogService.DayOf(Path.GetFileName(p), prefix, extension) == day)
            .OrderBy(p => DayLogService.Place(Path.GetFileName(p), prefix, extension).Number)];

    // ---- the field it was driven in, and what the screen said

    private const string Opened = "[Field] OpenFieldAsync: ", Told = "[Screen] ", NoScreen = "No screen connected: ";

    private DayLines ReadLines(List<string> logs)
    {
        var lines = new DayLines([], []);
        foreach (var path in logs)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(file);
                while (reader.ReadLine() is { } line)
                {
                    int at = line.IndexOf(Told, StringComparison.Ordinal);
                    if (at > 0 && ClockOf(line) is { } told)
                    {
                        var text = line[(at + Told.Length)..];
                        if (text.StartsWith(NoScreen, StringComparison.Ordinal)) text = text[NoScreen.Length..];
                        // A sound goes with a message that says why; an answer with the dialog it answers.
                        if (!text.StartsWith("Sound: ", StringComparison.Ordinal))
                            lines.Told.Add((told, text.StartsWith("Toast: ", StringComparison.Ordinal) ? text[7..] : text));
                        continue;
                    }
                    at = line.IndexOf(Opened, StringComparison.Ordinal);
                    // "<name> at <folder>": the folder's own name is the field's.
                    if (at > 0 && ClockOf(line) is { } opened)
                        lines.Opened.Add((opened, line[(line.LastIndexOfAny(['/', '\\']) + 1)..].Trim()));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log?.LogWarning("[Replay] {File} could not be read: {Why}", Path.GetFileName(path), ex.Message);
            }
        }
        return lines;
    }

    // "[19:24:41.171] [Debug] ...", the day's local time.
    private static double? ClockOf(string line) =>
        line.Length > 14 && line[0] == '[' && line[13] == ']'
        && TimeSpan.TryParseExact(line.AsSpan(1, 12), @"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture, out var t)
            ? t.TotalSeconds : null;

    private Stretch WithField(ReplayStretch run, bool hasImplement, DayLines lines,
        List<(double T, (double Lat, double Lon, double E, double N) At)> places)
    {
        // The field opened last before it, or, with the app opened on a field while it was driven, in its first moments.
        string? name = null;
        foreach (var (t, opened) in lines.Opened)
            if (t <= run.StartS + 5 || name is null && t <= run.EndS) name = opened;
        if (name is { Length: > 0 })
        {
            string folder = Path.Combine(FieldsFolder, name);
            return new Stretch(run, hasImplement, name, false, Directory.Exists(folder) ? folder : null);
        }
        int at = places.FindIndex(p => p.T >= run.StartS && p.T <= run.EndS);
        if (at < 0) return new Stretch(run, hasImplement, null, false, null);
        var here = FieldsAt(places[at].At);
        return here.Count == 0 ? new Stretch(run, hasImplement, null, false, null)
            : new Stretch(run, hasImplement, here[0].Name, here.Count > 1, here[0].DirectoryPath);
    }

    private string FieldsFolder => _settings.Settings.FieldsDirectory ?? "";

    // The fields whose own plane gives that place its numbers: a copy of a field has the same, so there can be several.
    private List<NearbyField> FieldsAt((double Lat, double Lon, double E, double N) at)
    {
        var fits = new List<(NearbyField Field, double Off, DateTime Changed)>();
        try
        {
            foreach (var near in _fields.FindFieldsNear(FieldsFolder, at.Lat, at.Lon, FieldWithinKm))
            {
                if (_fields.PeekField(near.DirectoryPath).Origin is not { } origin) continue;
                var plane = new LocalPlane(new Wgs84(origin.Latitude, origin.Longitude), new SharedFieldProperties());
                var place = plane.ConvertWgs84ToGeoCoord(new Wgs84(at.Lat, at.Lon));
                double off = Math.Sqrt(Math.Pow(place.Easting - at.E, 2) + Math.Pow(place.Northing - at.N, 2));
                if (off < SameOriginM) fits.Add((near, off, Directory.GetLastWriteTimeUtc(near.DirectoryPath)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            _log?.LogWarning("[Replay] The fields could not be looked through: {Why}", ex.Message);
        }
        if (fits.Count == 0) return [];
        double best = fits.Min(f => f.Off);
        return [.. fits.Where(f => f.Off < best + 0.5).OrderByDescending(f => f.Changed).Select(f => f.Field)];
    }

    // ---- JSON

    private void WriteRun(Utf8JsonWriter w, string day, Stretch run, ReplayRow[] rows, bool hasImplement,
        List<(double T, string Text)> told)
    {
        double t0 = rows[0].T, e0 = rows[0].E, n0 = rows[0].N, end = rows[^1].T;
        int every = Math.Max(1, (rows.Length + MostRows - 1) / MostRows);
        w.WriteString("day", day);
        w.WriteString("id", run.At.Id);
        Number(w, "start", t0, 3);
        Number(w, "end", end, 3);
        w.WriteBoolean("simulator", run.At.Simulator);
        w.WriteBoolean("implement", hasImplement);
        WriteField(w, run);
        WriteBoundary(w, run.FieldFolder, e0, n0);

        void Column(string name, Func<ReplayRow, double> of, double scale)
        {
            w.WriteStartArray(name);
            for (int i = 0; i < rows.Length; i += every)
            {
                double v = of(rows[i]);
                if (double.IsFinite(v)) w.WriteNumberValue((long)Math.Round(v * scale));
                else w.WriteNullValue();
            }
            w.WriteEndArray();
        }
        Column("t", r => r.T - t0, 1000);
        Column("e", r => r.E - e0, 100);
        Column("n", r => r.N - n0, 100);
        Column("heading", r => r.HeadingDeg, 10);
        Column("speed", r => r.SpeedKmh, 10);
        Column("roll", r => r.RollDeg, 100);
        Column("fix", r => r.Fix, 1);
        Column("flags", r => (r.AutoSteer ? 1 : 0) | (r.InTurn ? 2 : 0) | (r.WorkInput < 0 ? 0 : r.WorkInput == 0 ? 4 : 12), 1);
        Column("pass", r => r.Pass == ReplayRow.NoPass ? double.NaN : r.Pass, 1);
        Column("off", r => r.OffM, 1000);
        if (hasImplement)
        {
            Column("shift", r => r.LineShiftM, 1000);
            Column("ie", r => r.ImplementE - e0, 100);
            Column("in", r => r.ImplementN - n0, 100);
            Column("iheading", r => r.ImplementHeadingDeg, 10);
            Column("iroll", r => r.ImplementRollDeg, 100);
            Column("ioff", r => r.ImplementOffM, 1000);
        }

        w.WriteStartArray("passes");
        foreach (var p in ReplayAnalysis.Passes(rows))
        {
            w.WriteStartObject();
            w.WriteNumber("pass", p.Pass);
            Number(w, "from", p.StartS - t0, 3);
            Number(w, "to", p.EndS - t0, 3);
            Number(w, "counted", p.CountedFromS - t0, 3);
            Number(w, "metres", p.Metres, 1);
            Number(w, "speed", p.SpeedKmh, 1);
            Number(w, "mean", p.TractorMeanM, 4);
            Number(w, "furthest", p.TractorFurthestM, 4);
            Number(w, "within5", p.TractorWithin5, 3);
            Number(w, "roll", p.TractorRollDeg, 2);
            Number(w, "imean", p.ImplementMeanM, 4);
            Number(w, "ifurthest", p.ImplementFurthestM, 4);
            Number(w, "iwithin5", p.ImplementWithin5, 3);
            Number(w, "iroll", p.ImplementRollDeg, 2);
            w.WriteBoolean("lifted", p.ImplementLifted);
            w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WriteStartArray("told");
        foreach (var (t, text) in told.Where(m => m.T >= t0 && m.T <= end).Take(MostMessages))
        {
            w.WriteStartArray();
            w.WriteNumberValue((long)Math.Round((t - t0) * 1000));
            w.WriteStringValue(text);
            w.WriteEndArray();
        }
        w.WriteEndArray();
    }

    private static void WriteField(Utf8JsonWriter w, Stretch run)
    {
        if (run.Field is null) return;
        w.WriteString("field", run.Field);
        w.WriteBoolean("fieldMayBeCopy", run.FieldMayBeCopy);
    }

    private void WriteBoundary(Utf8JsonWriter w, string? folder, double e0, double n0)
    {
        if (folder is null) return;
        Boundary? boundary = null;
        try { boundary = _fields.PeekField(folder).Boundary; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            _log?.LogWarning("[Replay] The field's boundary could not be read: {Why}", ex.Message);
        }
        if (boundary is null) return;
        w.WriteStartArray("boundary");
        foreach (var ring in new[] { boundary.OuterBoundary }.Concat(boundary.InnerBoundaries))
        {
            if (ring is null || ring.Points.Count < 3) continue;
            w.WriteStartArray();
            foreach (var p in ring.Points)
            {
                w.WriteNumberValue((long)Math.Round((p.Easting - e0) * 100));
                w.WriteNumberValue((long)Math.Round((p.Northing - n0) * 100));
            }
            w.WriteEndArray();
        }
        w.WriteEndArray();
    }

    // A number that is not known is left out.
    private static void Number(Utf8JsonWriter w, string name, double value, int decimals)
    {
        if (double.IsFinite(value)) w.WriteNumber(name, Math.Round(value, decimals));
    }

    private static byte[] Json(Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            body(w);
            w.WriteEndObject();
        }
        return stream.ToArray();
    }
}
