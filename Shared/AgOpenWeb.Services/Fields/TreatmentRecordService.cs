// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Job;
using AgOpenWeb.Services.GeoJson;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Storage;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Fields;

/// <summary>
/// The record of a plant-protection treatment applied in a job (fork only; Fields and Jobs › pick a job › Treatment
/// Record). A professional user keeps a record of every application (in Portugal, Lei n.º 26/2013); a tester's was on
/// paper, with the litres read off the sprayer. The operator types what only they know (the crop, what it is against,
/// the products with their registration and dose, the water planned, who applied it and with what), and beside it the
/// app puts what it measured: the ground the job painted (<see cref="ICoverageMapService.ActualAreaCovered"/> for the
/// job in use, else what the job kept) and the litres the sprayer's module counted (the job's report,
/// <see cref="JobReport.Litres"/>), and works out each product's quantity from its dose. Either can be typed over.
/// The record is kept in the job's job.json (<see cref="Job.Treatment"/>), written as <see cref="TextFileName"/> beside it,
/// and every saved record of the year goes into one table of the season in the data folder
/// (<see cref="SeasonFolder"/>/treatments_&lt;year&gt;.csv, one row a product), made again from every job at each save.
/// It holds what Implementing Regulation (EU) 2023/564 asks of a treatment of surfaces (and Portugal's DGAV model): the
/// type of use, the date and start time, the crop's EPPO code and BBCH stage, the parcel numbers and a point inside the
/// field's boundary (worked out here as the record is saved, <see cref="InteriorPoint"/>), the area, and each product
/// with its authorisation number and its rate per hectare in L or kg. Neither the record nor the season's table goes
/// into a bug report or the day's work sent to the shared folder.
///
/// <para>Thread: the host loop owns it: every member is called there (the wiring's commands), checked with
/// <see cref="OwnerThread"/>. It keeps no state of its own; the record is the job's, replaced whole
/// (<see cref="Job.Treatment"/>), as the coverage autosave writes job.json from its worker.</para>
/// </summary>
public sealed class TreatmentRecordService
{
    /// <summary>The file a job's record is written to, in its folder.</summary>
    public const string TextFileName = "treatment.txt";

    /// <summary>The folder of the season's tables, in the data folder.</summary>
    public const string SeasonFolder = "Treatments";

    /// <summary>The most jobs read to find the last record to start a new one from.</summary>
    public const int MostJobsLookedAt = 200;

    private readonly IJobService _jobs;
    private readonly ICoverageMapService _coverage;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<TreatmentRecordService> _logger;
    private readonly Func<string> _dataRoot;

    public TreatmentRecordService(IJobService jobs, ICoverageMapService coverage, IUiDispatcher dispatcher,
        ILogger<TreatmentRecordService> logger, Func<string>? dataRoot = null)
    {
        _jobs = jobs;
        _coverage = coverage;
        _dispatcher = dispatcher;
        _logger = logger;
        _dataRoot = dataRoot ?? (() => AppDataRoot.Documents);
    }

    /// <summary>The time the records are made at (a test sets it).</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>A job's record as the page shows it, with what was measured and worked out; null when there is no such job.
    /// A job with no record gets one to start from: the last record of its field (its crop, target, products, water,
    /// parcels and people), else the last anywhere (its holder, people and sprayer), dated the job's start. The point
    /// shown is the record's, else the one a save would put in (from the field's boundary; none without one).</summary>
    public TreatmentView? ViewOf(string fieldName, string taskName)
    {
        OwnerThread.Assert(_dispatcher, "The treatment record");
        var (job, live) = JobOf(fieldName, taskName);
        if (job == null) return null;
        var record = job.Treatment;
        var start = record ?? StartFrom(job);
        var (measuredHa, measuredLitres) = Measured(job, live);
        var point = record is { Latitude: { } la, Longitude: { } lo } ? (la, lo) : PointOf(_jobs.JobFolder(fieldName, taskName));
        return new TreatmentView(job.FieldName, job.TaskName, job.WorkType, job.StartedAt, live, record != null, start,
            measuredHa, measuredLitres, Worked(start, measuredHa, measuredLitres), TreatmentRecord.DoseUnits,
            TreatmentRecord.UseType, point?.Lat, point?.Lon);
    }

    /// <summary>Saves a job's record (none: takes its record away) in its job.json, writes it as
    /// <see cref="TextFileName"/> beside it and makes the season's table again. Returns what to tell the operator;
    /// <paramref name="saved"/> says whether the job has it (a file beside it that could not be written is told too).</summary>
    public string Save(string fieldName, string taskName, TreatmentRecord? typed, out bool saved)
    {
        saved = false;
        OwnerThread.Assert(_dispatcher, "The treatment record");
        var (job, _) = JobOf(fieldName, taskName);
        var folder = _jobs.JobFolder(fieldName, taskName);
        if (job == null || folder == null) return "That job is not there any more";
        var record = typed?.Cleaned();
        if (typed != null && record == null) return "Nothing to save: give the products, the crop or who applied it";
        if (record != null && record.Date == null) record = (record with { Date = job.StartedAt }).Cleaned()!;
        if (record != null)
        {
            // The point is the app's, never a screen's: from the field's boundary now, else the one the record had.
            var point = PointOf(folder) ?? (job.Treatment is { Latitude: { } la, Longitude: { } lo } ? (la, lo) : null);
            string start = record.StartTime.Length > 0 ? record.StartTime
                : record.Date?.Date == job.StartedAt.Date ? job.StartedAt.ToString("HH:mm", CultureInfo.InvariantCulture) : "";
            record = (record with { StartTime = start, Latitude = point?.Lat, Longitude = point?.Lon }).Cleaned()!;
        }
        int? yearBefore = job.Treatment?.Date?.Year;
        if (!_jobs.SetTreatment(fieldName, taskName, record))
            return "The treatment record could not be saved: the job's file was refused or is a newer version's";
        saved = true;
        _logger.LogInformation("[Treatment] {What} for {Field} / {Job}", record == null ? "Record taken away" : "Record saved",
            fieldName, taskName);

        string? fault = null;
        string txt = Path.Combine(folder, TextFileName);
        try
        {
            if (record == null) { if (File.Exists(txt)) File.Delete(txt); }
            else if (ViewOf(fieldName, taskName) is { } view) Storage.AtomicJsonFile.WriteWhole(txt, TextOf(view, Now()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "[Treatment] {File} not written", TextFileName);
            fault = TextFileName;
        }
        foreach (int year in new[] { record?.Date?.Year, yearBefore }.OfType<int>().Distinct())
            if (!WriteSeason(year)) fault = fault == null ? SeasonFileName(year) : fault + " and " + SeasonFileName(year);

        if (record == null) return fault == null ? "Treatment record taken away" : "Treatment record taken away; not written: " + fault;
        return fault == null
            ? $"Treatment record saved: jobs/{taskName}/{TextFileName}, and the season's table {SeasonFolder}/{SeasonFileName(record.Date!.Value.Year)}"
            : "Treatment record saved in the job; not written: " + fault;
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonIn = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };

    /// <summary><see cref="Save"/> with the record as a screen sent it, one JSON object (empty: take the record away). A
    /// record that does not read changes nothing.</summary>
    public string SaveJson(string fieldName, string taskName, string json, out bool saved)
    {
        saved = false;
        OwnerThread.Assert(_dispatcher, "The treatment record");
        if (string.IsNullOrWhiteSpace(json)) return Save(fieldName, taskName, null, out saved);
        TreatmentRecord? typed;
        try
        {
            typed = System.Text.Json.JsonSerializer.Deserialize<TreatmentRecord>(json, JsonIn);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or InvalidOperationException
                                       or FormatException or ArgumentException)
        {
            _logger.LogWarning("[Treatment] A record that does not read was refused: {Why}", ex.Message);
            return "The treatment record was not saved: it did not read";
        }
        if (typed == null) return "The treatment record was not saved: it did not read";
        return Save(fieldName, taskName, typed, out saved);
    }

    /// <summary>The name of a season's table.</summary>
    public static string SeasonFileName(int year) => FormattableString.Invariant($"treatments_{year}.csv");

    /// <summary>What a record comes to with this ground and these litres: the ground and litres used (typed, else
    /// measured), the spray per hectare, each product's quantity (L or kg) and rate per hectare (L/ha or kg/ha: a dose per
    /// hectolitre by the spray per hectare applied, else the one planned) and the first day to harvest.</summary>
    public static TreatmentWorked Worked(TreatmentRecord? r, double measuredHa, double measuredLitres)
    {
        double ha = r?.AreaHa ?? measuredHa, litres = r?.Litres ?? measuredLitres;
        double perHa = double.IsFinite(ha) && ha > 0 && double.IsFinite(litres) ? litres / ha : double.NaN;
        double sprayPerHa = double.IsFinite(perHa) && perHa > 0 ? perHa : r?.WaterLha ?? double.NaN;
        var products = r?.Products ?? Array.Empty<TreatmentProduct>();
        var quantities = products.Select(p => TreatmentRecord.QuantityOf(p, ha, litres)).ToArray();
        var rates = products.Select(p => TreatmentRecord.RateOf(p, sprayPerHa)).ToArray();
        int? days = products.Select(p => p.SafetyDays).Max();
        DateTime? harvest = r?.Date is { } d && days is { } n ? d.AddDays(n) : null;
        return new TreatmentWorked(ha, litres, perHa, quantities, harvest, rates);
    }

    /// <summary>A record as text, a line a value (English, as the log; numbers with a point).</summary>
    public static string TextOf(TreatmentView v, DateTime made)
    {
        var c = CultureInfo.InvariantCulture;
        var r = v.Record ?? throw new ArgumentException("No record to write", nameof(v));
        var w = v.Worked;
        string N(double x, string f) => double.IsFinite(x) ? x.ToString(f, c) : "-";
        string Q(double? x) => x is { } q ? q.ToString("0.####", c) : "-";
        var sb = new StringBuilder();
        sb.AppendLine("Plant-protection treatment record");
        sb.AppendLine("Type of use: treatment of surfaces");
        sb.AppendLine(c, $"Farm or company: {Or(r.Holder)}");
        sb.AppendLine(c, $"Field: {v.Field}");
        sb.AppendLine(c, $"Parcels: {Or(r.Parcels)}");
        sb.AppendLine(c, $"Location: {(r.Latitude is { } la && r.Longitude is { } lo ? Coord(la) + ", " + Coord(lo) + " (latitude, longitude: a point inside the field's boundary)" : "-")}");
        sb.AppendLine(c, $"Job: {v.Job}");
        sb.AppendLine(c, $"Date: {r.Date?.ToString("yyyy-MM-dd", c) ?? "-"}, started {Or(r.StartTime)}");
        sb.AppendLine(c, $"Crop: {Or(r.Crop)}, EPPO code {Or(r.CropEppo)}, BBCH {Or(r.Bbch)}");
        sb.AppendLine(c, $"Against / for: {Or(r.Target)}");
        sb.AppendLine(c, $"Ground treated: {N(w.Hectares, "0.00")} ha{(r.AreaHa != null ? " (typed)" : " (measured)")}");
        sb.AppendLine(c, $"Spray used: {N(w.Litres, "0")} L{(r.Litres != null ? " (typed)" : " (sprayer module)")}");
        sb.AppendLine(c, $"Spray per hectare: {N(w.LitresPerHa, "0")} L/ha, planned {(r.WaterLha is { } planned ? planned.ToString("0", c) : "-")} L/ha");
        sb.AppendLine("Products:");
        if (r.Products.Count == 0) sb.AppendLine("  -");
        for (int i = 0; i < r.Products.Count; i++)
        {
            var p = r.Products[i];
            sb.AppendLine(c, $"  {p.Name}, registration {Or(p.Registration)}, active substance {Or(p.ActiveSubstance)}");
            sb.AppendLine(c, $"    dose {(p.Dose is { } d ? d.ToString("0.###", c) : "-")} {p.DoseUnit} = {Q(w.RatesPerHa[i])} {TreatmentRecord.RateUnitOf(p.DoseUnit)}, used {Q(w.Quantities[i])} {TreatmentRecord.QuantityUnitOf(p.DoseUnit)}, safety interval {(p.SafetyDays is { } s ? s.ToString(c) + " days" : "-")}");
            if (p.Seller.Length > 0 || p.SellerLicence.Length > 0)
                sb.AppendLine(c, $"    bought from {Or(p.Seller)}, licence {Or(p.SellerLicence)}");
        }
        sb.AppendLine(c, $"Harvest from: {w.HarvestFrom?.ToString("yyyy-MM-dd", c) ?? "-"}");
        sb.AppendLine(c, $"Applied by: {Or(r.Applicator)}, applicator's card {Or(r.ApplicatorLicence)}");
        sb.AppendLine(c, $"Equipment: {Or(r.Equipment)}");
        if (r.Notes.Length > 0) sb.AppendLine(c, $"Notes: {r.Notes}");
        sb.AppendLine(c, $"Written: {made.ToString("yyyy-MM-dd HH:mm", c)} by AgOpenWeb");
        return sb.ToString();
    }

    /// <summary>The header of a season's table: one row a product, every value Implementing Regulation (EU) 2023/564
    /// asks for in a column of its own (machine-readable), the record's own after them.</summary>
    public static readonly string[] SeasonColumns =
    {
        "date", "start_time", "use_type", "holder", "field", "parcels", "latitude", "longitude", "job", "crop",
        "crop_eppo", "bbch", "target", "area_ha", "applicator", "applicator_card", "product", "registration",
        "active_substance", "seller", "seller_licence", "dose", "dose_unit", "rate_per_ha", "rate_unit", "quantity",
        "quantity_unit", "spray_l", "spray_l_ha", "planned_l_ha", "safety_days", "harvest_from", "equipment", "notes",
    };

    /// <summary>The rows of one record in the season's table: one a product (one with no product when there is none).</summary>
    public static IEnumerable<string[]> SeasonRows(string field, string job, TreatmentRecord r, TreatmentWorked w)
    {
        var c = CultureInfo.InvariantCulture;
        string N(double x, string f) => double.IsFinite(x) ? x.ToString(f, c) : "";
        string[] Row(TreatmentProduct? p, double? rate, double? q) => new[]
        {
            r.Date?.ToString("yyyy-MM-dd", c) ?? "", r.StartTime, TreatmentRecord.UseType, r.Holder, field, r.Parcels,
            r.Latitude is { } la ? Coord(la) : "", r.Longitude is { } lo ? Coord(lo) : "", job, r.Crop, r.CropEppo, r.Bbch,
            r.Target, N(w.Hectares, "0.00"), r.Applicator, r.ApplicatorLicence, p?.Name ?? "", p?.Registration ?? "",
            p?.ActiveSubstance ?? "", p?.Seller ?? "", p?.SellerLicence ?? "", p?.Dose?.ToString("0.###", c) ?? "",
            p?.DoseUnit ?? "", rate?.ToString("0.####", c) ?? "", p != null ? TreatmentRecord.RateUnitOf(p.DoseUnit) : "",
            q?.ToString("0.####", c) ?? "", p != null ? TreatmentRecord.QuantityUnitOf(p.DoseUnit) : "", N(w.Litres, "0"),
            N(w.LitresPerHa, "0"), r.WaterLha?.ToString("0", c) ?? "", p?.SafetyDays?.ToString(c) ?? "",
            w.HarvestFrom?.ToString("yyyy-MM-dd", c) ?? "", r.Equipment, r.Notes,
        };
        if (r.Products.Count == 0) { yield return Row(null, null, null); yield break; }
        for (int i = 0; i < r.Products.Count; i++) yield return Row(r.Products[i], w.RatesPerHa[i], w.Quantities[i]);
    }

    /// <summary>A latitude or longitude as written: six decimals (about 0.1 m), a point.</summary>
    private static string Coord(double x) => x.ToString("0.000000", CultureInfo.InvariantCulture);

    /// <summary>A point inside the field's boundary of the job in this folder (WGS84, six decimals); null with no field
    /// file, no boundary, or one that does not read. The job's folder is &lt;field&gt;/jobs/&lt;task&gt;.</summary>
    private (double Lat, double Lon)? PointOf(string? jobFolder)
    {
        string? fieldDir = jobFolder == null ? null : Path.GetDirectoryName(Path.GetDirectoryName(jobFolder));
        if (fieldDir == null || !GeoJsonFieldService.Exists(fieldDir)) return null;
        try
        {
            var (field, _) = GeoJsonFieldService.Load(fieldDir);
            if (field.Boundary?.OuterBoundary is not { IsValid: true } outer) return null;
            static List<(double E, double N)> Ring(BoundaryPolygon b) => b.Points.Select(p => (p.Easting, p.Northing)).ToList();
            var holes = field.Boundary.InnerBoundaries.Where(b => b.IsValid)
                .Select(b => (IReadOnlyList<(double E, double N)>)Ring(b)).ToList();
            if (InteriorPoint.Of(Ring(outer), holes) is not { } p) return null;
            var plane = new LocalPlane(new Wgs84(field.Origin.Latitude, field.Origin.Longitude), new SharedFieldProperties());
            var w = plane.ConvertGeoCoordToWgs84(new GeoCoord(p.Northing, p.Easting));
            if (!double.IsFinite(w.Latitude) || !double.IsFinite(w.Longitude)) return null;
            return (Math.Round(w.Latitude, 6), Math.Round(w.Longitude, 6));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
                                       or FormatException or InvalidOperationException or ArgumentException)
        {
            _logger.LogWarning("[Treatment] No point from {Field}'s boundary: {Why}", Path.GetFileName(fieldDir), ex.Message);
            return null;
        }
    }

    /// <summary>One line of the table: each cell quoted when it needs it, and a cell a spreadsheet would read as a
    /// formula (=, +, -, @ first) given a ' first, as a field or a product named so must not run in it.</summary>
    public static string CsvLine(IEnumerable<string> cells) => string.Join(",", cells.Select(Cell));

    private static string Cell(string s)
    {
        s ??= "";
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0]) && !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            s = "'" + s;
        return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    /// <summary>Makes a season's table again from every job's record of that year, oldest first; none: the table goes.</summary>
    private bool WriteSeason(int year)
    {
        string folder = Path.Combine(_dataRoot(), SeasonFolder), path = Path.Combine(folder, SeasonFileName(year));
        try
        {
            var rows = new List<(DateTime Date, string Field, string Job, IEnumerable<string[]> Rows)>();
            foreach (var s in _jobs.ListAllJobs())
            {
                var (job, live) = JobOf(s.FieldName, s.TaskName);
                if (job?.Treatment is not { Date: { } d } r || d.Year != year) continue;
                var (ha, litres) = Measured(job, live);
                rows.Add((d, job.FieldName, job.TaskName,
                    SeasonRows(job.FieldName, job.TaskName, r, Worked(r, ha, litres)).ToList()));
            }
            if (rows.Count == 0) { if (File.Exists(path)) File.Delete(path); return true; }
            var sb = new StringBuilder();
            sb.Append(CsvLine(SeasonColumns)).Append("\r\n");
            foreach (var x in rows.OrderBy(x => x.Date).ThenBy(x => x.Field, StringComparer.Ordinal).ThenBy(x => x.Job, StringComparer.Ordinal))
                foreach (var cells in x.Rows) sb.Append(CsvLine(cells)).Append("\r\n");
            Directory.CreateDirectory(folder);
            string aside = path + ".new";
            File.WriteAllText(aside, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            AtomicJsonFile.MoveIntoPlace(aside, path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "[Treatment] {File} not written", SeasonFileName(year));
            return false;
        }
    }

    /// <summary>The job, the one in use (its object, which the coverage autosave writes) or read from its file.</summary>
    private (Job? Job, bool Live) JobOf(string fieldName, string taskName)
    {
        var active = _jobs.ActiveJob;
        if (active != null && active.FieldName == fieldName && active.TaskName == taskName) return (active, true);
        return (_jobs.GetJob(fieldName, taskName), false);
    }

    /// <summary>What the app measured in a job: the ground covered, counted once (hectares; the map's for the job in use,
    /// else what its report kept, else for a job from before that what it painted working), and the sprayer's litres.
    /// NaN: not known.</summary>
    private (double Hectares, double Litres) Measured(Job job, bool live)
    {
        var report = job.Report;
        double sqM = live ? _coverage.ActualAreaCovered
            : report is { CoveredSqM: > 0 } ? report.CoveredSqM
            : job.Work.WorkPaintedSqM;
        return (double.IsFinite(sqM) && sqM > 0 ? sqM / 10_000 : double.NaN,
            report is { Litres: > 0 } ? report.Litres : double.NaN);
    }

    /// <summary>A record to start a job's from: the last of its field, else the people and sprayer of the last anywhere;
    /// dated the job's start, with no ground, litres or notes of its own. Null when no job has one.</summary>
    private TreatmentRecord? StartFrom(Job job)
    {
        TreatmentRecord? field = null, any = null;
        foreach (var s in _jobs.ListAllJobs().Take(MostJobsLookedAt))
        {
            if (s.FieldName == job.FieldName && s.TaskName == job.TaskName) continue;
            var r = _jobs.GetJob(s.FieldName, s.TaskName)?.Treatment;
            if (r == null) continue;
            any ??= r;
            if (s.FieldName == job.FieldName) { field = r; break; }
        }
        var last = field ?? any;
        if (last == null) return null;
        var start = last with
        {
            Date = job.StartedAt.Date, StartTime = job.StartedAt.ToString("HH:mm", CultureInfo.InvariantCulture),
            Bbch = "", AreaHa = null, Litres = null, Notes = "", Latitude = null, Longitude = null,
        };
        return field != null ? start
            : start with
            {
                Crop = "", CropEppo = "", Target = "", Parcels = "", Products = Array.Empty<TreatmentProduct>(), WaterLha = null,
            };
    }

    private static string Or(string s) => string.IsNullOrWhiteSpace(s) ? "-" : s;
}

/// <summary>What a record comes to (<see cref="TreatmentRecordService.Worked"/>): the ground and litres used (typed, else
/// measured; NaN: not known), the spray per hectare, each product's quantity in L or kg (null: not known), the first day
/// to harvest (the date and the longest safety interval), and each product's rate per hectare in L/ha or kg/ha.</summary>
public sealed record TreatmentWorked(
    double Hectares,
    double Litres,
    double LitresPerHa,
    IReadOnlyList<double?> Quantities,
    DateTime? HarvestFrom,
    IReadOnlyList<double?> RatesPerHa);

/// <summary>A job's treatment record as the page shows it (<see cref="TreatmentRecordService.ViewOf"/>): the job, whether
/// it is the one in use, whether it has a record (<see cref="Saved"/>) or this is one to start from (or none),
/// what was measured (NaN: not known), what the record comes to, the units a dose may be given in, the type of use, and
/// where it was (the record's point, else the one a save would put in; null: none).</summary>
public sealed record TreatmentView(
    string Field,
    string Job,
    string WorkType,
    DateTime StartedAt,
    bool Live,
    bool Saved,
    TreatmentRecord? Record,
    double MeasuredHa,
    double MeasuredLitres,
    TreatmentWorked Worked,
    IReadOnlyList<string> DoseUnits,
    string UseType,
    double? PointLatitude,
    double? PointLongitude);
