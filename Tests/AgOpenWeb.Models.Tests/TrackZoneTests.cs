// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Track;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.Models.Tests;

/// <summary>
/// A line's zone (fork only; Fork Extras › A zone for each line): so many passes left and right of A to B, in the pass
/// width it was set in, and so many metres past the line's ends. Renato, 26 Dec 2026: the lines of a test field's slopes
/// were drawn beside the tractor while it worked another slope.
/// </summary>
[TestFixture]
public class TrackZoneTests
{
    // An AB line from (0, 0) to (0, 100), driven north: right of A to B is east.
    private static TrackModel NorthLine() => TrackModel.FromABLine("North", new Vec3(0, 0, 0), new Vec3(0, 100, 0));

    private static List<Vec3> NorthCurve() =>
        Enumerable.Range(0, 11).Select(i => new Vec3(0, i * 10, 0)).ToList();

    [Test]
    public void The_passes_of_a_zone_are_those_whose_middles_lie_in_it_in_the_width_in_use()
    {
        var zone = new TrackZone(2, 3, 20, 3);
        Assert.Multiple(() =>
        {
            Assert.That(zone.LeftM, Is.EqualTo(-6));
            Assert.That(zone.RightM, Is.EqualTo(9));
            Assert.That(zone.Passes(3), Is.EqualTo((-2, 2)), "2L to 3R in the width it was set in");
            Assert.That(zone.Passes(1.5), Is.EqualTo((-4, 5)), "a narrower implement: twice the passes on the same ground");
            Assert.That(zone.Passes(6), Is.EqualTo((-1, 1)), "a wider one: the passes whose middles are in it");
            Assert.That(new TrackZone(0, 1, 0, 1).Passes(8), Is.EqualTo((0, 0)),
                "a zone narrower than a pass holds the pass its middle is on");
            Assert.That(zone.Passes(0.01), Is.EqualTo(zone.Passes(1)), "a width under 0.1 m counts as 1 m, as the cycle counts");
        });
    }

    [Test]
    public void A_zone_is_kept_only_within_its_limits()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new TrackZone(2, 3, 20, 3).IsValid, Is.True);
            Assert.That(new TrackZone(0, 1, 0, 3).IsValid, Is.True, "one pass on one side, nothing past the ends");
            Assert.That(new TrackZone(0, 0, 20, 3).IsValid, Is.False, "no pass at all");
            Assert.That(new TrackZone(-1, 3, 20, 3).IsValid, Is.False);
            Assert.That(new TrackZone(201, 0, 20, 3).IsValid, Is.False, "more than 200 passes on a side");
            Assert.That(new TrackZone(2, 3, -1, 3).IsValid, Is.False);
            Assert.That(new TrackZone(2, 3, 1001, 3).IsValid, Is.False);
            Assert.That(new TrackZone(2, 3, double.NaN, 3).IsValid, Is.False);
            Assert.That(new TrackZone(2, 3, 20, 0.05).IsValid, Is.False, "a pass width a track does not keep");
            Assert.That(new TrackZone(2, 3, 20, double.PositiveInfinity).IsValid, Is.False);
        });
    }

    [Test]
    public void The_menu_s_text_is_read_as_a_zone_or_as_none()
    {
        Assert.Multiple(() =>
        {
            Assert.That(TrackZone.TryParse("2,3,20", 3, out var zone), Is.True);
            Assert.That(zone, Is.EqualTo(new TrackZone(2, 3, 20, 3)));
            Assert.That(TrackZone.TryParse("2,3,12.5", 3, out zone), Is.True);
            Assert.That(zone!.PastEndsM, Is.EqualTo(12.5), "a point, whatever the language");
            Assert.That(TrackZone.TryParse("off", 3, out zone), Is.True, "off is no zone");
            Assert.That(zone, Is.Null);
            Assert.That(TrackZone.TryParse("0,0,20", 3, out zone), Is.False, "no pass");
            Assert.That(zone, Is.Null);
            Assert.That(TrackZone.TryParse("2,3", 3, out _), Is.False);
            Assert.That(TrackZone.TryParse("2,3,20,4", 3, out _), Is.False);
            Assert.That(TrackZone.TryParse("a,b,c", 3, out _), Is.False);
            Assert.That(TrackZone.TryParse("2.5,3,20", 3, out _), Is.False, "whole passes only");
            Assert.That(TrackZone.TryParse("2,3,NaN", 3, out _), Is.False);
            Assert.That(TrackZone.TryParse("", 3, out _), Is.False);
            Assert.That(TrackZone.TryParse(null, 3, out _), Is.False);
            Assert.That(TrackZone.TryParse("2,3,20", 0.05, out _), Is.False, "no width a track keeps");
        });
    }

    [Test]
    public void A_and_B_swapped_the_zone_s_sides_change_places()
    {
        Assert.That(new TrackZone(2, 3, 20, 3).Mirrored(), Is.EqualTo(new TrackZone(3, 2, 20, 3)));
    }

    [Test]
    public void Only_an_open_line_or_curve_with_passes_either_side_can_have_a_zone()
    {
        var closed = TrackModel.FromCurve("Lap", NorthCurve(), isClosed: true);
        var onTheLine = TrackModel.FromCurve("Boundary follow", NorthCurve());
        onTheLine.NoPassOffset = true;
        Assert.Multiple(() =>
        {
            Assert.That(TrackZone.CanHave(NorthLine()), Is.True);
            Assert.That(TrackZone.CanHave(TrackModel.FromCurve("Curve", NorthCurve())), Is.True);
            Assert.That(TrackZone.CanHave(closed), Is.False, "a closed track's laps go round the field");
            Assert.That(TrackZone.CanHave(TrackModel.FromPivot("Pivot", new Vec3(0, 0, 0), 100)), Is.False);
            Assert.That(TrackZone.CanHave(onTheLine), Is.False, "its passes are laid on the line");
            Assert.That(TrackZone.CanHave(TrackModel.FromRecordedPath("Path", NorthCurve())), Is.False);
            Assert.That(TrackZone.CanHave(null), Is.False);
            // A file's line with no length has no sides: its zone held the tractor wherever it was, and Auto track took it.
            Assert.That(TrackZone.CanHave(TrackModel.FromCurve("No length", new List<Vec3> { new(5, 5, 0), new(5, 5, 0) })), Is.False);
        });
    }

    [Test]
    public void A_zone_counts_only_with_the_extra_on_and_only_when_it_can_be_kept()
    {
        var line = NorthLine();
        line.Zone = new TrackZone(2, 3, 20, 3);
        var bad = NorthLine();
        bad.Zone = new TrackZone(0, 0, 20, 3);
        Assert.Multiple(() =>
        {
            Assert.That(TrackZone.Of(line, on: true), Is.EqualTo(line.Zone));
            Assert.That(TrackZone.Of(line, on: false), Is.Null, "Fork Extras › A zone for each line off: as official");
            Assert.That(TrackZone.Of(bad, on: true), Is.Null);
            Assert.That(TrackZone.Of(NorthLine(), on: true), Is.Null, "no zone set");
        });
    }

    [Test]
    public void An_AB_line_s_zone_holds_the_ground_beside_it_and_past_its_ends()
    {
        var shape = new TrackZoneShape(NorthLine().Points, new TrackZone(2, 3, 20, 3));
        Assert.Multiple(() =>
        {
            Assert.That(shape.Length, Is.EqualTo(100).Within(1e-9));
            Assert.That(shape.Locate(5, 50).Across, Is.EqualTo(5).Within(1e-9), "+ right of A to B");
            Assert.That(shape.Locate(-5, 50).Across, Is.EqualTo(-5).Within(1e-9));
            Assert.That(shape.Locate(0, -10).Along, Is.EqualTo(-10).Within(1e-9), "before A");
            Assert.That(shape.Contains(8.9, 50), Is.True, "3 passes of 3 m right");
            Assert.That(shape.Contains(9.1, 50), Is.False);
            Assert.That(shape.Contains(-5.9, 50), Is.True, "2 passes left");
            Assert.That(shape.Contains(-6.1, 50), Is.False);
            Assert.That(shape.Contains(0, -19), Is.True, "20 m before A");
            Assert.That(shape.Contains(0, -21), Is.False);
            Assert.That(shape.Contains(0, 119), Is.True, "20 m past B");
            Assert.That(shape.Contains(0, 121), Is.False);
            Assert.That(shape.DistanceOutside(5, 50), Is.EqualTo(0));
            Assert.That(shape.DistanceOutside(12, 50), Is.EqualTo(3).Within(1e-9));
            Assert.That(shape.DistanceOutside(0, -25), Is.EqualTo(5).Within(1e-9));
            Assert.That(shape.DistanceOutside(12, -24), Is.EqualTo(5).Within(1e-9), "3 across and 4 along");
        });
    }

    [Test]
    public void A_curve_s_zone_holds_the_same_ground_as_the_same_line_drawn_as_an_AB_line()
    {
        var shape = new TrackZoneShape(NorthCurve(), new TrackZone(2, 3, 20, 3));
        Assert.Multiple(() =>
        {
            Assert.That(shape.Length, Is.EqualTo(100).Within(1e-6));
            Assert.That(shape.Contains(8.9, 50), Is.True);
            Assert.That(shape.Contains(9.1, 50), Is.False);
            Assert.That(shape.Contains(-5.9, 50), Is.True);
            Assert.That(shape.Contains(0, -19), Is.True, "the curve run on straight past A");
            Assert.That(shape.Contains(0, -21), Is.False);
            Assert.That(shape.Contains(0, 121), Is.False);
        });
    }

    [Test]
    public void A_bent_curve_s_zone_follows_the_bend()
    {
        // North 100 m, then a quarter circle of 30 m to the east, then east 100 m.
        var pts = new List<Vec3>();
        for (int i = 0; i <= 10; i++) pts.Add(new Vec3(0, i * 10, 0));
        for (int k = 1; k <= 9; k++)
        {
            double a = k * System.Math.PI / 20;
            pts.Add(new Vec3(30 - 30 * System.Math.Cos(a), 100 + 30 * System.Math.Sin(a), a));
        }
        for (int i = 0; i <= 10; i++) pts.Add(new Vec3(30 + i * 10, 130, System.Math.PI / 2));
        var shape = new TrackZoneShape(pts, new TrackZone(1, 1, 10, 4));
        Assert.Multiple(() =>
        {
            Assert.That(shape.Contains(2, 50), Is.True, "beside the first straight");
            Assert.That(shape.Contains(80, 132), Is.True, "beside the second one, 2 m left of it");
            Assert.That(shape.Contains(80, 125), Is.False, "5 m right of the second straight");
            Assert.That(shape.Contains(50, 50), Is.False, "inside the bend, far from both");
        });
    }

    [Test]
    public void An_AB_line_s_outline_and_lines_never_run_on_across_the_field()
    {
        var shape = new TrackZoneShape(NorthLine().Points, new TrackZone(2, 3, 20, 3));
        var ring = shape.Outline();
        var pass = shape.Offset(4.5);
        Assert.Multiple(() =>
        {
            Assert.That(ring, Has.Count.EqualTo(6), "three points each side: a line of two would be drawn across the field");
            Assert.That(ring.Min(p => p.Easting), Is.EqualTo(-6).Within(1e-9));
            Assert.That(ring.Max(p => p.Easting), Is.EqualTo(9).Within(1e-9));
            Assert.That(ring.Min(p => p.Northing), Is.EqualTo(-20).Within(1e-9));
            Assert.That(ring.Max(p => p.Northing), Is.EqualTo(120).Within(1e-9));
            Assert.That(pass, Has.Count.EqualTo(3));
            Assert.That(pass.All(p => System.Math.Abs(p.Easting - 4.5) < 1e-9), Is.True, "a pass 4.5 m right of the line");
        });
    }

    [Test]
    public void A_line_is_cut_to_the_zone_s_length()
    {
        var shape = new TrackZoneShape(NorthLine().Points, new TrackZone(2, 3, 20, 3));
        // An AB pass as the map draws it: two points across the field.
        var across = shape.ClipAlong(new List<Vec3> { new(3, -3000, 0), new(3, 3000, 0) });
        // A curve's pass of many points, from 50 m before A to 100 m past B.
        var curve = shape.ClipAlong(Enumerable.Range(0, 26).Select(i => new Vec3(3, -50 + i * 10, 0)).ToList());
        // Wholly past B.
        var none = shape.ClipAlong(new List<Vec3> { new(3, 200, 0), new(3, 210, 0), new(3, 220, 0) });
        Assert.Multiple(() =>
        {
            Assert.That(across, Has.Count.EqualTo(1));
            Assert.That(across[0], Has.Count.EqualTo(3), "given its middle, so the map does not run it on");
            Assert.That(across[0].Min(p => p.Northing), Is.EqualTo(-20).Within(1e-6));
            Assert.That(across[0].Max(p => p.Northing), Is.EqualTo(120).Within(1e-6));
            Assert.That(curve, Has.Count.EqualTo(1));
            Assert.That(curve[0].First().Northing, Is.EqualTo(-20).Within(1e-6), "cut where it comes into the zone");
            Assert.That(curve[0].Last().Northing, Is.EqualTo(120).Within(1e-6), "and where it leaves it");
            Assert.That(none, Is.Empty);
        });
    }
}
