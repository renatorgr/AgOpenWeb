// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Job;
using AgOpenWeb.Services.Fields;
using AgOpenWeb.Services.GeoJson;
using AgOpenWeb.Services.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// A job's plant-protection treatment record (fork only; <see cref="TreatmentRecordService"/>): kept in job.json beside
/// what the app measured, written as text and in the season's table, on the real job service and disk.
/// </summary>
[TestFixture]
public class TreatmentRecordServiceTests
{
    private string _root = null!, _fields = null!;
    private JobService _jobs = null!;
    private ICoverageMapService _coverage = null!;
    private TreatmentRecordService _svc = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "aow-treatment-" + Guid.NewGuid().ToString("N"));
        _fields = Path.Combine(_root, "Fields");
        foreach (var f in new[] { "Couto", "Olival" }) Directory.CreateDirectory(Path.Combine(_fields, f));
        _jobs = new JobService(() => _fields);
        _coverage = Substitute.For<ICoverageMapService>();
        var host = Substitute.For<IUiDispatcher>();
        host.CheckAccess().Returns(true);
        _svc = new TreatmentRecordService(_jobs, _coverage, host, NullLogger<TreatmentRecordService>.Instance, () => _root)
        {
            Now = () => new DateTime(2026, 12, 25, 13, 0, 0),
        };
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_root, true);

    private static TreatmentProduct Product(string name, double? dose, string unit, int? days = null) =>
        new(name, "APV 123", "copper", dose, unit, days);

    private static TreatmentRecord Record(params TreatmentProduct[] products) =>
        new(new DateTime(2026, 3, 10), "Olives", "Peacock spot", products, 300, null, null, "R. Silva", "PT-1", "600 L sprayer", "");

    // A job that is not the one in use, with what its report kept.
    private Job Closed(string field, string task, double coveredSqM, double litres)
    {
        var job = _jobs.CreateJob(field, "Spraying", "", task);
        job.Report = JobReport.None with { CoveredSqM = coveredSqM, Litres = litres };
        _jobs.CloseCurrentJob();
        return job;
    }

    private string SeasonOf(int year) => Path.Combine(_root, "Treatments", $"treatments_{year}.csv");

    [Test]
    public void A_record_saved_is_in_the_job_beside_it_as_text_and_in_the_seasons_table()
    {
        Closed("Couto", "Spray 1", 20_000, 610);
        var said = _svc.Save("Couto", "Spray 1", Record(Product("Copper A", 2.5, "kg/ha", 14), Product("Wetter", 50, "mL/hL")), out bool saved);

        var view = _svc.ViewOf("Couto", "Spray 1")!;
        var text = File.ReadAllText(Path.Combine(_jobs.JobFolder("Couto", "Spray 1")!, "treatment.txt"));
        var rows = File.ReadAllLines(SeasonOf(2026));
        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.True);
            Assert.That(said, Does.StartWith("Treatment record saved"));
            Assert.That(view.Saved, Is.True);
            Assert.That(view.MeasuredHa, Is.EqualTo(2).Within(1e-9));
            Assert.That(view.Worked.LitresPerHa, Is.EqualTo(305).Within(1e-9));
            Assert.That(view.Worked.Quantities[0], Is.EqualTo(5).Within(1e-9), "2.5 kg/ha on 2 ha");
            Assert.That(view.Worked.Quantities[1], Is.EqualTo(0.305).Within(1e-9), "50 mL in each 100 L of 610 L, in litres");
            Assert.That(view.Worked.RatesPerHa[0], Is.EqualTo(2.5).Within(1e-9), "a dose per hectare is its rate");
            Assert.That(view.Worked.RatesPerHa[1], Is.EqualTo(0.1525).Within(1e-9), "50 mL/hL in 305 L/ha, in L/ha");
            Assert.That(view.Worked.HarvestFrom, Is.EqualTo(new DateTime(2026, 3, 24)), "14 days on");
            Assert.That(view.UseType, Is.EqualTo("surfaces"));
            Assert.That((view.PointLatitude, view.PointLongitude), Is.EqualTo(((double?)null, (double?)null)), "the field has no boundary");
            Assert.That(text, Does.Contain("Type of use: treatment of surfaces"));
            Assert.That(text, Does.Contain("Location: -"));
            Assert.That(text, Does.Contain("Ground treated: 2.00 ha (measured)"));
            Assert.That(text, Does.Contain("dose 2.5 kg/ha = 2.5 kg/ha, used 5 kg, safety interval 14 days"));
            Assert.That(text, Does.Contain("dose 50 mL/hL = 0.1525 L/ha, used 0.305 L, safety interval -"));
            Assert.That(rows, Has.Length.EqualTo(3), "the header and a row a product");
            Assert.That(rows[0].TrimStart('\uFEFF'), Is.EqualTo(string.Join(",", TreatmentRecordService.SeasonColumns)));
            Assert.That(rows[1], Is.EqualTo("2026-03-10,,surfaces,,Couto,,,,Spray 1,Olives,,,Peacock spot,2.00,R. Silva,PT-1,"
                + "Copper A,APV 123,copper,,,2.5,kg/ha,2.5,kg/ha,5,kg,610,305,300,14,2026-03-24,600 L sprayer,"));
            Assert.That(rows[2], Does.Contain(",Wetter,APV 123,copper,,,50,mL/hL,0.1525,L/ha,0.305,L,610,"));
        });
    }

    [Test]
    public void What_the_law_asks_is_kept_and_written_and_the_point_is_the_apps_from_the_fields_boundary()
    {
        // A field 200 m square with an obstacle 100 m square in its middle: the point is in the field and not in it.
        string dir = Path.Combine(_fields, "Olival");
        static BoundaryPolygon Ring(double w, double s, double e, double n) => new()
        {
            Points = { new BoundaryPoint(w, s, 0), new BoundaryPoint(e, s, 0), new BoundaryPoint(e, n, 0), new BoundaryPoint(w, n, 0) },
        };
        var field = new Field
        {
            Name = "Olival", DirectoryPath = dir, Origin = new Position { Latitude = 39.5, Longitude = -8.25 },
            Boundary = new Boundary { OuterBoundary = Ring(0, 0, 200, 200), InnerBoundaries = { Ring(50, 50, 150, 150) } },
        };
        GeoJsonFieldService.Save(field, tracks: null);
        var job = _jobs.CreateJob("Olival", "Spraying", "", "Spray 1");
        _jobs.CloseCurrentJob();
        var typed = Record(new TreatmentProduct("Copper A", "APV 123", "copper", 400, "g/hL", 14, "Agro Lda", "AV-77"))
            with
            {
                Date = job.StartedAt.Date, Holder = "Quinta X", Parcels = "1234-5678; 1234-5679", CropEppo = "olveu", Bbch = "6 5",
                Latitude = 10, Longitude = 10, AreaHa = 2, Litres = 600,
            };
        _svc.Save("Olival", "Spray 1", typed, out bool saved);

        var r = _jobs.GetJob("Olival", "Spray 1")!.Treatment!;
        var local = new LocalPlane(new Wgs84(39.5, -8.25), new SharedFieldProperties())
            .ConvertWgs84ToGeoCoord(new Wgs84(r.Latitude!.Value, r.Longitude!.Value));
        var view = _svc.ViewOf("Olival", "Spray 1")!;
        var text = File.ReadAllText(Path.Combine(_jobs.JobFolder("Olival", "Spray 1")!, "treatment.txt"));
        var row = File.ReadAllLines(SeasonOf(job.StartedAt.Year))[1];
        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.True);
            Assert.That(field.Boundary.IsPointInside(local.Easting, local.Northing), Is.True,
                $"the point is in the field and not in its obstacle: {local.Easting:0.0}, {local.Northing:0.0}");
            Assert.That((view.PointLatitude, view.PointLongitude), Is.EqualTo((r.Latitude, r.Longitude)));
            Assert.That(r.StartTime, Is.EqualTo(job.StartedAt.ToString("HH:mm")), "the job's start on its day");
            Assert.That((r.CropEppo, r.Bbch), Is.EqualTo(("OLVEU", "65")));
            Assert.That(view.Worked.Quantities[0], Is.EqualTo(2.4).Within(1e-9), "400 g in each 100 L of 600 L, in kg");
            Assert.That(view.Worked.RatesPerHa[0], Is.EqualTo(1.2).Within(1e-9), "in kg/ha");
            Assert.That(text, Does.Contain("Farm or company: Quinta X"));
            Assert.That(text, Does.Contain("Parcels: 1234-5678; 1234-5679"));
            Assert.That(text, Does.Contain(FormattableString.Invariant($"Location: {r.Latitude:0.000000}, {r.Longitude:0.000000} (latitude, longitude")));
            Assert.That(text, Does.Contain("Crop: Olives, EPPO code OLVEU, BBCH 65"));
            Assert.That(text, Does.Contain("dose 400 g/hL = 1.2 kg/ha, used 2.4 kg"));
            Assert.That(text, Does.Contain("bought from Agro Lda, licence AV-77"));
            Assert.That(row, Does.StartWith(FormattableString.Invariant(
                $"{job.StartedAt:yyyy-MM-dd},{job.StartedAt:HH:mm},surfaces,Quinta X,Olival,1234-5678; 1234-5679,{r.Latitude:0.000000},{r.Longitude:0.000000},Spray 1,Olives,OLVEU,65,")));
            Assert.That(row, Does.Contain(",Agro Lda,AV-77,400,g/hL,1.2,kg/ha,2.4,kg,600,300,"));
        });
    }

    [Test]
    public void A_start_time_EPPO_code_or_growth_stage_not_right_is_not_kept()
    {
        var r = Record() with { StartTime = "8:05", CropEppo = "OL-VE", Bbch = "6", Parcels = new string('9', 300),
            Latitude = 91, Longitude = 5 };
        var kept = r.Cleaned()!;
        Assert.Multiple(() =>
        {
            Assert.That(kept.StartTime, Is.EqualTo("08:05"));
            Assert.That(kept.CropEppo, Is.Empty);
            Assert.That(kept.Bbch, Is.Empty);
            Assert.That(kept.Parcels, Has.Length.EqualTo(TreatmentRecord.MaxParcels));
            Assert.That((kept.Latitude, kept.Longitude), Is.EqualTo(((double?)null, (double?)null)), "no place on the earth");
            Assert.That((r with { StartTime = "24:00" }).Cleaned()!.StartTime, Is.Empty);
        });
    }

    [Test]
    public void What_the_operator_typed_takes_the_place_of_what_was_measured()
    {
        Closed("Couto", "Spray 1", 20_000, 610);
        _svc.Save("Couto", "Spray 1", Record(Product("Copper A", 2, "L/ha")) with { AreaHa = 1.5, Litres = 450 }, out _);
        var w = _svc.ViewOf("Couto", "Spray 1")!.Worked;
        Assert.Multiple(() =>
        {
            Assert.That(w.Hectares, Is.EqualTo(1.5));
            Assert.That(w.LitresPerHa, Is.EqualTo(300));
            Assert.That(w.Quantities[0], Is.EqualTo(3));
        });
    }

    [Test]
    public void The_job_in_use_keeps_its_record_at_its_next_save_and_measures_by_the_map()
    {
        _jobs.CreateJob("Couto", "Spraying", "", "Spray 1");
        _coverage.ActualAreaCovered.Returns(12_000);
        _svc.Save("Couto", "Spray 1", Record(Product("Copper A", 1, "L/ha")), out _);
        _jobs.SuspendCurrentJob(); // writes the job whole
        Assert.Multiple(() =>
        {
            Assert.That(_jobs.GetJob("Couto", "Spray 1")!.Treatment!.Products[0].Name, Is.EqualTo("Copper A"));
            Assert.That(File.ReadAllText(SeasonOf(2026)), Does.Contain(",1.20,"), "the ground the map had at the save");
        });
    }

    [Test]
    public void A_job_with_no_record_starts_from_the_last_of_its_field_and_nothing_is_saved_by_looking()
    {
        Closed("Couto", "Spray 1", 20_000, 610);
        _svc.Save("Couto", "Spray 1", Record(Product("Copper A", 2, "L/ha")) with { AreaHa = 1.5, Notes = "wind" }, out _);
        Closed("Couto", "Spray 2", 5_000, 0);
        Closed("Olival", "Spray 3", 5_000, 0);
        var same = _svc.ViewOf("Couto", "Spray 2")!;
        var other = _svc.ViewOf("Olival", "Spray 3")!;
        Assert.Multiple(() =>
        {
            Assert.That(same.Saved, Is.False);
            Assert.That(same.Record!.Products[0].Name, Is.EqualTo("Copper A"));
            Assert.That(same.Record.AreaHa, Is.Null, "the ground and the notes are each job's own");
            Assert.That(same.Record.Notes, Is.Empty);
            Assert.That(same.Record.Date!.Value.Date, Is.EqualTo(DateTime.Today), "the job's day, not the last record's");
            Assert.That(same.Record.StartTime, Is.EqualTo(_jobs.GetJob("Couto", "Spray 2")!.StartedAt.ToString("HH:mm")), "the job's start");
            Assert.That(double.IsNaN(same.MeasuredLitres), Is.True, "no sprayer module counted");
            Assert.That(other.Record!.Applicator, Is.EqualTo("R. Silva"), "another field: who and with what only");
            Assert.That(other.Record.Products, Is.Empty);
            Assert.That((other.Record.CropEppo, other.Record.Parcels), Is.EqualTo(("", "")), "the crop and the parcels are the field's");
            Assert.That(_jobs.GetJob("Couto", "Spray 2")!.Treatment, Is.Null);
        });
    }

    [Test]
    public void A_record_taken_away_leaves_the_job_its_text_and_the_table()
    {
        Closed("Couto", "Spray 1", 20_000, 610);
        _svc.Save("Couto", "Spray 1", Record(Product("Copper A", 2, "L/ha")), out _);
        _svc.SaveJson("Couto", "Spray 1", "", out bool saved);
        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.True);
            Assert.That(_jobs.GetJob("Couto", "Spray 1")!.Treatment, Is.Null);
            Assert.That(File.Exists(Path.Combine(_jobs.JobFolder("Couto", "Spray 1")!, "treatment.txt")), Is.False);
            Assert.That(File.Exists(SeasonOf(2026)), Is.False, "no record left in that year");
        });
    }

    [Test]
    public void A_record_moved_to_another_year_leaves_the_first_years_table()
    {
        Closed("Couto", "Spray 1", 20_000, 610);
        _svc.Save("Couto", "Spray 1", Record(Product("Copper A", 2, "L/ha")), out _);
        _svc.Save("Couto", "Spray 1", Record(Product("Copper A", 2, "L/ha")) with { Date = new DateTime(2025, 11, 2) }, out _);
        Assert.That((File.Exists(SeasonOf(2026)), File.Exists(SeasonOf(2025))), Is.EqualTo((false, true)));
    }

    [TestCase("{\"crop\":", TestName = "A_record_that_does_not_read_changes_nothing")]
    [TestCase("null", TestName = "A_null_record_changes_nothing")]
    [TestCase("{\"crop\":\"  \",\"products\":[{\"name\":\" \",\"dose\":3}]}", TestName = "A_record_with_nothing_in_it_changes_nothing")]
    public void Refused(string json)
    {
        Closed("Couto", "Spray 1", 20_000, 610);
        _svc.Save("Couto", "Spray 1", Record(Product("Copper A", 2, "L/ha")), out _);
        _svc.SaveJson("Couto", "Spray 1", json, out bool saved);
        Assert.That((saved, _jobs.GetJob("Couto", "Spray 1")!.Treatment!.Products.Count), Is.EqualTo((false, 1)));
    }

    [Test]
    public void What_a_screen_sends_is_held_to_its_limits_and_names_of_no_folder_are_refused()
    {
        Closed("Couto", "Spray 1", 20_000, 610);
        string many = string.Join(",", Enumerable.Range(0, 9).Select(i => $"{{\"name\":\"P{i}\",\"dose\":-1,\"doseUnit\":\"spoons\",\"safetyDays\":99999}}"));
        _svc.SaveJson("Couto", "Spray 1", $"{{\"date\":\"2026-03-10\",\"crop\":\"{new string('x', 300)}\",\"areaHa\":-2,\"litres\":1e9,\"notes\":\"a\\nb\",\"products\":[{many}]}}", out _);
        var r = _jobs.GetJob("Couto", "Spray 1")!.Treatment!;
        _svc.Save("..", "Spray 1", Record(), out bool outside);
        Assert.Multiple(() =>
        {
            Assert.That(r.Date, Is.EqualTo(new DateTime(2026, 3, 10)));
            Assert.That(r.Crop, Has.Length.EqualTo(TreatmentRecord.MaxText));
            Assert.That((r.AreaHa, r.Litres), Is.EqualTo(((double?)null, (double?)null)));
            Assert.That(r.Notes, Is.EqualTo("a b"));
            Assert.That(r.Products, Has.Count.EqualTo(TreatmentRecord.MaxProducts));
            Assert.That(r.Products[0], Is.EqualTo(new TreatmentProduct("P0", "", "", null, "L/ha", null)));
            Assert.That((r.Latitude, r.Longitude), Is.EqualTo(((double?)null, (double?)null)), "a screen gives no point");
            Assert.That(outside, Is.False);
        });
    }

    [TestCase("=1+1", "'=1+1")]
    [TestCase("@x", "'@x")]
    [TestCase("-5", "-5")]
    [TestCase("a,\"b\"", "\"a,\"\"b\"\"\"")]
    [TestCase("=a,b", "\"'=a,b\"")]
    public void A_cell_never_runs_as_a_formula(string cell, string written) =>
        Assert.That(TreatmentRecordService.CsvLine(new[] { cell }), Is.EqualTo(written));

    [Test]
    public void A_job_file_whose_record_does_not_read_is_still_listed()
    {
        Closed("Couto", "Spray 1", 20_000, 610);
        var path = Path.Combine(_jobs.JobFolder("Couto", "Spray 1")!, "job.json");
        File.WriteAllText(path, File.ReadAllText(path).TrimEnd().TrimEnd('}') + ",\"treatment\":{\"products\":7}}");
        Assert.That((_jobs.GetJob("Couto", "Spray 1") != null, _jobs.GetJob("Couto", "Spray 1")!.Treatment), Is.EqualTo((true, (TreatmentRecord?)null)));
    }
}
