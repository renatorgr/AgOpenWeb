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
    /// <summary>Begin accumulating samples (still gated by IsEngaged + speed + XTE).</summary>
    void Start();

    /// <summary>Pause accumulation. Existing samples and analysis are preserved.</summary>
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
    /// (AutoSteerService.ProcessSimulatedPosition): the path the samples are judged straight on. Fork only.
    /// </summary>
    void AddPosition(double easting, double northing);

    /// <summary>
    /// Start again with no samples after the ViewModel wrote the recommended offset to the vehicle config and pushed
    /// PGN 252: the samples kept were taken with the zero before, and the tractor now comes back to its line, so
    /// Apply is offered again only with 200 samples taken with the new zero. Fork; upstream shifted the buffer by the
    /// offset (ApplyOffsetCorrection) and offered Apply again at once.
    /// </summary>
    void StartAgainAfterApply();

    /// <summary>Atomic snapshot of the current analysis state for UI consumption.</summary>
    SmartWasSnapshot GetSnapshot();

    /// <summary>True if Start has been called and Stop hasn't.</summary>
    bool IsCollecting { get; }

    /// <summary>
    /// Fired on the UDP receive thread after each AnalyzeData() pass.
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

    /// <summary>Samples left out since the last Apply or Reset because the tractor's path was not straight
    /// 10 m before and after them (fork).</summary>
    public int NotStraight { get; init; }

    /// <summary>The share of the samples kept taken with a section on (0 to 1); NaN with none, or with no section
    /// control to ask (fork). Kept in the calibration record: the angle the wheels need to go straight changes with
    /// the implement's load.</summary>
    public double SectionOnShare { get; init; }

    /// <summary>The mean speed of the samples kept, m/s; NaN with none (fork).</summary>
    public double MeanSpeedMps { get; init; }
}
