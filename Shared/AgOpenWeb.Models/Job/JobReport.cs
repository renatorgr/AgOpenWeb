// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;

namespace AgOpenWeb.Models.Job;

/// <summary>
/// What a job's report counts while the job is open (fork only; <c>JobReportService</c>), kept in its job.json as
/// <c>report</c>: the way driven, the U-turns, the ground worked, the time moving and how much of it RTK fixed, AutoSteer
/// engaged and off (with why), the NTRIP connection lost, the work switch's changes and the litres the sprayer's module
/// counted. One object replaced whole: the host loop writes it every second while the coverage autosave writes job.json
/// from a worker thread. A tester wrote his day reports by hand from the logs (Dec 2026); the report has them in the app.
/// </summary>
/// <param name="DistanceM">The way the tractor drove while the job was open, m (a step over 5 m between two looks is a
/// jump, not driven).</param>
/// <param name="UTurns">U-turns driven to their end.</param>
/// <param name="WorkedSqM">The implement's strips while the job was open, overlap counted each time (the field card's
/// Worked), m².</param>
/// <param name="MovingSeconds">Seconds with the tractor over 1 km/h.</param>
/// <param name="RtkFixedSeconds">Of those, with the fix RTK fixed (quality 4).</param>
/// <param name="RtkFloatSeconds">Of those, with RTK float (quality 5).</param>
/// <param name="AutoSteerSeconds">Of those, with AutoSteer on.</param>
/// <param name="AutoSteerOffs">AutoSteer going off (by the app or the operator).</param>
/// <param name="OffReasons">Why it went off, the most kept (<see cref="MaxReasons"/>; the rest under "Other").</param>
/// <param name="NtripDrops">The NTRIP stream lost while it was on.</param>
/// <param name="WorkChanges">The work switch going from in work to lifted or back.</param>
/// <param name="WorkShortDrops">Of those, lifted for under 2 s with the tractor moving: a sensor that let go.</param>
/// <param name="Litres">Litres the sprayer's module counted while the job was open.</param>
/// <param name="FirstMovingAt">When the tractor first moved in the job (local time).</param>
/// <param name="LastMovingAt">When it last moved in the job (local time).</param>
/// <param name="CoveredSqM">The ground covered at the last look, overlap counted once (the field card's Actual), m²; 0 for
/// a report from before it was kept.</param>
public sealed record JobReport(
    double DistanceM,
    int UTurns,
    double WorkedSqM,
    double MovingSeconds,
    double RtkFixedSeconds,
    double RtkFloatSeconds,
    double AutoSteerSeconds,
    int AutoSteerOffs,
    IReadOnlyList<JobReportReason> OffReasons,
    int NtripDrops,
    int WorkChanges,
    int WorkShortDrops,
    double Litres,
    DateTime? FirstMovingAt,
    DateTime? LastMovingAt,
    double CoveredSqM = 0)
{
    /// <summary>The most rows of reasons, <see cref="OtherReason"/> one of them: a new reason past the others is counted
    /// there.</summary>
    public const int MaxReasons = 20;

    /// <summary>Where the reasons past <see cref="MaxReasons"/> go.</summary>
    public const string OtherReason = "Other";

    /// <summary>The longest reason kept, characters.</summary>
    public const int MaxReasonLength = 160;

    /// <summary>A job with nothing counted yet.</summary>
    public static JobReport None { get; } =
        new(0, 0, 0, 0, 0, 0, 0, 0, Array.Empty<JobReportReason>(), 0, 0, 0, 0, null, null);

    /// <summary>This report with one more AutoSteer off for <paramref name="reason"/>.</summary>
    public JobReport WithOff(string reason)
    {
        reason = string.IsNullOrWhiteSpace(reason) ? OtherReason : reason.Trim();
        if (reason.Length > MaxReasonLength) reason = reason[..MaxReasonLength];
        var list = new List<JobReportReason>(OffReasons);
        int at = list.FindIndex(r => r.Reason == reason);
        // Nineteen kept apart and "Other": never more than MaxReasons rows.
        if (at < 0 && reason != OtherReason && list.Count(r => r.Reason != OtherReason) >= MaxReasons - 1)
        {
            reason = OtherReason;
            at = list.FindIndex(r => r.Reason == reason);
        }
        if (at >= 0) list[at] = list[at] with { Count = list[at].Count + 1 };
        else list.Add(new JobReportReason(reason, 1));
        return this with { AutoSteerOffs = AutoSteerOffs + 1, OffReasons = list.OrderByDescending(r => r.Count).ToArray() };
    }
}

/// <summary>Why AutoSteer went off, and how many times.</summary>
public sealed record JobReportReason(string Reason, int Count);
