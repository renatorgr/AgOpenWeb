// AgOpenWeb
// Copyright (C) 2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Logging;

/// <summary>
/// The whole day's logs kept on the disk (fork only), so a field job can be looked at whole afterwards. A bug report
/// holds the last 5 minutes of the GPS cycle (the recorder's ring, <c>gps_data_log.csv</c>), and a tester does not
/// always make his report within 5 minutes of what he reports, nor one in every job (Renato, 7 Dec 2026). Every GPS
/// cycle is written to <c>&lt;data folder&gt;/DayLogs/gps_yyyy-MM-dd.csv</c> (the columns and rows of
/// <c>gps_data_log.csv</c>) and every line of the app's log to <c>DayLogs/log_yyyy-MM-dd.txt</c> (as <c>logs.txt</c>
/// has them, the Debug lines too), one file of each per day of the computer's calendar. A report made for Renato's
/// version's own service takes what was written since the last report sent (<see cref="AddToReport"/>), the
/// implement's GPS file (<c>ImplementGps/</c>) too, so a report at the end of a job holds the whole job.
///
/// <para>Nothing is added to the GPS cycle: the recorder already keeps each cycle in its ring (on the host loop), and
/// the writer takes what is new from it once a second, copied under the recorder's lock into an array of its own made
/// once, and the log store's new lines the same way. The ring holds 5 minutes, so only a disk slow for that long loses
/// rows, and they are counted. A day's file stops at <see cref="DefaultMaxDayFileBytes"/>; the folder is kept under
/// <see cref="DefaultMaxFolderBytes"/> by deleting whole days, the oldest first, never today's; nothing is written
/// while the disk has less than <see cref="DefaultMinFreeBytes"/> free. Fork Extras › Whole day's logs off: nothing is
/// written (what comes meanwhile is passed over) and the page asks for none in a report.</para>
///
/// <para><b>Thread.</b> The writer task owns the day files: it opens, writes, flushes and closes them and deletes the
/// old days, and its state is its own. <see cref="Start"/> and <see cref="Stop"/> run on the host loop (the
/// backend's); the stop waits up to 2 s for the writer to write what is left. <see cref="AddToReport"/> runs on the
/// bug report's own thread and only reads the files (opened shared, up to their last whole line);
/// <see cref="MarkSent"/> runs on the outbox's task. What was sent (each kind's file and how far,
/// <see cref="SentFileName"/>) is read and written by those two under one lock. <see cref="Describe"/> reads numbers
/// the writer keeps, from any thread.</para>
/// </summary>
public sealed class DayLogService
{
    public const string FolderName = "DayLogs";
    public const string GpsPrefix = "gps_";
    public const string LogPrefix = "log_";

    /// <summary>What the reports sent took of each kind of file: <c>kind \t file \t bytes</c>, one line each.</summary>
    public const string SentFileName = "sent.txt";

    /// <summary>Where a report holds the files: <c>day_logs/</c>, with <see cref="RangesEntry"/> and a README.</summary>
    public const string ReportFolder = "day_logs/";
    /// <summary>The parts of each file a report holds: <c>kind \t file \t from \t to</c> (bytes), read again when the
    /// report is sent (<see cref="MarkSent"/>).</summary>
    public const string RangesEntry = ReportFolder + "ranges.txt";
    public const string ReadmeEntry = ReportFolder + "README.txt";

    /// <summary>A day's file stops here: 10 GPS rows a second make about 150 MB in 24 h, and a flood of log lines must
    /// not fill the tablet.</summary>
    public const long DefaultMaxDayFileBytes = 256L * 1024 * 1024;
    /// <summary>The folder is kept under this: some 30 working days of 10 hours.</summary>
    public const long DefaultMaxFolderBytes = 2L * 1024 * 1024 * 1024;
    /// <summary>Nothing is written while the disk has less than this free.</summary>
    public const long DefaultMinFreeBytes = 512L * 1024 * 1024;
    /// <summary>What one report takes of the log and of the implement's GPS at most, the newest, before the zip packs
    /// them; the tractor's GPS rows twice that, some 14 hours at 10 a second (170 bytes a row). The zip packs the rows to
    /// about 30 %, the log lines to 9 % and the implement's rows to 13 % (Renato's reports of 5 Dec 2026), so a report
    /// with all three full is some 40 MB, under the 50 MB the report service takes.</summary>
    public const long DefaultReportBytesPerKind = 48L * 1024 * 1024;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private const long TidyEveryMs = 60_000;
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>A kind of file a report takes: its folder in the data folder, its name before the day and its
    /// extension, whether its first line names the columns (given again to a part that starts further in), and how many
    /// times <see cref="DefaultReportBytesPerKind"/> a report takes of it.</summary>
    private sealed record Kind(string Key, string Folder, string Prefix, string Extension, bool HasHeader, int Room);

    private readonly Kind[] _kinds =
    {
        new("gps", FolderName, GpsPrefix, ".csv", true, 2),
        new("log", FolderName, LogPrefix, ".txt", false, 1),
        new("implement", Implement.ImplementGpsLog.FolderName, "ImplementGps_", ".csv", true, 1),
    };

    private readonly GpsDataRecorder _recorder;
    private readonly LogStore _logs;
    private readonly ConfigurationStore _store;
    private readonly ILogger? _log;
    private readonly string _dataFolder, _folder;
    private readonly long _maxFolderBytes, _minFreeBytes, _reportBytesPerKind;
    private readonly Func<DateTime> _now;
    private readonly object _sentLock = new();

    // the writer's own (see the class comment)
    private readonly GpsDataRecorder.GpsRecord[] _rows = new GpsDataRecorder.GpsRecord[600];
    private readonly List<LogEntry> _lines = new();
    private readonly StringBuilder _text = new(1024);
    private readonly DayFile _gps, _logFile;
    private long _gpsNext, _logNext;

    // How far each log store's lines were written, for the process (on Android and iOS the process outlives the
    // backend, and the next backend's service goes on from there instead of writing the log kept again).
    private static readonly ConditionalWeakTable<LogStore, StrongBox<long>> Written = new();
    private long _lastTidyMs = long.MinValue;
    private volatile bool _lowDisk;
    private long _rowsLost, _linesLost, _notWritten;

    private CancellationTokenSource? _stop;
    private Task? _writer;

    public DayLogService(GpsDataRecorder recorder, LogStore logs, ConfigurationStore store, ILoggerFactory? loggers = null,
        string? dataFolder = null, long maxDayFileBytes = DefaultMaxDayFileBytes, long maxFolderBytes = DefaultMaxFolderBytes,
        long minFreeBytes = DefaultMinFreeBytes, long reportBytesPerKind = DefaultReportBytesPerKind,
        Func<DateTime>? localNow = null)
    {
        _recorder = recorder;
        _logs = logs;
        _store = store;
        _log = loggers?.CreateLogger("DayLog");
        _dataFolder = dataFolder ?? AppDataRoot.Documents;
        _folder = Path.Combine(_dataFolder, FolderName);
        _maxFolderBytes = maxFolderBytes;
        _minFreeBytes = minFreeBytes;
        _reportBytesPerKind = reportBytesPerKind;
        _now = localNow ?? (() => DateTime.Now);
        _gps = new DayFile(_folder, GpsPrefix, ".csv", GpsDataRecorder.Header, maxDayFileBytes);
        _logFile = new DayFile(_folder, LogPrefix, ".txt", null, maxDayFileBytes);
        // From the next GPS cycle; the log from its first line (or where the backend before this one in the process
        // stopped), so what the app said as it started is in the day's file.
        _gpsNext = recorder.Total;
        _logNext = Volatile.Read(ref Written.GetOrCreateValue(logs).Value);
    }

    /// <summary>On the host loop, from <c>WebBackend.StartServices</c>: the writer starts.</summary>
    public void Start()
    {
        if (_writer != null) return;
        _stop = new CancellationTokenSource();
        var stop = _stop.Token;
        _writer = Task.Run(() => WriteLoopAsync(stop));
    }

    /// <summary>On the host loop, from <c>WebBackend.StopServices</c>: what is left is written and the files closed,
    /// waited for up to 2 s.</summary>
    public void Stop()
    {
        var writer = _writer;
        if (writer == null) return;
        _stop?.Cancel();
        try { writer.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        _writer = null;
    }

    private async Task WriteLoopAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                bool last = stop.IsCancellationRequested;
                if (!last)
                {
                    try { await Task.Delay(Interval, stop).ConfigureAwait(false); }
                    catch (OperationCanceledException) { last = true; }
                }
                try { Pass(); }
                catch (Exception ex) { _log?.LogWarning(ex, "[DayLog] Writing the day's logs failed"); }
                if (last) break;
            }
        }
        finally
        {
            _gps.Close();
            _logFile.Close();
        }
    }

    /// <summary>One pass of the writer: the GPS rows and log lines made since the last, written and flushed, and once a
    /// minute the disk looked at. The writer's; a test calls it with no writer started.</summary>
    internal void Pass()
    {
        long nowMs = Environment.TickCount64;
        if (_lastTidyMs == long.MinValue || nowMs - _lastTidyMs >= TidyEveryMs)
        {
            _lastTidyMs = nowMs;
            Tidy();
        }
        bool on = _store.ForkExtras.IsOn(ForkExtra.DayLogs);
        bool write = on && !_lowDisk;
        if (!on)
        {   // switched off: the files let go, nothing written, what comes meanwhile passed over
            _gps.Close();
            _logFile.Close();
        }

        int n;
        do
        {
            n = _recorder.CopySince(_gpsNext, _rows, out _gpsNext, out long lost);
            if (!on) continue;
            if (lost > 0) Interlocked.Add(ref _rowsLost, lost);
            if (!write) { Interlocked.Add(ref _notWritten, n); continue; }
            for (int i = 0; i < n; i++)
            {
                _text.Clear();
                GpsDataRecorder.AppendRow(_text, _rows[i]);
                _gps.Write(_rows[i].Timestamp.ToLocalTime(), _text);
            }
        } while (n == _rows.Length);

        _logNext = _logs.CopySince(_logNext, _lines, out long linesLost);
        Volatile.Write(ref Written.GetOrCreateValue(_logs).Value, _logNext);
        if (on)
        {
            if (linesLost > 0) Interlocked.Add(ref _linesLost, linesLost);
            if (!write) Interlocked.Add(ref _notWritten, _lines.Count);
            else
                foreach (var line in _lines)
                {
                    _text.Clear();
                    line.AppendTo(_text);
                    _logFile.Write(line.Timestamp, _text);
                }
        }
        _lines.Clear();
        if (write)
        {
            _gps.Flush();
            _logFile.Flush();
        }
    }

    /// <summary>For tests with no writer started: the files closed, as the writer's end does.</summary>
    internal void CloseFiles()
    {
        _gps.Close();
        _logFile.Close();
    }

    // Once a minute on the writer: the disk's free space, and the folder kept under its size by deleting whole days,
    // the oldest first, never today's nor a day being written.
    private void Tidy()
    {
        bool wasLow = _lowDisk;
        _lowDisk = FreeBytes(_folder) is long free && free < _minFreeBytes;
        if (_lowDisk != wasLow)
        {
            if (_lowDisk) _log?.LogWarning("[DayLog] Less than {Mb} MB free on the disk: the day's logs are not written", _minFreeBytes >> 20);
            else _log?.LogInformation("[DayLog] Room on the disk again: the day's logs are written");
        }
        if (!Directory.Exists(_folder)) return;
        var days = new SortedDictionary<string, List<FileInfo>>(StringComparer.Ordinal);
        long total = 0;
        foreach (var f in new DirectoryInfo(_folder).EnumerateFiles())
        {
            var day = DayOf(f.Name, GpsPrefix, ".csv") ?? DayOf(f.Name, LogPrefix, ".txt");
            if (day == null) continue;
            if (!days.TryGetValue(day, out var list)) days[day] = list = new List<FileInfo>();
            list.Add(f);
            total += f.Length;
        }
        if (total <= _maxFolderBytes) return;
        string today = Day(_now());
        foreach (var (day, files) in days)
        {
            if (total <= _maxFolderBytes) break;
            if (string.CompareOrdinal(day, today) >= 0 || day == _gps.OpenDay || day == _logFile.OpenDay) continue;
            foreach (var f in files)
            {
                long length = f.Length;
                try { f.Delete(); total -= length; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _log?.LogWarning("[DayLog] Could not delete {File}: {Why}", f.Name, ex.Message);
                }
            }
            _log?.LogInformation("[DayLog] Deleted the logs of {Day}: the folder is kept under {Mb} MB", day, _maxFolderBytes >> 20);
        }
    }

    // The free space on the disk that holds the folder, or null when the system can't say.
    private static long? FreeBytes(string folder)
    {
        try
        {
            string at = OperatingSystem.IsWindows() ? Path.GetPathRoot(Path.GetFullPath(folder))! : NearestExisting(folder);
            return new DriveInfo(at).AvailableFreeSpace;
        }
        catch (Exception) { return null; }
    }

    private static string NearestExisting(string folder)
    {
        var d = Path.GetFullPath(folder);
        while (!Directory.Exists(d) && Path.GetDirectoryName(d) is { } up) d = up;
        return d;
    }

    /// <summary>The day in a file's name (<c>gps_yyyy-MM-dd.csv</c>, or <c>..._2.csv</c> and on for another build's
    /// columns), or null for a name that is not one.</summary>
    internal static string? DayOf(string name, string prefix, string extension)
    {
        if (!name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(extension, StringComparison.Ordinal)
            || name.Length < prefix.Length + 10 + extension.Length) return null;
        var day = name.Substring(prefix.Length, 10);
        if (!DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return null;
        var rest = name.Substring(prefix.Length + 10, name.Length - prefix.Length - 10 - extension.Length);
        return rest.Length == 0 || (rest.Length > 1 && rest[0] == '_' && rest.Skip(1).All(char.IsAsciiDigit)) ? day : null;
    }

    private static string Day(DateTime local) => local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>One line for the bug report: the files written today, and what was not written. Any thread.</summary>
    public string Describe()
    {
        if (!_store.ForkExtras.IsOn(ForkExtra.DayLogs)) return "Day logs: off (Fork Extras)";
        var b = new StringBuilder("Day logs: ");
        b.Append(_gps.Describe()).Append("; ").Append(_logFile.Describe());
        long lost = Interlocked.Read(ref _rowsLost), lines = Interlocked.Read(ref _linesLost), not = Interlocked.Read(ref _notWritten);
        if (lost > 0) b.Append(CultureInfo.InvariantCulture, $"; {lost} GPS rows gone from the ring before they were written");
        if (lines > 0) b.Append(CultureInfo.InvariantCulture, $"; {lines} log lines gone before they were written");
        if (not > 0) b.Append(CultureInfo.InvariantCulture, $"; {not} rows and lines not written (disk nearly full)");
        if (_lowDisk) b.Append("; NOT WRITING: the disk is nearly full");
        return b.ToString();
    }

    // ---- The report ---------------------------------------------------------------------------------------------

    /// <summary>A part of a file a report takes: its name, its path, and the bytes from and to (a whole line each).</summary>
    private sealed record Part(Kind Kind, string Name, string Path, long From, long To);

    /// <summary>
    /// Adds to a bug report the day's files written since the last report sent (<see cref="SentFileName"/>; with none
    /// sent yet, today's): the GPS rows, the log lines and the implement's GPS, under <see cref="ReportFolder"/>, each
    /// kind at most the newest <see cref="DefaultReportBytesPerKind"/> (the GPS rows twice that), with <see cref="RangesEntry"/> (read again when
    /// the report is sent) and a README that says what is in and what was left out. A part that starts in the middle of
    /// a file gets the file's first line again (the columns). On the report's own thread: it only reads the files.
    /// </summary>
    public void AddToReport(ZipArchive archive)
    {
        Dictionary<string, (string File, long To)> sent;
        lock (_sentLock) sent = ReadSent();
        string today = Day(_now());
        var ranges = new StringBuilder();
        var readme = new StringBuilder();
        readme.Append("The day's logs written since the last report sent from this computer (Renato's version only;\n")
            .Append("Fork Extras: Whole day's logs). Kept on the computer in the data folder's DayLogs and ImplementGps.\n")
            .Append("  gps_*.csv: every GPS cycle, the columns of gps_data_log.csv (timestamp = UTC time of day).\n")
            .Append("  log_*.txt: every line of the app's log, as logs.txt (local time), Debug lines too.\n")
            .Append("  ImplementGps_*.csv: the implement's GPS (Network IO, Implement GPS), when it was on.\n")
            .Append(CultureInfo.InvariantCulture, $"Made {_now():yyyy-MM-dd HH:mm:ss} (local). {Describe()}\n\n");
        bool any = false;
        foreach (var kind in _kinds)
        {
            sent.TryGetValue(kind.Key, out var mark);
            var parts = Unsent(kind, mark.File, mark.To, today, out long leftOut);
            foreach (var p in parts)
            {
                Copy(archive, p);
                any = true;
                ranges.Append(CultureInfo.InvariantCulture, $"{kind.Key}\t{p.Name}\t{p.From}\t{p.To}\n");
                readme.Append(CultureInfo.InvariantCulture, $"{p.Name}: ")
                    .Append(p.From == 0 ? "the whole file" : string.Create(CultureInfo.InvariantCulture, $"from byte {p.From}"))
                    .Append(CultureInfo.InvariantCulture, $", {(p.To - p.From) / 1048576.0:0.0} MB\n");
            }
            if (leftOut > 0)
                readme.Append(CultureInfo.InvariantCulture,
                    $"Left out of {kind.Key}: {leftOut / 1048576.0:0.0} MB written before that (a report takes {(_reportBytesPerKind * kind.Room) >> 20} MB of it at most), still on the computer.\n");
        }
        if (!any) readme.Append("Nothing written since the last report sent.\n");
        AddText(archive, RangesEntry, ranges.ToString());
        AddText(archive, ReadmeEntry, readme.ToString());
    }

    // The parts of one kind's files not sent yet: from what was sent (that file from its end, the later ones whole), or
    // with nothing sent yet today's; the newest kept up to the report's room, the rest counted as left out.
    private List<Part> Unsent(Kind kind, string? sentFile, long sentTo, string today, out long leftOut)
    {
        leftOut = 0;
        var parts = new List<Part>();
        string dir = Path.Combine(_dataFolder, kind.Folder);
        if (!Directory.Exists(dir)) return parts;
        var names = Directory.GetFiles(dir, kind.Prefix + "*" + kind.Extension)
            .Select(f => Path.GetFileName(f))
            .Where(n => DayOf(n, kind.Prefix, kind.Extension) != null)
            .OrderBy(n => n, StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (sentFile == null ? DayOf(name, kind.Prefix, kind.Extension) != today : string.CompareOrdinal(name, sentFile) < 0)
                continue;
            string path = Path.Combine(dir, name);
            long to, from = name == sentFile ? sentTo : 0;
            try { to = LastLineEnd(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (to < from) from = 0; // not the file that was sent (made again)
            if (to > from) parts.Add(new Part(kind, name, path, from, to));
        }
        long room = _reportBytesPerKind * kind.Room;
        for (int i = parts.Count - 1; i >= 0; i--)
        {
            var p = parts[i];
            long length = p.To - p.From;
            if (length <= room) { room -= length; continue; }
            long from = room <= 0 ? p.To : NextLineStart(p.Path, p.To - room, p.To);
            leftOut += from - p.From;
            for (int j = 0; j < i; j++) leftOut += parts[j].To - parts[j].From;
            parts.RemoveRange(0, i);
            if (from >= p.To) parts.RemoveAt(0);
            else parts[0] = p with { From = from };
            break;
        }
        return parts;
    }

    // Opened for reading beside the writer (which may be adding to it), and for its deletion.
    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>The file's length up to the end of its last whole line (a line being written is left out).</summary>
    internal static long LastLineEnd(string path)
    {
        using var f = OpenShared(path);
        long end = f.Length;
        var buffer = new byte[4096];
        while (end > 0)
        {
            int n = (int)Math.Min(buffer.Length, end);
            f.Position = end - n;
            f.ReadExactly(buffer, 0, n);
            int at = Array.LastIndexOf(buffer, (byte)'\n', n - 1);
            if (at >= 0) return end - n + at + 1;
            end -= n;
        }
        return 0;
    }

    /// <summary>The first line's start at or after <paramref name="at"/> (just after a line's end), or
    /// <paramref name="to"/> with none before it.</summary>
    internal static long NextLineStart(string path, long at, long to)
    {
        if (at <= 0) return 0;
        using var f = OpenShared(path);
        f.Position = at - 1; // the byte before: a line's end there makes `at` a line's start
        var buffer = new byte[4096];
        long pos = at - 1;
        while (pos < to)
        {
            int n = f.Read(buffer, 0, (int)Math.Min(buffer.Length, to - pos));
            if (n <= 0) break;
            int i = Array.IndexOf(buffer, (byte)'\n', 0, n);
            if (i >= 0) return Math.Min(to, pos + i + 1);
            pos += n;
        }
        return to;
    }

    private static void Copy(ZipArchive archive, Part p)
    {
        var entry = archive.CreateEntry(ReportFolder + p.Name, CompressionLevel.Optimal);
        using var output = entry.Open();
        using var input = OpenShared(p.Path);
        if (p.From > 0 && p.Kind.HasHeader)
        {   // the file's first line, the columns, before a part from further in
            var first = new byte[64 * 1024];
            int n = input.Read(first, 0, first.Length);
            int end = Array.IndexOf(first, (byte)'\n', 0, Math.Max(0, n));
            if (end >= 0) output.Write(first, 0, end + 1);
        }
        input.Position = p.From;
        var buffer = new byte[81920];
        long left = p.To - p.From;
        while (left > 0)
        {
            int n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (n <= 0) break;
            output.Write(buffer, 0, n);
            left -= n;
        }
    }

    private static void AddText(ZipArchive archive, string name, string text)
    {
        using var w = new StreamWriter(archive.CreateEntry(name).Open(), Utf8);
        w.Write(text);
    }

    /// <summary>
    /// A report was sent (the outbox's task): what its <see cref="RangesEntry"/> says it took is now sent, so the next
    /// report starts after it. A report sent later than a newer one (it waited in the outbox) moves nothing back. A
    /// report with none is left alone.
    /// </summary>
    public void MarkSent(string zipPath)
    {
        var took = new Dictionary<string, (string File, long To)>(StringComparer.Ordinal);
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = zip.GetEntry(RangesEntry);
            if (entry == null) return;
            using var r = new StreamReader(entry.Open(), Utf8);
            while (r.ReadLine() is { } line)
            {
                var f = line.Split('\t');
                if (f.Length < 4 || _kinds.All(k => k.Key != f[0]) || f[1] != Path.GetFileName(f[1])
                    || !long.TryParse(f[3], NumberStyles.None, CultureInfo.InvariantCulture, out long to)) continue;
                if (!took.TryGetValue(f[0], out var had) || Later(f[1], to, had)) took[f[0]] = (f[1], to);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _log?.LogWarning("[DayLog] Could not read what the report sent took ({Zip}): {Why}", Path.GetFileName(zipPath), ex.Message);
            return;
        }
        if (took.Count == 0) return;
        lock (_sentLock)
        {
            var sent = ReadSent();
            bool changed = false;
            foreach (var (kind, at) in took)
                if (!sent.TryGetValue(kind, out var had) || Later(at.File, at.To, had))
                {
                    sent[kind] = at;
                    changed = true;
                }
            if (!changed) return;
            try { WriteSent(sent); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log?.LogWarning("[DayLog] Could not keep what the report sent took: {Why}", ex.Message);
            }
        }
    }

    private static bool Later(string file, long to, (string File, long To) than)
    {
        int c = string.CompareOrdinal(file, than.File);
        return c > 0 || (c == 0 && to > than.To);
    }

    private string SentPath => Path.Combine(_folder, SentFileName);

    // Under _sentLock.
    private Dictionary<string, (string File, long To)> ReadSent()
    {
        var sent = new Dictionary<string, (string File, long To)>(StringComparer.Ordinal);
        try
        {
            if (!File.Exists(SentPath)) return sent;
            foreach (var line in File.ReadAllLines(SentPath, Utf8))
            {
                var f = line.Split('\t');
                if (f.Length >= 3 && long.TryParse(f[2], NumberStyles.None, CultureInfo.InvariantCulture, out long to))
                    sent[f[0]] = (f[1], to);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.LogWarning("[DayLog] Could not read what the reports sent took: {Why}", ex.Message);
        }
        return sent;
    }

    // Under _sentLock: written aside, then put in the file's place whole.
    private void WriteSent(Dictionary<string, (string File, long To)> sent)
    {
        Directory.CreateDirectory(_folder);
        var text = new StringBuilder();
        foreach (var (kind, at) in sent.OrderBy(k => k.Key, StringComparer.Ordinal))
            text.Append(CultureInfo.InvariantCulture, $"{kind}\t{at.File}\t{at.To}\n");
        string aside = SentPath + ".new";
        File.WriteAllText(aside, text.ToString(), Utf8);
        File.Move(aside, SentPath, overwrite: true);
    }

    // ---- One kind of day file, written by the writer --------------------------------------------------------------

    /// <summary>The file of the day being written for one kind: opened on the first line of a day, given its columns
    /// when new, stopped at its size; a day's file begun with other columns (another build's) is left as it is and the
    /// rows go to <c>..._2</c>, as the implement's GPS file does. The writer's only, but <see cref="Describe"/>.</summary>
    private sealed class DayFile
    {
        private readonly string _folder, _prefix, _extension;
        private readonly string? _header;
        private readonly long _max;
        private StreamWriter? _w;
        private DateTime _date = DateTime.MinValue;
        private long _size, _dropped;
        private bool _failed, _full;
        private volatile string? _name, _error, _openDay;

        public DayFile(string folder, string prefix, string extension, string? header, long max)
        {
            _folder = folder;
            _prefix = prefix;
            _extension = extension;
            _header = header;
            _max = max;
        }

        /// <summary>The day of the file being written (<c>yyyy-MM-dd</c>), or null.</summary>
        public string? OpenDay => _openDay;

        public void Write(DateTime local, StringBuilder line)
        {
            if (_failed) { _dropped++; return; }
            try
            {
                if (_w == null || local.Date != _date) Open(local.Date);
                long bytes = Environment.NewLine.Length;
                foreach (var chunk in line.GetChunks()) bytes += Utf8.GetByteCount(chunk.Span);
                if (_size + bytes > _max)
                {
                    _dropped++;
                    _full = true;
                    _error = string.Create(CultureInfo.InvariantCulture, $"the day's file is full ({_max >> 20} MB)");
                    return;
                }
                _w!.Write(line);
                _w.WriteLine();
                Interlocked.Add(ref _size, bytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Fail(ex);
            }
        }

        /// <summary>Once a pass: what was written goes to the disk; after a failure the next line tries again.</summary>
        public void Flush()
        {
            _failed = false;
            if (_w == null) return;
            try
            {
                _w.Flush();
                if (!_full) _error = null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Fail(ex); }
        }

        private void Fail(Exception ex)
        {
            _dropped++;
            _failed = true;
            _error = ex.Message;
            try { _w?.Dispose(); } catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException) { }
            _w = null;
            _openDay = null;
        }

        private void Open(DateTime date)
        {
            Close();
            Directory.CreateDirectory(_folder);
            string day = Day(date);
            string path = FileOfDay(day);
            var info = new FileInfo(path);
            long size = info.Exists ? info.Length : 0;
            var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete);
            bool cut = size > 0 && EndsMidLine(path);
            _w = new StreamWriter(stream, Utf8, 64 * 1024);
            if (cut)
            {   // a line the app was writing when it stopped: ended, so the next row is a row of its own
                _w.WriteLine();
                size += Environment.NewLine.Length;
            }
            if (size == 0 && _header != null)
            {
                _w.WriteLine(_header);
                size += Utf8.GetByteCount(_header) + Environment.NewLine.Length;
            }
            Interlocked.Exchange(ref _size, size);
            _date = date;
            _full = false;
            _openDay = day;
            _name = FolderName + "/" + Path.GetFileName(path);
        }

        public void Close()
        {
            if (_w == null) return;
            try { _w.Dispose(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _error = ex.Message; }
            _w = null;
            _openDay = null;
        }

        private string FileOfDay(string day)
        {
            string path = Path.Combine(_folder, _prefix + day + _extension);
            for (int k = 2; _header != null && HasOtherColumns(path); k++)
                path = Path.Combine(_folder, string.Create(CultureInfo.InvariantCulture, $"{_prefix}{day}_{k}{_extension}"));
            return path;
        }

        private bool HasOtherColumns(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0) return false;
            using var r = new StreamReader(OpenShared(path), Utf8);
            return r.ReadLine() != _header;
        }

        private static bool EndsMidLine(string path)
        {
            using var f = OpenShared(path);
            if (f.Length == 0) return false;
            f.Position = f.Length - 1;
            return f.ReadByte() != '\n';
        }

        public string Describe()
        {
            var name = _name;
            var b = new StringBuilder(name ?? _prefix + "(none yet)");
            if (name != null) b.Append(CultureInfo.InvariantCulture, $" {Interlocked.Read(ref _size) / 1048576.0:0.0} MB");
            if (_dropped > 0) b.Append(CultureInfo.InvariantCulture, $", {_dropped} not written");
            if (_error is { } e) b.Append(", ").Append(e);
            return b.ToString();
        }
    }
}
