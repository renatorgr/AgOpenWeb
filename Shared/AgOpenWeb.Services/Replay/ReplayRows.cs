// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Text;

namespace AgOpenWeb.Services.Replay;

/// <summary>
/// The rows of the two records as <see cref="ReplayRow"/>s: <c>DayLogs/gps_*.csv</c> (<c>GpsDataRecorder.Header</c>) and
/// <c>ImplementGps/ImplementGps_*.csv</c> (<c>ImplementGpsLog.Header</c>). A row with no time or no place for the tractor is
/// passed over.
/// </summary>
internal sealed class ReplayRows : IDisposable
{
    private readonly ReplayCsv _csv;
    private readonly ReplaySource _source;
    private readonly double _utcOffsetS;
    private readonly int[] _c;

    private static readonly string[] GpsColumns =
        ["timestamp", "easting", "northing", "heading", "speed", "fix", "roll", "xte", "has_guidance", "paths_away",
         "autosteer", "yt_executing", "sentence"];
    private static readonly string[] ImplementColumns =
        ["tablet_utc", "pivot_e", "pivot_n", "tractor_heading", "tractor_speed_kmh", "tractor_fix", "tractor_roll", "xte_cm",
         "pass", "autosteer", "line_shift_cm", "work_e", "work_n", "impl_heading", "impl_roll_used", "impl_work_input",
         "impl_lat", "impl_lon", "antenna_e", "antenna_n", "impl_fix"];

    /// <param name="utcOffset">Local time less UTC on that day: both records' times are UTC, the day is a local one.</param>
    public ReplayRows(string path, ReplaySource source, TimeSpan utcOffset, long from = 0, long to = -1)
    {
        _csv = new ReplayCsv(path, from, to);
        _source = source;
        _utcOffsetS = utcOffset.TotalSeconds;
        _c = Array.ConvertAll(source == ReplaySource.Gps ? GpsColumns : ImplementColumns, _csv.Column);
    }

    public ReplayRow Row { get; private set; }
    public long RowAt => _csv.LineAt;
    public long NextAt => _csv.NextAt;

    /// <summary>Goes to the next row that has a time and a place for the tractor.</summary>
    public bool Next()
    {
        while (_csv.Next())
        {
            var row = _source == ReplaySource.Gps ? Gps() : Implement();
            if (!double.IsFinite(row.T) || !double.IsFinite(row.E) || !double.IsFinite(row.N)) continue;
            Row = row;
            return true;
        }
        return false;
    }

    private ReplayRow Gps()
    {
        var r = ReplayRow.Empty;
        r.T = TimeOfDay(_csv.Field(_c[0]));
        r.E = _csv.Number(_c[1]);
        r.N = _csv.Number(_c[2]);
        r.HeadingDeg = _csv.Number(_c[3]);
        r.SpeedKmh = _csv.Number(_c[4]) * 3.6;
        r.Fix = Whole(_csv.Number(_c[5]));
        r.RollDeg = _csv.Number(_c[6]);
        r.AutoSteer = _csv.IsOne(_c[10]);
        r.InTurn = _csv.IsOne(_c[11]);
        r.Simulator = _csv.Field(_c[12]).SequenceEqual("SIM"u8);
        if (_csv.IsOne(_c[8]) && !r.InTurn)
        {
            r.OffM = _csv.Number(_c[7]);
            double pass = _csv.Number(_c[9]);
            r.Pass = double.IsNaN(pass) ? ReplayRow.NoPass : (int)pass;
        }
        return r;
    }

    private ReplayRow Implement()
    {
        var r = ReplayRow.Empty;
        // 2026-12-24T12:27:08.983Z
        var utc = _csv.Field(_c[0]);
        r.T = utc.Length > 11 && utc[10] == 'T' ? TimeOfDay(utc[11..].TrimEnd((byte)'Z')) : double.NaN;
        r.E = _csv.Number(_c[1]);
        r.N = _csv.Number(_c[2]);
        r.HeadingDeg = _csv.Number(_c[3]);
        r.SpeedKmh = _csv.Number(_c[4]);
        r.Fix = Whole(_csv.Number(_c[5]));
        r.RollDeg = _csv.Number(_c[6]);
        r.Pass = ReplayRow.ParsePass(_csv.Field(_c[8]));
        r.AutoSteer = _csv.IsOne(_c[9]);
        // no pass with AutoSteer on: a U-turn, a way onto a line, contour (ImplementGpsService.OnCycle)
        r.InTurn = r.AutoSteer && r.Pass == ReplayRow.NoPass;
        r.LineShiftM = _csv.Number(_c[10]) / 100;
        // The guidance is given the tractor less the shift, so the distance from the pass itself is the two together.
        if (r.Pass != ReplayRow.NoPass)
            r.OffM = _csv.Number(_c[7]) / 100 + (double.IsNaN(r.LineShiftM) ? 0 : r.LineShiftM);
        r.ImplementE = _csv.Number(_c[11]);
        r.ImplementN = _csv.Number(_c[12]);
        r.ImplementHeadingDeg = _csv.Number(_c[13]);
        r.ImplementRollDeg = _csv.Number(_c[14]);
        var work = _csv.Field(_c[15]);
        r.WorkInput = work.Length != 1 ? -1 : work[0] == '1' ? 1 : 0;
        return r;
    }

    /// <summary>Where the implement's antenna was on the ground and on the field's plane, for finding the field of a day
    /// with no log: null unless this row has both, RTK fixed.</summary>
    public (double Lat, double Lon, double E, double N)? AntennaPlace()
    {
        if (_source != ReplaySource.Implement || _csv.Number(_c[20]) != 4) return null;
        double lat = _csv.Number(_c[16]), lon = _csv.Number(_c[17]), e = _csv.Number(_c[18]), n = _csv.Number(_c[19]);
        return double.IsFinite(lat + lon + e + n) ? (lat, lon, e, n) : null;
    }

    // "17:33:00.814" as seconds of the local day.
    private double TimeOfDay(ReadOnlySpan<byte> text)
    {
        if (text.Length < 8 || text[2] != ':' || text[5] != ':'
            || !Utf8Parser.TryParse(text[..2], out int h, out int a) || a != 2 || h > 23
            || !Utf8Parser.TryParse(text[3..5], out int m, out int b) || b != 2 || m > 59
            || !Utf8Parser.TryParse(text[6..], out double s, out int c) || c != text.Length - 6 || !(s is >= 0 and < 61))
            return double.NaN;
        double t = h * 3600 + m * 60 + s + _utcOffsetS;
        return t < 0 ? t + 86400 : t >= 86400 ? t - 86400 : t;
    }

    private static int Whole(double v) => double.IsNaN(v) ? 0 : (int)v;

    public void Dispose() => _csv.Dispose();
}
