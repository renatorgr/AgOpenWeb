// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace AgOpenWeb.Models.Base;

/// <summary>
/// A point well inside a field: inside its outer boundary, outside every hole, and as far from all their edges as a
/// look along <see cref="Lines"/> lines across the field finds (fork only). A treatment record names where it was applied
/// with such a point when there is no parcel number (Implementing Regulation (EU) 2023/564: the parcel of the area aid
/// application, else a way the Member State accepts, such as coordinates). The centre of the boundary's box, or its
/// centroid, can lie outside an L-shaped or curved field; a point on the edge says little about which field it is.
/// Pure: plane metres in, plane metres out.
/// </summary>
public static class InteriorPoint
{
    /// <summary>How many lines across the field are looked along.</summary>
    public const int Lines = 64;

    /// <summary>The point, easting and northing on the field's plane, with its distance to the nearest edge; null when the
    /// outer ring has fewer than 3 points, a point that is not a number, or no ground inside (every look found none).</summary>
    public static (double Easting, double Northing, double Clearance)? Of(
        IReadOnlyList<(double E, double N)> outer, IReadOnlyList<IReadOnlyList<(double E, double N)>>? holes = null)
    {
        if (outer == null || outer.Count < 3) return null;
        var rings = new List<IReadOnlyList<(double E, double N)>> { outer };
        if (holes != null)
            foreach (var h in holes)
                if (h != null && h.Count >= 3) rings.Add(h);
        double minN = double.PositiveInfinity, maxN = double.NegativeInfinity;
        foreach (var ring in rings)
            foreach (var (e, n) in ring)
            {
                if (!double.IsFinite(e) || !double.IsFinite(n)) return null;
                if (ring == outer) { minN = Math.Min(minN, n); maxN = Math.Max(maxN, n); }
            }
        if (!(maxN > minN)) return null;

        (double E, double N, double C)? best = null;
        var crossings = new List<double>();
        for (int i = 0; i < Lines; i++)
        {
            double y = minN + (i + 0.5) * (maxN - minN) / Lines;
            crossings.Clear();
            foreach (var ring in rings)
                for (int a = 0, b = ring.Count - 1; a < ring.Count; b = a++)
                {
                    var (ea, na) = ring[a];
                    var (eb, nb) = ring[b];
                    if ((na > y) == (nb > y)) continue;
                    crossings.Add(ea + (y - na) * (eb - ea) / (nb - na));
                }
            crossings.Sort();
            // Even-odd over the outer ring and the holes together: each pair of crossings is a stretch inside.
            for (int k = 0; k + 1 < crossings.Count; k += 2)
            {
                double x = (crossings[k] + crossings[k + 1]) / 2;
                if (!(crossings[k + 1] > crossings[k])) continue;
                double c = Clearance(rings, x, y);
                if (best == null || c > best.Value.C) best = (x, y, c);
            }
        }
        return best is { } p ? (p.E, p.N, p.C) : null;
    }

    private static double Clearance(List<IReadOnlyList<(double E, double N)>> rings, double x, double y)
    {
        double least = double.PositiveInfinity;
        foreach (var ring in rings)
            for (int a = 0, b = ring.Count - 1; a < ring.Count; b = a++)
            {
                var (ea, na) = ring[b];
                var (eb, nb) = ring[a];
                double de = eb - ea, dn = nb - na, len2 = de * de + dn * dn;
                double t = len2 > 0 ? Math.Clamp(((x - ea) * de + (y - na) * dn) / len2, 0, 1) : 0;
                double ex = ea + t * de - x, ny = na + t * dn - y;
                least = Math.Min(least, ex * ex + ny * ny);
            }
        return Math.Sqrt(least);
    }
}
