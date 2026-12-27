// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services.Coverage;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Section;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// Where the implement went while it worked, for the work's pattern on the map (fork only; <see cref="WorkTrail"/>). The
/// pattern was laid straight over the whole field: an installer's rake and triple mower on a curve had straight swaths
/// over it (27 Dec 2026).
/// </summary>
[TestFixture, NonParallelizable] // ConfigurationStore is a singleton
public class WorkTrailTests
{
    private const double Tick = 0.04; // m a control tick, 14 km/h at 100 Hz

    private readonly WorkTrailSpan[] _whole = { new(-4.5, 4.5) };
    private string _jobDir = null!;

    [SetUp]
    public void SetUp()
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        _jobDir = Path.Combine(Path.GetTempPath(), $"agopenweb_worktrail_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_jobDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_jobDir)) Directory.Delete(_jobDir, recursive: true);
    }

    // North along e, from n0 on for the metres given.
    private static void North(WorkTrail trail, double e, double n0, double metres, WorkTrailSpan[] working,
        WorkTrailKind kind = WorkTrailKind.None)
    {
        for (int i = 0; i <= Math.Round(metres / Tick); i++) trail.Step(e, n0 + i * Tick, 0, working, kind);
    }

    private static WorkTrailUpdate All(WorkTrail trail) => trail.Read(new WorkTrailReader())!;

    [Test]
    public void On_a_straight_pass_a_point_every_five_metres_and_where_the_implement_is_now()
    {
        var trail = new WorkTrail();
        North(trail, 10, 0, 52, _whole);

        var part = All(trail).Parts.Single();
        Assert.Multiple(() =>
        {
            Assert.That(part.Points, Has.Length.EqualTo(11), "0 to 50 m, one every 5 m");
            Assert.That(part.Points[^1].Northing, Is.EqualTo(50).Within(0.5));
            Assert.That(part.Now!.Value.Northing, Is.EqualTo(52).Within(0.05));
            Assert.That(part.Now!.Value.Way, Is.EqualTo(52).Within(0.05), "the way driven: the pattern's place along the strip");
            Assert.That((part.Left, part.Right), Is.EqualTo((-4.5f, 4.5f)));
        });
    }

    [Test]
    public void Round_a_bend_the_strip_between_two_points_stays_within_five_centimetres_of_the_way_driven()
    {
        const double Radius = 8; // a U-turn
        var trail = new WorkTrail();
        for (double a = 0; a <= Math.PI; a += Tick / Radius)
            trail.Step(-Radius * Math.Cos(a), Radius * Math.Sin(a), a, _whole, WorkTrailKind.None);

        var points = All(trail).Parts.Single().Points;
        double worst = 0;
        for (int i = 0; i + 1 < points.Length; i++)
        {
            // The outer end of the implement between two points, on the straight piece drawn, against its own circle.
            double E(WorkTrailPoint p) => p.Easting - 4.5 * Math.Cos(p.Heading);
            double N(WorkTrailPoint p) => p.Northing + 4.5 * Math.Sin(p.Heading);
            double midE = (E(points[i]) + E(points[i + 1])) / 2, midN = (N(points[i]) + N(points[i + 1])) / 2;
            worst = Math.Max(worst, Math.Abs(Radius + 4.5 - Math.Sqrt(midE * midE + midN * midN)));
        }
        Assert.Multiple(() =>
        {
            Assert.That(worst, Is.LessThan(0.05), "m between the piece drawn and the ground worked, at the outer end");
            Assert.That(points, Has.Length.InRange(60, 95), "no more points than the bend needs");
        });
    }

    [Test]
    public void A_section_that_goes_off_ends_its_strip_and_the_rest_goes_on_from_the_same_place()
    {
        var trail = new WorkTrail();
        North(trail, 0, 0, 20, _whole);
        North(trail, 0, 20 + Tick, 20, new WorkTrailSpan[] { new(-4.5, 0) });
        trail.Step(0, 40 + 2 * Tick, 0, default, WorkTrailKind.None); // lifted

        var parts = All(trail).Parts;
        Assert.Multiple(() =>
        {
            Assert.That(parts, Has.Count.EqualTo(2));
            Assert.That(parts.All(p => p.Now == null), Is.True, "nothing works now");
            Assert.That(parts[1].Points[0], Is.EqualTo(parts[0].Points[^1]), "no gap between the two");
            Assert.That((parts[1].Left, parts[1].Right), Is.EqualTo((-4.5f, 0f)));
            Assert.That(parts[1].Points[^1].Northing, Is.EqualTo(40).Within(0.1));
        });
    }

    [Test]
    public void A_jump_ends_the_strip_and_no_piece_lies_across_it()
    {
        var trail = new WorkTrail();
        North(trail, 0, 0, 10, _whole);
        North(trail, 60, 100, 10, _whole); // the simulator put somewhere else with the sections on

        var parts = All(trail).Parts;
        Assert.That(parts, Has.Count.EqualTo(2));
        Assert.That(parts[0].Points.All(p => p.Easting == 0) && parts[1].Points.All(p => p.Easting == 60), Is.True);
    }

    [Test]
    public void A_place_that_is_no_number_ends_the_strip_and_is_not_kept()
    {
        var trail = new WorkTrail();
        North(trail, 0, 0, 10, _whole);
        trail.Step(double.NaN, 11, 0, _whole, WorkTrailKind.None);
        North(trail, 0, 12, 10, _whole);

        var parts = All(trail).Parts;
        Assert.That(parts, Has.Count.EqualTo(2));
        Assert.That(parts.SelectMany(p => p.Points).All(p => float.IsFinite(p.Easting) && float.IsFinite(p.Way)), Is.True);
    }

    [Test]
    public void A_reader_gets_what_was_added_since_it_last_looked_and_all_of_it_when_it_starts_over()
    {
        var trail = new WorkTrail();
        var reader = new WorkTrailReader();
        North(trail, 0, 0, 12, _whole);
        var first = trail.Read(reader)!;
        Assert.That(trail.Read(reader), Is.Null, "nothing new");

        North(trail, 0, 12 + Tick, 10, _whole);
        var second = trail.Read(reader)!;
        Assert.Multiple(() =>
        {
            Assert.That(first.StartsOver, Is.True, "a screen that connects");
            Assert.That(second.StartsOver, Is.False);
            Assert.That(second.Parts.Single().From, Is.EqualTo(first.Parts.Single().Points.Length));
            Assert.That(second.Parts.Single().Points, Has.Length.EqualTo(2), "15 and 20 m");
        });

        trail.Clear();
        var cleared = trail.Read(reader)!;
        Assert.That(cleared.StartsOver && cleared.Parts.Count == 0, Is.True, "the applied area deleted");
    }

    [Test]
    public void Past_the_most_points_the_trail_stops_growing()
    {
        var trail = new WorkTrail();
        // Swung to and fro: a point a tick.
        for (int i = 0; i < WorkTrail.MostPoints + 2000; i++)
            trail.Step(0, i * 0.001, (i & 1) * 0.2, _whole, WorkTrailKind.None);
        Assert.That(trail.Count.Points, Is.InRange(WorkTrail.MostPoints, WorkTrail.MostPoints + 1));
    }

    // ---- with the painted area ----

    private (SectionControlService Sections, CoverageMapService Coverage, WorkTrail Trail) Backend()
    {
        var config = ConfigurationStore.Instance;
        config.NumSections = 3;
        for (int i = 0; i < 3; i++) config.Tool.SetSectionWidth(i, 300);
        config.Tool.LookAheadOnSetting = 0;
        config.Tool.LookAheadOffSetting = 0;
        var trail = new WorkTrail();
        var coverage = new CoverageMapService(config, trail);
        coverage.SetFieldBounds(-100, 100, -100, 100);
        var sections = new SectionControlService(Substitute.For<IToolPositionService>(), coverage, config, trail);
        sections.RecalculateSectionPositions();
        sections.SetAllSections(SectionButtonState.On);
        return (sections, coverage, trail);
    }

    // An S of 40 m either side, north from n0: the easting and the heading at a northing.
    private static (double E, double H) Curve(double n) =>
        (20 * Math.Sin(n / 20), Math.Atan2(Math.Cos(n / 20), 1));

    private static void DriveCurve(SectionControlService sections, double n0, double n1)
    {
        for (double n = n0; n <= n1; n += 0.05)
        {
            var (e, h) = Curve(n);
            sections.Update(new Vec3(e, n, h), h, h, 3.0);
        }
    }

    [Test]
    public void The_sections_painting_on_a_curve_leave_their_way_with_its_direction_at_each_place()
    {
        var (sections, coverage, trail) = Backend();
        DriveCurve(sections, -60, 60);

        var part = All(trail).Parts.Single(p => p.Points.Length > 2);
        Assert.Multiple(() =>
        {
            Assert.That((part.Left, part.Right), Is.EqualTo((-4.5f, 4.5f)), "three sections side by side are one width");
            foreach (var p in part.Points)
            {
                var (e, h) = Curve(p.Northing);
                Assert.That(p.Easting, Is.EqualTo(e).Within(0.05));
                Assert.That(p.Heading, Is.EqualTo(h).Within(0.01), "along the curve, not along the line's first heading");
                Assert.That(coverage.IsPointCovered(p.Easting, p.Northing), Is.True, "over the painted area");
            }
        });
    }

    [Test]
    public void A_section_off_by_hand_leaves_its_width_out()
    {
        var (sections, _, trail) = Backend();
        sections.SetSectionState(1, SectionButtonState.Off); // the middle one
        DriveCurve(sections, -20, 20);

        var spans = All(trail).Parts.Where(p => p.Points.Length > 2).Select(p => (p.Left, p.Right));
        Assert.That(spans, Is.EquivalentTo(new[] { (-4.5f, -1.5f), (1.5f, 4.5f) }));
    }

    [Test]
    public void The_strip_ends_where_the_painted_area_ends()
    {
        var (sections, coverage, trail) = Backend();
        // Half a metre a tick, as the simulator's 10x goes: a section told to stop maps on for two ticks and paints nothing.
        void Go(double n) => sections.Update(new Vec3(0, n, 0), 0, 0, 5.0);
        for (double n = 0; n <= 20; n += 0.5) Go(n);
        sections.SetAllSections(SectionButtonState.Off);
        for (double n = 20.5; n <= 25; n += 0.5) Go(n);

        var end = All(trail).Parts[^1].Points[^1];
        Assert.Multiple(() =>
        {
            Assert.That(end.Northing, Is.EqualTo(20).Within(0.001));
            Assert.That(coverage.IsPointCovered(0, end.Northing - 0.2), Is.True);
            Assert.That(coverage.IsPointCovered(0, end.Northing + 0.2), Is.False);
        });
    }

    [Test]
    public void It_is_saved_with_the_job_and_read_with_it_again()
    {
        var (sections, coverage, trail) = Backend();
        DriveCurve(sections, -60, 60);
        var before = All(trail).Parts.Where(p => p.Points.Length > 1).ToList();
        coverage.SaveToFile(_jobDir, "job");
        Assert.That(File.Exists(Path.Combine(_jobDir, "jobs", "job", WorkTrailFile.Name)), Is.True);

        var (_, again, read) = Backend();
        again.LoadFromFile(_jobDir, "job");
        var after = All(read).Parts;
        Assert.Multiple(() =>
        {
            Assert.That(after, Has.Count.EqualTo(before.Count));
            Assert.That(after[^1].Points.Take(before[^1].Points.Length), Is.EqualTo(before[^1].Points));
            Assert.That(after.All(p => p.Now == null), Is.True, "nothing works yet");
        });

        again.ClearAll(); // the applied area deleted
        again.SaveToFile(_jobDir, "job");
        Assert.That(read.Count.Runs, Is.Zero);
        Assert.That(File.Exists(Path.Combine(_jobDir, "jobs", "job", WorkTrailFile.Name)), Is.False);
    }

    [Test]
    public void A_damaged_file_is_no_trail_and_a_later_versions_is_left_as_it_is()
    {
        var points = new[] { new WorkTrailPoint(0, 0, 0, 0), new WorkTrailPoint(0, 5, 0, 5) };
        var runs = new[] { new WorkTrailFile.Run(-3, 3, WorkTrailKind.DrivenBtoA, points) };
        WorkTrailFile.Write(_jobDir, runs);
        string path = Path.Combine(_jobDir, WorkTrailFile.Name);
        var good = File.ReadAllBytes(path);
        Assert.That(WorkTrailFile.Read(_jobDir).Single().Points, Is.EqualTo(points));

        var damaged = (byte[])good.Clone();
        damaged[30] ^= 1;
        File.WriteAllBytes(path, damaged);
        Assert.That(WorkTrailFile.Read(_jobDir), Is.Empty, "a bit turned over");
        File.WriteAllBytes(path, good[..^9]);
        Assert.That(WorkTrailFile.Read(_jobDir), Is.Empty, "cut short by a power cut");

        var later = (byte[])good.Clone();
        later[4] = 2;
        File.WriteAllBytes(path, later);
        Assert.That(WorkTrailFile.Read(_jobDir), Is.Empty);
        WorkTrailFile.Write(_jobDir, runs);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(later), "a newer build's file is not written over");
    }

    [Test]
    public void Painting_erased_by_hand_takes_its_pieces_out_and_leaves_the_others()
    {
        var (sections, coverage, trail) = Backend();
        for (double n = -60; n <= 60; n += 0.05) sections.Update(new Vec3(0, n, 0), 0, 0, 3.0);
        int generation = trail.Generation;

        coverage.EditByHand(new[] { (IReadOnlyList<Vec2>)new[] { new Vec2(-10, -5), new Vec2(10, -5), new Vec2(10, 5), new Vec2(-10, 5) } },
            null, paint: false);

        var pieces = All(trail).Parts.SelectMany(p => p.Points.Zip(p.Points.Skip(1))).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(trail.Generation, Is.Not.EqualTo(generation), "every screen gets it again");
            Assert.That(pieces.Any(p => p.First.Northing < 4.5 && p.Second.Northing > -4.5), Is.False, "none over the ground erased");
            Assert.That(pieces.Min(p => p.First.Northing), Is.LessThan(-55));
            Assert.That(pieces.Max(p => p.Second.Northing), Is.GreaterThan(55));
        });
    }

    [Test]
    public void A_field_closed_lets_it_go_and_leaves_the_jobs_file()
    {
        var (sections, coverage, trail) = Backend();
        DriveCurve(sections, -30, 30);
        coverage.SaveToFile(_jobDir, "job");
        string path = Path.Combine(_jobDir, "jobs", "job", WorkTrailFile.Name);
        var kept = File.ReadAllBytes(path);

        coverage.ClearFieldBounds();
        coverage.ClearAll();
        Assert.That(trail.Count.Runs, Is.Zero);
        coverage.SaveToFile(_jobDir, "job"); // an autosave that comes late
        Assert.That(File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(kept), Is.True);
    }
}
