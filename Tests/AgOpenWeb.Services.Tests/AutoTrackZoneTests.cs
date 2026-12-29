// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Track;
using AgOpenWeb.Services.Track;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// Auto track with each line's zone (fork only; Fork Extras › A zone for each line): the line whose zone holds the
/// tractor comes first, the line whose pass is driven where two zones overlap, and the tractor in no zone goes by how far it is from
/// each zone. Renato, 26 Dec 2026: a field divided into zones by its planned lines.
/// </summary>
[TestFixture]
public class AutoTrackZoneTests
{
    // An AB line north from (e, 0) to (e, 100), with a zone of so many 6 m passes left and right.
    private static TrackModel North(string name, double e, int left = 0, int right = 0)
    {
        var track = TrackModel.FromABLine(name, new Vec3(e, 0, 0), new Vec3(e, 100, 0));
        if (left + right > 0) track.Zone = new TrackZone(left, right, 20, 6);
        return track;
    }

    // The line Auto Track comes to with this one in use, driven 10 m straight on with a 6 m implement.
    private static string Taken(List<TrackModel> tracks, string inUse, double e, double n, bool zones, double headingDeg = 0)
    {
        var picker = new AutoTrackPicker();
        var line = tracks.Find(t => t.Name == inUse)!;
        double h = headingDeg * Math.PI / 180;
        for (double m = 0; m <= 10; m += 0.2)
            line = picker.Pick(tracks, line, 0, new(e + m * Math.Sin(h), n + m * Math.Cos(h), h, 2, false), new(6, 6, 0), zones);
        return line.Name;
    }

    [Test]
    public void The_line_whose_zone_holds_the_tractor_is_taken_though_another_is_nearer()
    {
        // A's zone is the 18 m right of it; B's starts at B. On B's pass (17 m), 2 m beside A's (15 m).
        var tracks = new List<TrackModel> { North("A", 0, right: 3), North("B", 20, right: 2) };
        Assert.Multiple(() =>
        {
            Assert.That(Taken(tracks, "B", 17, 50, zones: true), Is.EqualTo("A"));
            Assert.That(Taken(tracks, "B", 17, 50, zones: false), Is.EqualTo("B"), "with the extra off zones don't count");
            Assert.That(Taken(tracks, "A", 17, 50, zones: true), Is.EqualTo("A"));
            Assert.That(Taken(tracks, "A", 17, 50, zones: false), Is.EqualTo("B"));
        });
    }

    [Test]
    public void Where_two_zones_overlap_the_line_whose_pass_is_driven_is_taken()
    {
        var tracks = new List<TrackModel> { North("A", 0, right: 3), North("B", 20, left: 1, right: 1) };
        Assert.Multiple(() =>
        {
            Assert.That(Taken(tracks, "A", 17, 50, zones: true), Is.EqualTo("B"), "in both zones, on B's pass");
            Assert.That(Taken(tracks, "A", 15, 50, zones: true), Is.EqualTo("A"), "in both zones, on A's pass");
            Assert.That(Taken(tracks, "B", 5, 50, zones: true), Is.EqualTo("A"), "in A's zone only");
        });
    }

    [Test]
    public void Held_by_a_zone_whose_line_the_tractor_is_not_lined_up_with_it_keeps_the_line_it_has()
    {
        // The tractor heads east in A's zone (A runs north); C runs east, 30 m on.
        var c = TrackModel.FromABLine("C", new Vec3(-200, 80, 0), new Vec3(-100, 80, 0));
        var tracks = new List<TrackModel> { North("A", 0, right: 3), c };
        Assert.Multiple(() =>
        {
            Assert.That(Taken(tracks, "A", 5, 50, zones: true, headingDeg: 90), Is.EqualTo("A"),
                "turning in A's zone (a headland) does not take another zone's line");
            Assert.That(Taken(tracks, "A", 5, 50, zones: false, headingDeg: 90), Is.EqualTo("C"),
                "without zones the only line lined up");
        });
    }

    [Test]
    public void In_no_zone_a_line_with_a_zone_is_as_far_as_its_zone()
    {
        // A's zone ends 18 m right of it; D has none, its passes are at 25, 31, 37 m...
        var tracks = new List<TrackModel> { North("A", 0, right: 3), North("D", 40) };
        Assert.Multiple(() =>
        {
            Assert.That(Taken(tracks, "D", 19.5, 50, zones: true), Is.EqualTo("D"), "D is driven");
            Assert.That(Taken(tracks, "A", 19.5, 50, zones: true), Is.EqualTo("A"), "1.5 m from A's zone");
            Assert.That(Taken(tracks, "A", 24, 50, zones: true), Is.EqualTo("A"), "6 m from A's zone, on D's third pass");
            Assert.That(Taken(tracks, "A", 33, 50, zones: true), Is.EqualTo("D"), "15 m from A's zone, on D's pass");
            Assert.That(Taken(tracks, "A", 33, 50, zones: false), Is.EqualTo("A"), "on A's pass too");
        });
    }

    [Test]
    public void A_hidden_line_s_zone_takes_nothing()
    {
        var hidden = North("A", 0, right: 3);
        hidden.IsVisible = false;
        var tracks = new List<TrackModel> { hidden, North("B", 20, right: 2) };
        Assert.That(Taken(tracks, "B", 15, 50, zones: true), Is.EqualTo("B"));
    }
}
