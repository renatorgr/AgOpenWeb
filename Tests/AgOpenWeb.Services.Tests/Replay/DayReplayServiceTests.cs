// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using AgOpenWeb.IntegrationTests;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Services.Implement;
using AgOpenWeb.Services.Logging;
using AgOpenWeb.Services.Replay;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests.Replay;

/// <summary>
/// A recorded day read back for Replay a Day, on days made up here: the pieces it was driven in, the rows of one, what each
/// pass came to, the field and what the screen said.
/// </summary>
[TestFixture]
public class DayReplayServiceTests
{
    private const string Day = "2026-05-04";
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly TimeZoneInfo HourAhead =
        TimeZoneInfo.CreateCustomTimeZone("test+1", TimeSpan.FromHours(1), "test+1", "test+1");

    private string _folder = "";
    private bool _steering;

    [SetUp]
    public void MakeFolder()
    {
        _folder = Path.Combine(Path.GetTempPath(), "aow-replay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_folder, "Fields"));
        _steering = false;
    }

    [TearDown]
    public void RemoveFolder() => Directory.Delete(_folder, true);

    private DayReplayService Service(TimeZoneInfo? zone = null)
    {
        var settings = new TestSettingsService(_folder);
        settings.Settings.FieldsDirectory = Path.Combine(_folder, "Fields");
        return new DayReplayService(_folder, new FieldService(), settings, () => _steering, null, zone ?? Utc);
    }

    // ---- made-up days

    /// <summary>One fix: where the tractor is, how far off its pass, and the implement beside it.</summary>
    private record struct Fix(double T, double E, double N, double Heading, double Speed = 7.2, bool Steer = true,
        string Pass = "1R", double Xte = 0, double Shift = 0, double ImplementOff = 0, double Work = 1, double Roll = 0,
        double ImplementRoll = 0, string Sentence = "PAOGI");

    private const double BehindM = 5;

    /// <summary>A straight pass at 2 m/s, a fix every tenth of a second: from (e, n), <paramref name="metres"/> along the
    /// heading, the tractor <paramref name="xte"/> right of the line and the implement <paramref name="implementOff"/>.</summary>
    private static IEnumerable<Fix> Straight(double t, double e, double n, double heading, double metres,
        double xte = 0, double implementOff = 0, string pass = "1R", double shift = 0, double work = 1, bool steer = true)
    {
        var (sin, cos) = Math.SinCos(heading * Math.PI / 180);
        double off = xte + shift;
        for (int i = 0; i * 0.2 <= metres; i++)
            yield return new Fix(t + i * 0.1, e + i * 0.2 * sin + off * cos, n + i * 0.2 * cos - off * sin, heading,
                Steer: steer, Pass: steer ? pass : "", Xte: xte, Shift: shift, ImplementOff: implementOff, Work: work);
    }

    private static string Clock(double t) => TimeSpan.FromSeconds(t).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
    private static string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    // The columns in another order than the app writes them: they are found by name.
    private void WriteImplement(IEnumerable<Fix> fixes, string name = "ImplementGps_" + Day + ".csv", string end = "",
        Func<Fix, (double E, double N, double Heading)>? implement = null, (double Lat, double Lon, double E, double N)? antenna = null)
    {
        var sb = new StringBuilder("tablet_utc,pass,autosteer,xte_cm,line_shift_cm,pivot_e,pivot_n,tractor_heading,tractor_speed_kmh,"
            + "tractor_fix,tractor_roll,work_e,work_n,impl_heading,impl_roll_used,impl_work_input,impl_fix,impl_lat,impl_lon,antenna_e,antenna_n\n");
        foreach (var f in fixes)
        {
            var (sin, cos) = Math.SinCos(f.Heading * Math.PI / 180);
            double right = f.ImplementOff - f.Xte - f.Shift;
            var at = implement?.Invoke(f)
                ?? (f.E - BehindM * sin + right * cos, f.N - BehindM * cos - right * sin, f.Heading);
            sb.Append(CultureInfo.InvariantCulture, $"{Day}T{Clock(f.T)}Z,{f.Pass},{(f.Steer ? 1 : 0)},");
            sb.Append(f.Pass == "" ? "" : F(f.Xte * 100)).Append(',').Append(F(f.Shift * 100)).Append(',');
            sb.Append(CultureInfo.InvariantCulture, $"{F(f.E)},{F(f.N)},{F(f.Heading)},{F(f.Speed)},4,{F(f.Roll)},");
            sb.Append(CultureInfo.InvariantCulture, $"{F(at.Item1)},{F(at.Item2)},{F(at.Item3)},{F(f.ImplementRoll)},");
            sb.Append(f.Work < 0 ? "" : F(f.Work)).Append(",4,");
            if (antenna is { } a) sb.Append(CultureInfo.InvariantCulture, $"{a.Lat:F9},{a.Lon:F9},{F(a.E)},{F(a.N)}");
            else sb.Append(",,,");
            sb.Append('\n');
        }
        Write(ImplementGpsLog.FolderName, name, sb + end);
    }

    private void WriteGps(IEnumerable<Fix> fixes, string name = "gps_" + Day + ".csv")
    {
        var sb = new StringBuilder("timestamp,sentence,easting,northing,heading,speed,fix,roll,xte,has_guidance,paths_away,autosteer,yt_executing\n");
        foreach (var f in fixes)
        {
            int pass = f.Pass == "" ? 0 : ReplayRow.ParsePass(Encoding.ASCII.GetBytes(f.Pass));
            sb.Append(CultureInfo.InvariantCulture, $"{Clock(f.T)},{f.Sentence},{F(f.E)},{F(f.N)},{F(f.Heading)},{F(f.Speed / 3.6)},4,{F(f.Roll)},");
            sb.Append(CultureInfo.InvariantCulture, $"{F(f.Xte)},{(f.Pass == "" ? 0 : 1)},{pass},{(f.Steer ? 1 : 0)},0\n");
        }
        Write(DayLogService.FolderName, name, sb.ToString());
    }

    private void WriteLog(params string[] lines) =>
        Write(DayLogService.FolderName, "log_" + Day + ".txt", string.Join("\r\n", lines) + "\r\n");

    private void Write(string folder, string name, string text)
    {
        Directory.CreateDirectory(Path.Combine(_folder, folder));
        File.WriteAllText(Path.Combine(_folder, folder, name), text);
    }

    private static JsonElement Read(byte[]? json)
    {
        Assert.That(json, Is.Not.Null);
        return JsonDocument.Parse(json!).RootElement;
    }

    private static List<JsonElement> Runs(DayReplayService service, string day = Day) =>
        [.. Read(service.Day(day)).GetProperty("runs").EnumerateArray()];

    private static JsonElement OnlyRun(DayReplayService service)
    {
        var runs = Runs(service);
        Assert.That(runs, Has.Count.EqualTo(1));
        return Read(service.Run(Day, runs[0].GetProperty("id").GetString()!));
    }

    private static List<JsonElement> Passes(JsonElement run) => [.. run.GetProperty("passes").EnumerateArray()];
    private static double[] Column(JsonElement run, string name) =>
        [.. run.GetProperty(name).EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Null ? double.NaN : v.GetDouble())];
    private static double D(JsonElement e, string name) => e.GetProperty(name).GetDouble();

    // ---- the days and their pieces

    [Test]
    public void The_days_are_listed_the_newest_first_with_what_each_was_recorded_by()
    {
        WriteGps(Straight(36000, 0, 0, 0, 100));
        WriteImplement(Straight(36000, 0, 0, 0, 100));
        WriteImplement(Straight(36000, 0, 0, 0, 100), "ImplementGps_2026-05-06.csv");
        WriteGps(Straight(36000, 0, 0, 0, 100), "gps_2026-04-30_2.csv");
        Write(DayLogService.FolderName, "gps_holiday.csv", "x\n");

        var days = Read(Service().Days()).GetProperty("days").EnumerateArray()
            .Select(d => $"{d.GetProperty("day")} {d.GetProperty("gps")} {d.GetProperty("implement")}");

        Assert.That(days, Is.EqualTo(new[] { "2026-05-06 False True", "2026-05-04 True True", "2026-04-30 True False" }));
    }

    [Test]
    public void With_nothing_recorded_there_are_no_days()
    {
        Assert.That(Read(Service().Days()).GetProperty("days").GetArrayLength(), Is.Zero);
        Assert.That(Service().Day(Day), Is.Null);
    }

    [TestCase("2026-5-4")]
    [TestCase("../../secret")]
    [TestCase("2026-05-04/../../x")]
    [TestCase("")]
    public void Only_a_day_written_as_a_day_is_looked_for(string day)
    {
        WriteGps(Straight(36000, 0, 0, 0, 100));
        Assert.That(Service().Day(day), Is.Null);
        Assert.That(Service().Run(day, "g36000000"), Is.Null);
    }

    [Test]
    public void A_piece_that_is_not_there_is_not_given()
    {
        WriteGps(Straight(36000, 0, 0, 0, 100));
        Assert.That(Service().Run(Day, "g1"), Is.Null);
        Assert.That(Service().Run(Day, "../x"), Is.Null);
    }

    [Test]
    public void A_break_in_the_recording_and_a_long_stop_each_end_a_piece()
    {
        var parked = Enumerable.Range(0, 6000).Select(i => new Fix(36100 + i * 0.1, 0, 100, 0, 0, false, ""));
        WriteGps(Straight(36000, 0, 0, 0, 200 * 0.5)
            .Concat(parked.Where(f => f.T > 36050 + 50))
            .Concat(Straight(36800, 0, 100, 0, 100))
            .Concat(Straight(40000, 0, 200, 0, 100)));

        var runs = Runs(Service());

        Assert.That(runs.Select(r => D(r, "start")), Is.EqualTo(new[] { 36000.0, 36800, 40000 }).Within(6));
        Assert.That(runs.Select(r => D(r, "metres")), Is.EqualTo(new[] { 100.0, 100, 100 }).Within(2));
        Assert.That(D(runs[0], "end"), Is.LessThan(36120), "the long stop is not in the piece");
    }

    [Test]
    public void The_simulator_is_a_piece_of_its_own_and_said_so()
    {
        WriteGps(Straight(36000, 0, 0, 0, 100)
            .Concat(Straight(36051, 0, 100, 0, 100).Select(f => f with { Sentence = "SIM" })));
        Assert.That(Runs(Service()).Select(r => r.GetProperty("simulator").GetBoolean()), Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public void The_implements_record_is_used_beside_the_tractors_and_on_its_own_where_there_is_no_other()
    {
        WriteGps(Straight(36000, 0, 0, 0, 100));
        WriteImplement(Straight(36000, 0, 0, 0, 100).Concat(Straight(50000, 0, 0, 0, 100)));

        var runs = Runs(Service());

        Assert.That(runs.Select(r => r.GetProperty("id").GetString()![0]), Is.EqualTo(new[] { 'g', 'i' }));
        Assert.That(runs.All(r => r.GetProperty("implement").GetBoolean()), Is.True);
    }

    [Test]
    public void Times_are_the_tractors_own_clock_and_go_past_midnight_utc()
    {
        // 23:30 UTC the day before is half past midnight where the tractor is: the local day's first piece.
        WriteGps(Straight(23.5 * 3600, 0, 0, 0, 100).Concat(Straight(9 * 3600, 0, 0, 0, 100)));
        Assert.That(Runs(Service(HourAhead)).Select(r => D(r, "start")), Is.EqualTo(new[] { 1800.0, 36000 }).Within(0.1));
    }

    [Test]
    public void A_line_still_being_written_is_left_for_the_next_look()
    {
        WriteImplement(Straight(36000, 0, 0, 0, 100), end: Day + "T10:00:50.100Z,1R,1,0,0,99999");
        Assert.That(Column(OnlyRun(Service()), "e").Max(), Is.LessThan(100));
    }

    [Test]
    public void A_day_still_being_recorded_is_looked_at_again()
    {
        WriteGps(Straight(36000, 0, 0, 0, 100));
        var service = Service();
        Assert.That(Runs(service), Has.Count.EqualTo(1));
        WriteGps(Straight(36000, 0, 0, 0, 100).Concat(Straight(40000, 0, 0, 0, 100)));
        Assert.That(Runs(service), Has.Count.EqualTo(2));
    }

    [Test]
    public void It_is_refused_while_autosteer_is_on()
    {
        var service = Service();
        Assert.That(service.Refused, Is.False);
        _steering = true;
        Assert.That(service.Refused, Is.True);
    }

    [TestCase(typeof(ImplementGpsLog))]
    [TestCase(typeof(GpsDataRecorder))]
    public void Every_column_it_reads_is_one_the_record_has(Type record)
    {
        var header = (string)record.GetField("Header", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null)!;
        var read = (string[])typeof(ReplayRows).GetField(record == typeof(ImplementGpsLog) ? "ImplementColumns" : "GpsColumns",
            BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        Assert.That(read, Is.SubsetOf(header.Split(',')));
    }

    // ---- one piece

    [TestCase(0)]
    [TestCase(180)]
    [TestCase(37)]
    public void The_implement_is_measured_from_the_passs_own_line_right_of_the_way_driven(double heading)
    {
        // The tractor 3 cm right of the line, the implement 10 cm left of it.
        WriteImplement(Straight(36000, 1000, 2000, heading, 150, xte: 0.03, implementOff: -0.10));

        var pass = Passes(OnlyRun(Service())).Single();

        Assert.That(D(pass, "mean"), Is.EqualTo(0.03).Within(0.002));
        Assert.That(D(pass, "imean"), Is.EqualTo(-0.10).Within(0.002));
        Assert.That(D(pass, "within5"), Is.EqualTo(1));
        Assert.That(D(pass, "iwithin5"), Is.Zero);
        Assert.That(D(pass, "ifurthest"), Is.EqualTo(-0.10).Within(0.003));
    }

    [Test]
    public void With_the_line_moved_for_the_implement_both_are_still_measured_from_the_pass_itself()
    {
        // The line moved 8 cm right: the tractor on the moved line, the implement on the pass.
        WriteImplement(Straight(36000, 0, 0, 90, 150, xte: 0, shift: 0.08, implementOff: 0));

        var run = OnlyRun(Service());
        var pass = Passes(run).Single();

        Assert.That(D(pass, "mean"), Is.EqualTo(0.08).Within(0.002));
        Assert.That(D(pass, "imean"), Is.Zero.Within(0.002));
        Assert.That(Column(run, "shift").Distinct(), Is.EqualTo(new[] { 80.0 }));
    }

    [Test]
    public void On_a_curve_the_implement_is_measured_from_the_curve()
    {
        // A circle of 50 m to the right; the implement 5 m of the way behind, 12 cm outside it (left).
        const double r = 50;
        var fixes = Enumerable.Range(0, 900).Select(i => i * 0.2 / r).Select(a =>
            new Fix(36000 + a * r / 2, r - r * Math.Cos(a), r * Math.Sin(a), a * 180 / Math.PI));
        WriteImplement(fixes, implement: f =>
        {
            double a = f.Heading * Math.PI / 180 - BehindM / r, out12 = r + 0.12;
            return (r - out12 * Math.Cos(a), out12 * Math.Sin(a), a * 180 / Math.PI);
        });

        Assert.That(D(Passes(OnlyRun(Service())).Single(), "imean"), Is.EqualTo(-0.12).Within(0.005));
    }

    [Test]
    public void Beside_the_tractors_own_record_the_implement_is_put_by_the_moment_and_measured_the_same()
    {
        // The two records' planes apart, as after an Offset Fix: the implement goes where it was from the tractor.
        WriteGps(Straight(36000.04, 10, 20, 0, 150, xte: 0.02));
        WriteImplement(Straight(36000, 500, 700, 0, 150, xte: 0.02, implementOff: 0.09));

        var run = OnlyRun(Service());

        Assert.That(D(Passes(run).Single(), "imean"), Is.EqualTo(0.09).Within(0.003));
        var behind = Column(run, "n").Zip(Column(run, "in"), (n, i) => n - i).Where(double.IsFinite).ToList();
        Assert.That(behind.Average(), Is.EqualTo(BehindM * 100).Within(10));
    }

    [Test]
    public void The_first_metres_of_a_pass_are_not_counted_while_the_implement_swings_in()
    {
        WriteImplement(Straight(36000, 0, 0, 0, 20, implementOff: 1.0).Concat(
            Straight(36010.1, 0, 20.2, 0, 100, implementOff: 0.02)));

        var pass = Passes(OnlyRun(Service())).Single();

        Assert.That(D(pass, "ifurthest"), Is.EqualTo(0.02).Within(0.003));
        Assert.That(D(pass, "from"), Is.Zero.Within(0.5));
        Assert.That(D(pass, "counted"), Is.EqualTo(ReplayAnalysis.SettleM / 2).Within(0.5));
        Assert.That(D(pass, "metres"), Is.EqualTo(120 - ReplayAnalysis.SettleM).Within(1));
    }

    [Test]
    public void The_way_with_the_implement_lifted_is_left_out_and_a_pass_all_lifted_says_so()
    {
        WriteImplement(Straight(36000, 0, 0, 0, 100, implementOff: 0.03)
            .Concat(Straight(36050.1, 0, 100.2, 0, 100, implementOff: 0.60, work: 0))
            .Concat(Straight(36130, 3, 200, 180, 100, implementOff: 0.20, pass: "2R", work: 0)));

        var passes = Passes(OnlyRun(Service()));

        Assert.That(passes.Select(p => p.GetProperty("pass").GetInt32()), Is.EqualTo(new[] { 0, 1 }));
        Assert.That(passes.Select(p => p.GetProperty("lifted").GetBoolean()), Is.EqualTo(new[] { false, true }));
        Assert.That(D(passes[0], "imean"), Is.EqualTo(0.03).Within(0.01));
        Assert.That(D(passes[1], "imean"), Is.EqualTo(0.20).Within(0.01));
    }

    [Test]
    public void A_pass_driven_by_hand_and_one_driven_only_a_few_metres_are_no_results()
    {
        WriteImplement(Straight(36000, 0, 0, 0, 100, steer: false).Concat(Straight(36060, 0, 101, 0, 15)));
        Assert.That(Passes(OnlyRun(Service())), Is.Empty);
    }

    [Test]
    public void The_same_pass_driven_twice_is_two_results()
    {
        WriteImplement(Straight(36000, 0, 0, 0, 100, implementOff: 0.09)
            .Concat(Straight(36060, 0, 0, 0, 100, implementOff: 0.01)));
        Assert.That(Passes(OnlyRun(Service())).Select(p => D(p, "imean")), Is.EqualTo(new[] { 0.09, 0.01 }).Within(0.003));
    }

    [Test]
    public void A_receivers_noise_while_standing_on_a_pass_counts_nothing()
    {
        var noise = new Random(1);
        var standing = Enumerable.Range(0, 1200).Select(i => new Fix(36050.1 + i * 0.1,
            0.02 * noise.NextDouble(), 100 + 0.02 * noise.NextDouble(), 0, 0, Xte: 0.30, Shift: 0));
        WriteImplement(Straight(36000, 0, 0, 0, 100).Concat(standing).Concat(Straight(36170.2, 0, 100.2, 0, 100)));

        var pass = Passes(OnlyRun(Service())).Single();

        Assert.That(D(pass, "mean"), Is.Zero.Within(0.005));
        Assert.That(D(pass, "metres"), Is.EqualTo(200 - ReplayAnalysis.SettleM).Within(2));
    }

    [Test]
    public void A_long_piece_is_sent_with_fewer_rows_and_its_passes_from_them_all()
    {
        WriteGps(Straight(30000, 0, 0, 0, 0.2 * 2.5 * DayReplayService.MostRows));

        var run = OnlyRun(Service());
        double[] t = Column(run, "t");

        Assert.That(t, Has.Length.LessThanOrEqualTo(DayReplayService.MostRows));
        Assert.That(t[1] - t[0], Is.EqualTo(300).Within(1));
        Assert.That(D(Passes(run).Single(), "metres"), Is.EqualTo(0.5 * DayReplayService.MostRows - ReplayAnalysis.SettleM).Within(1));
    }

    // ---- the field, what the screen said, and what is not told

    private string MakeField(string name, double lat = 45.0, double lon = 5.0)
    {
        var field = new Field { Name = name, DirectoryPath = Path.Combine(_folder, "Fields", name), Origin = new Position { Latitude = lat, Longitude = lon } };
        field.Boundary = new Boundary { OuterBoundary = new BoundaryPolygon() };
        foreach (var (e, n) in new[] { (-10.0, -10.0), (60.0, -10.0), (60.0, 200.0), (-10.0, 200.0) })
            field.Boundary.OuterBoundary.Points.Add(new BoundaryPoint(e, n, 0));
        Directory.CreateDirectory(field.DirectoryPath);
        new FieldService().SaveField(field);
        return field.DirectoryPath;
    }

    [Test]
    public void The_field_open_then_is_told_with_its_boundary_from_the_first_place()
    {
        MakeField("North");
        WriteLog(@"[09:00:00.000] [Debug] AgOpenWeb.ViewModels.MainViewModel: [Field] OpenFieldAsync: South at C:\Data\Fields\South",
            @"[09:59:00.000] [Debug] AgOpenWeb.ViewModels.MainViewModel: [Field] OpenFieldAsync: North at C:\Data\Fields\North",
            @"[11:00:00.000] [Debug] AgOpenWeb.ViewModels.MainViewModel: [Field] OpenFieldAsync: East at C:\Data\Fields\East");
        WriteGps(Straight(36000, 20, 30, 0, 100));

        var run = OnlyRun(Service());

        Assert.That(run.GetProperty("field").GetString(), Is.EqualTo("North"));
        Assert.That(run.GetProperty("boundary")[0].EnumerateArray().Take(4).Select(v => v.GetInt32()),
            Is.EqualTo(new[] { -3000, -4000, 4000, -4000 }));
    }

    [Test]
    public void With_no_log_the_field_is_the_one_whose_plane_the_places_are_in()
    {
        MakeField("Near", 45.01, 5.0);
        MakeField("Right");
        var plane = new LocalPlane(new Wgs84(45.0, 5.0), new SharedFieldProperties());
        var at = plane.ConvertGeoCoordToWgs84(new GeoCoord(100, 50));
        WriteImplement(Straight(36000, 20, 30, 0, 100), antenna: (at.Latitude, at.Longitude, 50, 100));

        var run = Runs(Service()).Single();

        Assert.That(run.GetProperty("field").GetString(), Is.EqualTo("Right"));
        Assert.That(run.GetProperty("fieldMayBeCopy").GetBoolean(), Is.False);
    }

    [Test]
    public void What_the_screen_said_in_the_piece_is_given_with_its_moment()
    {
        WriteLog("[09:00:00.000] [Information] Screen: [Screen] Toast: Too early",
            "[10:00:10.500] [Information] Screen: [Screen] Toast: Line nudged 20 cm right",
            "[10:00:11.000] [Information] Screen: [Screen] Sound: AutoSteerOff",
            "[10:00:12.000] [Information] Screen: [Screen] No screen connected: Toast: Nobody saw it",
            "[10:00:13.000] [Information] Screen: [Screen] Module warning: Roll check",
            "[12:00:00.000] [Information] Screen: [Screen] Toast: Too late");
        WriteGps(Straight(36000, 0, 0, 0, 100));

        var told = OnlyRun(Service()).GetProperty("told").EnumerateArray().Select(m => $"{m[0]} {m[1]}");

        Assert.That(told, Is.EqualTo(new[] { "10500 Line nudged 20 cm right", "12000 Nobody saw it", "13000 Module warning: Roll check" }));
    }

    [Test]
    public void Where_it_is_on_the_earth_is_never_sent()
    {
        MakeField("Right");
        WriteImplement(Straight(36000, 20, 30, 0, 100), antenna: (45.000449, 5.000634, 50, 50));
        var service = Service();
        string run = Encoding.UTF8.GetString(service.Run(Day, Runs(service)[0].GetProperty("id").GetString()!)!)
            + Encoding.UTF8.GetString(service.Day(Day)!);
        Assert.That(run, Does.Not.Contain("45.0").And.Not.Contain("5.0006"));
    }
}
