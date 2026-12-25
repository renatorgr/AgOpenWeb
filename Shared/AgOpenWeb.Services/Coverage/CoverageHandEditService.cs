// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services.Fields;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Coverage;

/// <summary>
/// The painted area fixed by hand (fork only): the area selected on the map (the field card's <i>Unpainted in an
/// area</i>, an area by its corners or a strip as wide as the implement) marked as painted, or its painting erased, and
/// the last change taken back. A tester's coverage was put right from files at least seven times in a week (8 to 16 Dec
/// 2026: strips left unpainted by a WORK sensor that let go on a slope, a pass painted while lifted, a day without RTK),
/// with AgOpenWeb closed and the job's folder copied back.
/// <list type="bullet">
/// <item>Painting is kept to the field: the selection's ground inside the boundary less its obstacles, as the area's
/// count goes (<see cref="FieldProgressService"/>); with no boundary, all of it. An erase takes everything in the
/// selection, past the fence too, where paint that went over it is taken off.</item>
/// <item>The map does the change (<see cref="ICoverageMapService.EditByHand"/>), the worked area and the tiles with it;
/// the field card's numbers are counted again at once, and the job's pace and the session do not take the change for
/// work (<see cref="FieldProgressService.CoverageEditedByHand"/>).</item>
/// <item>One change can be taken back (<see cref="Undo"/>), while nothing has been painted, erased, cleared or loaded
/// since: the map says so (<see cref="ICoverageMapService.CanUndoHandEdit"/>), and the Status frame's tail says what can
/// be taken back (<see cref="UndoView"/>).</item>
/// </list>
/// <para>Commands <c>coverage.paint</c>, <c>coverage.erase</c> and <c>coverage.undo</c>, routed by
/// <c>RemoteServerWiring</c>, the Fork Extras page's <i>Field tools</i> owning them (<c>ForkExtras.OwnerOf</c>).
/// Registered in <c>BackendServices</c>; it starts and stops nothing.</para>
/// <para><b>Thread.</b> The host loop owns its state (the last change), and its three commands run there (debug and
/// test builds fail a call from another thread, <see cref="OwnerThread"/>); what it reads of the application's state (the
/// field, its boundary, the area selected) is read there too. The last change is one reference, written by the host loop
/// and read whole by the web server's threads for the Status frame (<see cref="UndoView"/>), with the map's own plain
/// reads.</para>
/// </summary>
public sealed class CoverageHandEditService
{
    /// <summary>The widest or tallest area changed at once, metres: no field is wider, and the change's record is
    /// kept for its undo.</summary>
    public const double MaxSpanM = 2000;

    private readonly ICoverageMapService _coverage;
    private readonly FieldState _field;
    private readonly FieldToolsState _tools;
    private readonly ConfigurationStore _config;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<CoverageHandEditService> _logger;
    private readonly FieldProgressService? _progress;
    private volatile CoverageHandEdit? _last;

    public CoverageHandEditService(ICoverageMapService coverage, FieldState field, FieldToolsState tools,
        ConfigurationStore config, IUiDispatcher dispatcher, ILogger<CoverageHandEditService> logger,
        FieldProgressService? progress = null)
    {
        _coverage = coverage;
        _field = field;
        _tools = tools;
        _config = config;
        _dispatcher = dispatcher;
        _logger = logger;
        _progress = progress;
    }

    /// <summary>What can be taken back now, for the page: 0 nothing, 1 a paint, 2 an erase, with its ground (m²).
    /// Any thread.</summary>
    public (byte Kind, double AreaSqM) UndoView()
    {
        var last = _last;
        if (last == null || !_coverage.CanUndoHandEdit(last)) return (0, 0);
        return (last.Painted ? (byte)1 : (byte)2, last.AreaSqM);
    }

    /// <summary>Marks the area selected as painted, kept to the field. Returns what to tell the operator.</summary>
    public string Paint() => Edit(paint: true);

    /// <summary>Erases the painting in the area selected. Returns what to tell the operator.</summary>
    public string Erase() => Edit(paint: false);

    /// <summary>Takes the last change back. Returns what to tell the operator.</summary>
    public string Undo()
    {
        OwnerThread.Assert(_dispatcher, "The painted area fixed by hand");
        var last = _last;
        if (last == null) return "Nothing to undo";
        if (!_coverage.UndoHandEdit(last))
        {
            _last = null;
            return "The painted area has changed since: that change can't be undone";
        }
        _last = null;
        _progress?.CoverageEditedByHand();
        string area = AreaText(last.AreaSqM);
        _logger.LogInformation("[Coverage] Undone by hand: the {What} of {Area} taken back",
            last.Painted ? "painting" : "erase", area);
        return last.Painted ? $"Undone: {area} no longer painted" : $"Undone: {area} painted again";
    }

    private string Edit(bool paint)
    {
        OwnerThread.Assert(_dispatcher, "The painted area fixed by hand");
        if (!_field.HasActiveField) return "Open a field first";
        var selection = _tools.AreaSelection;
        if (selection == null || selection.Count < 3) return "Draw an area on the map first";
        var ring = new List<Vec2>(selection.Count);
        double minE = double.MaxValue, maxE = double.MinValue, minN = double.MaxValue, maxN = double.MinValue;
        foreach (var c in selection)
        {
            if (!double.IsFinite(c.Easting) || !double.IsFinite(c.Northing)) return "Draw an area on the map first";
            ring.Add(c);
            minE = Math.Min(minE, c.Easting); maxE = Math.Max(maxE, c.Easting);
            minN = Math.Min(minN, c.Northing); maxN = Math.Max(maxN, c.Northing);
        }
        if (maxE - minE > MaxSpanM || maxN - minN > MaxSpanM)
            return FormattableString.Invariant($"The area is too large: at most {MaxSpanM / 1000:0} km across");

        var edit = _coverage.EditByHand(new[] { (IReadOnlyList<Vec2>)ring }, paint ? FieldRings() : null, paint);
        if (edit == null) return "No painted area to change: open a field first";
        if (edit.CellsChanged == 0)
            return paint ? "Nothing to paint: the area is painted already" : "Nothing to erase in this area";
        _last = edit;
        _progress?.CoverageEditedByHand();
        string area = AreaText(edit.AreaSqM);
        _logger.LogInformation("[Coverage] {What} by hand: {Area} in an area of {Corners} corners",
            paint ? "Painted" : "Erased", area, ring.Count);
        return paint ? $"Marked as painted: {area}" : $"Painting erased: {area}";
    }

    /// <summary>The field's boundary and its obstacles (even-odd), what painting is kept to; null with no boundary.</summary>
    private IReadOnlyList<IReadOnlyList<Vec2>>? FieldRings()
    {
        var b = _field.CurrentBoundary;
        if (b?.OuterBoundary == null || !b.OuterBoundary.IsValid) return null;
        var rings = new List<IReadOnlyList<Vec2>> { RingOf(b.OuterBoundary.Points) };
        foreach (var inner in b.InnerBoundaries)
            if (inner.IsValid) rings.Add(RingOf(inner.Points));
        return rings;
    }

    private static Vec2[] RingOf(List<AgOpenWeb.Models.BoundaryPoint> pts)
    {
        var ring = new Vec2[pts.Count];
        for (int i = 0; i < ring.Length; i++) ring[i] = new Vec2(pts[i].Easting, pts[i].Northing);
        return ring;
    }

    /// <summary>The ground in the units the operator chose: ha, or ac; under a tenth of a hectare in m², or ft², as the
    /// area panel says it (a strip never reads 0.00 ha).</summary>
    private string AreaText(double sqM)
    {
        var c = CultureInfo.InvariantCulture;
        if (sqM < 1000) return _config.IsMetric ? sqM.ToString("0", c) + " m²" : (sqM * 10.7639).ToString("0", c) + " ft²";
        return _config.IsMetric ? (sqM / 10000).ToString("0.00", c) + " ha" : (sqM / 4046.86).ToString("0.00", c) + " ac";
    }
}
