// AgOpenWeb
// Copyright (C) 2024-2025 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services.Interfaces;

namespace AgOpenWeb.Services.AutoSteer;

/// <summary>
/// Statistical WAS zero analyzer ported from upstream CSmartWAS.cs.
/// Accumulates steer-angle samples while autosteer is engaged and
/// driving conditions are stable, then recommends a WAS offset
/// based on the median of the distribution. Confidence scoring
/// combines normal-fit, magnitude penalty, and sample-size factor.
/// <para><b>Only where the tractor drives straight</b> (fork only; a tester's Smart WAS, 7 Dec 2026): the wheels are
/// at their true straight when the tractor's own path is straight, whatever the guidance asks, and nowhere else. A
/// reading counts only when the pivot's path from <see cref="StraightHalfM"/> before it to as far after it stays within
/// <see cref="StraightToleranceM"/> of the chord between the two ends (a bend of a radius over 1 km): curves, Go around
/// bends, U-turns, the way back onto a line after a nudge, Tune on Line's moves and AutoSteer joining a line are left
/// out. A reading is judged once the tractor is that far past it (the wheels at its moment make the path after it), so
/// it waits about 10 m before it counts, and one with no path known before it (just after Start or Apply, a jump of
/// the position) is left out. Upstream took every reading on a line within 0.5 m: on a slope with short runs, and
/// pressed four more times in 44 s, it moved a tester's zero 1.5° and the tractor then ran 10 cm beside its line on
/// both ways while sowing.</para>
/// <para><b>After Apply it starts again</b>: the readings kept are let go (they were taken with the zero before), so
/// Apply is offered again only with <see cref="MIN_SAMPLES"/> new ones. Upstream shifted the old ones by the offset
/// applied and offered Apply again at once, and each press took in the tractor's own way back to its line.</para>
/// <para><b>Threads</b>: <see cref="AddSample"/> on the PGN 253 receive thread (under AutoSteerService's steer data
/// lock), <see cref="AddPosition"/> on the GPS cycle's thread (AutoSteerService.ProcessSimulatedPosition), the commands
/// on the host loop; all of the state is under <c>_dataLock</c>. Whether a section is on is read from section control
/// without its owner's thread (the 100 Hz control tick): a reading a tick late is a share of a statistic.</para>
/// </summary>
public sealed class SmartWasCalibrationService : ISmartWasCalibrationService
{
    // Buffer sizing
    private const int MAX_SAMPLES = 2000;
    private const int MIN_SAMPLES = 200;

    // Gating thresholds — converted from upstream's km/h and mm to AgOpenWeb's m/s and m.
    private const double MIN_SPEED_MPS = 2.0 / 3.6;   // 2 km/h ≈ 0.5556 m/s
    private const double MAX_DIST_OFF_M = 0.5;        // 500 mm
    private const double MAX_ANGLE_DEG = 15.0;

    /// <summary>How far the path is looked at before a reading and after it (fork).</summary>
    public const double StraightHalfM = 10.0;

    /// <summary>How far the path may be from the chord of those 20 m (fork): 5 cm is a bend of a radius over 1 km, a
    /// wheel angle under 0.15° on a 2.7 m wheelbase, and well over an RTK fix's noise.</summary>
    public const double StraightToleranceM = 0.05;

    // The chord of the 20 m must be at least this share of them: a path that turned back (reversing) is not straight.
    private const double MinChordShare = 0.9;

    // A point of the path every 0.25 m at least; a step over 5 m is a jump (another field's plane, the simulator moved).
    private const double PathStepM = 0.25;
    private const double PathJumpM = 5.0;
    private const int PathCapacity = 512;     // 128 m at least: a reading needs 20 m of it.
    private const int PendingCapacity = 1024; // 10 m at 2 km/h and 10 readings a second is 180.

    // Confidence scoring weights (sum to 1.0)
    private const double NORMAL_FIT_1SIGMA_WEIGHT = 0.3;
    private const double NORMAL_FIT_2SIGMA_WEIGHT = 0.3;
    private const double MAGNITUDE_WEIGHT = 0.2;
    private const double SIZE_WEIGHT = 0.2;

    private const double EXPECTED_PCT_1SIGMA = 0.68;
    private const double EXPECTED_PCT_2SIGMA = 0.95;
    private const double MAX_OFFSET_DEG = 10.0;

    // Validity gates
    private const double MIN_VALID_CONFIDENCE = 40.0;

    private readonly IAutoSteerService _autoSteerService;
    private readonly ConfigurationStore _configStore;
    private readonly ISectionControlService? _sections;

    // A reading kept, with what it was taken in (for the calibration record).
    private readonly record struct Sample(double Angle, double SpeedMps, bool SectionOn);

    // A reading waiting for the path after it; D is the distance driven when it came.
    private readonly record struct Pending(double Angle, double SpeedMps, bool SectionOn, double D);

    private readonly List<Sample> _history = new(MAX_SAMPLES + 1);
    private readonly Queue<Pending> _pending = new(PendingCapacity);
    private readonly object _dataLock = new();

    // The pivot's path: a ring of points at least PathStepM apart, with the distance driven to each.
    private readonly double[] _pathE = new double[PathCapacity];
    private readonly double[] _pathN = new double[PathCapacity];
    private readonly double[] _pathD = new double[PathCapacity];
    private int _pathStart;
    private int _pathCount;
    // The last position heard (not kept as a point until PathStepM from the last point).
    private double _lastE, _lastN;
    private bool _hasLast;

    private double _meanAngle;
    private double _medianAngle;
    private double _stdDeviation;
    private double _recommendedOffset;
    private double _confidenceLevel;
    private bool _hasValidCalibration;
    private bool _isCollecting;
    private int _notStraight;

    public SmartWasCalibrationService(IAutoSteerService autoSteerService, ConfigurationStore configStore,
        ISectionControlService? sections = null)
    {
        _autoSteerService = autoSteerService;
        _configStore = configStore;
        _sections = sections;
    }

    public bool IsCollecting => _isCollecting;

    public event EventHandler<SmartWasSnapshot>? SnapshotChanged;

    public void Start()
    {
        lock (_dataLock)
        {
            // The path while it was stopped is not known.
            ForgetPathLocked();
            _isCollecting = true;
        }
    }

    public void Stop()
    {
        lock (_dataLock)
        {
            _isCollecting = false;
            ForgetPathLocked();
        }
    }

    public void Reset()
    {
        SmartWasSnapshot snap;
        lock (_dataLock)
        {
            ClearLocked();
            snap = BuildSnapshotLocked();
        }
        SnapshotChanged?.Invoke(this, snap);
    }

    public void AddPosition(double easting, double northing)
    {
        if (!_isCollecting) return;
        if (!double.IsFinite(easting) || !double.IsFinite(northing)) return;

        SmartWasSnapshot snap;
        lock (_dataLock)
        {
            if (!_isCollecting) return;
            if (_hasLast && Math.Sqrt(Sq(easting - _lastE) + Sq(northing - _lastN)) > PathJumpM)
            {
                // Another plane, the simulator put elsewhere: the readings waiting have no path after them.
                ForgetPathLocked();
            }
            _lastE = easting;
            _lastN = northing;
            _hasLast = true;
            if (_pathCount == 0)
            {
                PushPointLocked(easting, northing, 0);
                return;
            }
            int newest = Index(_pathCount - 1);
            double step = Math.Sqrt(Sq(easting - _pathE[newest]) + Sq(northing - _pathN[newest]));
            if (step < PathStepM) return;
            PushPointLocked(easting, northing, _pathD[newest] + step);
            if (!JudgePendingLocked()) return;
            snap = BuildSnapshotLocked();
        }
        SnapshotChanged?.Invoke(this, snap);
    }

    public void AddSample(double steerAngleDegrees, double speedMps, double crossTrackErrorMeters)
    {
        // Outside-lock fast checks. Speed and cross-track error are the caller's
        // own receive-thread values; IsCollecting / IsEngaged are single-field
        // reads that can race by one sample, which is harmless in a 200-sample average.
        if (!_isCollecting) return;
        if (!_autoSteerService.IsEngaged) return;
        if (!(speedMps >= MIN_SPEED_MPS)) return;
        if (!(Math.Abs(crossTrackErrorMeters) <= MAX_DIST_OFF_M)) return;
        if (!(Math.Abs(steerAngleDegrees) <= MAX_ANGLE_DEG)) return;

        // No Invert WAS flip here: the module has already applied the inversion to the
        // reported angle, and the zeroing formula (offset -= angle * cpd) is the same either
        // way (#103, see WasCalibration). Flipping made Smart WAS push the offset the wrong
        // way on inverted sensors.

        bool sectionOn = _sections?.IsAnySectionOn ?? false;
        lock (_dataLock)
        {
            if (!_isCollecting || !_hasLast || _pathCount == 0) return;
            // Waits for the path after it: the distance driven at its moment.
            int newest = Index(_pathCount - 1);
            double d = _pathD[newest] + Math.Sqrt(Sq(_lastE - _pathE[newest]) + Sq(_lastN - _pathN[newest]));
            if (_pending.Count >= PendingCapacity)
                _pending.Dequeue();
            _pending.Enqueue(new Pending(steerAngleDegrees, speedMps, sectionOn, d));
        }
    }

    public void StartAgainAfterApply()
    {
        SmartWasSnapshot snap;
        lock (_dataLock)
        {
            // The readings kept were taken with the zero before, and the tractor now comes back to its line: start
            // with nothing, and offer Apply again only with MIN_SAMPLES readings taken with the new zero.
            ClearLocked();
            snap = BuildSnapshotLocked();
        }
        SnapshotChanged?.Invoke(this, snap);
    }

    public SmartWasSnapshot GetSnapshot()
    {
        lock (_dataLock)
        {
            return BuildSnapshotLocked();
        }
    }

    private void ClearLocked()
    {
        _history.Clear();
        _notStraight = 0;
        ForgetPathLocked();
        _meanAngle = 0;
        _medianAngle = 0;
        _stdDeviation = 0;
        _recommendedOffset = 0;
        _confidenceLevel = 0;
        _hasValidCalibration = false;
    }

    private void ForgetPathLocked()
    {
        _pathStart = 0;
        _pathCount = 0;
        _hasLast = false;
        _pending.Clear();
    }

    private static double Sq(double v) => v * v;

    private int Index(int logical) => (_pathStart + logical) % PathCapacity;

    private void PushPointLocked(double e, double n, double d)
    {
        int i;
        if (_pathCount < PathCapacity)
            i = Index(_pathCount++);
        else
        {
            i = _pathStart;
            _pathStart = (_pathStart + 1) % PathCapacity;
        }
        _pathE[i] = e;
        _pathN[i] = n;
        _pathD[i] = d;
    }

    // Judges the readings the tractor is now StraightHalfM past; true when any was judged.
    private bool JudgePendingLocked()
    {
        double travelled = _pathD[Index(_pathCount - 1)];
        bool judged = false, kept = false;
        while (_pending.Count > 0 && _pending.Peek().D + StraightHalfM <= travelled)
        {
            var p = _pending.Dequeue();
            judged = true;
            if (IsStraightAroundLocked(p.D))
            {
                _history.Add(new Sample(p.Angle, p.SpeedMps, p.SectionOn));
                if (_history.Count > MAX_SAMPLES)
                    _history.RemoveAt(0);
                kept = true;
            }
            else
            {
                _notStraight++;
            }
        }
        if (kept && _history.Count >= MIN_SAMPLES)
            AnalyzeDataLocked();
        return judged;
    }

    /// <summary>The path from <see cref="StraightHalfM"/> before the distance <paramref name="d"/> to as far after it
    /// stays within <see cref="StraightToleranceM"/> of its chord, and the path is known that far back.</summary>
    private bool IsStraightAroundLocked(double d)
    {
        if (_pathCount < 2 || _pathD[Index(0)] > d - StraightHalfM)
            return false;
        int lo = FirstAtOrPastLocked(d - StraightHalfM);
        int hi = FirstAtOrPastLocked(d + StraightHalfM);
        if (lo < 0 || hi < 0 || hi <= lo)
            return false;
        int a = Index(lo), b = Index(hi);
        double ax = _pathE[b] - _pathE[a], ay = _pathN[b] - _pathN[a];
        double chord = Math.Sqrt(ax * ax + ay * ay);
        if (chord < 2 * StraightHalfM * MinChordShare)
            return false;
        for (int k = lo + 1; k < hi; k++)
        {
            int i = Index(k);
            double off = Math.Abs((_pathE[i] - _pathE[a]) * ay - (_pathN[i] - _pathN[a]) * ax) / chord;
            if (off > StraightToleranceM)
                return false;
        }
        return true;
    }

    // The first point of the path at or past the distance d (the distances only grow), -1 for none.
    private int FirstAtOrPastLocked(double d)
    {
        int lo = 0, hi = _pathCount - 1;
        if (_pathD[Index(hi)] < d) return -1;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_pathD[Index(mid)] >= d) hi = mid;
            else lo = mid + 1;
        }
        return lo;
    }

    private SmartWasSnapshot BuildSnapshotLocked()
    {
        int count = _history.Count;
        int sectionOn = 0;
        double speed = 0;
        for (int i = 0; i < count; i++)
        {
            if (_history[i].SectionOn) sectionOn++;
            speed += _history[i].SpeedMps;
        }
        return new SmartWasSnapshot
        {
            IsCollecting = _isCollecting,
            SampleCount = count,
            Mean = _meanAngle,
            Median = _medianAngle,
            StdDev = _stdDeviation,
            RecommendedOffset = _recommendedOffset,
            Confidence = _confidenceLevel,
            HasValidCalibration = _hasValidCalibration,
            NotStraight = _notStraight,
            SectionOnShare = count > 0 && _sections != null ? (double)sectionOn / count : double.NaN,
            MeanSpeedMps = count > 0 ? speed / count : double.NaN,
        };
    }

    private void AnalyzeDataLocked()
    {
        if (_history.Count < MIN_SAMPLES)
        {
            _hasValidCalibration = false;
            return;
        }

        CalculateStatisticsLocked();

        // Recommended offset is the negative of the median: if the operator's
        // wheels-straight zero-point lies at -2.3°, applying +2.3° corrects it.
        _recommendedOffset = -_medianAngle;

        _confidenceLevel = CalculateConfidenceLocked();

        _hasValidCalibration =
            _confidenceLevel > MIN_VALID_CONFIDENCE &&
            Math.Abs(_recommendedOffset) < MAX_OFFSET_DEG;
    }

    private void CalculateStatisticsLocked()
    {
        int count = _history.Count;

        // Mean
        double sum = 0;
        for (int i = 0; i < count; i++) sum += _history[i].Angle;
        _meanAngle = sum / count;

        // Median (sort a copy of the angles; the buffer stays in the order the readings came)
        var sorted = new double[count];
        for (int i = 0; i < count; i++) sorted[i] = _history[i].Angle;
        Array.Sort(sorted);
        _medianAngle = (count % 2 == 0)
            ? (sorted[count / 2 - 1] + sorted[count / 2]) * 0.5
            : sorted[count / 2];

        // Sample standard deviation
        if (count > 1)
        {
            double sumSquares = 0;
            for (int i = 0; i < count; i++)
            {
                double d = _history[i].Angle - _meanAngle;
                sumSquares += d * d;
            }
            _stdDeviation = Math.Sqrt(sumSquares / (count - 1));
        }
        else
        {
            _stdDeviation = 0;
        }
    }

    private double CalculateConfidenceLocked()
    {
        int count = _history.Count;
        if (count < MIN_SAMPLES) return 0;

        int within1Std = 0;
        int within2Std = 0;
        for (int i = 0; i < count; i++)
        {
            double deviation = Math.Abs(_history[i].Angle - _medianAngle);
            if (deviation <= _stdDeviation) within1Std++;
            if (deviation <= 2 * _stdDeviation) within2Std++;
        }

        double pct1 = (double)within1Std / count;
        double pct2 = (double)within2Std / count;

        double score1 = 1 - Math.Abs(pct1 - EXPECTED_PCT_1SIGMA) / EXPECTED_PCT_1SIGMA;
        double score2 = 1 - Math.Abs(pct2 - EXPECTED_PCT_2SIGMA) / EXPECTED_PCT_2SIGMA;
        double magnitudeScore = Math.Max(0, 1 - Math.Abs(_recommendedOffset) / MAX_OFFSET_DEG);
        double sizeFactor = Math.Min(1.0, (double)count / (MIN_SAMPLES * 3));

        double confidence =
            (score1 * NORMAL_FIT_1SIGMA_WEIGHT +
             score2 * NORMAL_FIT_2SIGMA_WEIGHT +
             magnitudeScore * MAGNITUDE_WEIGHT +
             sizeFactor * SIZE_WEIGHT) * 100.0;

        return Math.Max(0, Math.Min(100, confidence));
    }
}
