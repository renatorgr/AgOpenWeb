// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Track;
using AgOpenWeb.RemoteWiring;
using NUnit.Framework;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// <c>track.zone</c> (fork only; Fork Extras › A zone for each line): the zone a screen sets on a line is counted in the
/// pass width in use, a zone that does not read or a line that can't have one is refused with the operator told and the
/// line left as it was, and Auto Track then goes by the zones. Through the wiring's own door
/// (<c>RemoteServerWiring.ApplyTrackZone</c>); the file is <c>GeoJsonFieldServiceTests</c>' part.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class LineZoneCommandTests
{
    private MainViewModel _vm = null!;
    private readonly List<string> _told = new();

    private static Track Line(string name, double e) => new()
    {
        Name = name, Type = TrackType.ABLine, IsVisible = true,
        Points = new() { new Vec3(e, 0, 0), new Vec3(e, 100, 0) },
    };

    [SetUp]
    public void SetUp()
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        var store = ConfigurationStore.Instance;
        store.NumSections = 1;
        store.Tool.SetSectionWidth(0, 300); // a 3 m implement
        store.Tool.Overlap = 0;
        _vm = new MainViewModelBuilder().Build();
        _vm.SavedTracks.Add(Line("A", 0));
        _vm.SavedTracks.Add(Line("B", 20));
        _told.Clear();
        _vm.FailureReported += _told.Add;
    }

    [TearDown]
    public void TearDown() => ConfigurationStore.SetInstance(new ConfigurationStore());

    private void Zone(string arg) => RemoteServerWiring.ApplyTrackZone(_vm, ConfigurationStore.Instance, arg);

    [Test]
    public void A_zone_is_set_in_the_pass_width_in_use_and_taken_away_again()
    {
        Zone("0,2,3,20");
        Assert.That(_vm.SavedTracks[0].Zone, Is.EqualTo(new TrackZone(2, 3, 20, 3)), "three 3 m passes right, two left");
        Zone("0,off");
        Assert.Multiple(() =>
        {
            Assert.That(_vm.SavedTracks[0].Zone, Is.Null);
            Assert.That(_told, Is.Empty);
        });
    }

    [TestCase("0,0,0,20", TestName = "No pass on either side is refused")]
    [TestCase("0,201,0,20", TestName = "More than 200 passes is refused")]
    [TestCase("0,2,3,-1", TestName = "Metres past the ends under 0 are refused")]
    [TestCase("0,2,3", TestName = "A zone with a number missing is refused")]
    public void A_zone_that_does_not_read_is_refused_and_the_line_keeps_its_own(string arg)
    {
        Zone("0,1,1,20");
        Zone(arg);
        Assert.Multiple(() =>
        {
            Assert.That(_vm.SavedTracks[0].Zone, Is.EqualTo(new TrackZone(1, 1, 20, 3)));
            Assert.That(_told, Has.Count.EqualTo(1).And.Some.Contains("0 to 200 passes each side"));
        });
    }

    [Test]
    public void A_closed_lap_can_t_have_a_zone_and_an_index_out_of_the_list_changes_nothing()
    {
        var lap = Line("Lap", 40);
        lap.Points.Add(new Vec3(60, 100, 0));
        lap.Points.Add(new Vec3(40, 0, 0));
        lap.IsClosed = true;
        lap.Type = TrackType.Curve;
        _vm.SavedTracks.Add(lap);
        Zone("2,1,1,20");
        Zone("7,1,1,20");
        Assert.Multiple(() =>
        {
            Assert.That(lap.Zone, Is.Null);
            Assert.That(_told, Is.EqualTo(new[] { "'Lap' can't have a zone: only an open line or curve can" }));
            Assert.That(_vm.SavedTracks.Select(t => t.Zone), Is.All.Null);
        });
    }

    [Test]
    public void A_line_all_in_one_place_is_told_so_and_a_zone_its_file_gave_it_can_be_taken_away()
    {
        var spot = Line("Spot", 40);
        for (int i = 0; i < spot.Points.Count; i++) spot.Points[i] = new Vec3(40, 0, 0);
        spot.Zone = new TrackZone(1, 1, 20, 3);
        _vm.SavedTracks.Add(spot);
        Zone("2,3,3,20");
        Assert.Multiple(() =>
        {
            Assert.That(spot.Zone, Is.EqualTo(new TrackZone(1, 1, 20, 3)));
            Assert.That(_told, Is.EqualTo(new[] { "'Spot' can't have a zone: its points are all in one place" }));
        });
        Zone("2,off");
        Assert.That(spot.Zone, Is.Null);
    }

    [TestCase(true, "A", TestName = "Auto track then takes the line whose zone holds the tractor")]
    [TestCase(false, "B", TestName = "With the extra off Auto track takes the line whose pass is driven, as official")]
    public void Auto_track_goes_by_the_zones(bool extraOn, string taken)
    {
        ConfigurationStore.Instance.Tool.SetSectionWidth(0, 600);
        Zone("0,0,4,20"); // A's zone: the 24 m right of it
        if (!extraOn) ConfigurationStore.Instance.ForkExtras.Off |= ForkExtra.LineZones;
        // the other line in use (Auto Track looks only with a line in use), so a change is seen
        _vm.SelectedTrack = _vm.SavedTracks.First(t => t.Name != taken);
        _vm.IsAutoTrackEnabled = true;
        for (double n = 50; n < 55; n += 0.2) // in A's zone, on B's first pass and 2 m beside A's third
            _vm.UpdateAutoTrackSelection(new Position { Easting = 17, Northing = n, Heading = 0, Speed = 2 });
        Assert.That(_vm.SelectedTrack?.Name, Is.EqualTo(taken));
    }
}
