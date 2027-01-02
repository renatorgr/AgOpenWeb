// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Headland;
using AgOpenWeb.Models.Job;
using AgOpenWeb.Services.Fields;
using AgOpenWeb.Services.GeoJson;
using AgOpenWeb.Services.Headland;
using AgOpenWeb.Services.Tram;
using AgOpenWeb.Services.YouTurn;
using TrackType = AgOpenWeb.Models.Track.TrackType;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The tractor's power cut while a field or a job is saved, and a field's small files held by another program as the
/// field opens (31 Dec 2026): a job.json cut short took the job, and its painted area, out of the list; a damaged
/// field.geojson opened as an empty field; and a small file not read was saved over with nothing in it.
/// </summary>
[TestFixture]
public class FieldFilesPowerCutTests
{
    private string _dir = null!;
    private string FieldFile => Path.Combine(_dir, "field.geojson");

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"AgOpenWeb_PowerCut_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
        GeoJsonFieldService.Save(new Field
        {
            Name = "Cut", DirectoryPath = _dir, Origin = new Position { Latitude = 40, Longitude = -8 },
        }, new[] { Line("AB 1") });
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static Models.Track.Track Line(string name) => new()
    {
        Name = name, Type = TrackType.ABLine, IsVisible = true,
        Points = new() { new Vec3(0, 0, 0), new Vec3(0, 100, 0) },
    };

    private static void CutShort(string path)
    {
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);
    }

    private static FileStream Hold(string path) => new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    private Job SavedJob(string notes)
    {
        var job = new Job { FieldName = Path.GetFileName(_dir), TaskName = "Sowing", Notes = notes, StartedAt = new DateTime(2026, 11, 2), Status = JobStatus.InProgress };
        JobJsonService.Save(job, _dir);
        return job;
    }

    private string JobFile => Path.Combine(_dir, "jobs", "Sowing", "job.json");

    [Test]
    public void A_jobs_file_cut_short_is_read_from_the_save_before()
    {
        var job = SavedJob("first");
        job.Notes = "second";
        JobJsonService.Save(job, _dir);
        CutShort(JobFile);

        var listed = JobJsonService.LoadAll(_dir).Single();
        Assert.That((listed.TaskName, listed.Notes, listed.StartedAt), Is.EqualTo(("Sowing", "first", new DateTime(2026, 11, 2))));

        listed.Notes = "third";
        JobJsonService.Save(listed, _dir);
        CutShort(JobFile);
        Assert.That(JobJsonService.Load(_dir, "Sowing")!.Notes, Is.EqualTo("first"), "the damaged one never took the place of its good copy");
    }

    [Test]
    public void A_damaged_job_with_no_copy_is_still_listed_with_its_painted_area()
    {
        SavedJob("first");
        CutShort(JobFile);
        Assert.That(JobJsonService.LoadAll(_dir), Is.Empty, "nothing painted, nothing to keep");
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(JobFile)!, "coverage"));

        var listed = JobJsonService.LoadAll(_dir).Single();

        Assert.That(listed.TaskName, Is.EqualTo("Sowing"));
        Assert.That(listed.Notes, Does.Contain("damaged"));
        Assert.That(listed.Status, Is.EqualTo(JobStatus.InProgress), "so the field's next open goes on with it");
    }

    /// <summary>Windows replaces a file in two steps, the old one aside and the new one in: the cut between them left the
    /// copy alone, and nobody looked at it.</summary>
    [Test]
    public void A_job_or_a_field_with_only_the_copy_of_its_save_before_is_still_there()
    {
        SavedJob("first");
        File.Move(JobFile, JobFile + ".bak");
        Assert.That(JobJsonService.LoadAll(_dir).Single().Notes, Is.EqualTo("first"));
        Assert.That(File.Exists(JobFile), Is.True, "whole again at once");

        File.Move(FieldFile, FieldFile + ".bak", overwrite: true);
        Assert.That(GeoJsonFieldService.Exists(_dir), Is.True);
        Assert.That(new FieldService().LoadField(_dir).Name, Is.EqualTo("Cut"));
        Assert.That(GeoJsonFieldService.LoadTracks(_dir).Single().Name, Is.EqualTo("AB 1"));
    }

    [Test]
    public void A_job_held_by_another_program_is_never_read_from_its_older_copy()
    {
        var job = SavedJob("first");
        job.Notes = "second";
        JobJsonService.Save(job, _dir);

        using (Hold(JobFile))
            Assert.That(() => JobJsonService.Load(_dir, "Sowing"), Throws.InstanceOf<IOException>());

        Assert.That(JobJsonService.Load(_dir, "Sowing")!.Notes, Is.EqualTo("second"));
    }

    [Test]
    public void A_look_at_a_damaged_field_reads_its_copy_and_leaves_the_folder_as_it_is()
    {
        GeoJsonFieldService.SaveTracks(_dir, new[] { Line("AB 1") });
        CutShort(FieldFile);
        var before = Directory.GetFiles(_dir).ToDictionary(f => f, File.ReadAllText);

        Assert.That(new FieldService().PeekField(_dir).Origin.Latitude, Is.EqualTo(40).Within(1e-9));

        Assert.That(Directory.GetFiles(_dir).ToDictionary(f => f, File.ReadAllText), Is.EqualTo(before));
        Assert.That(GeoJsonFieldService.TakeRestored(_dir), Is.Null, "told as it is opened");
    }

    [Test]
    public void A_damaged_field_opens_from_the_save_before_and_says_so()
    {
        GeoJsonFieldService.SaveTracks(_dir, new[] { Line("AB 1"), Line("AB 2") });
        GeoJsonFieldService.SaveTracks(_dir, new[] { Line("AB 1"), Line("AB 2"), Line("AB 3") });
        CutShort(FieldFile);

        var field = new FieldService().LoadField(_dir);

        Assert.Multiple(() =>
        {
            Assert.That(field.Origin.Latitude, Is.EqualTo(40).Within(1e-9));
            Assert.That(GeoJsonFieldService.TakeRestored(_dir), Is.Not.Null);
            Assert.That(GeoJsonFieldService.LoadTracks(_dir).Select(t => t.Name), Is.EqualTo(new[] { "AB 1", "AB 2" }));
            Assert.That(Directory.GetFiles(_dir, "field.geojson.corrupt.*"), Has.Length.EqualTo(1), "the damaged one is kept");
            Assert.That(new FieldService().LoadField(_dir).Name, Is.EqualTo("Cut"));
            Assert.That(GeoJsonFieldService.TakeRestored(_dir), Is.Null, "whole again: told once");
        });
    }

    [Test]
    public void A_field_held_by_another_program_is_never_read_from_its_older_copy()
    {
        GeoJsonFieldService.SaveTracks(_dir, new[] { Line("AB 2") });

        using (Hold(FieldFile))
            Assert.That(() => GeoJsonFieldService.LoadTracks(_dir), Throws.InstanceOf<IOException>());

        Assert.That(GeoJsonFieldService.LoadTracks(_dir).Single().Name, Is.EqualTo("AB 2"));
    }

    [Test]
    public void A_save_refused_leaves_nothing_beside_the_field_and_is_told()
    {
        var fields = new FieldService();
        var told = new List<string>();
        fields.NotSaved += told.Add;
        Directory.CreateDirectory(FieldFile + ".tmp"); // a folder in the way of the file written aside

        for (int i = 0; i < 3; i++)
            fields.WriteInBackground(GeoJsonFieldService.PrepareSaveTracks(_dir, new[] { Line("AB 2") }), _ => { });
        Assert.That(fields.FlushWrites(TimeSpan.FromSeconds(20)), Is.True);

        Assert.That(told, Has.Count.EqualTo(1), "once, not at every save");
        Assert.That(told[0], Does.StartWith("The field's last change was not saved"));
        Assert.That(GeoJsonFieldService.LoadTracks(_dir).Single().Name, Is.EqualTo("AB 1"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void A_move_the_power_cut_short_is_undone_or_finished_as_the_field_opens(bool allInPlace)
    {
        HeadlandSegmentFileService.Save(_dir, new[] { new HeadlandSegment { Name = "North", Offset = 12 } });
        string segments = Path.Combine(_dir, HeadlandSegmentFileService.FileName), before = File.ReadAllText(FieldFile);
        // As a move leaves them: the field's own file in place, the headland's still waiting (or in place too).
        File.Copy(FieldFile, FieldFile + GeoJsonFieldService.BeforeMoveSuffix);
        File.WriteAllText(FieldFile, before.Replace("AB 1", "Moved"));
        File.Copy(segments, segments + (allInPlace ? GeoJsonFieldService.BeforeMoveSuffix : GeoJsonFieldService.MovingSuffix));

        new FieldService().LoadField(_dir);

        Assert.That(GeoJsonFieldService.LoadTracks(_dir).Single().Name, Is.EqualTo(allInPlace ? "Moved" : "AB 1"));
        Assert.That(Directory.GetFiles(_dir).Select(Path.GetFileName),
            Is.EquivalentTo(new[] { "field.geojson", HeadlandSegmentFileService.FileName }));
    }

    [Test]
    public void The_copy_of_the_save_before_does_not_bring_back_the_field_before_its_move()
    {
        GeoJsonFieldService.SaveTracks(_dir, new[] { Line("AB 1") }); // so there is a copy
        Assume.That(File.Exists(FieldFile + ".bak"));

        GeoJsonFieldService.MoveField(_dir, 1, 0, moveTracks: true);

        Assert.That(File.Exists(FieldFile + ".bak"), Is.False);
    }

    [Test]
    public void The_fields_small_files_held_as_it_opens_are_not_saved_over()
    {
        HeadlandSegmentFileService.Save(_dir, new[] { new HeadlandSegment { Name = "North", Offset = 12 } });
        UTurnSkipFileService.Save(_dir, new UTurnSkipFileService.Choice(1, 2));
        TramSystemFileService.Save(_dir, new[] { new Models.Tram.TramSystem { Name = "T" } });
        string[] files = { HeadlandSegmentFileService.FileName, UTurnSkipFileService.FileName, "TramSystems.json" };

        var held = files.Select(f => Hold(Path.Combine(_dir, f))).ToList();
        Assert.That(HeadlandSegmentFileService.Load(_dir), Is.Empty, "opened with none: the test's own premise");
        Assert.That(UTurnSkipFileService.Load(_dir), Is.EqualTo(UTurnSkipFileService.Choice.Normal));
        Assert.That(TramSystemFileService.Load(_dir), Is.Empty);
        Assert.That(() => HeadlandSegmentFileService.Look(_dir), Throws.InstanceOf<IOException>(), "not taken for none by who keeps a copy");
        held.ForEach(h => h.Dispose());

        // What the field has in use, saved as it closes.
        Assert.That(() => HeadlandSegmentFileService.Save(_dir, Array.Empty<HeadlandSegment>()), Throws.InstanceOf<IOException>());
        Assert.That(UTurnSkipFileService.Save(_dir, new UTurnSkipFileService.Choice(2, 1)), Is.False);
        Assert.That(() => TramSystemFileService.Save(_dir, Array.Empty<Models.Tram.TramSystem>()), Throws.InstanceOf<IOException>());

        // Read as the field opens again, they are all there and saved as ever.
        Assert.That(HeadlandSegmentFileService.Load(_dir).Single().Name, Is.EqualTo("North"));
        Assert.That(UTurnSkipFileService.Load(_dir), Is.EqualTo(new UTurnSkipFileService.Choice(1, 2)));
        Assert.That(TramSystemFileService.Load(_dir).Single().Name, Is.EqualTo("T"));
        HeadlandSegmentFileService.Save(_dir, Array.Empty<HeadlandSegment>());
        Assert.That(HeadlandSegmentFileService.Load(_dir), Is.Empty);
    }

    [Test]
    public void A_damaged_small_file_is_kept_beside_the_new_one()
    {
        var path = Path.Combine(_dir, HeadlandSegmentFileService.FileName);
        File.WriteAllText(path, "[{\"Name\":");

        Assert.That(HeadlandSegmentFileService.Load(_dir), Is.Empty);
        Assert.That(HeadlandSegmentFileService.Load(_dir), Is.Empty); // opened again with nothing saved: one copy
        HeadlandSegmentFileService.Save(_dir, new[] { new HeadlandSegment { Name = "New" } });

        Assert.That(HeadlandSegmentFileService.Load(_dir).Single().Name, Is.EqualTo("New"));
        Assert.That(File.ReadAllText(Directory.GetFiles(_dir, HeadlandSegmentFileService.FileName + ".corrupt.*").Single()), Is.EqualTo("[{\"Name\":"));
    }

    /// <summary>A recorded path, a contour strip: with the copy alone (Windows replaces a file in two steps) there were none,
    /// and the next one saved was the only one left (CodeRabbit).</summary>
    [Test]
    public void The_recorded_paths_and_strips_of_the_copy_alone_are_read_and_kept()
    {
        var path = new List<Models.Track.RecPathPoint> { new(0, 0, 0, 5, false), new(0, 10, 0, 5, false) };
        string paths = Path.Combine(_dir, "recorded-paths.geojson"), strips = Path.Combine(_dir, "contours.geojson");
        GeoJsonFieldService.SaveRecordedPath(_dir, "One", path);
        GeoJsonFieldService.AppendContours(_dir, new[] { new List<Vec3> { new(0, 0, 0), new(0, 50, 0) } });
        foreach (var file in new[] { paths, strips })
        {
            File.Copy(file, file + ".tmp");                    // the new file, not in its place yet
            File.Move(file, file + ".bak", overwrite: true);
        }

        Assert.That(GeoJsonFieldService.LoadContours(_dir), Has.Count.EqualTo(1));
        GeoJsonFieldService.AppendContours(_dir, new[] { new List<Vec3> { new(9, 0, 0), new(9, 50, 0) } });
        Assert.That(GeoJsonFieldService.LoadContours(_dir), Has.Count.EqualTo(2));

        GeoJsonFieldService.SaveRecordedPath(_dir, "Two", path);
        Assert.That(GeoJsonFieldService.ListRecordedPaths(_dir), Is.EqualTo(new[] { "One", "Two" }));
        GeoJsonFieldService.DeleteRecordedPath(_dir, "One");
        GeoJsonFieldService.DeleteRecordedPath(_dir, "Two");
        Assert.That(GeoJsonFieldService.ListRecordedPaths(_dir), Is.Empty, "all deleted: the copy goes too");
    }

    /// <summary>A build before 2027 left the copy as the last path or the strips were deleted (Fable on fork #934).</summary>
    [Test]
    public void The_copy_left_by_an_older_build_as_the_last_one_was_deleted_brings_nothing_back()
    {
        var path = new List<Models.Track.RecPathPoint> { new(0, 0, 0, 5, false), new(0, 10, 0, 5, false) };
        string paths = Path.Combine(_dir, "recorded-paths.geojson"), strips = Path.Combine(_dir, "contours.geojson");
        GeoJsonFieldService.SaveRecordedPath(_dir, "One", path);
        GeoJsonFieldService.AppendContours(_dir, new[] { new List<Vec3> { new(0, 0, 0), new(0, 50, 0) } });
        File.Move(paths, paths + ".bak", overwrite: true);
        File.Move(strips, strips + ".bak", overwrite: true);

        Assert.That(GeoJsonFieldService.ListRecordedPaths(_dir), Is.Empty);
        Assert.That(GeoJsonFieldService.LoadRecordedPath(_dir, "One"), Is.Null);
        Assert.That(GeoJsonFieldService.LoadContours(_dir), Is.Empty);
        Assert.That(File.Exists(paths), Is.False);
    }

    /// <summary>The broadcaster asks for the names at 10 Hz: one that threw left every screen with no tractor, no dialogs and
    /// no sections (Fable on fork #934).</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Recorded_paths_that_do_not_read_are_none_and_the_next_one_recorded_is_saved(bool copyAlone)
    {
        var path = new List<Models.Track.RecPathPoint> { new(0, 0, 0, 5, false), new(0, 10, 0, 5, false) };
        string paths = Path.Combine(_dir, "recorded-paths.geojson");
        if (copyAlone)
        {
            File.WriteAllText(paths + ".bak", "");
            File.WriteAllText(paths + ".tmp", "");
        }
        else File.WriteAllText(paths, "{\"type\":");

        Assert.That(GeoJsonFieldService.ListRecordedPaths(_dir), Is.Empty);
        GeoJsonFieldService.SaveRecordedPath(_dir, "Two", path);
        Assert.That(GeoJsonFieldService.ListRecordedPaths(_dir), Is.EqualTo(new[] { "Two" }));
        Assert.That(Directory.GetFiles(_dir, "recorded-paths.geojson.corrupt.*"), Has.Length.EqualTo(copyAlone ? 0 : 1));
    }
}
