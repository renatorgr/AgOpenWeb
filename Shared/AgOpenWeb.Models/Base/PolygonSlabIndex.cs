// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace AgOpenWeb.Models.Base;

/// <summary>
/// A polygon's edges sorted into 5 m strips of easting, for point-in-polygon tests that run on
/// every control tick. A point's test needs only the edges whose easting span holds it (the
/// crossing rule of <see cref="GeometryMath.CrossesSouth"/>): a dozen or so on a field
/// boundary with a point every metre, instead of every edge. The answers are those of
/// <see cref="GeometryMath.IsPointInPolygon{T}"/>. Immutable: build a new one when the polygon
/// changes.
/// </summary>
public sealed class PolygonSlabIndex
{
    private const double SlabWidth = 5.0;

    // Edge k runs from (E1[k], N1[k]) to (E2[k], N2[k]).
    private readonly double[] _e1, _n1, _e2, _n2;
    private readonly int[][] _slabs;
    private readonly double _minE, _maxE, _minN, _maxN;

    private PolygonSlabIndex(double[] e1, double[] n1, double[] e2, double[] n2, int[][] slabs,
        double minE, double maxE, double minN, double maxN)
    {
        _e1 = e1; _n1 = n1; _e2 = e2; _n2 = n2; _slabs = slabs;
        _minE = minE; _maxE = maxE; _minN = minN; _maxN = maxN;
    }

    /// <summary>The index of a polygon, or null when it has fewer than three points.</summary>
    public static PolygonSlabIndex? Build<T>(IReadOnlyList<T> polygon) where T : IPlanarPoint
    {
        int n = polygon.Count;
        if (n < 3) return null;

        var e1 = new double[n]; var n1 = new double[n]; var e2 = new double[n]; var n2 = new double[n];
        double minE = double.MaxValue, maxE = double.MinValue, minN = double.MaxValue, maxN = double.MinValue;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            e1[i] = polygon[i].Easting; n1[i] = polygon[i].Northing;
            e2[i] = polygon[j].Easting; n2[i] = polygon[j].Northing;
            minE = Math.Min(minE, e1[i]); maxE = Math.Max(maxE, e1[i]);
            minN = Math.Min(minN, n1[i]); maxN = Math.Max(maxN, n1[i]);
        }

        int slabCount = (int)((maxE - minE) / SlabWidth) + 1;
        var lists = new List<int>?[slabCount];
        for (int k = 0; k < n; k++)
        {
            // Every strip the edge's easting span touches (a superset of where it can count).
            int s0 = Slab(Math.Min(e1[k], e2[k]), minE, slabCount);
            int s1 = Slab(Math.Max(e1[k], e2[k]), minE, slabCount);
            for (int s = s0; s <= s1; s++) (lists[s] ??= new List<int>()).Add(k);
        }
        var slabs = new int[slabCount][];
        for (int s = 0; s < slabCount; s++) slabs[s] = lists[s]?.ToArray() ?? Array.Empty<int>();
        return new PolygonSlabIndex(e1, n1, e2, n2, slabs, minE, maxE, minN, maxN);
    }

    private static int Slab(double easting, double minE, int slabCount) =>
        Math.Clamp((int)((easting - minE) / SlabWidth), 0, slabCount - 1);

    /// <summary>The polygon's edges, for another index of the same polygon (<see cref="PolygonClearGrid"/>).</summary>
    internal int EdgeCount => _e1.Length;
    internal (double E1, double N1, double E2, double N2) Edge(int k) => (_e1[k], _n1[k], _e2[k], _n2[k]);

    public double MinEasting => _minE;
    public double MaxEasting => _maxE;
    public double MinNorthing => _minN;
    public double MaxNorthing => _maxN;

    /// <summary>Is the point inside the polygon?</summary>
    public bool Contains(double easting, double northing)
    {
        // Outside the bounding box no edge, or every edge pair, lies south of the point.
        if (easting < _minE || easting > _maxE || northing < _minN || northing > _maxN) return false;

        var edges = _slabs[Slab(easting, _minE, _slabs.Length)];
        WorkCounters.PolygonTests++;
        WorkCounters.PolygonEdges += edges.Length;
        bool inside = false;
        foreach (int k in edges)
            if (GeometryMath.CrossesSouth(_e1[k], _n1[k], _e2[k], _n2[k], easting, northing))
                inside = !inside;
        return inside;
    }

    /// <summary>
    /// Does an edge of the polygon run through the band from <paramref name="left"/> to <paramref name="right"/> and
    /// <paramref name="ahead"/> m along <paramref name="heading"/> (square to the two)? One that only touches it, within a
    /// millimetre, does not. Only the edges in the strips the band lies over are looked at.
    /// </summary>
    public bool CrossesBand(Vec2 left, Vec2 right, double heading, double ahead)
    {
        const double inside = 0.001;
        double se = Math.Sin(heading), ce = Math.Cos(heading);
        double lowE = Math.Min(left.Easting, right.Easting) + Math.Min(0, se * ahead);
        double highE = Math.Max(left.Easting, right.Easting) + Math.Max(0, se * ahead);
        double lowN = Math.Min(left.Northing, right.Northing) + Math.Min(0, ce * ahead);
        double highN = Math.Max(left.Northing, right.Northing) + Math.Max(0, ce * ahead);
        if (!(highE >= _minE && lowE <= _maxE && highN >= _minN && lowN <= _maxN)) return false;

        // The band in its own measure: x across from the left corner (to the heading's right), y along the heading.
        double width = (right.Easting - left.Easting) * ce - (right.Northing - left.Northing) * se;
        double x1 = Math.Max(inside, width - inside), y1 = Math.Max(0, ahead - inside);
        int last = Slab(highE, _minE, _slabs.Length);
        for (int s = Slab(lowE, _minE, _slabs.Length); s <= last; s++)
        {
            var edges = _slabs[s];
            WorkCounters.PolygonEdges += edges.Length;
            foreach (int k in edges)
            {
                if (Math.Max(_n1[k], _n2[k]) < lowN || Math.Min(_n1[k], _n2[k]) > highN) continue;
                double pe = _e1[k] - left.Easting, pn = _n1[k] - left.Northing, qe = _e2[k] - left.Easting, qn = _n2[k] - left.Northing;
                if (EntersBand(pe * ce - pn * se, pe * se + pn * ce, qe * ce - qn * se, qe * se + qn * ce, inside, x1, y1)) return true;
            }
        }
        return false;
    }

    /// <summary>Has the stretch from p to q a point with x in x0..x1 and y in 0..y1? (Liang-Barsky.)</summary>
    private static bool EntersBand(double px, double py, double qx, double qy, double x0, double x1, double y1)
    {
        double t0 = 0, t1 = 1, dx = qx - px, dy = qy - py;
        return Clip(-dx, px - x0, ref t0, ref t1) && Clip(dx, x1 - px, ref t0, ref t1)
            && Clip(-dy, py, ref t0, ref t1) && Clip(dy, y1 - py, ref t0, ref t1);

        static bool Clip(double p, double q, ref double t0, ref double t1)
        {
            if (p == 0) return q >= 0;
            double t = q / p;
            if (p < 0) { if (t > t1) return false; if (t > t0) t0 = t; }
            else { if (t < t0) return false; if (t < t1) t1 = t; }
            return true;
        }
    }
}
