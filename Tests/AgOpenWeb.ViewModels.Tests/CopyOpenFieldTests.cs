// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services;
using AgOpenWeb.Services.GeoJson;
using NSubstitute;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>A field made from the field that is open has the lines as they are on the screen, not as they were at the last save.</summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class CopyOpenFieldTests
{
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        _root = Path.Combine(Path.GetTempPath(), "aow-copyopen-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_root, true); } catch { }
        ConfigurationStore.SetInstance(new ConfigurationStore());
    }

    [Test]
    public async Task A_nudge_made_since_the_last_save_is_in_the_copy()
    {
        string dir = Path.Combine(_root, "F");
        Directory.CreateDirectory(dir);
        var outer = new BoundaryPolygon();
        foreach (var (e, n) in new[] { (0.0, 0.0), (200.0, 0.0), (200.0, 200.0), (0.0, 200.0) })
            outer.Points.Add(new BoundaryPoint(e, n, 0));
        GeoJsonFieldService.Save(new Field
        {
            Name = "F", DirectoryPath = dir, Origin = new Position { Latitude = 39.42, Longitude = -7.53 },
            Boundary = new Boundary { OuterBoundary = outer },
        }, tracks: null);
        GeoJsonFieldService.SaveTracks(dir, new[] { TrackModel.FromABLine("AB", new Vec3(20, 10, 0), new Vec3(20, 190, 0)) });
        var b = new MainViewModelBuilder { FieldService = new FieldService() };
        b.SettingsService.Settings.Returns(new AppSettings { FieldsDirectory = _root });
        var vm = b.Build();
        await vm.OpenFieldAsync(dir, "F");
        vm.SavedTracks.Single(t => t.Name == "AB").NudgeDistance = 0.37;

        vm.RemoteCreateFromExisting("F", "Copy", copyFlags: false, copyMapping: false, copyHeadland: false, copyLines: true);
        string copy = Path.Combine(_root, "Copy");
        for (int i = 0; i < 500 && !(vm.IsFieldOpen && vm.CurrentFieldName == "Copy"); i++) await Task.Delay(20);

        Assert.That(GeoJsonFieldService.LoadTracks(copy).Single(t => t.Name == "AB").NudgeDistance,
            Is.EqualTo(0.37).Within(1e-6));
    }
}
