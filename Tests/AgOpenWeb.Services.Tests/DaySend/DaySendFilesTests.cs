// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.IO.Compression;
using System.Text;
using AgOpenWeb.Services.DaySend;

namespace AgOpenWeb.Services.Tests.DaySend;

/// <summary>
/// The day's work packed for the shared folder (<see cref="DaySendFiles"/>): the whole day's GPS rows and log lines, the
/// implement's GPS, the jobs worked that day with their fields and the calibrations, in zips the Drive connector reads
/// (under 10 MB each), and never the settings, AgShare's link, the NTRIP casters or the treatment records. Renato,
/// 27 Dec 2026. Fork only.
/// </summary>
public class DaySendFilesTests
{
    private const string Day = "2026-12-27";
    private const string Pc = "SURFACE_4";
    private string _root = "", _data = "", _fields = "", _shared = "", _work = "";
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "aow-daysend-" + Guid.NewGuid().ToString("N"));
        _data = Path.Combine(_root, "AgOpenWeb");
        _fields = Path.Combine(_data, "Fields");
        _shared = Path.Combine(_root, "My Drive", "Agopenweb");
        _work = Path.Combine(_data, "DaySend", "out");
        Directory.CreateDirectory(_shared);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private DaySendRoots Roots => new(_data, _fields);

    // A file written on `day` (the computer's own day, as the app names its day files).
    private static string Put(string path, string text, string day = Day)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        var d = DateTime.ParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        File.SetLastWriteTime(path, new DateTime(d.Year, d.Month, d.Day, 12, 0, 0, DateTimeKind.Local));
        return path;
    }

    private DaySendOutcome Send(DaySendRecord? before = null, bool force = false, long cap = DaySendFiles.MaxZipBytes) =>
        DaySendFiles.Send(Roots, _shared, Day, "SURFACE 4", before, force, _work, "26.8.1+abc1234", Now, cap);

    private string Dest(string name) => Path.Combine(DaySendFiles.Destination(_shared), name);

    private static Dictionary<string, string> Entries(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);
        return archive.Entries.ToDictionary(e => e.FullName, e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); });
    }

    // The day a tester's tablet keeps: its day logs, the implement's GPS, a field worked with a job, a field not worked
    // that day, the settings and the casters beside them.
    private void ADay()
    {
        Put(Path.Combine(_data, "DayLogs", $"gps_{Day}.csv"), "time,lat,lon\n1,38.1,-8.1\n2,38.2,-8.2\n");
        Put(Path.Combine(_data, "DayLogs", $"log_{Day}.txt"), "[NTRIP] Streaming\n[AutoSteer] on\n");
        Put(Path.Combine(_data, "DayLogs", "gps_2026-12-26.csv"), "time\n0\n", "2026-12-26");
        Put(Path.Combine(_data, "ImplementGps", $"ImplementGps_{Day}.csv"), "utc,across_cm\n1,3.2\n");
        Put(Path.Combine(_data, "appsettings.json"), "{\"ntripPassword\":\"secret\"}");
        Put(Path.Combine(_data, "NtripProfiles", "caster.json"), "{\"password\":\"secret\"}");
        string couto = Path.Combine(_fields, "Couto");
        Put(Path.Combine(couto, "field.geojson"), "{\"type\":\"FeatureCollection\"}", "2026-12-20");
        Put(Path.Combine(couto, "agshare.txt"), "field-id");
        Put(Path.Combine(couto, "appsettings.json"), "{}");
        Put(Path.Combine(couto, "background.png"), "png");
        Put(Path.Combine(couto, "field.geojson.tmp"), "half");
        Put(Path.Combine(couto, "jobs", "Sowing", "job.json"), "{\"name\":\"Sowing\",\"treatment\":{\"operator\":\"Renato\",\"card\":\"123\"}}");
        Put(Path.Combine(couto, "jobs", "Sowing", "treatment.txt"), "Applied by Renato, card 123");
        Put(Path.Combine(couto, "jobs", "Sowing", "coverage", "tile_0_0.bin"), "cells");
        Put(Path.Combine(couto, "jobs", "Spraying", "job.json"), "{\"name\":\"Spraying\"}", "2026-12-10");
        Put(Path.Combine(_fields, "Tapada", "field.geojson"), "{}", "2026-12-15");
        Put(Path.Combine(_fields, "Tapada", "jobs", "Sowing", "job.json"), "{}", "2026-12-15");
        Put(Path.Combine(_data, "Calibrations", "Maxxum 135.jsonl"), "{\"kind\":\"rollZero\"}\n");
        Put(Path.Combine(_data, "Calibrations", "Puma 180.jsonl"), "{}\n", "2026-12-01");
    }

    [Test]
    public void A_day_is_sent_as_a_zip_of_each_kind_and_its_list_with_nothing_secret_in_them()
    {
        ADay();
        var o = Send();

        Assert.That(o.Error, Is.Null);
        Assert.That(o.Record!.Names, Is.EqualTo(new[]
        {
            $"gps_{Day}_{Pc}.zip", $"log_{Day}_{Pc}.zip", $"ImplementGps_{Day}_{Pc}.zip", $"jobs_{Day}_{Pc}.zip", $"day_{Day}_{Pc}.txt",
        }), "the day's list last");
        Assert.That(Entries(Dest($"gps_{Day}_{Pc}.zip")), Is.EqualTo(new Dictionary<string, string>
        {
            [$"gps_{Day}.csv"] = "time,lat,lon\n1,38.1,-8.1\n2,38.2,-8.2\n",
        }), "that day's rows only, as written");
        Assert.That(Entries(Dest($"log_{Day}_{Pc}.zip")).Keys, Is.EqualTo(new[] { $"log_{Day}.txt" }));
        Assert.That(Entries(Dest($"ImplementGps_{Day}_{Pc}.zip")).Keys, Is.EqualTo(new[] { $"ImplementGps_{Day}.csv" }));

        var jobs = Entries(Dest($"jobs_{Day}_{Pc}.zip"));
        Assert.That(jobs.Keys, Is.EquivalentTo(new[]
        {
            "Fields/Couto/field.geojson", "Fields/Couto/jobs/Sowing/job.json", "Fields/Couto/jobs/Sowing/coverage/tile_0_0.bin",
            "Calibrations/Maxxum 135.jsonl",
        }), "the field worked that day with its job worked that day, and that day's calibrations; no picture, AgShare link, "
            + "settings, treatment record or leftover of a save");
        Assert.That(jobs["Fields/Couto/jobs/Sowing/job.json"], Does.Not.Contain("treatment").And.Not.Contain("123"));
        Assert.That(jobs["Fields/Couto/jobs/Sowing/job.json"], Does.Contain("Sowing"));

        var list = File.ReadAllText(Dest($"day_{Day}_{Pc}.txt"));
        Assert.That(list, Does.Contain("26.8.1+abc1234").And.Contain($"jobs_{Day}_{Pc}.zip").And.Contain("Never sent"));
        var sent = Directory.GetFiles(DaySendFiles.Destination(_shared)).Select(Path.GetFileName);
        Assert.That(sent, Is.EquivalentTo(o.Record.Names), "nothing else, no copy left aside");
        foreach (var zip in sent.Where(n => n!.EndsWith(".zip")))
            foreach (var text in Entries(Dest(zip!)).Values)
                Assert.That(text, Does.Not.Contain("secret"));
        Assert.That(Directory.Exists(_work), Is.False, "the zips made here are let go");
    }

    [Test]
    public void Rows_past_a_zips_room_go_on_in_the_next_zip_with_the_columns_line_first()
    {
        var random = new Random(27);
        var rows = new StringBuilder("time,lat,lon,raw\n");
        for (int i = 0; rows.Length < 4_200_000; i++)
        {
            var bytes = new byte[60];
            random.NextBytes(bytes);
            rows.Append(i).Append(",38.1,-8.1,").Append(Convert.ToBase64String(bytes)).Append('\n');
        }
        string gps = Put(Path.Combine(_data, "DayLogs", $"gps_{Day}.csv"), rows.ToString());
        const long cap = 1024 * 1024;

        var o = Send(cap: cap);

        var zips = o.Record!.Names.Where(n => n.StartsWith("gps_")).ToList();
        Assert.That(zips.Count, Is.GreaterThanOrEqualTo(3), "rows that barely pack (some 2.8 MB packed) take three zips or more");
        Assert.That(zips[0], Is.EqualTo($"gps_{Day}_{Pc}.zip"));
        Assert.That(zips[1], Is.EqualTo($"gps_{Day}_{Pc}_2.zip"));
        var whole = new StringBuilder();
        for (int i = 0; i < zips.Count; i++)
        {
            Assert.That(new FileInfo(Dest(zips[i])).Length, Is.LessThanOrEqualTo(cap), zips[i]);
            var (name, text) = Entries(Dest(zips[i])).Single();
            Assert.That(name, Is.EqualTo(i == 0 ? $"gps_{Day}.csv" : $"gps_{Day}.part{i + 1}.csv"));
            Assert.That(text, Does.EndWith("\n"), "cut at a line's end");
            if (i > 0)
            {
                Assert.That(text, Does.StartWith("time,lat,lon,raw\n"), "each piece readable on its own");
                text = text["time,lat,lon,raw\n".Length..];
            }
            whole.Append(text);
        }
        Assert.That(whole.ToString(), Is.EqualTo(File.ReadAllText(gps)), "every row once, in order");
    }

    [Test]
    public void A_day_as_it_was_last_sent_is_not_sent_again_unless_pressed_or_changed()
    {
        ADay();
        var first = Send().Record!;

        var again = Send(first);
        Assert.That(again.Unchanged, Is.True);
        Assert.That(again.Record, Is.Null);

        Assert.That(Send(first, force: true).Record, Is.Not.Null, "pressed, sent whatever");

        File.AppendAllText(Path.Combine(_data, "DayLogs", $"log_{Day}.txt"), "[AutoSteer] off\n");
        File.SetLastWriteTime(Path.Combine(_data, "DayLogs", $"log_{Day}.txt"), new DateTime(2026, 12, 27, 13, 0, 0, DateTimeKind.Local));
        var changed = Send(first);
        Assert.That(changed.Record, Is.Not.Null, "a file grown since");
        Assert.That(Entries(Dest($"log_{Day}_{Pc}.zip")).Values.Single(), Does.EndWith("[AutoSteer] off\n"));
    }

    [Test]
    public void Only_this_computers_names_of_that_day_written_before_are_deleted()
    {
        ADay();
        Directory.CreateDirectory(DaySendFiles.Destination(_shared));
        foreach (var name in new[] { $"gps_{Day}_{Pc}_2.zip", "invoice.pdf", $"gps_{Day}_OTHERPC.zip", $"gps_2026-12-26_{Pc}.zip" })
            File.WriteAllText(Dest(name), "x");
        var before = new DaySendRecord(Day, "old", DaySendFiles.Destination(_shared),
            [$"gps_{Day}_{Pc}_2.zip", "invoice.pdf", $"gps_{Day}_OTHERPC.zip", $"gps_2026-12-26_{Pc}.zip", "../outside.zip"], Now.AddHours(-3));

        Send(before);

        Assert.That(File.Exists(Dest($"gps_{Day}_{Pc}_2.zip")), Is.False, "this computer's zip of that day not written again");
        Assert.That(File.Exists(Dest("invoice.pdf")), Is.True);
        Assert.That(File.Exists(Dest($"gps_{Day}_OTHERPC.zip")), Is.True, "another computer's");
        Assert.That(File.Exists(Dest($"gps_2026-12-26_{Pc}.zip")), Is.True, "another day's");
    }

    [Test]
    public void A_copy_aside_an_app_closed_in_a_send_left_is_deleted_once_old_and_only_ours()
    {
        ADay();
        string dest = DaySendFiles.Destination(_shared);
        Directory.CreateDirectory(dest);
        var old = new DateTime(2026, 12, 27, 17, 0, 0, DateTimeKind.Utc);
        string Left(string name, DateTime at)
        {
            string path = Path.Combine(dest, name);
            File.WriteAllText(path, "half");
            File.SetLastWriteTimeUtc(path, at);
            return path;
        }
        var ours = Left($"~0a1b2c3d_gps_2026-12-26_{Pc}.zip.tmp", old);
        var oursList = Left($"~0a1b2c3d_day_2026-12-26_{Pc}.txt.tmp", old);
        var justNow = Left($"~ffffffff_log_{Day}_{Pc}.zip.tmp", Now.UtcDateTime.AddMinutes(-1));
        var other = Left("~0a1b2c3d_gps_2026-12-26_OTHERPC.zip.tmp", old);
        var notOurs = Left("~$invoice.docx.tmp", old);

        Send();

        Assert.That(File.Exists(ours), Is.False);
        Assert.That(File.Exists(oursList), Is.False);
        Assert.That(File.Exists(justNow), Is.True, "maybe a send still running");
        Assert.That(File.Exists(other), Is.True, "another computer's");
        Assert.That(File.Exists(notOurs), Is.True);
    }

    [TestCase("gps_2026-12-27_SURFACE_4.zip", true)]
    [TestCase("gps_2026-12-27_SURFACE_4_3.zip", true)]
    [TestCase("jobs_2026-12-27_SURFACE_4.zip", true)]
    [TestCase("day_2026-12-27_SURFACE_4.txt", true)]
    [TestCase("gps_2026-12-27_SURFACE_4_x.zip", false)]
    [TestCase("gps_2026-12-27_SURFACE_4.csv", false)]
    [TestCase("gps_2026-12-27_SURFACE_40.zip", false)]
    [TestCase("../gps_2026-12-27_SURFACE_4.zip", false)]
    [TestCase("hand-test-results-SURFACE_4.jsonl", false)]
    public void Which_names_are_ours(string name, bool ours) =>
        Assert.That(DaySendFiles.IsOursFor(name, Day, Pc), Is.EqualTo(ours));

    [Test]
    public void A_shared_folder_not_there_is_said_and_a_day_with_no_files_is_nothing()
    {
        Assert.That(Send().Nothing, Is.True, "no files of that day");
        ADay();
        Directory.Delete(_shared, recursive: true);
        var o = Send();
        Assert.That(o.Error, Does.Contain("not there"));
        Assert.That(Directory.Exists(_shared), Is.False, "never made: a drive not running must not get a folder of the same name");
    }
}
