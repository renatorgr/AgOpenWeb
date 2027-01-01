// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Coverage;
using AgOpenWeb.Services.Interfaces;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The painted area fixed by hand (fork only; <see cref="CoverageMapService.EditByHand"/>): an area drawn on the map
/// marked as painted, or its painting erased, and that change taken back. A tester's coverage was put right from files at
/// least seven times in a week (8 to 16 Dec 2026), with the app closed.
/// </summary>
[TestFixture, NonParallelizable]
public class CoverageHandEditTests
{
    private string _jobDir = null!;
    private ConfigurationStore _store = null!;

    [SetUp]
    public void SetUp()
    {
        _jobDir = Path.Combine(Path.GetTempPath(), $"agopenweb_handedit_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_jobDir);
        _store = new ConfigurationStore();
        ConfigurationStore.SetInstance(_store);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_jobDir)) Directory.Delete(_jobDir, recursive: true);
    }

    private CoverageMapService Map()
    {
        var svc = new CoverageMapService(_store);
        svc.SetFieldBounds(-100, 100, -100, 100);
        return svc;
    }

    private static IReadOnlyList<IReadOnlyList<Vec2>> Box(double e0, double n0, double e1, double n1) =>
        new[] { (IReadOnlyList<Vec2>)new[] { new Vec2(e0, n0), new Vec2(e1, n0), new Vec2(e1, n1), new Vec2(e0, n1) } };

    // A north-running strip [e0, e1] x [n0, n1] painted by a section, as the implement paints.
    private static void PaintStrip(CoverageMapService svc, double e0, double e1, double n0, double n1, int zone = 0)
    {
        svc.StartMapping(zone, new Vec2(e0, n0), new Vec2(e1, n0));
        for (double n = n0 + 1; n <= n1; n += 1)
            svc.AddCoveragePoint(zone, new Vec2(e0, n), new Vec2(e1, n));
        svc.StopMapping(zone);
    }

    private static ushort PixelAt(CoverageMapService svc, double e, double n)
    {
        var b = svc.DisplayBoundsWorld!.Value;
        var d = svc.DisplayDimensions!.Value;
        int x = (int)Math.Floor((e - b.MinE) / d.CellSize);
        int y = (int)Math.Floor((n - b.MinN) / d.CellSize);
        return svc.GetDisplayPixels()![(long)y * d.Width + x];
    }

    private static byte[] BitsCopy(CoverageMapService svc)
    {
        var view = svc.DetectionBits()!;
        var field = typeof(CoverageBits).GetField("_bits", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        return ((byte[])field.GetValue(view)!).ToArray();
    }

    [Test]
    public void An_area_marked_as_painted_paints_its_cells_and_adds_its_ground_to_the_worked_area()
    {
        var svc = Map();
        int generation = svc.WorkedGeneration, cleared = svc.TimesCleared;
        int reloads = 0;
        svc.CoverageUpdated += (_, e) => { if (e.IsFullReload) reloads++; };

        var edit = svc.EditByHand(Box(0, 0, 10, 10), null, paint: true);

        Assert.Multiple(() =>
        {
            Assert.That(edit, Is.Not.Null);
            Assert.That(edit!.Painted, Is.True);
            Assert.That(edit.CellsChanged, Is.EqualTo(100 * 100), "every 0.1 m cell whose centre is in the 10 m square");
            Assert.That(edit.AreaSqM, Is.EqualTo(100).Within(1e-9));
            Assert.That(svc.ActualAreaCovered, Is.EqualTo(100).Within(1e-9));
            Assert.That(svc.TotalWorkedArea, Is.EqualTo(100).Within(1e-9), "the field card's Worked grows by it");
            Assert.That(svc.IsPointCovered(5, 5), Is.True);
            Assert.That(svc.IsPointCovered(0.05, 9.95), Is.True, "to its edges");
            Assert.That(svc.IsPointCovered(10.05, 5), Is.False);
            Assert.That(svc.IsPointCovered(-0.05, 5), Is.False);
            Assert.That(PixelAt(svc, 5, 5), Is.Not.Zero, "drawn on the map");
            Assert.That(svc.WorkedGeneration, Is.EqualTo(generation), "painting never takes worked area away");
            Assert.That(svc.TimesCleared, Is.EqualTo(cleared));
            Assert.That(reloads, Is.EqualTo(1), "the screens get the whole coverage again");
            Assert.That(svc.CanUndoHandEdit(edit), Is.True);
        });

        var again = svc.EditByHand(Box(0, 0, 10, 10), null, paint: true);
        Assert.That(again!.CellsChanged, Is.Zero, "painted already: nothing more");
        Assert.That(svc.TotalWorkedArea, Is.EqualTo(100).Within(1e-9));
    }

    [Test]
    public void Painting_over_ground_painted_already_adds_only_the_new_ground_and_keeps_its_colours()
    {
        _store.Tool.IsMultiColoredSections = true;
        _store.Tool.IsSectionsNotZones = true;
        var svc = Map();
        PaintStrip(svc, 1, 4, 1, 19, zone: 2); // inside the area below
        double worked = svc.TotalWorkedArea, actual = svc.ActualAreaCovered;
        ushort stripColour = PixelAt(svc, 2, 10);
        Assume.That(stripColour, Is.Not.Zero);

        var edit = svc.EditByHand(Box(0, 0, 10, 20), null, paint: true);

        Assert.Multiple(() =>
        {
            Assert.That(edit!.AreaSqM, Is.EqualTo(200 - actual).Within(1e-6), "the ground the strip left");
            Assert.That(svc.ActualAreaCovered, Is.EqualTo(200).Within(1e-6));
            Assert.That(svc.TotalWorkedArea, Is.EqualTo(worked + edit.AreaSqM).Within(1e-6));
            Assert.That(PixelAt(svc, 2, 10), Is.EqualTo(stripColour), "the strip keeps its section's colour");
            Assert.That(PixelAt(svc, 8, 10), Is.Not.Zero.And.Not.EqualTo(stripColour), "the new ground in the first section's");
        });
    }

    [Test]
    public void Painting_is_kept_to_the_clip_a_field_less_its_obstacles()
    {
        var svc = Map();
        var field = new[]
        {
            (IReadOnlyList<Vec2>)new[] { new Vec2(0, 0), new Vec2(20, 0), new Vec2(20, 20), new Vec2(0, 20) },
            new[] { new Vec2(5, 5), new Vec2(8, 5), new Vec2(8, 8), new Vec2(5, 8) },
        };

        var edit = svc.EditByHand(Box(-10, -10, 10, 10), field, paint: true);

        Assert.Multiple(() =>
        {
            Assert.That(edit!.AreaSqM, Is.EqualTo(100 - 9).Within(1e-9), "the 10 m square in the field, less the 3 m obstacle");
            Assert.That(svc.IsPointCovered(-1, -1), Is.False, "outside the field");
            Assert.That(svc.IsPointCovered(6.5, 6.5), Is.False, "in the obstacle");
            Assert.That(svc.IsPointCovered(2, 2), Is.True);
        });
    }

    [Test]
    public void An_erase_takes_the_painting_off_inside_the_area_only()
    {
        var svc = Map();
        PaintStrip(svc, -10, -4, -20, 20);
        double actual = svc.ActualAreaCovered, worked = svc.TotalWorkedArea;
        int generation = svc.WorkedGeneration, cleared = svc.TimesCleared;
        Assume.That(svc.IsPointCovered(-7, 0), Is.True);

        var edit = svc.EditByHand(Box(-20, -5, 0, 5), null, paint: false);

        Assert.Multiple(() =>
        {
            Assert.That(edit!.Painted, Is.False);
            Assert.That(edit.AreaSqM, Is.EqualTo(6 * 10).Within(3), "the strip's 6 m across the 10 m of the area");
            Assert.That(svc.IsPointCovered(-7, 0), Is.False, "erased");
            Assert.That(svc.IsPointCovered(-7, 10), Is.True, "past the area: as it was");
            Assert.That(svc.IsPointCovered(-7, -10), Is.True);
            Assert.That(svc.ActualAreaCovered, Is.EqualTo(actual - edit.AreaSqM).Within(1e-6));
            // The strips' total less the ground erased, never below the ground still painted (here the cells, with the
            // painting margin each side of the strip, are a little more than the strip).
            Assert.That(svc.TotalWorkedArea, Is.EqualTo(Math.Max(actual, worked) - edit.AreaSqM).Within(1e-6));
            Assert.That(svc.TotalWorkedArea, Is.GreaterThanOrEqualTo(svc.ActualAreaCovered));
            Assert.That(PixelAt(svc, -7, 0), Is.Zero, "the map shows it erased");
            Assert.That(PixelAt(svc, -7, 10), Is.Not.Zero);
            Assert.That(svc.WorkedGeneration, Is.Not.EqualTo(generation), "worked area taken away: judged again");
            Assert.That(svc.TimesCleared, Is.Not.EqualTo(cleared), "the U-turn planner's worked stretches start again");
        });
    }

    [Test]
    public void An_erase_never_leaves_the_worked_area_below_the_ground_still_painted()
    {
        var svc = Map();
        svc.EditByHand(Box(0, 0, 10, 10), null, paint: true);
        // Worked == Actual: the edits' own arithmetic, with nothing overlapping, keeps them equal.
        svc.EditByHand(Box(0, 0, 5, 10), null, paint: false);
        Assert.That(svc.TotalWorkedArea, Is.EqualTo(svc.ActualAreaCovered).Within(1e-9));
        Assert.That(svc.ActualAreaCovered, Is.EqualTo(50).Within(1e-9));
    }

    [Test]
    public void Undo_of_a_paint_puts_the_map_back_as_it_was()
    {
        var svc = Map();
        PaintStrip(svc, -10, -4, -20, 20);
        var bits = BitsCopy(svc);
        var pixels = svc.GetDisplayPixels()!.ToArray();
        double worked = svc.TotalWorkedArea, actual = svc.ActualAreaCovered;

        var edit = svc.EditByHand(Box(-12, -30, 12, 30), null, paint: true)!;
        Assume.That(edit.CellsChanged, Is.GreaterThan(0));
        int generation = svc.WorkedGeneration;

        Assert.That(svc.UndoHandEdit(edit), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(BitsCopy(svc), Is.EqualTo(bits), "every cell as it was");
            Assert.That(svc.GetDisplayPixels(), Is.EqualTo(pixels), "every pixel as it was");
            Assert.That(svc.TotalWorkedArea, Is.EqualTo(worked).Within(1e-9));
            Assert.That(svc.ActualAreaCovered, Is.EqualTo(actual).Within(1e-9));
            Assert.That(svc.WorkedGeneration, Is.Not.EqualTo(generation), "undoing a paint takes worked area away");
            Assert.That(svc.CanUndoHandEdit(edit), Is.False, "once");
            Assert.That(svc.UndoHandEdit(edit), Is.False);
        });
    }

    [Test]
    public void Undo_of_an_erase_puts_the_cells_and_their_colours_back()
    {
        _store.Tool.IsMultiColoredSections = true;
        _store.Tool.IsSectionsNotZones = true;
        var svc = Map();
        PaintStrip(svc, -10, -4, -20, 20, zone: 3);
        PaintStrip(svc, 4, 10, -20, 20, zone: 5);
        var bits = BitsCopy(svc);
        var pixels = svc.GetDisplayPixels()!.ToArray();
        double worked = svc.TotalWorkedArea, actual = svc.ActualAreaCovered;

        var edit = svc.EditByHand(Box(-20, -5, 20, 5), null, paint: false)!;
        Assume.That(svc.IsPointCovered(7, 0), Is.False);

        Assert.That(svc.UndoHandEdit(edit), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(BitsCopy(svc), Is.EqualTo(bits), "every cell as it was");
            Assert.That(svc.GetDisplayPixels(), Is.EqualTo(pixels), "every pixel in its own section's colour");
            Assert.That(svc.TotalWorkedArea, Is.EqualTo(worked).Within(1e-9));
            Assert.That(svc.ActualAreaCovered, Is.EqualTo(actual).Within(1e-9));
        });
    }

    // The sections paint under the same lock, a row of the edit at a time between: what they painted meanwhile is theirs,
    // and stays when the edit is taken back.
    [Test]
    public void Undo_keeps_what_the_sections_painted_while_the_area_was_being_changed([Values] bool paint)
    {
        var svc = Map();
        PaintStrip(svc, 0, 6, 0, 20);
        bool once = false;
        svc.HandEditRowDone = () =>
        {
            if (once) return;
            once = true;
            PaintStrip(svc, 40, 46, 0, 20);             // the implement, elsewhere: 120 m2
        };
        var edit = svc.EditByHand(Box(0, 0, 10, 10), null, paint)!;
        double undone = 2 * 6 * 20;                     // the two strips, as if nothing had been changed by hand
        Assume.That(once && edit.CellsChanged > 0, Is.True);

        Assert.That(svc.UndoHandEdit(edit), Is.True);
        Assert.That(svc.TotalWorkedArea, Is.EqualTo(undone).Within(0.5), "the strip before and the one painted meanwhile");
        Assert.That(svc.IsPointCovered(43, 10), Is.True);
    }

    // Painting near the edge grows the grid, and past a size its display cells with it, between two rows of the edit.
    [Test]
    public void An_area_changed_while_the_grid_grows_is_shown_as_it_is([Values] bool paint)
    {
        var svc = new CoverageMapService(_store);
        svc.SetFieldBounds(-250, 250, -250, 250);
        PaintStrip(svc, -20, 20, -20, 20);
        double cell = svc.DisplayDimensions!.Value.CellSize;
        bool once = false;
        svc.HandEditRowDone = () =>
        {
            if (once) return;
            once = true;
            for (double e = 245; e < 2600; e += 200) PaintStrip(svc, e, e + 3, 0, 5);
        };
        svc.EditByHand(Box(-10, -10, 30, 10), null, paint);
        Assume.That(svc.DisplayDimensions!.Value.CellSize, Is.GreaterThan(cell), "the display cells grew meanwhile");

        Assert.Multiple(() =>
        {
            Assert.That(svc.IsPointCovered(25, 5), Is.EqualTo(paint));
            Assert.That(PixelAt(svc, 25, 5) != 0, Is.EqualTo(paint), "the ground painted by hand is drawn");
            Assert.That(svc.IsPointCovered(5, 5), Is.EqualTo(paint));
            Assert.That(PixelAt(svc, 5, 5) != 0, Is.EqualTo(paint), "the ground erased is not");
        });
    }

    [Test]
    public void Nothing_is_undone_once_the_map_is_painted_or_cleared_since()
    {
        var svc = Map();
        var edit = svc.EditByHand(Box(0, 0, 10, 10), null, paint: true)!;
        PaintStrip(svc, 40, 46, 0, 20); // the implement paints elsewhere
        Assert.Multiple(() =>
        {
            Assert.That(svc.CanUndoHandEdit(edit), Is.False, "painted since");
            Assert.That(svc.UndoHandEdit(edit), Is.False);
            Assert.That(svc.IsPointCovered(5, 5), Is.True, "nothing changed");
        });

        var erase = svc.EditByHand(Box(0, 0, 10, 10), null, paint: false)!;
        svc.ClearAll();
        Assert.That(svc.CanUndoHandEdit(erase), Is.False, "cleared since");
        Assert.That(svc.UndoHandEdit(erase), Is.False);
        Assert.That(svc.IsPointCovered(5, 5), Is.False);
    }

    [Test]
    public void A_save_after_an_erase_keeps_the_ground_erased_when_the_job_is_opened_again()
    {
        var svc = Map();
        PaintStrip(svc, -10, -4, -20, 20);
        svc.SaveToFile(_jobDir);
        svc.EditByHand(Box(-20, -5, 0, 5), null, paint: false);
        svc.EditByHand(Box(20, 20, 30, 30), null, paint: true);
        svc.SaveToFile(_jobDir);

        var reopened = new CoverageMapService(_store);
        reopened.SetFieldBounds(-100, 100, -100, 100);
        reopened.LoadFromFile(_jobDir);
        Assert.Multiple(() =>
        {
            Assert.That(reopened.IsPointCovered(-7, 0), Is.False, "the ground erased stays erased");
            Assert.That(reopened.IsPointCovered(-7, 10), Is.True);
            Assert.That(reopened.IsPointCovered(25, 25), Is.True, "the ground painted by hand stays painted");
            Assert.That(reopened.TotalWorkedArea, Is.EqualTo(svc.TotalWorkedArea).Within(1e-6), "the worked area with it");
        });
    }

    // On a large field a map cell is 25 cells of 0.1 m and turns darker once half of them are painted twice (#1306).
    [Test]
    public void Ground_painted_twice_is_counted_from_nothing_again_after_an_erase()
    {
        var svc = new CoverageMapService(_store);
        svc.SetFieldBounds(-1673, 1673, -607, 607);
        Assert.That(svc.DisplayDimensions!.Value.CellSize, Is.EqualTo(0.5).Within(1e-9), "the case needs coarse cells");
        void TwoPassesALittleOver()
        {
            PaintStrip(svc, 0, 4, 0, 20);
            PaintStrip(svc, 3.8, 8, 0, 20); // 0.2 m over: 10 cells of the 25 in the map cell at 3.5 to 4.0
        }

        TwoPassesALittleOver();
        ushort light = PixelAt(svc, 1.2, 10.2);
        Assert.That(PixelAt(svc, 3.7, 10.2), Is.EqualTo(light), "less than half painted twice");

        svc.EditByHand(Box(-1, -1, 9, 21), clip: null, paint: false);
        Assert.That(PixelAt(svc, 3.7, 10.2), Is.Zero, "erased");
        TwoPassesALittleOver();
        Assert.That(PixelAt(svc, 3.7, 10.2), Is.EqualTo(light), "the cells painted twice before the erase don't count");
    }

    [Test]
    public void The_crisp_edge_lines_in_an_area_erased_go_and_the_rest_stay()
    {
        var svc = Map();
        PaintStrip(svc, -10, -4, -20, 20);
        static bool InErased(Vec2 p) => p.Easting > -20 && p.Easting < 0 && p.Northing > -5 && p.Northing < 5;
        Assume.That(svc.GetCoveragePerimeter().SelectMany(l => l).Any(InErased), Is.True);

        svc.EditByHand(Box(-20, -5, 0, 5), null, paint: false);

        var points = svc.GetCoveragePerimeter().SelectMany(l => l).ToList();
        Assert.That(points.Any(InErased), Is.False, "no edge drawn round ground no longer painted");
        Assert.That(points.Any(p => p.Northing > 8), Is.True, "the edge of the strip past the area stays");
        Assert.That(points.Any(p => p.Northing < -8), Is.True);
    }

    // The walk lets go of an edge vertex with worked ground outside it (#1205); an erase cuts what is left, and a section
    // painting through it goes on with its edge past the ground erased.
    /// <summary>The direction markers (official #1304) on ground erased by hand go with it, on the screens too, and out of
    /// the job's file; painting an area by hand leaves them.</summary>
    [Test]
    public void The_direction_markers_in_an_area_erased_go_and_the_rest_stay()
    {
        var svc = Map();
        PaintStrip(svc, 0, 3, -90, 90); // marks at -70, -10 and 50
        svc.SaveToFile(_jobDir);
        float[] At() => svc.GetDirectionMarks(0, out _).Select(m => m.Northing).ToArray();
        Assert.That(At(), Is.EqualTo(new[] { -70f, -10f, 50f }).Within(1.1f));
        svc.GetDirectionMarks(0, out int before);

        svc.EditByHand(Box(5, -20, 20, 0), null, paint: true);
        svc.GetDirectionMarks(0, out int painted);
        svc.EditByHand(Box(-5, -20, 20, 0), null, paint: false);
        svc.GetDirectionMarks(0, out int erased);

        Assert.Multiple(() =>
        {
            Assert.That(painted, Is.EqualTo(before), "painted by hand: as they were");
            Assert.That(erased, Is.Not.EqualTo(before), "every screen gets them all again");
            Assert.That(At(), Is.EqualTo(new[] { -70f, 50f }).Within(1.1f));
        });
        svc.SaveToFile(_jobDir);
        var opened = new CoverageMapService(_store);
        opened.LoadFromFile(_jobDir);
        Assert.That(opened.GetDirectionMarks(0, out _), Has.Length.EqualTo(2));
    }

    [Test]
    public void Erased_under_a_section_still_painting_its_edge_goes_on_past_the_area()
    {
        var svc = Map();
        PaintStrip(svc, -4, 2, -20, 20, zone: 1); // the pass beside: the strip's right side is inside it
        svc.StartMapping(0, new Vec2(-10, -20), new Vec2(-4, -20));
        for (double n = -19; n <= 0; n += 1) svc.AddCoveragePoint(0, new Vec2(-10, n), new Vec2(-4, n));
        Assume.That(svc.GetCoveragePerimeter().SelectMany(l => l).Any(p => p.Easting is > -10.1 and < -9 && p.Northing > -3), Is.True);

        svc.EditByHand(Box(-20, -5, -4.5, 5), null, paint: false);
        for (double n = 1; n <= 20; n += 1) svc.AddCoveragePoint(0, new Vec2(-10, n), new Vec2(-4, n));

        var lines = svc.GetCoveragePerimeter().Select(l => l.Where(p => p.Easting < -9).ToList()).Where(l => l.Count > 1).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(lines, Has.Count.EqualTo(2), "one before the ground erased, one after it");
            Assert.That(lines.Any(l => l.All(p => p.Northing < -5)), Is.True);
            Assert.That(lines.Any(l => l.All(p => p.Northing > 0) && l.Max(p => p.Northing) > 19.9), Is.True, "to the implement's edge now");
        });
    }

    [Test]
    public void With_no_grid_yet_an_erase_changes_nothing_and_painting_makes_one()
    {
        // A field with no boundary has no grid until the first fix makes one round the tractor.
        var svc = new CoverageMapService(_store);
        Assert.That(svc.EditByHand(Box(0, 0, 10, 10), null, paint: false), Is.Null);
        Assert.That(svc.IsFieldBoundsSet, Is.False);

        var edit = svc.EditByHand(Box(0, 0, 10, 10), null, paint: true);
        Assert.That(edit!.AreaSqM, Is.EqualTo(100).Within(1e-9));
        Assert.That(svc.IsPointCovered(5, 5), Is.True);
    }

    [Test]
    public void An_area_past_the_grids_edge_grows_the_grid_and_keeps_what_is_painted()
    {
        var svc = Map(); // -100..100 each way
        PaintStrip(svc, -10, -4, -20, 20);
        var edit = svc.EditByHand(Box(90, 0, 130, 10), null, paint: true);
        Assert.Multiple(() =>
        {
            Assert.That(edit!.AreaSqM, Is.EqualTo(400).Within(1e-9), "all of it, past the old edge too");
            Assert.That(svc.IsPointCovered(125, 5), Is.True);
            Assert.That(svc.IsPointCovered(-7, 0), Is.True, "the strip kept");
            Assert.That(svc.CanUndoHandEdit(edit), Is.True);
        });
        Assert.That(svc.UndoHandEdit(edit), Is.True);
        Assert.That(svc.IsPointCovered(125, 5), Is.False);
        Assert.That(svc.IsPointCovered(-7, 0), Is.True);
    }
}
