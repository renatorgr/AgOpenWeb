// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Track;
using Line = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.Services.Tests;

/// <summary>A field's boundary built from its tracks (Boundary menu › Build from tracks): CodeRabbit's reading of 2 Jan
/// 2027.</summary>
[TestFixture]
public class BoundaryBuilderTests
{
    private static Line Of(params (double E, double N)[] points) => new()
    {
        Name = "T", Type = points.Length == 2 ? TrackType.ABLine : TrackType.Curve,
        Points = points.Select(p => new Vec3(p.E, p.N, 0)).ToList(),
    };

    private static BoundaryPolygon? Build(params Line[] tracks) =>
        new BoundaryBuilderService().BuildBoundaryFromTracks(tracks.ToList());

    [Test]
    public void Four_lines_round_a_field_give_its_boundary()
    {
        var b = Build(Of((0, 0), (200, 0)), Of((200, 0), (200, 100)), Of((200, 100), (0, 100)), Of((0, 100), (0, 0)));
        Assert.That(b, Is.Not.Null);
        Assert.That(GeometryMath.PolygonArea(b!.Points), Is.EqualTo(20_000).Within(1));
    }

    /// <summary>The crossing just past a bend was looked for on the first piece within 5 m of it: counted across the corner,
    /// the track ended short of the next one and the boundary lost its other sides.</summary>
    [Test]
    public void A_line_crossed_just_past_its_bend_reaches_the_next_one()
    {
        var bent = new List<(double, double)>();
        for (int n = 40; n <= 100; n++) bent.Add((0, n));
        for (int e = 1; e <= 50; e++) bent.Add((e, 100));
        var b = Build(Of(bent.ToArray()), Of((2, 100), (42, 60)), Of((-10, 60), (60, 60)));
        Assert.That(b, Is.Not.Null);
        Assert.That(GeometryMath.PolygonArea(b!.Points), Is.EqualTo(880).Within(2), "(0, 60), (0, 100), (2, 100), (42, 60)");
    }

    /// <summary>A piece of the one line was given as the boundary, with nothing inside it.</summary>
    [Test]
    public void Lines_across_one_line_go_round_nothing()
    {
        Assert.That(Build(Of((0, 0), (100, 0)), Of((20, -50), (20, 50)), Of((80, -50), (80, 50))), Is.Null);
    }
}
