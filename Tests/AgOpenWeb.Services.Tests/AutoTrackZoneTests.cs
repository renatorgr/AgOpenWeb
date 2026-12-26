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
/// tractor comes first, the nearer line where two zones overlap, and the tractor in no zone goes by how far it is from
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

    [Test]
    public void The_line_whose_zone_holds_the_tractor_is_taken_though_another_is_nearer()
    {
        // A's zone is the 18 m right of it; B's starts at B.
        var tracks = new List<TrackModel> { North("A", 0, right: 3), North("B", 20, right: 2) };
        var at = new Vec2(16, 50);
        Assert.Multiple(() =>
        {
            Assert.That(AutoTrackSelectionService.FindClosestTrack(tracks, at, 0, zonesOn: true)?.Name, Is.EqualTo("A"));
            Assert.That(AutoTrackSelectionService.FindClosestTrack(tracks, at, 0, zonesOn: false)?.Name, Is.EqualTo("B"),
                "with the extra off: the nearer line, as official");
            Assert.That(AutoTrackSelectionService.FindClosestTrack(tracks, at, 0)?.Name, Is.EqualTo("B"),
                "zones count only when asked");
        });
    }

    [Test]
    public void Where_two_zones_overlap_the_nearer_line_is_taken()
    {
        var tracks = new List<TrackModel> { North("A", 0, right: 3), North("B", 20, left: 1, right: 1) };
        Assert.Multiple(() =>
        {
            Assert.That(AutoTrackSelectionService.FindClosestTrack(tracks, new Vec2(16, 50), 0, zonesOn: true)?.Name,
                Is.EqualTo("B"), "in both zones, 4 m from B and 16 m from A");
            Assert.That(AutoTrackSelectionService.FindClosestTrack(tracks, new Vec2(5, 50), 0, zonesOn: true)?.Name,
                Is.EqualTo("A"), "in A's zone only");
        });
    }

    [Test]
    public void Held_by_a_zone_whose_line_the_tractor_is_not_lined_up_with_it_keeps_the_line_it_has()
    {
        // The tractor heads east in A's zone (A runs north); C runs east, far away.
        var c = TrackModel.FromABLine("C", new Vec3(-200, 300, 0), new Vec3(-100, 300, 0));
        var tracks = new List<TrackModel> { North("A", 0, right: 3), c };
        Assert.Multiple(() =>
        {
            Assert.That(AutoTrackSelectionService.FindClosestTrack(tracks, new Vec2(5, 50), Math.PI / 2, zonesOn: true),
                Is.Null, "turning in A's zone (a headland) does not take another zone's line");
            Assert.That(AutoTrackSelectionService.FindClosestTrack(tracks, new Vec2(5, 50), Math.PI / 2, zonesOn: false)?.Name,
                Is.EqualTo("C"), "without zones the only line lined up, as official");
        });
    }

    [Test]
    public void In_no_zone_a_line_with_a_zone_is_as_far_as_its_zone()
    {
        // A's zone ends 18 m right of it; D, 55 m east, has none.
        var tracks = new List<TrackModel> { North("A", 0, right: 3), North("D", 55) };
        var at = new Vec2(30, 50);
        Assert.Multiple(() =>
        {
            Assert.That(AutoTrackSelectionService.FindClosestTrack(tracks, at, 0, zonesOn: true)?.Name, Is.EqualTo("A"),
                "12 m from A's zone, 25 m from D");
            Assert.That(AutoTrackSelectionService.FindClosestTrack(tracks, at, 0, zonesOn: false)?.Name, Is.EqualTo("D"),
                "30 m from A, 25 m from D");
        });
    }

    [Test]
    public void A_hidden_line_s_zone_takes_nothing()
    {
        var hidden = North("A", 0, right: 3);
        hidden.IsVisible = false;
        var tracks = new List<TrackModel> { hidden, North("B", 20, right: 2) };
        Assert.That(AutoTrackSelectionService.FindClosestTrack(tracks, new Vec2(16, 50), 0, zonesOn: true)?.Name,
            Is.EqualTo("B"));
    }
}
