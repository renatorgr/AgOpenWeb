// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services.Coverage;
using AgOpenWeb.Services.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The painted area fixed by hand, the service the page's buttons reach (fork only; <see cref="CoverageHandEditService"/>):
/// the area selected on the map marked as painted (kept to the field) or erased (all of it), the last change taken back,
/// and what the operator is told.
/// </summary>
[TestFixture, NonParallelizable]
public class CoverageHandEditServiceTests
{
    private ConfigurationStore _store = null!;
    private CoverageMapService _map = null!;
    private FieldState _field = null!;
    private FieldToolsState _tools = null!;
    private CoverageHandEditService _svc = null!;

    [SetUp]
    public void SetUp()
    {
        _store = new ConfigurationStore();
        ConfigurationStore.SetInstance(_store);
        _map = new CoverageMapService(_store);
        _map.SetFieldBounds(-100, 100, -100, 100);
        _field = new FieldState { ActiveField = new Field { Name = "Test" } };
        _tools = new FieldToolsState();
        var host = Substitute.For<IUiDispatcher>();
        host.CheckAccess().Returns(true);
        _svc = new CoverageHandEditService(_map, _field, _tools, _store, host, NullLogger<CoverageHandEditService>.Instance);
    }

    private static Vec2[] Box(double e0, double n0, double e1, double n1) =>
        new[] { new Vec2(e0, n0), new Vec2(e1, n0), new Vec2(e1, n1), new Vec2(e0, n1) };

    private static BoundaryPolygon Polygon(params (double E, double N)[] corners)
    {
        var p = new BoundaryPolygon();
        foreach (var (e, n) in corners) p.Points.Add(new BoundaryPoint { Easting = e, Northing = n });
        p.UpdateBounds();
        return p;
    }

    [Test]
    public void Nothing_is_changed_without_a_field_or_an_area()
    {
        Assert.That(_svc.Paint(), Is.EqualTo("Draw an area on the map first"));
        _tools.AreaSelection = new[] { new Vec2(0, 0), new Vec2(10, 0) };
        Assert.That(_svc.Erase(), Is.EqualTo("Draw an area on the map first"), "two corners are no area");
        _tools.AreaSelection = Box(0, 0, 10, 10);
        _field.ActiveField = null;
        Assert.That(_svc.Paint(), Is.EqualTo("Open a field first"));
        Assert.That(_map.ActualAreaCovered, Is.Zero);
        Assert.That(_svc.Undo(), Is.EqualTo("Nothing to undo"));
    }

    [Test]
    public void An_area_wider_than_any_field_is_refused()
    {
        _tools.AreaSelection = Box(-1500, 0, 1500, 10);
        Assert.That(_svc.Paint(), Does.StartWith("The area is too large"));
        Assert.That(_map.ActualAreaCovered, Is.Zero);
    }

    [Test]
    public void Painting_is_kept_to_the_field_less_its_obstacles_and_an_erase_is_not()
    {
        _field.CurrentBoundary = new Boundary
        {
            OuterBoundary = Polygon((0, 0), (20, 0), (20, 20), (0, 20)),
            InnerBoundaries = { Polygon((5, 5), (8, 5), (8, 8), (5, 8)) },
        };
        _tools.AreaSelection = Box(-10, -10, 10, 10);

        Assert.That(_svc.Paint(), Is.EqualTo("Marked as painted: 91 m²"));
        Assert.Multiple(() =>
        {
            Assert.That(_map.IsPointCovered(2, 2), Is.True);
            Assert.That(_map.IsPointCovered(-2, -2), Is.False, "outside the field");
            Assert.That(_map.IsPointCovered(6, 6), Is.False, "in an obstacle");
        });

        // Paint past the fence (the implement's own, at the edge) is taken off by an erase.
        _map.EditByHand(new[] { (IReadOnlyList<Vec2>)Box(-3, 0, 0, 10) }, null, paint: true);
        Assume.That(_map.IsPointCovered(-2, 5), Is.True);
        Assert.That(_svc.Erase(), Is.EqualTo("Painting erased: 121 m²"));
        Assert.That(_map.IsPointCovered(-2, 5), Is.False);
        Assert.That(_map.ActualAreaCovered, Is.Zero.Within(1e-9));
    }

    [Test]
    public void The_last_change_is_taken_back_once_and_the_page_is_told_what_it_was()
    {
        _tools.AreaSelection = Box(0, 0, 100, 100); // a hectare
        Assert.That(_svc.UndoView(), Is.EqualTo(((byte)0, 0d)));

        Assert.That(_svc.Paint(), Is.EqualTo("Marked as painted: 1.00 ha"));
        Assert.That(_svc.UndoView(), Is.EqualTo(((byte)1, 10_000d)));

        Assert.That(_svc.Undo(), Is.EqualTo("Undone: 1.00 ha no longer painted"));
        Assert.That(_map.ActualAreaCovered, Is.Zero.Within(1e-9));
        Assert.That(_svc.UndoView().Kind, Is.Zero);
        Assert.That(_svc.Undo(), Is.EqualTo("Nothing to undo"));

        _map.EditByHand(new[] { (IReadOnlyList<Vec2>)Box(0, 0, 100, 100) }, null, paint: true);
        _tools.AreaSelection = Box(0, 0, 50, 100);
        Assert.That(_svc.Erase(), Is.EqualTo("Painting erased: 0.50 ha"));
        Assert.That(_svc.UndoView(), Is.EqualTo(((byte)2, 5_000d)));
        Assert.That(_svc.Undo(), Is.EqualTo("Undone: 0.50 ha painted again"));
        Assert.That(_map.ActualAreaCovered, Is.EqualTo(10_000).Within(1e-6));
    }

    [Test]
    public void A_change_painted_over_since_is_not_taken_back()
    {
        _tools.AreaSelection = Box(0, 0, 10, 10);
        _svc.Paint();
        _map.StartMapping(0, new Vec2(40, 0), new Vec2(46, 0));
        _map.AddCoveragePoint(0, new Vec2(40, 5), new Vec2(46, 5));
        _map.StopMapping(0);

        Assert.That(_svc.UndoView().Kind, Is.Zero, "the button goes");
        Assert.That(_svc.Undo(), Is.EqualTo("The painted area has changed since: that change can't be undone"));
        Assert.That(_map.IsPointCovered(5, 5), Is.True, "left as it is");
    }

    [Test]
    public void Nothing_to_change_says_so_and_keeps_the_change_before()
    {
        _tools.AreaSelection = Box(0, 0, 10, 10);
        _svc.Paint();
        Assert.That(_svc.Paint(), Is.EqualTo("Nothing to paint: the area is painted already"));
        Assert.That(_svc.UndoView().Kind, Is.EqualTo(1), "the paint before can still be taken back");
        _tools.AreaSelection = Box(50, 50, 60, 60);
        Assert.That(_svc.Erase(), Is.EqualTo("Nothing to erase in this area"));
    }

    [Test]
    public void The_ground_is_told_in_acres_with_the_units_imperial()
    {
        _store.IsMetric = false;
        _tools.AreaSelection = Box(0, 0, 100, 100);
        Assert.That(_svc.Paint(), Is.EqualTo("Marked as painted: 2.47 ac"));
    }
}
