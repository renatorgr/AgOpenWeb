// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgOpenWeb.Models.Job;
using AgOpenWeb.Services.Storage;

namespace AgOpenWeb.Services.Fields;

/// <summary>
/// Reads and writes <c>job.json</c> per-session metadata under
/// <c>&lt;FieldDirectory&gt;/jobs/&lt;TaskName&gt;/job.json</c>.
/// Coverage and section-log binaries live next to the json but are
/// owned by other services.
/// </summary>
public static class JobJsonService
{
    private const string JobsFolder = "jobs";
    private const string JobFileName = "job.json";

    /// <summary>
    /// The folder under <c>jobs/</c> that coverage painted with no job is autosaved to (#1244): a
    /// power cut or a crash then loses nothing. It has no job.json, so it is never listed as a job;
    /// no job may take its name. A clean close or exit removes it; one found when the field opens
    /// was left by a session that ended without saving, and is kept as a job
    /// (<see cref="AgOpenWeb.Services.Interfaces.IJobService.KeepUnsavedCoverage"/>).
    /// </summary>
    public const string UnsavedTaskName = "_unsaved";

    /// <summary>
    /// The job.json version this build writes. A new member doesn't change it (a reader ignores
    /// it, a writer keeps it: <see cref="Job.UnknownProperties"/>); a change of meaning raises it.
    /// A job in a newer version, or whose coverage is (<see cref="Coverage.CoverageTileStore"/>),
    /// is listed but never written: <see cref="IsNewerFormat"/>.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: true) }
    };

    public static string JobsRoot(string fieldDirectory) =>
        Path.Combine(fieldDirectory, JobsFolder);

    public static string JobDirectory(string fieldDirectory, string taskName) =>
        Path.Combine(JobsRoot(fieldDirectory), taskName);

    public static string JobFilePath(string fieldDirectory, string taskName) =>
        Path.Combine(JobDirectory(fieldDirectory, taskName), JobFileName);

    public static bool Exists(string fieldDirectory, string taskName) => IsThere(JobFilePath(fieldDirectory, taskName));

    // The copy of the save before alone is a job too: a power cut as the file is replaced can leave that (Windows moves
    // the old one aside, then the new one in).
    private static bool IsThere(string path) => File.Exists(path) || File.Exists(path + AtomicJsonFile.BackupSuffix);

    /// <summary>
    /// List task names of every job in this field's <c>jobs/</c> folder.
    /// Order is filesystem-defined; callers should sort by metadata.
    /// </summary>
    public static IReadOnlyList<string> ListTaskNames(string fieldDirectory)
    {
        var root = JobsRoot(fieldDirectory);
        if (!Directory.Exists(root)) return Array.Empty<string>();

        return Directory.GetDirectories(root)
            .Where(d => IsThere(Path.Combine(d, JobFileName)))
            .Select(Path.GetFileName)
            .Where(n => !string.IsNullOrEmpty(n) && n != UnsavedTaskName) // (given its job.json, not its name yet: SaveUnsavedAs)
            .Cast<string>()
            .ToArray();
    }

    /// <summary>
    /// Write a <c>job.json</c>, creating the
    /// <c>&lt;field&gt;/jobs/&lt;TaskName&gt;/</c> folder if needed.
    /// Caller owns deciding what <see cref="Job.TaskName"/> is — if the
    /// folder name needs to change, rename it and re-save.
    /// </summary>
    public static void Save(Job job, string fieldDirectory)
    {
        lock (FileGate) SaveOne(job, fieldDirectory, null);
    }

    /// <summary>Write the job.json of the work done with no job into the folder it is kept in
    /// (<see cref="UnsavedTaskName"/>), before that folder is given the job's name.</summary>
    public static void SaveUnsavedAs(Job job, string fieldDirectory)
    {
        lock (FileGate) SaveOne(job, fieldDirectory, null, UnsavedTaskName);
    }

    /// <summary>
    /// Write the job's job.json with another work type, the job itself left as it is (Fields and Jobs' Set on
    /// Job, fork): the caller gives the job the type once it is saved, so a save that fails changes nothing.
    /// False when nothing was written: the job.json is a newer build's (it may have become one since a check).
    /// </summary>
    public static bool TrySaveWithWorkType(Job job, string fieldDirectory, string workType)
    {
        lock (FileGate) return SaveOne(job, fieldDirectory, dto => dto.WorkType = workType);
    }

    /// <summary>Saves a job with this treatment record in place of its own (none: no record), without giving it to the
    /// job: false for a newer build's job.json, which is never written. Fork only (<c>TreatmentRecordService</c>).</summary>
    public static bool TrySaveWithTreatment(Job job, string fieldDirectory, TreatmentRecord? treatment)
    {
        lock (FileGate) return SaveOne(job, fieldDirectory, dto => dto.Treatment = JobDto.WriteTreatment(treatment));
    }

    /// <summary>A job.json read for a bug report (<see cref="WithoutTreatment"/>), never in the middle of a save.</summary>
    public static string ReadWithoutTreatment(string path)
    {
        lock (FileGate) return WithoutTreatment(AtomicJsonFile.ReadAllText(path));
    }

    /// <summary>A job.json's text without its treatment record, for a bug report: the record holds who applied it and
    /// their card number. As it is with no record; a file with one that does not read is told as such, not copied.</summary>
    public static string WithoutTreatment(string json)
    {
        const string member = "treatment";
        if (!json.Contains(member, StringComparison.OrdinalIgnoreCase)) return json;
        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(json) is System.Text.Json.Nodes.JsonObject o)
            {
                foreach (var key in o.Select(p => p.Key).Where(k => k.Equals(member, StringComparison.OrdinalIgnoreCase)).ToArray())
                    o.Remove(key);
                return o.ToJsonString(SerializerOptions);
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException) { }
        return "(left out: this job.json has a treatment record and does not read)";
    }

    // One job.json read or written at a time in the process: the coverage autosave saves the job from its worker
    // (fork) while the host loop can save it (a job ended or suspended) or read it (the jobs list), and two writes of
    // one file at once could leave the end of one after the other, or a read take half of one (Sourcery on fork #326).
    private static readonly object FileGate = new();

    private static bool SaveOne(Job job, string fieldDirectory, Action<JobDto>? change, string? folder = null)
    {
        if (string.IsNullOrWhiteSpace(fieldDirectory))
            throw new ArgumentException("fieldDirectory must be set", nameof(fieldDirectory));
        if (string.IsNullOrWhiteSpace(job.TaskName))
            throw new ArgumentException("Job.TaskName must be set", nameof(job));

        var dir = JobDirectory(fieldDirectory, folder ?? job.TaskName);
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

        var path = Path.Combine(dir, JobFileName);
        // A newer build's job: read, never written. By its coverage too, which this build shows as none: the worked area
        // kept in the job.json was replaced by 0 as the field closed.
        if (IsThere(path) && IsNewerJob(dir))
            return false;

        var dto = JobDto.FromJob(job);
        change?.Invoke(dto);
        var json = JsonSerializer.Serialize(dto, SerializerOptions);
        // Whole, on the disk, the one before kept (.bak): written over in place every 30 s while working, a power cut could
        // leave it cut short, and the job with its painted area was no longer listed.
        AtomicJsonFile.WriteAtomic(path, json);
        return true;
    }

    /// <summary>
    /// The job was saved by a newer build, its job.json or its coverage, in a format this one
    /// doesn't fully understand: it is listed, but its coverage isn't loaded and nothing is
    /// written to it, so this build can't overwrite what it doesn't understand.
    /// </summary>
    public static bool IsNewerFormat(string fieldDirectory, string taskName) => IsNewerJob(JobDirectory(fieldDirectory, taskName));

    /// <summary><see cref="IsNewerFormat"/> of a job by its folder, as the coverage map knows it.</summary>
    public static bool IsNewerJob(string jobDirectory) =>
        SchemaVersionOf(Path.Combine(jobDirectory, JobFileName)) > CurrentSchemaVersion
        || new Coverage.CoverageTileStore(jobDirectory).IsNewerFormat;

    /// <summary>A job.json's schemaVersion; 1 when it has none, or there is no readable file.</summary>
    private static int SchemaVersionOf(string path)
    {
        if (!File.Exists(path)) return CurrentSchemaVersion;
        try
        {
            using var doc = JsonDocument.Parse(AtomicJsonFile.ReadAllText(path));
            foreach (var p in doc.RootElement.EnumerateObject())
                if (string.Equals(p.Name, "schemaVersion", StringComparison.OrdinalIgnoreCase)
                    && p.Value.TryGetInt32(out int v))
                    return Math.Max(1, v);
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException) { }
        return CurrentSchemaVersion;
    }

    /// <summary>
    /// Load a single job by task name. Returns null if the directory or
    /// <c>job.json</c> is missing. A damaged one is read from the copy of the save before; with none, a job
    /// with a painted area is made again from its folder, so that can still be opened (any other is an exception). One another program holds is an
    /// <see cref="IOException"/>, never its older copy.
    /// </summary>
    public static Job? Load(string fieldDirectory, string taskName)
    {
        var path = JobFilePath(fieldDirectory, taskName);
        lock (FileGate)
        {
            if (!IsThere(path)) return null;
            var read = AtomicJsonFile.Read<JobDto>(path, SerializerOptions, quarantineOnFailure: false);
            if (read.Held) throw new IOException($"{JobFileName} of '{taskName}' is in use by another program");
            if (read.Recovered)
            {
                // Whole again at once: the next save would put the damaged one in the place of its good copy.
                try { AtomicJsonFile.WriteWhole(path, AtomicJsonFile.ReadAllText(path + AtomicJsonFile.BackupSuffix)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            var fieldName = ResolveFieldName(fieldDirectory);
            if (read.Value is { } dto) return dto.ToJob(fieldName: fieldName, taskName: taskName);
            if (!Directory.Exists(Path.Combine(Path.GetDirectoryName(path)!, "coverage")))
                throw new InvalidDataException($"{JobFileName} of '{taskName}' does not read");
            var when = Directory.GetLastWriteTime(Path.GetDirectoryName(path)!);
            return new Job
            {
                FieldName = fieldName,
                TaskName = taskName,
                Notes = "This job's file was damaged: its painted area is kept, its notes and times are not.",
                StartedAt = when,
                LastOpenedAt = when,
                Status = JobStatus.InProgress,
            };
        }
    }

    /// <summary>
    /// Load every job in this field's <c>jobs/</c> folder. Skips one another
    /// program holds, or that is damaged with nothing painted — caller can log the skip if desired by listing task
    /// names separately.
    /// </summary>
    public static IReadOnlyList<Job> LoadAll(string fieldDirectory)
    {
        var taskNames = ListTaskNames(fieldDirectory);
        var jobs = new List<Job>(taskNames.Count);
        foreach (var name in taskNames)
        {
            try
            {
                var job = Load(fieldDirectory, name);
                if (job != null) jobs.Add(job);
            }
            catch
            {
                // intentionally swallow per-job parse errors here so one
                // bad job.json doesn't block the rest of the listing.
            }
        }
        return jobs;
    }

    private static string ResolveFieldName(string fieldDirectory) =>
        Path.GetFileName(fieldDirectory.TrimEnd(Path.DirectorySeparatorChar)) ?? string.Empty;

    private sealed class JobDto
    {
        public int SchemaVersion { get; set; }
        public Guid Id { get; set; }
        public string? FieldName { get; set; }
        public string? TaskName { get; set; }
        public string? WorkType { get; set; }
        public string? Notes { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }
        public DateTime? LastOpenedAt { get; set; }
        // Read leniently: a status a newer build added must not make the job unreadable (it would
        // drop out of the list). Such a job is never written, so the stand-in is never saved.
        public JsonElement? Status { get; set; }
        public double DistanceTraveledMeters { get; set; }
        public double AreaWorkedHectares { get; set; }
        public int UTurnCount { get; set; }
        public double WorkSeconds { get; set; }
        public double WorkPaintedSqM { get; set; }
        public double SectionsOnSeconds { get; set; }
        public JobRig? Rig { get; set; }
        /// <summary>The job's report (fork only, <c>JobReportService</c>); none for a job saved before it. Read
        /// leniently, as the status is: a report that does not read is none, and the job is still listed.</summary>
        public JsonElement? Report { get; set; }
        /// <summary>The treatment recorded in the job (fork only, <c>TreatmentRecordService</c>); read leniently too, and
        /// held to its limits as it is read (<see cref="TreatmentRecord.Cleaned"/>): the file can be edited by hand.</summary>
        public JsonElement? Treatment { get; set; }

        /// <summary>Members this build doesn't read, kept as they were.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Other { get; set; }

        public static JobDto FromJob(Job j) => FromJob(j, j.Work, j.Report, j.Treatment);

        /// <summary><paramref name="work"/> is the job's totals taken once: this runs on the coverage autosave's
        /// worker while the host loop samples the job's pace, and the three numbers written are one sample's.</summary>
        private static JobDto FromJob(Job j, JobWorkTotals work, JobReport? report, TreatmentRecord? treatment) => new()
        {
            SchemaVersion = CurrentSchemaVersion,
            Id = j.Id,
            FieldName = j.FieldName,
            TaskName = j.TaskName,
            WorkType = j.WorkType,
            Notes = j.Notes,
            StartedAt = j.StartedAt,
            EndedAt = j.EndedAt,
            LastOpenedAt = j.LastOpenedAt,
            Status = JsonSerializer.SerializeToElement(j.Status, SerializerOptions),
            DistanceTraveledMeters = j.DistanceTraveledMeters,
            AreaWorkedHectares = j.AreaWorkedHectares,
            UTurnCount = j.UTurnCount,
            WorkSeconds = work.WorkSeconds,
            WorkPaintedSqM = work.WorkPaintedSqM,
            SectionsOnSeconds = work.SectionsOnSeconds,
            Rig = j.Rig,
            Report = report != null ? JsonSerializer.SerializeToElement(report, SerializerOptions) : null,
            Treatment = WriteTreatment(treatment),
            Other = j.UnknownProperties?.ToDictionary(p => p.Key, p => p.Value),
        };

        public Job ToJob(string fieldName, string taskName) => new()
        {
            Id = Id == Guid.Empty ? Guid.NewGuid() : Id,
            // The folders it is in, not the names in the file: a field copied with its work has the first field's name in
            // its jobs, and they were opened and saved there.
            FieldName = fieldName,
            TaskName = taskName,
            WorkType = WorkType ?? string.Empty,
            Notes = Notes ?? string.Empty,
            StartedAt = StartedAt ?? DateTime.Now,
            EndedAt = EndedAt,
            LastOpenedAt = LastOpenedAt ?? DateTime.Now,
            Status = ReadStatus(Status),
            DistanceTraveledMeters = DistanceTraveledMeters,
            AreaWorkedHectares = AreaWorkedHectares,
            UTurnCount = UTurnCount,
            Work = new JobWorkTotals(WorkSeconds, WorkPaintedSqM, SectionsOnSeconds),
            Rig = Rig,
            Report = ReadReport(Report),
            Treatment = ReadTreatment(Treatment),
            UnknownProperties = Other,
        };

        internal static JsonElement? WriteTreatment(TreatmentRecord? t) =>
            t != null ? JsonSerializer.SerializeToElement(t, SerializerOptions) : null;

        private static TreatmentRecord? ReadTreatment(JsonElement? e)
        {
            if (e is not { ValueKind: JsonValueKind.Object } o) return null;
            try
            {
                return o.Deserialize<TreatmentRecord>(SerializerOptions)?.Cleaned();
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException
                                           or FormatException or ArgumentException)
            {
                return null;
            }
        }

        private static JobReport? ReadReport(JsonElement? e)
        {
            if (e is not { ValueKind: JsonValueKind.Object } o) return null;
            try
            {
                var r = o.Deserialize<JobReport>(SerializerOptions);
                if (r == null) return null;
                var reasons = (r.OffReasons ?? Array.Empty<JobReportReason>())
                    .Where(x => x != null && !string.IsNullOrEmpty(x.Reason) && x.Count > 0).ToArray();
                return r with { OffReasons = reasons };
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException
                                           or FormatException or ArgumentException)
            {
                return null;
            }
        }

        private static JobStatus ReadStatus(JsonElement? e)
        {
            if (e is { ValueKind: JsonValueKind.String } s && Enum.TryParse<JobStatus>(s.GetString(), true, out var named))
                return named;
            if (e is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out int i) && Enum.IsDefined(typeof(JobStatus), i))
                return (JobStatus)i;
            return JobStatus.InProgress;
        }
    }
}
