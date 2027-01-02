// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Nodes;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Services.GeoJson;
using AgOpenWeb.Models.Track;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// A field's files where something stops half way (CodeRabbit's reading of the field files, 1 January 2027): an import
/// made again, a move refused or cut short, strips added as the power goes, the copy of a file deleted, saves that wait.
/// </summary>
[TestFixture]
public class FieldFilesKeptWholeTests
{
    private string _dir = null!;
    private string FilePath => In("field.geojson");
    private string In(string name) => Path.Combine(_dir, name);

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"agopenweb_whole_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
        GeoJsonFieldService.Save(NewField(), tracks: null);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private Field NewField()
    {
        var outer = new BoundaryPolygon();
        foreach (var (e, n) in new[] { (0.0, 0.0), (200.0, 0.0), (200.0, 200.0), (0.0, 200.0) })
            outer.Points.Add(new BoundaryPoint(e, n, 0));
        outer.UpdateBounds();
        return new Field
        {
            Name = "F", DirectoryPath = _dir, Origin = new Position { Latitude = 39.42, Longitude = -7.53 },
            Boundary = new Boundary { OuterBoundary = outer },
        };
    }

    private static TrackModel Line(string name) => TrackModel.FromABLine(name, new Vec3(10, 10, 0), new Vec3(10, 190, 0));

    private void MakeNewerFormat()
    {
        var o = JsonNode.Parse(File.ReadAllText(FilePath))!.AsObject();
        o["features"]![0]!["properties"]!["formatVersion"] = 99;
        File.WriteAllText(FilePath, o.ToJsonString());
    }

    private static Vec3[] Strip(double e) => new[] { new Vec3(e, 0, 0), new Vec3(e, 100, 0) };

    private double[] StripsRead() => GeoJsonFieldService.LoadContours(_dir).Select(s => Math.Round(s[0].Easting, 2)).ToArray();

    // ---------- imports ----------

    [Test]
    public void Files_copied_beside_a_newer_builds_field_are_not_deleted_unread()
    {
        MakeNewerFormat();
        File.WriteAllLines(In("ABLines.txt"), new[] { "Old,0,0,0,0,50" });
        File.WriteAllLines(In("Flags.txt"), new[] { "$Flags", "0" });

        new FieldService().LoadField(_dir);

        Assert.That((File.Exists(In("ABLines.txt")), File.Exists(In("Flags.txt"))), Is.EqualTo((true, true)),
            "nothing is written in a newer build's field, so its AgOpenGPS files were deleted with nothing read from them");
    }

    [Test]
    public void Nor_beside_its_copy_alone()
    {
        MakeNewerFormat();
        File.Move(FilePath, FilePath + ".bak"); // a replace cut between its two steps
        File.WriteAllLines(In("ABLines.txt"), new[] { "Old,0,0,0,0,50" });

        new FieldService().LoadField(_dir);

        Assert.That(File.Exists(In("ABLines.txt")), Is.True);
    }

    [Test]
    public void A_curve_of_two_points_named_as_an_imported_AB_line_is_another_line()
    {
        File.WriteAllLines(In("ABLines.txt"), new[] { "Old,0,0,0,0,50" });
        new FieldService().LoadField(_dir);
        var tracks = GeoJsonFieldService.LoadTracks(_dir);
        tracks.Single().Type = TrackType.Curve;
        GeoJsonFieldService.SaveTracks(_dir, tracks);
        File.WriteAllLines(In("ABLines.txt"), new[] { "Old,0,0,0,0,50" });

        new FieldService().LoadField(_dir);

        Assert.That(GeoJsonFieldService.LoadTracks(_dir).Select(t => t.Type), Is.EquivalentTo(new[] { TrackType.Curve, TrackType.ABLine }));
    }

    [Test]
    public void An_AB_line_file_that_could_not_be_deleted_adds_its_lines_once()
    {
        var lines = new[] { "Old,0,0,0,0,50" };
        File.WriteAllLines(In("ABLines.txt"), lines);
        new FieldService().LoadField(_dir);
        int first = GeoJsonFieldService.LoadTracks(_dir).Count;
        File.WriteAllLines(In("ABLines.txt"), lines);

        new FieldService().LoadField(_dir);

        Assert.That((first, GeoJsonFieldService.LoadTracks(_dir).Count), Is.EqualTo((1, 1)));
    }

    [Test]
    public void A_background_whose_place_could_not_be_saved_is_imported_the_next_time()
    {
        File.WriteAllBytes(In("BackPic.png"), new byte[] { 1, 2, 3 });
        File.WriteAllLines(In("BackPic.txt"), new[] { "$BackPic", "True", "200.000", "0.000", "200.000", "0.000" });
        Directory.CreateDirectory(FilePath + ".tmp"); // the field's file can't be written aside
        Assert.Catch(() => new FieldService().LoadField(_dir));
        Directory.Delete(FilePath + ".tmp");

        new FieldService().LoadField(_dir);

        Assert.Multiple(() =>
        {
            Assert.That(GeoJsonFieldService.LoadBackground(_dir), Is.Not.Null, "its image was moved before its place was saved, and the place was then deleted");
            Assert.That((File.Exists(In(FieldBackground.DefaultImageFile)), File.Exists(In("BackPic.png"))), Is.EqualTo((true, false)));
        });
    }

    // ---------- saves ----------

    [Test]
    public void A_field_with_only_its_copy_left_keeps_its_tracks_when_it_is_saved()
    {
        GeoJsonFieldService.SaveTracks(_dir, new[] { Line("North") });
        File.Move(FilePath, FilePath + ".bak", overwrite: true); // a replace cut between its two steps

        GeoJsonFieldService.Save(NewField(), tracks: null);

        Assert.That(GeoJsonFieldService.LoadTracks(_dir).Select(t => t.Name), Is.EqualTo(new[] { "North" }));
    }

    [Test]
    public void A_field_is_not_read_while_an_earlier_save_still_waits()
    {
        using var held = new ManualResetEventSlim();
        var fields = new FieldService { SettleWait = TimeSpan.FromMilliseconds(50) };
        fields.WriteInBackground(new GeoJsonFieldService.FieldWrite(null, () => held.Wait(10_000)), _ => { });
        fields.WriteInBackground(GeoJsonFieldService.PrepareSaveTracks(_dir, new[] { Line("New") }), _ => { });
        try
        {
            Assert.That(() => fields.PeekTracks(_dir), Throws.InstanceOf<IOException>(), "it was read without the track");
        }
        finally { held.Set(); }

        Assert.That(fields.FlushWrites(TimeSpan.FromSeconds(10)), Is.True);
        Assert.That(fields.PeekTracks(_dir).Select(t => t.Name), Is.EqualTo(new[] { "New" }));
    }

    // ---------- a move ----------

    [Test]
    public void A_newer_builds_field_is_not_moved()
    {
        MakeNewerFormat();
        var before = File.ReadAllText(FilePath);

        Assert.That(() => GeoJsonFieldService.MoveField(_dir, 1, 0, moveTracks: true), Throws.InstanceOf<IOException>());

        Assert.That(File.ReadAllText(FilePath), Is.EqualTo(before));
    }

    [Test]
    public void A_copy_left_by_an_earlier_move_is_never_put_back_by_the_next_one()
    {
        var old = File.ReadAllText(FilePath);
        GeoJsonFieldService.MoveField(_dir, 1, 0, moveTracks: true);
        File.WriteAllText(FilePath + GeoJsonFieldService.BeforeMoveSuffix, old); // it could not be deleted then
        var moved = File.ReadAllText(FilePath);

        // The next move's first file is written aside, and the power goes.
        Assert.Catch(() => GeoJsonFieldService.PutInPlace(new[] { (FilePath, moved) }, (_, _, _) => throw new InvalidOperationException("power off")));
        File.WriteAllText(FilePath + GeoJsonFieldService.MovingSuffix, moved);
        GeoJsonFieldService.FinishMove(_dir);

        Assert.That(File.ReadAllText(FilePath), Is.EqualTo(moved), "it went back to where it was before both moves");
    }

    [Test]
    public void A_file_moved_aside_and_not_replaced_is_put_back()
    {
        var before = File.ReadAllText(FilePath);

        // What Windows' ReplaceFile can leave (error 1177): the file under its other name, and none in its place.
        Assert.Catch(() => GeoJsonFieldService.PutInPlace(new[] { (FilePath, "moved") }, (_, path, aside) =>
        {
            File.Move(path, aside);
            throw new IOException("unable to move the replacement");
        }));
        GeoJsonFieldService.FinishMove(_dir);

        Assert.That(File.Exists(FilePath) ? File.ReadAllText(FilePath) : "no field", Is.EqualTo(before));
    }

    // ---------- contours and recorded paths ----------

    [TestCase(1)]
    [TestCase(40)]
    [TestCase(150)]
    public void Strips_cut_short_by_the_power_lose_only_the_last_one(int bytesMissing)
    {
        for (int k = 1; k <= 3; k++) GeoJsonFieldService.AppendContours(_dir, new[] { Strip(k) });
        var path = In(GeoJsonFieldService.ContoursFileName);
        int whole = (int)new FileInfo(path).Length;
        GeoJsonFieldService.AppendContours(_dir, new[] { Strip(4) });
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length - 4 - bytesMissing)]);
        Assume.That(bytes.Length - 4 - bytesMissing, Is.GreaterThan(whole));

        var read = StripsRead();
        GeoJsonFieldService.AppendContours(_dir, new[] { Strip(5) });

        Assert.Multiple(() =>
        {
            Assert.That(read, Is.EqualTo(new[] { 1.0, 2.0, 3.0 }), "as the field opens");
            Assert.That(StripsRead(), Is.EqualTo(new[] { 1.0, 2.0, 3.0, 5.0 }), "and with the next strip added");
            Assert.That(Directory.GetFiles(_dir, "contours.geojson.corrupt.*"), Has.Length.EqualTo(1), "what was cut is kept beside it");
        });
    }

    [Test]
    public void Contours_and_recorded_paths_deleted_leave_no_copy()
    {
        var points = new List<RecPathPoint> { new(0, 0, 0, 5, false), new(0, 50, 0, 5, false) };
        GeoJsonFieldService.SaveRecordedPath(_dir, "One", points);
        GeoJsonFieldService.SaveRecordedPath(_dir, "Two", points);
        GeoJsonFieldService.DeleteRecordedPath(_dir, "One");
        GeoJsonFieldService.DeleteRecordedPath(_dir, "Two");
        File.WriteAllText(In(GeoJsonFieldService.ContoursFileName + ".bak"), "{}");
        GeoJsonFieldService.AppendContours(_dir, new[] { Strip(1) });
        GeoJsonFieldService.DeleteContours(_dir);

        Assert.That(Directory.GetFiles(_dir, "*.bak").Select(Path.GetFileName).Where(f => f != "field.geojson.bak"), Is.Empty,
            "read in the place of the next file of that name when it is damaged, it brought the deleted ones back");
    }

    [Test]
    public void Contour_strips_wait_for_a_file_another_program_holds_for_a_moment()
    {
        // Refused at once, the strips added as the field closes were gone: nobody tried again (Fable on fork #918).
        GeoJsonFieldService.AppendContours(_dir, new[] { Strip(10) });
        string file = Path.Combine(_dir, GeoJsonFieldService.ContoursFileName);
        var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var letGo = Task.Run(async () => { await Task.Delay(120); held.Dispose(); });

        GeoJsonFieldService.AppendContours(_dir, new[] { Strip(20) });
        letGo.Wait();

        Assert.That(StripsRead(), Is.EqualTo(new[] { 10.0, 20.0 }));
    }

    // A disk that fills up as strips are added: some of them are on it when the write is refused.
    private sealed class DiskThatFills(byte[] file, int room) : MemoryStream
    {
        private bool _filled;
        public DiskThatFills Loaded() { base.Write(file, 0, file.Length); return this; }
        public override void Write(ReadOnlySpan<byte> bytes) => Write(bytes.ToArray(), 0, bytes.Length);
        public override void Write(byte[] bytes, int offset, int count)
        {
            if (_filled || count <= room) { base.Write(bytes, offset, count); return; }
            base.Write(bytes, offset, room);
            _filled = true;
            throw new IOException("No space left on device");
        }
    }

    [Test]
    public void Strips_the_disk_took_only_in_part_leave_the_file_as_it_was()
    {
        for (int k = 1; k <= 2; k++) GeoJsonFieldService.AppendContours(_dir, new[] { Strip(k) });
        var path = In(GeoJsonFieldService.ContoursFileName);
        var before = File.ReadAllBytes(path);
        long close = System.Text.Encoding.UTF8.GetString(before).LastIndexOf("\n]", StringComparison.Ordinal);
        var added = new byte[before.Length];
        using var disk = new DiskThatFills(before, added.Length / 2).Loaded();

        Assert.Throws<IOException>(() => GeoJsonFieldService.AddAt(disk, close, added));

        Assert.That(disk.ToArray(), Is.EqualTo(before), "the whole batch is added by the next save, and no strip twice");
    }
}
