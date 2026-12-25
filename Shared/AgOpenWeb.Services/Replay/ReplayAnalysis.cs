// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

namespace AgOpenWeb.Services.Replay;

/// <summary>
/// What the replay works out of the rows of a stretch: where the implement was from the pass, the implement of the other
/// record beside each of the tractor's rows, and what each pass came to. Pure: rows in, rows and passes out.
/// </summary>
internal static class ReplayAnalysis
{
    /// <summary>Rows of the same pass this far apart in time are still one drive of it.</summary>
    public const double SamePassGapS = 5;
    /// <summary>A drive of a pass shorter than this is not in the table.</summary>
    public const double MinPassMetres = 20;
    /// <summary>A pass is counted from where the tractor first came this near it: the way onto the line is not the pass.</summary>
    public const double OnLineM = 0.30;
    /// <summary>The first metres of a pass that are not counted, as the implement is still swinging in behind the tractor
    /// after the turn; a pass too short for it is counted whole.</summary>
    public const double SettleM = 25;
    /// <summary>The share of the way within this distance of the pass is given.</summary>
    public const double WithinM = 0.05;
    /// <summary>An implement's row this far in time from the tractor's is not of the same moment.</summary>
    public const double SameMomentS = 0.6;

    private const double PointEveryM = 0.2;
    // The line at a place is taken from the points this far either side of it: the way it goes, and its place.
    private const int WayPoints = 5, PlacePoints = 2;
    // The implement may be this far before the first row of its pass (a trailed one, as the tractor comes onto it).
    private const double BeforeStartM = 15;

    /// <summary>
    /// The implement's working centre from its pass (<see cref="ReplayRow.ImplementOffM"/>), + right of travel. The records do
    /// not hold the pass's line, but each row says how far the tractor was from it: the tractor's place less that distance,
    /// across its heading, is a point of the line, and those points, one drive of a pass at a time, are the line the
    /// implement is measured from. On a straight line they lie within a millimetre of one another's line.
    /// </summary>
    public static void FillImplementOffLine(ReplayRow[] rows)
    {
        var points = new List<(double E, double N)>();
        var at = new List<(int Row, int Point)>();
        int i = 0;
        while (i < rows.Length)
        {
            int end = DriveEnd(rows, i, steered: false);
            if (end == i) { i++; continue; }
            Line(rows, i, end, points, at);
            foreach (var (row, point) in at)
                rows[row].ImplementOffM = OffLine(points, point, rows[row]);
            i = end;
        }
    }

    // The row after the last one of the drive of a pass that starts at `from`; `from` itself when no pass starts there.
    private static int DriveEnd(ReplayRow[] rows, int from, bool steered)
    {
        if (!OnPass(rows[from], steered)) return from;
        int last = from;
        for (int k = from + 1; k < rows.Length && rows[k].T - rows[last].T <= SamePassGapS; k++)
        {
            if (!OnPass(rows[k], steered)) continue;
            if (rows[k].Pass != rows[from].Pass) break;
            last = k;
        }
        return last + 1;
    }

    private static bool OnPass(in ReplayRow r, bool steered = false) =>
        r.Pass != ReplayRow.NoPass && double.IsFinite(r.OffM) && double.IsFinite(r.HeadingDeg)
        && (!steered || r.AutoSteer && !r.InTurn);

    private static void Line(ReplayRow[] rows, int from, int to, List<(double E, double N)> points, List<(int, int)> at)
    {
        points.Clear();
        at.Clear();
        double sumE = 0, sumN = 0, firstE = 0, firstN = 0;
        int count = 0;
        for (int k = from; k < to; k++)
        {
            if (!OnPass(rows[k])) continue;
            var (sin, cos) = Math.SinCos(rows[k].HeadingDeg * Math.PI / 180);
            double e = rows[k].E - rows[k].OffM * cos, n = rows[k].N + rows[k].OffM * sin;
            if (count > 0 && Hypot(e - firstE, n - firstN) >= PointEveryM)
            {
                points.Add((sumE / count, sumN / count));
                sumE = sumN = 0;
                count = 0;
            }
            if (count == 0) (firstE, firstN) = (e, n);
            sumE += e;
            sumN += n;
            count++;
            at.Add((k, points.Count));
        }
        if (count > 0) points.Add((sumE / count, sumN / count));
    }

    private static double OffLine(List<(double E, double N)> points, int start, in ReplayRow row)
    {
        double e = row.ImplementE, n = row.ImplementN;
        if (points.Count < 2 || !double.IsFinite(e) || !double.IsFinite(n)) return double.NaN;
        // From the tractor's own place on the line to the point nearest the implement: a little behind it, or ahead.
        int near = start;
        double best = Hypot(e - points[near].E, n - points[near].N);
        foreach (int way in (ReadOnlySpan<int>)[-1, 1])
        {
            int misses = 0;
            for (int k = start + way; k >= 0 && k < points.Count && misses < 3; k += way)
            {
                double d = Hypot(e - points[k].E, n - points[k].N);
                if (d < best) { best = d; near = k; misses = 0; }
                else misses++;
            }
        }
        var a = points[Math.Max(0, near - WayPoints)];
        var b = points[Math.Min(points.Count - 1, near + WayPoints)];
        double wayE = b.E - a.E, wayN = b.N - a.N, length = Hypot(wayE, wayN);
        if (length < PointEveryM / 2) return double.NaN;
        wayE /= length;
        wayN /= length;
        // + right of the way the tractor faces, also where it drove backwards.
        var (sin, cos) = Math.SinCos(row.HeadingDeg * Math.PI / 180);
        if (wayE * sin + wayN * cos < 0) (wayE, wayN) = (-wayE, -wayN);
        double placeE = 0, placeN = 0;
        int from = Math.Max(0, near - PlacePoints), to = Math.Min(points.Count - 1, near + PlacePoints);
        for (int k = from; k <= to; k++) { placeE += points[k].E; placeN += points[k].N; }
        double dE = e - placeE / (to - from + 1), dN = n - placeN / (to - from + 1);
        return Math.Abs(dE * wayE + dN * wayN) > BeforeStartM ? double.NaN : dE * wayN - dN * wayE;
    }

    /// <summary>
    /// Puts the implement of <paramref name="implement"/> beside the tractor of <paramref name="rows"/>. The implement's
    /// rows are written up to half a second after their moment, so its place is not taken as it is: it is where it stood
    /// from the tractor of its own row, put on the tractor of the row nearest in time.
    /// </summary>
    public static void AttachImplement(ReplayRow[] rows, ReplayRow[] implement)
    {
        int k = 0;
        for (int i = 0; i < rows.Length; i++)
        {
            while (k + 1 < implement.Length
                && Math.Abs(implement[k + 1].T - rows[i].T) <= Math.Abs(implement[k].T - rows[i].T)) k++;
            if (k >= implement.Length || Math.Abs(implement[k].T - rows[i].T) > SameMomentS) continue;
            ref readonly var from = ref implement[k];
            ref var r = ref rows[i];
            r.ImplementRollDeg = from.ImplementRollDeg;
            r.ImplementOffM = from.ImplementOffM;
            r.WorkInput = from.WorkInput;
            r.LineShiftM = from.LineShiftM;
            if (r.Pass != ReplayRow.NoPass && double.IsFinite(from.LineShiftM)) r.OffM += from.LineShiftM;
            var (sin, cos) = Math.SinCos(from.HeadingDeg * Math.PI / 180);
            double dE = from.ImplementE - from.E, dN = from.ImplementN - from.N;
            double ahead = dE * sin + dN * cos, right = dE * cos - dN * sin;
            (sin, cos) = Math.SinCos(r.HeadingDeg * Math.PI / 180);
            r.ImplementE = r.E + ahead * sin + right * cos;
            r.ImplementN = r.N + ahead * cos - right * sin;
            r.ImplementHeadingDeg = r.HeadingDeg + from.ImplementHeadingDeg - from.HeadingDeg;
        }
    }

    /// <summary>
    /// What each pass driven with AutoSteer came to, one entry for each time it was driven. Everything is weighed by the way
    /// driven, so standing on a pass counts nothing, and counted from <see cref="SettleM"/> after the tractor came onto the
    /// line (<see cref="OnLineM"/>). Where the implement's WORK input is known, only the way in work counts; a pass driven
    /// with it lifted all the way is given all the same and says so.
    /// </summary>
    public static List<ReplayPass> Passes(ReplayRow[] rows)
    {
        var found = new List<ReplayPass>();
        int i = 0;
        while (i < rows.Length)
        {
            int end = DriveEnd(rows, i, steered: true);
            if (end == i) { i++; continue; }
            var pass = Sum(rows, i, end, SettleM, workOnly: true) ?? Sum(rows, i, end, 0, workOnly: true)
                ?? Sum(rows, i, end, SettleM, workOnly: false) ?? Sum(rows, i, end, 0, workOnly: false);
            if (pass is not null) found.Add(pass);
            i = end;
        }
        return found;
    }

    private static ReplayPass? Sum(ReplayRow[] rows, int from, int to, double settleM, bool workOnly)
    {
        var tractor = new Weighed();
        var implement = new Weighed();
        var tractorRoll = new Weighed();
        var implementRoll = new Weighed();
        double onLineM = 0, metres = 0, seconds = 0, start = double.NaN, counted = double.NaN, end = double.NaN;
        bool lifted = false;
        int before = from;
        for (int k = from + 1; k < to; k++)
        {
            double way = Hypot(rows[k].E - rows[before].E, rows[k].N - rows[before].N), dt = rows[k].T - rows[before].T;
            // Steps of a tenth of a metre at least: a receiver's noise while standing is no way driven.
            if (way < 0.1) { if (dt > 1) before = k; continue; }
            before = k;
            if (dt > SamePassGapS || !OnPass(rows[k], steered: true)) continue;
            if (double.IsNaN(start))
            {
                if (!(Math.Abs(rows[k].OffM) <= OnLineM)) continue;
                start = rows[k].T - dt;
            }
            end = rows[k].T;
            onLineM += way;
            if (onLineM <= settleM) continue;
            if (rows[k].WorkInput == 0)
            {
                if (workOnly) continue;
                lifted = true;
            }
            if (double.IsNaN(counted)) counted = rows[k].T - dt;
            metres += way;
            seconds += dt;
            tractor.Add(rows[k].OffM, way);
            implement.Add(rows[k].ImplementOffM, way);
            tractorRoll.Add(rows[k].RollDeg, way);
            implementRoll.Add(rows[k].ImplementRollDeg, way);
        }
        if (metres < MinPassMetres) return null;
        return new ReplayPass(rows[from].Pass, start, end, counted, metres, seconds > 0 ? metres / seconds * 3.6 : double.NaN,
            tractor.Mean, tractor.Furthest, tractor.Within, implement.Mean, implement.Furthest, implement.Within,
            tractorRoll.Mean, implementRoll.Mean, lifted);
    }

    private struct Weighed
    {
        private double _sum, _way, _within, _furthest;

        public void Add(double value, double way)
        {
            if (!double.IsFinite(value)) return;
            _sum += value * way;
            _way += way;
            if (Math.Abs(value) <= WithinM) _within += way;
            if (Math.Abs(value) > Math.Abs(_furthest)) _furthest = value;
        }

        public readonly double Mean => _way > 0 ? _sum / _way : double.NaN;
        public readonly double Furthest => _way > 0 ? _furthest : double.NaN;
        public readonly double Within => _way > 0 ? _within / _way : double.NaN;
    }

    private static double Hypot(double a, double b) => Math.Sqrt(a * a + b * b);
}
