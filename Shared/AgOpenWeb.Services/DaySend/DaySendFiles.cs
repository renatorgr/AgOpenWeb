// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AgOpenWeb.Services.Calibration;
using AgOpenWeb.Services.Fields;
using AgOpenWeb.Services.HandTests;
using AgOpenWeb.Services.Implement;
using AgOpenWeb.Services.Logging;
using AgOpenWeb.Services.Storage;

namespace AgOpenWeb.Services.DaySend;

/// <summary>Where the files of a day are read from: the data folder (its <c>DayLogs</c>, <c>ImplementGps</c> and
/// <c>Calibrations</c>) and the fields' folder.</summary>
public sealed record DaySendRoots(string DataFolder, string FieldsFolder);

/// <summary>A day sent: its day (<c>yyyy-MM-dd</c>), what its files were when sent (<see cref="DaySendFiles.Sources"/>'s
/// signature), the folder they went to, the names written there, and when.</summary>
public sealed record DaySendRecord(string Day, string Signature, string Folder, IReadOnlyList<string> Names, DateTimeOffset SentAt);

/// <summary>What one day's send did: sent (with its record), nothing new since the last send, nothing at all that day, or
/// failed (<see cref="Error"/>); the bytes written, and what was left out and why.</summary>
public sealed record DaySendOutcome(string Day, DaySendRecord? Record, bool Unchanged, bool Nothing, string? Error,
    long Bytes, IReadOnlyList<string> LeftOut);

/// <summary>A day's files, found by <see cref="DaySendFiles.Sources"/>: the day logs' GPS rows and lines, the implement's
/// GPS rows, and the jobs worked that day with their fields and the calibrations kept that day (each with its name in the
/// zip), what was left out, and a signature of them all (their names, sizes and times).</summary>
public sealed record DaySources(string Day, IReadOnlyList<string> Gps, IReadOnlyList<string> Log, IReadOnlyList<string> Implement,
    IReadOnlyList<(string Path, string Entry)> Jobs, IReadOnlyList<string> LeftOut, string Signature)
{
    public bool IsEmpty => Gps.Count == 0 && Log.Count == 0 && Implement.Count == 0 && Jobs.Count == 0;
}

/// <summary>
/// The day's work sent to a shared folder (fork only; the Fork Extras page's box
/// <i>Send the Day's Work</i>): the files of a day packed in zips of at most <see cref="MaxZipBytes"/> each and put in
/// <c>&lt;shared folder&gt;/Work records/</c>. No state and no thread of its own: <see cref="DaySendService"/> runs it on a
/// worker, one send at a time, with what it was handed.
/// <para>
/// The names, each with the day and the computer (<see cref="HandTestSharedFolder.ComputerPart"/>), so two computers
/// never write over each other's: <c>gps_&lt;day&gt;_&lt;PC&gt;.zip</c> (the day logs' GPS rows),
/// <c>log_&lt;day&gt;_&lt;PC&gt;.zip</c> (the day's log lines), <c>ImplementGps_&lt;day&gt;_&lt;PC&gt;.zip</c> (the implement's
/// GPS), <c>jobs_&lt;day&gt;_&lt;PC&gt;.zip</c> (the jobs worked that day, the files of their fields and the calibrations kept
/// that day), each followed by <c>_2</c>, <c>_3</c> ... when one zip does not hold it all, and
/// <c>day_&lt;day&gt;_&lt;PC&gt;.txt</c>, what each zip holds and what was left out, written last. A file of rows is cut at a
/// line's end, its next piece in the next zip as <c>&lt;name&gt;.part2.csv</c> with the columns' line first again.
/// </para>
/// <para>
/// Never in them (Renato's rule): the settings (<c>appsettings.json</c>), AgShare's link (<c>agshare.txt</c>), the NTRIP
/// casters (none of their files is read), a job's treatment record (<c>treatment.txt</c>, and its part of
/// <c>job.json</c>: <see cref="JobJsonService.ReadWithoutTreatment"/>, as a bug report) and the fields' pictures.
/// </para>
/// </summary>
public static class DaySendFiles
{
    /// <summary>The folder in the shared folder the day's work goes to.</summary>
    public const string SubFolder = "Work records";

    /// <summary>The most one zip may be: under the 10 MB a cloud drive's connector reads (Google Drive's).</summary>
    public const long MaxZipBytes = 9L * 1024 * 1024;

    /// <summary>A field's file larger than this is left out (said in the day's list).</summary>
    public const long MaxFieldFileBytes = 5L * 1024 * 1024;

    public const string GpsPrefix = "gps_", LogPrefix = "log_", ImplementPrefix = "ImplementGps_", JobsPrefix = "jobs_", ListPrefix = "day_";

    private static readonly string[] Pictures = [".png", ".jpg", ".jpeg", ".tif", ".tiff", ".bmp", ".webp", ".gif"];
    private static readonly string[] Leftovers = [".tmp", ".moving", ".before-move", ".restoring", ".bak"];

    /// <summary>The folder the day's work goes to in <paramref name="shared"/>.</summary>
    public static string Destination(string shared) => Path.Combine(shared, SubFolder);

    /// <summary>The day's files: the day logs of <paramref name="day"/> (<c>yyyy-MM-dd</c>, the computer's own day, as the
    /// files are named), the implement's GPS of that day, every job with a file written that day (its folder, its field's
    /// own files beside it) and every field with a file of its own written that day, and the calibrations written that
    /// day. Never throws: a folder that can't be read is said in <see cref="DaySources.LeftOut"/>.</summary>
    public static DaySources Sources(DaySendRoots roots, string day)
    {
        var leftOut = new List<string>();
        var gps = DayFiles(Path.Combine(roots.DataFolder, DayLogService.FolderName), DayLogService.GpsPrefix, ".csv", day, leftOut);
        var log = DayFiles(Path.Combine(roots.DataFolder, DayLogService.FolderName), DayLogService.LogPrefix, ".txt", day, leftOut);
        var implement = DayFiles(Path.Combine(roots.DataFolder, ImplementGpsLog.FolderName), ImplementGpsLog.FilePrefix, ".csv", day, leftOut);
        var jobs = new List<(string, string)>();
        AddFields(roots.FieldsFolder, day, jobs, leftOut);
        AddCalibrations(Path.Combine(roots.DataFolder, CalibrationHistoryService.FolderName), day, jobs, leftOut);

        var sig = new StringBuilder();
        foreach (var f in gps.Concat(log).Concat(implement)) sig.Append(Stamp(f, Path.GetFileName(f)));
        foreach (var (path, entry) in jobs) sig.Append(Stamp(path, entry));
        string signature = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sig.ToString())));
        return new DaySources(day, gps, log, implement, jobs, leftOut, signature);
    }

    /// <summary>
    /// Sends <paramref name="day"/>'s files to <see cref="Destination"/> of <paramref name="shared"/>: packed in
    /// <paramref name="work"/> (a folder of this computer's, emptied first), then each copied there aside and moved into
    /// place, the day's list last, then the names written for that day before (<paramref name="before"/>) that this send
    /// did not write again deleted there (only names of this computer's, as this class writes them). Nothing is written
    /// when the day's files are as when <paramref name="before"/> was sent to the same folder, unless
    /// <paramref name="force"/>, nor when the day has none. Never throws.
    /// </summary>
    public static DaySendOutcome Send(DaySendRoots roots, string shared, string day, string computer, DaySendRecord? before,
        bool force, string work, string build, DateTimeOffset now, long cap = MaxZipBytes)
    {
        string dest = Destination(shared);
        DaySources sources;
        try { sources = Sources(roots, day); }
        catch (Exception ex) when (IsFileError(ex)) { return Failed(day, "its files could not be listed: " + ex.Message); }
        if (sources.IsEmpty) return new DaySendOutcome(day, null, false, true, null, 0, sources.LeftOut);
        if (!force && before is { } b && b.Signature == sources.Signature && SameFolder(b.Folder, dest))
            return new DaySendOutcome(day, null, true, false, null, 0, sources.LeftOut);
        if (!Directory.Exists(shared)) return Failed(day, "the shared folder is not there: " + shared);

        string pc = HandTestSharedFolder.ComputerPart(computer);
        var leftOut = new List<string>(sources.LeftOut);
        var made = new List<(string Name, string Path, string Holds)>();
        try
        {
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            Directory.CreateDirectory(work);
            PackLines(work, $"{GpsPrefix}{day}_{pc}", sources.Gps, true, cap, made, leftOut);
            PackLines(work, $"{LogPrefix}{day}_{pc}", sources.Log, false, cap, made, leftOut);
            PackLines(work, $"{ImplementPrefix}{day}_{pc}", sources.Implement, true, cap, made, leftOut);
            PackFiles(work, $"{JobsPrefix}{day}_{pc}", sources.Jobs, cap, made, leftOut);

            string listName = $"{ListPrefix}{day}_{pc}.txt";
            string listPath = Path.Combine(work, listName);
            File.WriteAllText(listPath, DayList(day, pc, build, now, made, leftOut), new UTF8Encoding(false));

            Directory.CreateDirectory(dest);
            RemoveLeftCopies(dest, pc, now);
            long bytes = 0;
            var names = new List<string>();
            foreach (var (name, path, _) in made.Append((listName, listPath, "")))
            {
                bytes += new FileInfo(path).Length;
                PutInPlace(path, Path.Combine(dest, name));
                names.Add(name);
            }
            if (before is not null && SameFolder(before.Folder, dest))
                foreach (var old in before.Names.Except(names, StringComparer.OrdinalIgnoreCase))
                    if (IsOursFor(old, day, pc)) TryDelete(Path.Combine(dest, old));
            return new DaySendOutcome(day, new DaySendRecord(day, sources.Signature, dest, names, now), false, false, null, bytes, leftOut);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return Failed(day, ex.Message);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (IsFileError(ex)) { }
        }
    }

    /// <summary>A name this class writes for <paramref name="day"/> and the computer <paramref name="pc"/> (as
    /// <see cref="HandTestSharedFolder.ComputerPart"/> gives it): the only names a send deletes.</summary>
    public static bool IsOursFor(string name, string day, string pc)
    {
        if (name.IndexOfAny(['/', '\\']) >= 0 || name.Contains("..", StringComparison.Ordinal)) return false;
        if (name.Equals($"{ListPrefix}{day}_{pc}.txt", StringComparison.Ordinal)) return true;
        foreach (var prefix in new[] { GpsPrefix, LogPrefix, ImplementPrefix, JobsPrefix })
        {
            string start = $"{prefix}{day}_{pc}";
            if (!name.StartsWith(start, StringComparison.Ordinal) || !name.EndsWith(".zip", StringComparison.Ordinal)) continue;
            var rest = name[start.Length..^4];
            if (rest.Length == 0 || (rest.Length > 1 && rest[0] == '_' && rest.Skip(1).All(char.IsAsciiDigit))) return true;
        }
        return false;
    }

    // A day's files of one kind, in the order they were written (`_10` after `_2`). A file of rows still being written
    // is taken as far as its last whole line when it is packed.
    private static List<string> DayFiles(string folder, string prefix, string extension, string day, List<string> leftOut)
    {
        var found = new List<string>();
        try
        {
            if (!Directory.Exists(folder)) return found;
            foreach (var path in Directory.EnumerateFiles(folder, prefix + day + "*" + extension))
                if (DayLogService.DayOf(Path.GetFileName(path), prefix, extension) == day) found.Add(path);
        }
        catch (Exception ex) when (IsFileError(ex)) { leftOut.Add(Path.GetFileName(folder) + ": could not be listed: " + ex.Message); }
        found.Sort((a, b2) =>
        {
            var pa = DayLogService.Place(Path.GetFileName(a), prefix, extension);
            var pb = DayLogService.Place(Path.GetFileName(b2), prefix, extension);
            int c = pa.Number.CompareTo(pb.Number);
            return c != 0 ? c : string.CompareOrdinal(a, b2);
        });
        return found;
    }

    // Each field with a file written that day: its own files (not its pictures, not agshare.txt, none over
    // MaxFieldFileBytes) and each of its jobs with a file written that day (not treatment.txt).
    private static void AddFields(string fieldsFolder, string day, List<(string, string)> files, List<string> leftOut)
    {
        IEnumerable<string> fields;
        try { fields = Directory.Exists(fieldsFolder) ? Directory.EnumerateDirectories(fieldsFolder).OrderBy(d => d, StringComparer.Ordinal).ToList() : []; }
        catch (Exception ex) when (IsFileError(ex)) { leftOut.Add("Fields: could not be listed: " + ex.Message); return; }
        foreach (var field in fields)
        {
            string fieldName = Path.GetFileName(field);
            try
            {
                var jobs = new List<string>();
                string jobsFolder = Path.Combine(field, "jobs");
                if (Directory.Exists(jobsFolder))
                    foreach (var job in Directory.EnumerateDirectories(jobsFolder).OrderBy(d => d, StringComparer.Ordinal))
                        if (Directory.EnumerateFiles(job, "*", SearchOption.AllDirectories).Any(f => WrittenOn(f, day) && !IsTreatment(f)))
                            jobs.Add(job);
                var own = Directory.EnumerateFiles(field).OrderBy(f => f, StringComparer.Ordinal).ToList();
                if (jobs.Count == 0 && !own.Any(f => WrittenOn(f, day) && Sendable(f))) continue;
                foreach (var f in own)
                {
                    string name = Path.GetFileName(f);
                    if (!Sendable(f)) continue;
                    if (new FileInfo(f).Length > MaxFieldFileBytes) { leftOut.Add($"Fields/{fieldName}/{name}: over {MaxFieldFileBytes / (1024 * 1024)} MB"); continue; }
                    files.Add((f, $"Fields/{fieldName}/{name}"));
                }
                foreach (var job in jobs)
                    foreach (var f in Directory.EnumerateFiles(job, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
                    {
                        if (IsTreatment(f) || IsLeftover(f) || IsSecret(f)) continue;
                        string rel = Path.GetRelativePath(field, f).Replace('\\', '/');
                        files.Add((f, $"Fields/{fieldName}/{rel}"));
                    }
            }
            catch (Exception ex) when (IsFileError(ex)) { leftOut.Add($"Fields/{fieldName}: could not be read: {ex.Message}"); }
        }
    }

    private static void AddCalibrations(string folder, string day, List<(string, string)> files, List<string> leftOut)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var f in Directory.EnumerateFiles(folder, "*.jsonl").OrderBy(f => f, StringComparer.Ordinal))
                if (WrittenOn(f, day)) files.Add((f, $"{CalibrationHistoryService.FolderName}/{Path.GetFileName(f)}"));
        }
        catch (Exception ex) when (IsFileError(ex)) { leftOut.Add("Calibrations: could not be listed: " + ex.Message); }
    }

    // A field's own file that may go: not its pictures, not AgShare's link, not a file left by a save or a move.
    private static bool Sendable(string path)
    {
        string name = Path.GetFileName(path);
        if (IsSecret(path)) return false;
        if (Pictures.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase))) return false;
        return !IsLeftover(path);
    }

    // AgShare's link and the settings (which hold the NTRIP and AgShare logins): never sent, wherever they are.
    private static bool IsSecret(string path)
    {
        string name = Path.GetFileName(path);
        return name.Equals("agshare.txt", StringComparison.OrdinalIgnoreCase) || name.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLeftover(string path) =>
        Leftovers.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    private static bool IsTreatment(string path) =>
        Path.GetFileName(path).Equals(TreatmentRecordService.TextFileName, StringComparison.OrdinalIgnoreCase);

    private static bool WrittenOn(string path, string day) =>
        File.GetLastWriteTime(path).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) == day;

    private static string Stamp(string path, string name)
    {
        var info = new FileInfo(path);
        return string.Create(CultureInfo.InvariantCulture, $"{name}|{(info.Exists ? info.Length : -1)}|{(info.Exists ? info.LastWriteTimeUtc.Ticks : 0)}\n");
    }

    // Files of rows (or lines) into zips of at most `cap`, cut at a line's end: a piece after the first gets the columns'
    // line first (`withHeader`) and the name `<name>.partN<ext>`.
    private static void PackLines(string work, string zipBase, IReadOnlyList<string> files, bool withHeader, long cap,
        List<(string, string, string)> made, List<string> leftOut)
    {
        int index = 0, piece = 1, number = 1;
        long from = 0;
        while (index < files.Count)
        {
            string zipName = number == 1 ? zipBase + ".zip" : $"{zipBase}_{number}.zip";
            string zipPath = Path.Combine(work, zipName);
            var holds = new List<string>();
            using (var stream = new FileStream(zipPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                while (index < files.Count)
                {
                    string file = files[index], name = Path.GetFileName(file);
                    long end;
                    try { end = DayLogService.LastLineEnd(file); }
                    catch (Exception ex) when (IsFileError(ex)) { leftOut.Add($"{name}: could not be read: {ex.Message}"); index++; from = 0; piece = 1; continue; }
                    if (from >= end) { index++; from = 0; piece = 1; continue; }
                    string entry = piece == 1 ? name : $"{Path.GetFileNameWithoutExtension(name)}.part{piece}{Path.GetExtension(name)}";
                    byte[] header = withHeader && from > 0 ? DayLogService.FirstLine(file) : [];
                    long at = DayLogService.CopyLines(archive, entry, file, from, end, header, () => stream.Position, cap - DayLogService.ZipTail);
                    if (at == from)
                    {
                        if (holds.Count > 0) break; // the next zip
                        leftOut.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: a line from byte {from} on is longer than a zip may be"));
                        index++; from = 0; piece = 1;
                        continue;
                    }
                    holds.Add(string.Create(CultureInfo.InvariantCulture, $"{entry}: {name} bytes {from} to {at}"));
                    if (at >= end) { index++; from = 0; piece = 1; }
                    else { from = at; piece++; break; }
                }
            }
            if (holds.Count == 0) { File.Delete(zipPath); continue; }
            made.Add((zipName, zipPath, string.Join("; ", holds)));
            number++;
        }
    }

    // Whole files into zips of at most `cap`; a job.json without its treatment record. A file that does not fit an empty
    // zip is left out.
    private static void PackFiles(string work, string zipBase, IReadOnlyList<(string Path, string Entry)> files, long cap,
        List<(string, string, string)> made, List<string> leftOut)
    {
        int index = 0, number = 1;
        long room = cap - DayLogService.ZipTail;
        while (index < files.Count)
        {
            string zipName = number == 1 ? zipBase + ".zip" : $"{zipBase}_{number}.zip";
            string zipPath = Path.Combine(work, zipName);
            int count = 0;
            using (var stream = new FileStream(zipPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                while (index < files.Count)
                {
                    var (path, entry) = files[index];
                    byte[]? text = null;
                    long length;
                    try
                    {
                        if (Path.GetFileName(path).Equals("job.json", StringComparison.OrdinalIgnoreCase))
                            text = Encoding.UTF8.GetBytes(JobJsonService.ReadWithoutTreatment(path));
                        length = text?.Length ?? new FileInfo(path).Length;
                    }
                    catch (Exception ex) when (IsFileError(ex)) { leftOut.Add($"{entry}: could not be read: {ex.Message}"); index++; continue; }
                    if (stream.Position + DayLogService.MostPacked(length) > room)
                    {
                        if (count > 0) break; // the next zip
                        leftOut.Add($"{entry}: larger than a zip may be");
                        index++;
                        continue;
                    }
                    try
                    {
                        using var output = archive.CreateEntry(entry, CompressionLevel.Optimal).Open();
                        if (text is not null) output.Write(text);
                        else
                        {
                            using var input = DayLogService.OpenShared(path);
                            CopyAtMost(input, output, length); // a file still growing: as long as it was measured
                        }
                    }
                    catch (Exception ex) when (IsFileError(ex)) { leftOut.Add($"{entry}: could not be read: {ex.Message}"); }
                    count++;
                    index++;
                }
            }
            if (count == 0) { File.Delete(zipPath); continue; }
            made.Add((zipName, zipPath, string.Create(CultureInfo.InvariantCulture, $"{count} files of the fields worked that day and the calibrations")));
            number++;
        }
    }

    private static void CopyAtMost(Stream input, Stream output, long length)
    {
        var buffer = new byte[81920];
        for (long left = length; left > 0;)
        {
            int n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (n <= 0) break;
            output.Write(buffer, 0, n);
            left -= n;
        }
    }

    // What each zip holds, for whoever reads them (the tests ticked from the work records, a person).
    private static string DayList(string day, string pc, string build, DateTimeOffset now, IReadOnlyList<(string Name, string Path, string Holds)> made,
        IReadOnlyList<string> leftOut)
    {
        var sb = new StringBuilder();
        sb.Append("AgOpenWeb: the day's work of ").Append(day).Append(", computer ").Append(pc).Append(", build ").Append(build).Append('\n');
        sb.Append("Sent ").Append(now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)).Append('\n');
        sb.Append('\n');
        foreach (var (name, path, holds) in made)
            sb.Append(name).Append(string.Create(CultureInfo.InvariantCulture, $" ({new FileInfo(path).Length / 1024.0 / 1024.0:0.0} MB): ")).Append(holds).Append('\n');
        if (!made.Any(m => m.Name.StartsWith(GpsPrefix, StringComparison.Ordinal)))
            sb.Append("No GPS rows of the whole day: Fork Extras › Whole day's logs kept is off, or nothing was written that day.\n");
        if (leftOut.Count > 0)
        {
            sb.Append("\nLeft out:\n");
            foreach (var l in leftOut) sb.Append("- ").Append(l).Append('\n');
        }
        sb.Append("\nNever sent: the settings (appsettings.json), AgShare's link (agshare.txt), the NTRIP casters, the treatment records, the fields' pictures.\n");
        return sb.ToString();
    }

    // Copied aside in the folder and moved over the one there: a cloud drive never uploads half a zip. The copy's name
    // starts with "~", so whatever takes the day's files by their names' start never takes it.
    private static void PutInPlace(string from, string to)
    {
        string tmp = Path.Combine(Path.GetDirectoryName(to)!, "~" + Guid.NewGuid().ToString("N")[..8] + "_" + Path.GetFileName(to) + ".tmp");
        try
        {
            File.Copy(from, tmp, overwrite: true);
            AtomicJsonFile.MoveIntoPlace(tmp, to);
            tmp = "";
        }
        finally
        {
            if (tmp.Length > 0) TryDelete(tmp);
        }
    }

    /// <summary>
    /// The copies aside (<see cref="PutInPlace"/>) of this computer's names that an app closed in the middle of a send left
    /// in <paramref name="dest"/>, deleted once 10 minutes old (a send's copy is moved into place within seconds).
    /// </summary>
    internal static void RemoveLeftCopies(string dest, string pc, DateTimeOffset now)
    {
        try
        {
            foreach (var path in Directory.EnumerateFiles(dest, "~*.tmp"))
            {
                string name = Path.GetFileName(path);
                if (name.Length < 15 || name[9] != '_' || !name[1..9].All(char.IsAsciiHexDigit)) continue;
                string inner = name[10..^4];
                if (!IsOursAnyDay(inner, pc)) continue;
                if (now.UtcDateTime - File.GetLastWriteTimeUtc(path) < TimeSpan.FromMinutes(10)) continue;
                TryDelete(path);
            }
        }
        catch (Exception ex) when (IsFileError(ex)) { }
    }

    private static bool IsOursAnyDay(string name, string pc)
    {
        foreach (var prefix in new[] { GpsPrefix, LogPrefix, ImplementPrefix, JobsPrefix, ListPrefix })
            if (name.StartsWith(prefix, StringComparison.Ordinal) && name.Length >= prefix.Length + 10
                && IsOursFor(name, name.Substring(prefix.Length, 10), pc))
                return true;
        return false;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (IsFileError(ex)) { }
    }

    private static bool SameFolder(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static DaySendOutcome Failed(string day, string why) => new(day, null, false, false, why, 0, []);

    internal static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidDataException or ArgumentException;
}
