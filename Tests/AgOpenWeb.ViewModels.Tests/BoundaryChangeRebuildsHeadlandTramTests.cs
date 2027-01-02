// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Tram;
using AgOpenWeb.Services;
using AgOpenWeb.Services.GeoJson;
using AgOpenWeb.Services.Tram;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// The headland and the tram lines are built on the outer boundary. Redrawing a smaller
/// boundary over the old one used to leave both where they were (a headland outside the new
/// field, tram lines along the old edge), and deleting the outer boundary left a headland
/// with no boundary at all. Now a change of the outer boundary rebuilds them and says so.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class BoundaryChangeRebuildsHeadlandTramTests
{
    private string _root = null!;
    private TramLineService _tram = null!;
    private MainViewModel _vm = null!;

    [SetUp]
    public void SetUp()
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        var config = ConfigurationStore.Instance;
        config.Vehicle.TrackWidth = 1.8;
        config.Tram.TramWidth = 12;
        _root = Path.Combine(Path.GetTempPath(), "aow-bndchange-" + Guid.NewGuid().ToString("N"));
        var dir = Path.Combine(_root, "F");
        Directory.CreateDirectory(dir);
        var field = new Field { Name = "F", DirectoryPath = dir, Origin = new Position { Latitude = 52, Longitude = 5 } };
        GeoJsonFieldService.Save(field, tracks: null);

        _tram = new TramLineService(new TramLineOffsetService(), NullLogger<TramLineService>.Instance, config);
        var b = new MainViewModelBuilder { FieldService = new FieldService(), TramLineService = _tram };
        b.SettingsService.Settings.Returns(new AppSettings { FieldsDirectory = _root });
        _vm = b.Build();
        _vm.ActiveField = field;
        _vm.IsFieldOpen = true; // CurrentFieldName follows ActiveField

        Square(0, 200);
        _vm.RemoteCreateHeadlandWholeBoundary(20);
        _vm.TramSystems.Add(new TramSystem { Name = "Tram 1 (Boundary)", ReferenceBoundaryIndex = 0, ReferenceTrackName = null, TramWidth = 12, PassCount = 1 });
        _vm.BuildTramLinesCommand!.Execute(null);

        Assume.That(Area(_vm.CurrentHeadlandLine!), Is.InRange(25_000, 26_000), "a 160 × 160 m headland line to start with");
        Assume.That(_tram.OuterBoundaryTrack, Is.Not.Empty, "tram lines along the boundary to start with");
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_root, true); } catch { }
        ConfigurationStore.SetInstance(new ConfigurationStore());
    }

    /// <summary>Draw a square from (lo, lo) to (hi, hi) on the map.</summary>
    private void Square(double lo, double hi) =>
        _vm.RemoteCreateBoundaryFromMapPoints(new[] { (lo, lo), (hi, lo), (hi, hi), (lo, hi) });

    private static double Area(IReadOnlyList<Vec3> ring)
    {
        double sum = 0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            sum += ring[j].Easting * ring[i].Northing - ring[i].Easting * ring[j].Northing;
        return Math.Abs(sum) / 2;
    }

    /// <summary>A KML file over the boundary left the headland and the tram lines on the old one (CodeRabbit on fork #920).</summary>
    [Test]
    public void A_boundary_from_a_KML_file_rebuilds_them_too()
    {
        string? old = Environment.GetEnvironmentVariable(AppDataRoot.EnvVar);
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, _root);
        try
        {
            (_vm.State.Field.OriginLatitude, _vm.State.Field.OriginLongitude) = (52, 5);
            var plane = new LocalPlane(new Wgs84(52, 5), new SharedFieldProperties());
            string Corner(double e, double n)
            {
                var p = plane.ConvertGeoCoordToWgs84(new GeoCoord(n, e));
                return FormattableString.Invariant($"{p.Longitude:F8},{p.Latitude:F8},0");
            }
            string ring = string.Join(" ", Corner(50, 50), Corner(150, 50), Corner(150, 150), Corner(50, 150), Corner(50, 50));
            Directory.CreateDirectory(Path.Combine(AppDataRoot.Documents, "Import"));
            File.WriteAllText(Path.Combine(AppDataRoot.Documents, "Import", "new.kml"),
                $"<kml><Placemark><Polygon><outerBoundaryIs><LinearRing><coordinates>{ring}</coordinates></LinearRing></outerBoundaryIs></Polygon></Placemark></kml>");

            _vm.RemoteImportKmlBoundary("new.kml");

            Assert.That(_vm.StatusMessage, Does.Contain("KML boundary imported").And.Contain("headland rebuilt on the new boundary").And.Contain("tram lines rebuilt"));
            Assert.That(Area(_vm.CurrentHeadlandLine!), Is.InRange(3_500, 3_700), "20 m inside the new square");
            Assert.That(_tram.OuterBoundaryTrack, Is.Not.Empty);
            foreach (var p in _tram.OuterBoundaryTrack)
                Assert.That(Math.Min(Math.Min(p.Easting - 50, 150 - p.Easting), Math.Min(p.Northing - 50, 150 - p.Northing)),
                    Is.GreaterThan(-0.1), $"tram point ({p.Easting:F1}, {p.Northing:F1}) inside the new square");
        }
        finally { Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, old); }
    }

    [Test]
    public void Redrawing_the_boundary_smaller_rebuilds_the_headland_and_the_tram_lines_on_it()
    {
        Square(50, 150);

        var line = _vm.CurrentHeadlandLine!;
        Assert.Multiple(() =>
        {
            Assert.That(_vm.StatusMessage, Does.Contain("headland rebuilt on the new boundary").And.Contain("tram lines rebuilt"));
            Assert.That(_vm.HeadlandSegments, Has.Count.EqualTo(1));
            Assert.That(_vm.HeadlandSegments[0].Offset, Is.EqualTo(20), "the distance is kept");
            Assert.That(Area(line), Is.InRange(3_500, 3_700), "a 60 × 60 m headland line, 20 m inside the new square");
            foreach (var p in line)
                Assert.That(p.Easting, Is.InRange(69.5, 130.5), $"headland point ({p.Easting:F1}, {p.Northing:F1}) 20 m inside the new square");
            foreach (var p in _tram.OuterBoundaryTrack)
            {
                Assert.That(p.Easting, Is.InRange(50, 150), $"tram point ({p.Easting:F1}, {p.Northing:F1}) inside the new square");
                Assert.That(p.Northing, Is.InRange(50, 150), $"tram point ({p.Easting:F1}, {p.Northing:F1}) inside the new square");
            }
        });
    }

    [Test]
    public void Deleting_the_outer_boundary_removes_the_headland_and_the_tram_lines_along_it()
    {
        _vm.RefreshBoundaryList();
        _vm.SelectedBoundaryIndex = 0;
        _vm.DeleteBoundaryCommand!.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_vm.HasBoundary, Is.False, "the outer boundary is gone");
            Assert.That(_vm.StatusMessage, Does.Contain("headland removed").And.Contain("tram lines rebuilt"));
            Assert.That(_vm.HasHeadland, Is.False);
            Assert.That(_vm.HeadlandSegments, Is.Empty);
            Assert.That(_vm.State.Field.HeadlandLine, Is.Null);
            Assert.That(_tram.HasTramLines, Is.False, "no boundary, no boundary tram lines");
        });
    }

    [Test]
    public void Redrawing_the_boundary_drops_the_line_segments_drawn_on_the_old_one()
    {
        _vm.RemoteCreateHeadlandFromMapPoints(false, 15, 0, 0, 200, 0); // a line along the old south edge
        Assume.That(_vm.HeadlandSegments, Has.Count.EqualTo(2));
        var notices = new List<string>();
        _vm.FailureReported += notices.Add;

        Square(50, 150);

        Assert.That(_vm.StatusMessage, Does.Contain("1 line/curve segment(s) of the old one dropped"));
        Assert.That(notices, Has.Some.Contains("Line 2").And.Contains("Draw them again"),
            "the operator is told which drawn line went, not only in the status line");
        Assert.That(_vm.HeadlandSegments.Select(s => s.Type), Is.EqualTo(new[] { Models.Headland.HeadlandSegmentType.Boundary }));
    }

    /// <summary>A headland wider than the new field takes was "rebuilt" as the fence itself (CodeRabbit).</summary>
    [Test]
    public void A_boundary_too_small_for_the_headland_removes_it_and_says_so()
    {
        var notices = new List<string>();
        _vm.FailureReported += notices.Add;

        Square(50, 80); // 20 m from each side leaves nothing of 30 m

        Assert.That(_vm.HasHeadland, Is.False);
        Assert.That(_vm.State.Field.HeadlandLine, Is.Null);
        Assert.That(_vm.HeadlandSegments, Is.Empty);
        Assert.That(_vm.StatusMessage, Does.Contain("headland removed"));
        Assert.That(notices, Has.Some.Contains("(20 m) leaves nothing of the new field"));
    }
    /// <summary>Of a three-cornered field the headland has three points: taken for nothing left, it was removed, and none could
    /// be made (CodeRabbit on fork #934).</summary>
    [Test]
    public void A_three_cornered_boundary_keeps_its_headland_and_takes_a_new_one()
    {
        _vm.RemoteCreateBoundaryFromMapPoints(new[] { (0.0, 0.0), (200.0, 0.0), (100.0, 200.0) });
        Assert.That(_vm.HeadlandSegments, Has.Count.EqualTo(1));
        double area = Area(_vm.State.Field.HeadlandLine!);
        Assert.That(area, Is.InRange(1000, 15000), "inside the field's 2 ha");

        _vm.RemoteCreateHeadlandWholeBoundary(10);
        Assert.That(Area(_vm.State.Field.HeadlandLine!), Is.GreaterThan(area));
    }
}
