// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.State;
using AgOpenWeb.Models.Track;
using AgOpenWeb.Services.GeoJson;
using AgOpenWeb.Services.Track;
using Microsoft.Extensions.Logging.Abstractions;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The swap buttons' list (<see cref="SwapListService"/>): each line on or off for the swap buttons and Auto Track, the
/// line in use never off, and nothing of it in the field's file.
/// </summary>
[TestFixture]
public class SwapListServiceTests
{
    private FieldState _field = null!;
    private SwapListService _list = null!;

    private static TrackModel Line(string name, double e, TrackType type = TrackType.ABLine) => new()
    {
        Name = name, Type = type, IsVisible = true,
        Points = new() { new Vec3(e, 0, 0), new Vec3(e, 100, 0) },
    };

    [SetUp]
    public void SetUp()
    {
        _field = new FieldState();
        foreach (var t in new[] { Line("A", 0), Line("B", 20), Line("C", 40), Line("Way", 60, TrackType.RecordedPath) })
            _field.Tracks.Add(t);
        _field.ActiveTrack = _field.Tracks[0];
        _field.Tracks[0].IsActive = true;
        _list = new SwapListService(_field, NullLogger<SwapListService>.Instance);
    }

    private string Off => string.Join(" ", _field.Tracks.Where(t => t.LeftOut).Select(t => t.Name));

    [Test]
    public void A_line_goes_off_and_on_and_all_go_on_at_once()
    {
        Assert.That(_list.Apply("1,0"), Is.Null);
        Assert.That(_list.Apply("2,0"), Is.Null);
        Assert.That(Off, Is.EqualTo("B C"));
        Assert.That(_field.Tracks.Select(t => t.TakenBySwap), Is.EqualTo(new[] { true, false, false, false }), "a recorded path is never one");
        Assert.That(_field.Tracks.All(t => t.IsVisible), Is.True, "the ticks in the Tracks list stay");
        _list.Apply("1,1");
        Assert.That(Off, Is.EqualTo("C"));
        _list.Apply("1,0");
        _list.Apply("all");
        Assert.That(Off, Is.Empty);
    }

    [Test]
    public void The_line_in_use_is_refused_and_a_line_chosen_is_on()
    {
        Assert.That(_list.Apply("0,0"), Is.EqualTo("'A' is in use: swap to another line first"));
        Assert.That(Off, Is.Empty);
        _list.Apply("1,0");
        _field.Tracks[1].IsActive = true;
        Assert.That(Off, Is.Empty);
    }

    [TestCase("")]
    [TestCase("1")]
    [TestCase("1,")]
    [TestCase("1,2")]
    [TestCase("-1,0")]
    [TestCase("4,0")]
    [TestCase("99999999999,0")]
    [TestCase("1,0,0")]
    [TestCase("ALL")]
    [TestCase("3,0")] // a recorded path
    public void Anything_else_changes_nothing(string arg)
    {
        Assert.That(_list.Apply(arg), Is.Null);
        Assert.That(Off, Is.Empty);
    }

    [Test]
    public void It_is_not_in_the_fields_file_so_every_line_is_on_at_the_next_opening()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"aow_swap_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var field = new Field { Name = "Test", DirectoryPath = dir, Origin = new Position { Latitude = 38, Longitude = -8 } };
            GeoJsonFieldService.Save(field, _field.Tracks.ToList());
            string before = File.ReadAllText(Path.Combine(dir, "field.geojson"));
            _list.Apply("1,0");
            GeoJsonFieldService.Save(field, _field.Tracks.ToList());
            var (_, tracks) = GeoJsonFieldService.Load(dir);
            Assert.Multiple(() =>
            {
                Assert.That(File.ReadAllText(Path.Combine(dir, "field.geojson")), Is.EqualTo(before));
                Assert.That(tracks.Any(t => t.LeftOut), Is.False);
            });
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
