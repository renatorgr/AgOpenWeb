// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Track;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.Models.Tests;

/// <summary>
/// Where a line's A and B were put, when the line was run on straight past them (<see cref="TrackRunOn"/>; fork only): the
/// letters on the map stay there whatever is done with the line, as AgOpenGPS's <c>ptA</c> and <c>ptB</c>.
/// </summary>
[TestFixture]
public class TrackRunOnTests
{
    // Made from (0, 0) north to (0, 40), round to (30, 40), and run on 20 m before A and 50 m past B.
    private static readonly Vec3 A = new(0, 0, 0), B = new(30, 40, 0);

    private static TrackModel Line() => new TrackModel
    {
        Name = "L", Type = TrackType.Curve,
        Points = [new(0, -20, 0), new(0, -10, 0), new(0, 0, 0), new(0, 40, 0), new(30, 40, 0), new(60, 40, 0), new(80, 40, 0)],
    }.PutFrom(A, B);

    private static void At(TrackModel line, double aE, double aN, double bE, double bN, string why)
    {
        var ends = TrackRunOn.Ends(line);
        Assert.That(ends, Is.Not.Null, why);
        Assert.Multiple(() =>
        {
            Assert.That(ends!.Value.A.Easting, Is.EqualTo(aE).Within(1e-6), why + ": A east");
            Assert.That(ends.Value.A.Northing, Is.EqualTo(aN).Within(1e-6), why + ": A north");
            Assert.That(ends.Value.B.Easting, Is.EqualTo(bE).Within(1e-6), why + ": B east");
            Assert.That(ends.Value.B.Northing, Is.EqualTo(bN).Within(1e-6), why + ": B north");
        });
    }

    [Test]
    public void The_letters_are_where_A_and_B_were_put()
    {
        var line = Line();
        Assert.That(line.RunOn, Is.EqualTo(new TrackRunOn(20, 50)));
        At(line, 0, 0, 30, 40, "as made");
    }

    [Test]
    public void Turned_round_they_change_places()
    {
        var line = Line();
        line.Points.Reverse();
        line.SwapSides();
        At(line, 30, 40, 0, 0, "A and B swapped");
    }

    [Test]
    public void The_line_made_longer_or_shorter_leaves_them_until_it_is_cut_back_past_one()
    {
        var line = Line();
        line.MoveEnd([new(0, -70, 0), .. line.Points], atStart: true, 50);
        At(line, 0, 0, 30, 40, "50 m longer at A");
        line.MoveEnd([.. line.Points[..^1], new(70, 40, 0)], atStart: false, -10);
        At(line, 0, 0, 30, 40, "10 m shorter at B");
        line.MoveEnd([.. line.Points[..4], new(10, 40, 0)], atStart: false, -60);
        At(line, 0, 0, 10, 40, "cut back past B: B at the line's end");
    }

    [Test]
    public void An_end_moved_in_the_editor_is_where_it_was_put_and_the_other_keeps_its_letter()
    {
        var line = Line();
        var points = line.Points.ToList();
        points[^1] = new Vec3(75, 60, 0);
        line.Reshape(points);
        At(line, 0, 0, 75, 60, "the end at B moved");

        line = Line();
        points = line.Points.ToList();
        points[3] = new Vec3(5, 45, 0);
        line.Reshape(points);
        Assert.That(line.RunOn, Is.EqualTo(new TrackRunOn(20, 50)), "a point in the middle moved: both ends as they were");

        line.Reshape([new(0, 0, 0), new(0, 100, 0)]);
        Assert.That(TrackRunOn.Ends(line), Is.Null, "drawn anew: its letters at its two ends");
    }

    [Test]
    public void A_line_not_run_on_a_closed_one_and_one_too_short_for_it_have_their_letters_at_their_ends()
    {
        var plain = new TrackModel { Points = [new(0, 0, 0), new(0, 100, 0)] }.PutFrom(new Vec3(0, 0.001, 0), new Vec3(0, 100, 0));
        var lap = Line();
        lap.IsClosed = true;
        var tooShort = Line();
        tooShort.Points = [new(0, 0, 0), new(0, 60, 0)];
        Assert.Multiple(() =>
        {
            Assert.That(plain.RunOn, Is.Null, "nothing but the last millimetre");
            Assert.That(TrackRunOn.Ends(lap), Is.Null, "closed");
            Assert.That(TrackRunOn.Ends(tooShort), Is.Null, "a run-on as long as the line");
            Assert.That(new TrackRunOn(double.NaN, 5).IsValid, Is.False);
            Assert.That(new TrackRunOn(-1, 5).IsValid, Is.False);
            Assert.That(new TrackRunOn(5, double.PositiveInfinity).IsValid, Is.False);
            Assert.That(new TrackRunOn(0, 0).IsValid, Is.False);
        });
    }
}
