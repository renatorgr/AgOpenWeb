// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Guidance;
using AgOpenWeb.Models.State;
using AgOpenWeb.Models.Track;
using AgOpenWeb.Services.Track;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The passes a line would give, worked out while its points are placed (<see cref="LinePreviewService"/>,
/// <see cref="LinePasses"/>, fork only): the passes of the line Finish makes, all over the field, and only those of the
/// last points asked about.
/// </summary>
[TestFixture]
public class LinePreviewServiceTests
{
    private const double Width = 6;

    // A field with a rounded outline, a corner every few metres, as one driven round.
    private static readonly List<Vec2> Rounded = Enumerable.Range(0, 90)
        .Select(i => 2 * Math.PI * i / 90)
        .Select(a => (a, r: 90 + 25 * Math.Cos(2 * a) + 12 * Math.Sin(3 * a)))
        .Select(q => new Vec2(q.r * Math.Sin(q.a), q.r * Math.Cos(q.a)))
        .ToList();

    private FieldState _field = null!;
    private LinePreviewService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _field = new FieldState();
        var store = new ConfigurationStore { NumSections = 1 };
        store.Tool.SetSectionWidth(0, 640);
        store.Tool.Overlap = 0.4;
        _service = new LinePreviewService(_field, store, NullLogger<LinePreviewService>.Instance);
    }

    private void Fence(IEnumerable<Vec2> ring)
    {
        var outer = new BoundaryPolygon { Points = ring.Select(p => new BoundaryPoint(p.Easting, p.Northing, 0)).ToList() };
        outer.UpdateBounds();
        _field.CurrentBoundary = new Boundary { OuterBoundary = outer };
    }

    private async Task<LinePreviewService.Preview> Asked(int request, string kind, params Vec2[] points)
    {
        _service.Apply(string.Create(CultureInfo.InvariantCulture, $"{request}|{kind}|") + string.Join(';',
            points.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Easting:F3},{p.Northing:F3}"))));
        await _service.Work;
        return _service.Current!;
    }

    private static double Apart(Vec2 p, IReadOnlyList<Vec2> line)
    {
        double best = double.MaxValue;
        for (int i = 0; i + 1 < line.Count; i++)
        {
            double dx = line[i + 1].Easting - line[i].Easting, dy = line[i + 1].Northing - line[i].Northing;
            double t = Math.Clamp(((p.Easting - line[i].Easting) * dx + (p.Northing - line[i].Northing) * dy) / (dx * dx + dy * dy + 1e-12), 0, 1);
            best = Math.Min(best, Math.Sqrt(Math.Pow(p.Easting - line[i].Easting - t * dx, 2) + Math.Pow(p.Northing - line[i].Northing - t * dy, 2)));
        }
        return best;
    }

    [Test]
    public async Task Two_points_on_the_fence_show_passes_all_over_the_field()
    {
        Fence(Rounded);
        var shown = await Asked(1, "points", Rounded[10], Rounded[30]);

        Assert.That((shown.Request, shown.Every), Is.EqualTo((1, 1)));
        Assert.That(shown.PassWidth, Is.EqualTo(Width).Within(1e-9), "the implement's width less its overlap");
        var ring = Rounded.Append(Rounded[0]).ToList();
        int looked = 0;
        Assert.Multiple(() =>
        {
            for (double e = -110; e <= 110; e += 5)
                for (double n = -120; n <= 120; n += 5)
                {
                    var p = new Vec2(e, n);
                    if (!GeometryMath.IsPointInPolygon(Rounded, p) || Apart(p, ring) < Width) continue;
                    looked++;
                    Assert.That(shown.Pieces.Min(q => Apart(p, q.Points)), Is.LessThan(Width / 2 + 0.7), $"no pass by {e}, {n}");
                }
            foreach (var p in shown.Pieces.SelectMany(q => q.Points))
                Assert.That(GeometryMath.IsPointInPolygon(Rounded, p) || Apart(p, ring) < 0.01, $"{p.Easting:F2}, {p.Northing:F2} is outside the field");
        });
        Assert.That(looked, Is.GreaterThan(300));
    }

    // What Finish makes of the same points, its passes made as the map's guidelines and the pass steered are.
    [TestCase(3)]
    [TestCase(2)]
    public async Task The_passes_shown_are_the_passes_of_the_line_Finish_makes(int count)
    {
        Fence(Rounded);
        var taps = new[] { new Vec2(-50, -40), new Vec2(10, 15), new Vec2(60, 5) }.Take(count).ToArray();
        var shown = await Asked(1, "points", taps);

        var line = DrawnLine.FromTaps(taps.Select(p => new Vec3(p.Easting, p.Northing, 0)).ToList(), Rounded).Points;
        var track = count == 2 ? TrackModel.FromABLine("", line[0], line[1]) : TrackModel.FromCurve("", line, isClosed: false);
        Assert.Multiple(() =>
        {
            Assert.That(line, count == 2 ? Has.Count.EqualTo(2) : Has.Count.GreaterThan(2));
            Assert.That(shown.Pieces.Select(p => p.Pass).Distinct().Count(), Is.GreaterThan(25));
            foreach (var piece in shown.Pieces)
            {
                double at = PassGeometry.Offset(track, piece.Pass, Width);
                IReadOnlyList<Vec2> pass;
                if (count == 2)
                {
                    double h = Math.Atan2(line[1].Easting - line[0].Easting, line[1].Northing - line[0].Northing);
                    pass = line.Select(p => new Vec2(p.Easting + Math.Cos(h) * at, p.Northing - Math.Sin(h) * at)).ToList();
                    pass = new[] { Along(pass[0], h, -500), Along(pass[1], h, 500) };
                }
                else
                    pass = CurveProcessing.ExtendPass(CurveProcessing.CurvePass(line, at)).Select(p => new Vec2(p.Easting, p.Northing)).ToList();
                Assert.That(piece.Points.Max(p => Apart(p, pass)), Is.LessThan(0.01), $"pass {piece.Pass}");
            }
        });

        static Vec2 Along(Vec2 p, double h, double by) => new(p.Easting + Math.Sin(h) * by, p.Northing + Math.Cos(h) * by);
    }

    // A curve between the same two points on the fence follows the fence; a straight line goes across.
    [Test]
    public async Task The_passes_of_a_straight_line_between_two_points_on_the_fence_are_straight()
    {
        Fence(Rounded);
        var curve = await Asked(1, "points", Rounded[10], Rounded[30]);
        var shown = await Asked(2, "straight", Rounded[10], Rounded[30]);

        Vec2 a = Rounded[10], b = Rounded[30];
        double h = Math.Atan2(b.Easting - a.Easting, b.Northing - a.Northing);
        double Across(Vec2 p) => (p.Easting - a.Easting) * Math.Cos(h) - (p.Northing - a.Northing) * Math.Sin(h);
        var (from, to) = DrawnLine.ExtendStraight(new Vec3(a.Easting, a.Northing, 0), new Vec3(b.Easting, b.Northing, 0), Rounded);
        var track = TrackModel.FromABLine("", from, to);
        Assert.Multiple(() =>
        {
            Assert.That(curve.Pieces.Max(q => q.Points.Count), Is.GreaterThan(2), "the same points, as a curve");
            Assert.That(shown.Pieces.Select(q => q.Pass).Distinct().Count(), Is.GreaterThan(20), "all over the field");
            foreach (var piece in shown.Pieces)
                foreach (var p in piece.Points)
                    Assert.That(Across(p), Is.EqualTo(PassGeometry.Offset(track, piece.Pass, Width)).Within(0.01), $"pass {piece.Pass}");
        });
    }

    [Test]
    public async Task A_and_B_on_the_fence_follow_the_way_round_chosen()
    {
        Fence(Rounded);
        var shorter = await Asked(1, "fence", Rounded[10], Rounded[30], Rounded[20]);
        var longer = await Asked(2, "fence", Rounded[10], Rounded[30], Rounded[60]);

        double Nearest(LinePreviewService.Preview p, int corner) => p.Pieces.Where(q => q.Pass is 0 or -1).Min(q => Apart(Rounded[corner], q.Points));
        Assert.Multiple(() =>
        {
            Assert.That(shorter.Request, Is.EqualTo(1));
            Assert.That(longer.Request, Is.EqualTo(2));
            Assert.That(Nearest(shorter, 20), Is.EqualTo(Width / 2).Within(0.3), "the first pass runs along the fence between A and B");
            Assert.That(Nearest(longer, 60), Is.EqualTo(Width / 2).Within(0.3));
            Assert.That(Nearest(shorter, 60), Is.GreaterThan(Width), "not along the side of the field the way does not go by");
        });
    }

    [Test]
    public async Task With_no_boundary_ten_passes_each_side_are_shown()
    {
        var shown = await Asked(1, "points", new Vec2(0, 0), new Vec2(20, 40), new Vec2(60, 60));
        Assert.That(shown.Pieces.Select(p => p.Pass).OrderBy(n => n), Is.EqualTo(Enumerable.Range(-10, 20)));
    }

    [Test]
    public async Task Off_and_points_that_make_no_line_show_nothing()
    {
        Fence(Rounded);
        foreach (string arg in new[] { "off", "2|points|1.000,2.000", "2|points|1,2;x,3", "2|points|1,2;NaN,3", "2|fence|0,0;10,10", "2|other|0,0;9,9", "", "x|points|0,0;9,9",
                     "2|straight|1,2", "2|straight|0,0;9,9;20,9", "2|straight|0,0;0.7,0.7" })
        {
            var before = await Asked(1, "points", Rounded[10], Rounded[30]);
            Assert.That(before.Pieces, Is.Not.Empty);
            _service.Apply(arg);
            await _service.Work;
            Assert.That(_service.Current!.Pieces, Is.Empty, $"'{arg}'");
            Assert.That(_service.Current.Version, Is.GreaterThan(before.Version), "sent to the screens");
        }
    }

    [Test]
    public async Task Off_with_nothing_shown_sends_nothing()
    {
        _service.Apply("off");
        await _service.Work;
        Assert.That(_service.Current, Is.Null);
    }

    [Test]
    public async Task Only_the_last_points_asked_about_are_shown()
    {
        Fence(Rounded);
        var works = new List<Task>();
        for (int i = 1; i <= 20; i++)
        {
            _service.Apply(string.Create(CultureInfo.InvariantCulture, $"{i}|points|-50,-40;{i},15;60,5"));
            works.Add(_service.Work);
        }
        await Task.WhenAll(works);
        var last = _service.Current!;
        Assert.That(last.Request, Is.EqualTo(20));

        // Left while its passes are worked out: they do not come after.
        _service.Apply("21|points|-50,-40;0,15;60,5");
        var late = _service.Work;
        _service.Apply("off");
        await late;
        Assert.That(_service.Current!.Pieces, Is.Empty);
    }

    [Test]
    public void A_field_with_room_for_more_passes_than_are_worked_out_has_one_in_so_many()
    {
        var square = new List<Vec2> { new(-1000, -1000), new(1000, -1000), new(1000, 1000), new(-1000, 1000) };
        var line = TrackModel.FromABLine("", new Vec3(0, -1000, 0), new Vec3(0, 1000, 0));
        var found = LinePasses.Of(line, 2, square, CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(found.Every, Is.EqualTo(3), "1000 passes, 400 at most");
            Assert.That(found.Pieces, Has.Count.LessThanOrEqualTo(LinePasses.Most + 2));
            Assert.That(found.Pieces.All(p => p.Pass % 3 == 0));
            Assert.That(found.Pieces.Max(p => p.Points[0].Easting), Is.GreaterThan(990));
            Assert.That(found.Pieces.Min(p => p.Points[0].Easting), Is.LessThan(-990));
        });
    }

    [Test]
    public void A_curve_through_all_the_corners_has_no_more_passes_than_are_worked_out()
    {
        var square = new List<Vec2> { new(-1000, -1000), new(1000, -1000), new(1000, 1000), new(-1000, 1000) };
        var line = TrackModel.FromCurve("", square.Select(p => new Vec3(p.Easting, p.Northing, 0)).ToList(), isClosed: false);
        var found = LinePasses.Of(line, 2, square, CancellationToken.None);
        Assert.That(found.Pieces.Select(p => p.Pass).Distinct().Count(), Is.LessThanOrEqualTo(LinePasses.Most + 2), "twice as many fit in the field");
        Assert.That(found.Whole, Is.False);
    }

    /// <summary>A and B tapped past the field: the passes ran the field's own diagonal from there, and came short of it.</summary>
    [TestCase(300, 310)]
    [TestCase(310, 300)]
    [TestCase(-900, -910)]
    public void A_line_of_two_points_past_the_field_still_has_its_passes(double a, double b)
    {
        var square = new List<Vec2> { new(0, 0), new(100, 0), new(100, 100), new(0, 100) };
        var line = TrackModel.FromABLine("", new Vec3(120, a, 0), new Vec3(120, b, 0));
        var found = LinePasses.Of(line, 10, square, CancellationToken.None);
        Assert.That(found.Pieces, Has.Count.EqualTo(10));
        Assert.That(found.Pieces.All(p => Math.Abs(p.Points[0].Northing - p.Points[^1].Northing) > 99.9), "right across");
    }

    [Test]
    public void Out_of_time_the_passes_nearest_the_line_are_kept()
    {
        var line = TrackModel.FromCurve("", new List<Vec3> { new(-50, -40, 0), new(10, 15, 0), new(60, 5, 0) }, isClosed: false);
        var found = LinePasses.Of(line, Width, Rounded, new CancellationToken(canceled: true));
        Assert.That(found.Whole, Is.False);
        Assert.That(found.Pieces.Select(p => p.Pass).Distinct(), Is.EqualTo(new[] { 0 }));
    }
}
