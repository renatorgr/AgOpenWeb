// AgOpenWeb
// Copyright (C) 2024-2025 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;

namespace AgOpenWeb.Services.Interfaces;

/// <summary>
/// Smart WAS (Wheel Angle Sensor) automatic zero calibration.
/// Accumulates steer-angle samples while autosteer is engaged and the
/// vehicle is driving cleanly, then recommends a WAS offset based on
/// statistical analysis of the distribution.
///
/// Ported from upstream CSmartWAS.cs. Complementary to the manual
/// one-shot zero in WasCalibrationStepViewModel — operators may use
/// either workflow.
/// </summary>
public interface ISmartWasCalibrationService
{
    /// <summary>Begin accumulating samples (still gated by IsEngaged + speed + XTE). Fork: publishes the snapshot; while
    /// it already collects, changes nothing (Sourcery on fork #657).</summary>
    void Start();

    /// <summary>Pause accumulation. Existing samples and analysis are preserved. Fork: the samples still waiting for the
    /// path after them are left out, and the snapshot is published.</summary>
    void Stop();

    /// <summary>Clear the buffer and zero all analysis results.</summary>
    void Reset();

    /// <summary>
    /// Add a steer-angle sample (degrees) with the vehicle speed (m/s) and cross-track
    /// error (m) the caller holds for the same moment. Called from
    /// AutoSteerService.ProcessSteerData on the UDP receive thread. Internally gated:
    /// rejects unless IsCollecting and the sample passes the speed/XTE/angle/engaged
    /// thresholds. Fork: a sample that passes waits until the tractor has driven 10 m on, and is kept only when the
    /// tractor's path (<see cref="AddPosition"/>) was straight 10 m before it and after it.
    /// </summary>
    void AddSample(double steerAngleDegrees, double speedMps, double crossTrackErrorMeters);

    /// <summary>
    /// The pivot's position in the field's plane (m), once a fix, from the GPS cycle's thread
    /// (AutoSteerService.ProcessSimulatedPosition): the path the samples are judged straight on. A step over 2 m, or more
    /// than a second, since the last fix is a gap: the samples waiting are left out. So is a fix not
    /// <paramref name="measuredBy"/> (turned down by the fix checks, moved by the RTK hold: Sourcery on fork #657), and
    /// no sample is taken until a fix that is. Fork only.
    /// </summary>
    void AddPosition(double easting, double northing, bool measuredBy);

    /// <summary>
    /// Takes the calibration to apply and starts again with no samples, in one step: true with its snapshot when it is
    /// valid and of the steering set-up in use (the vehicle and tool profiles, the WAS offset, counts per degree,
    /// Ackermann, Invert WAS), so a second Apply finds nothing, and Apply is offered again only with 200 samples taken
    /// with the new zero; false with nothing taken otherwise (one of another set-up is let go). Publishes the snapshot
    /// left. Fork (Sourcery on fork #657); upstream shifted the buffer by the offset (ApplyOffsetCorrection) and offered
    /// Apply again at once.
    /// </summary>
    bool TakeForApply(out SmartWasSnapshot taken);

    /// <summary>Atomic snapshot of the current analysis state for UI consumption.</summary>
    SmartWasSnapshot GetSnapshot();

    /// <summary>True if Start has been called and Stop hasn't.</summary>
    bool IsCollecting { get; }

    /// <summary>
    /// Fired on the UDP receive thread after each AnalyzeData() pass.
    /// Fork: on the GPS cycle's thread when a sample is judged, on the receive thread when a full queue lets one go, and
    /// on the host loop at Start, Stop, Reset and Apply.
    /// Subscribers MUST marshal to UI thread before mutating INPC
    /// properties (Dispatcher.UIThread.Post). See PR #320 for the
    /// canonical reference on the cross-thread INPC hazard.
    /// </summary>
    event EventHandler<SmartWasSnapshot>? SnapshotChanged;
}

/// <summary>
/// Atomic results bundle. All values reflect the buffer state at the
/// moment GetSnapshot() (or SnapshotChanged) was produced.
/// </summary>
public readonly struct SmartWasSnapshot
{
    /// <summary>Grows with every snapshot the service makes (fork): one that arrives after a newer one is older (each
    /// is published outside the service's lock, from three threads) and is left.</summary>
    public long Version { get; init; }

    public bool IsCollecting { get; init; }
    public int SampleCount { get; init; }
    public double Mean { get; init; }
    public double Median { get; init; }
    public double StdDev { get; init; }

    /// <summary>Recommended WAS offset in degrees (sign already negated from median).</summary>
    public double RecommendedOffset { get; init; }

    /// <summary>0..100. Above 40 with |offset| &lt; 10° qualifies as a usable calibration.</summary>
    public double Confidence { get; init; }

    /// <summary>True when Confidence &gt; 40 and |RecommendedOffset| &lt; 10.</summary>
    public bool HasValidCalibration { get; init; }

    /// <summary>Samples left out since the last Apply or Reset because the tractor's path was not seen straight
    /// 10 m before and after them (fork): a bend, no path known before them, a gap in the fixes, no path seen when they
    /// came (a fix it may not measure by). In what <see cref="ISmartWasCalibrationService.TakeForApply"/> hands over,
    /// the samples still waiting for the path after them, which Apply lets go, are counted too.</summary>
    public int NotStraight { get; init; }

    /// <summary>The share of the samples kept taken with a section on (0 to 1); NaN with none, or with no section
    /// control to ask (fork). Kept in the calibration record: the angle the wheels need to go straight changes with
    /// the implement's load.</summary>
    public double SectionOnShare { get; init; }

    /// <summary>The mean speed of the samples kept, m/s; NaN with none (fork).</summary>
    public double MeanSpeedMps { get; init; }

    /// <summary>The counts per degree of the steering set-up the samples were taken in, 0 with none (fork). What
    /// <see cref="ISmartWasCalibrationService.TakeForApply"/> hands over is turned into WAS counts by it: the set-up was
    /// checked to be the one in use in the same step (Sourcery on fork #657).</summary>
    public double CountsPerDegree { get; init; }
}
