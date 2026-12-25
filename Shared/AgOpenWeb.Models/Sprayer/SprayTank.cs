// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;

namespace AgOpenWeb.Models.Sprayer;

/// <summary>A place in a field kept by the tank: where spraying stopped before a refill (the field's plane, m).</summary>
public sealed record SprayTankMark(string Field, double Easting, double Northing);

/// <summary>
/// What a sprayer's tank holds since it was last filled (fork only; <c>SprayTankService</c>), kept in the data folder so a
/// restart in the middle of a tank does not lose it. Pure: <see cref="Step"/> gives the next one.
/// </summary>
/// <param name="StartL">Litres in the tank when it was filled (or as typed).</param>
/// <param name="FilledAt">When (local time).</param>
/// <param name="MeasuredL">Litres the sprayer's module counted since.</param>
/// <param name="EstimatedL">Litres worked out from the ground sprayed since, for the time nothing was counted.</param>
/// <param name="PendingL">Of those, the ones since the module's count last moved: its next step covers them.</param>
/// <param name="SprayedSqM">The ground sprayed since, overlap counted each time, m².</param>
/// <param name="ModuleTotalL">The module's count at the last look it was heard; null: never.</param>
/// <param name="Metered">The module's count has moved since the fill: it has a flow meter that counts.</param>
/// <param name="LastSprayed">The last place sprayed from this tank.</param>
/// <param name="Stopped">Where spraying stopped before this fill, until it is taken up again there.</param>
public sealed record SprayTankState(
    double StartL,
    DateTime FilledAt,
    double MeasuredL = 0,
    double EstimatedL = 0,
    double PendingL = 0,
    double SprayedSqM = 0,
    double? ModuleTotalL = null,
    bool Metered = false,
    SprayTankMark? LastSprayed = null,
    SprayTankMark? Stopped = null)
{
    /// <summary>The largest tank, L.</summary>
    public const double MaxTankL = 20_000;

    /// <summary>The largest rate planned, L/ha.</summary>
    public const double MaxRateLha = 5_000;

    /// <summary>The ground sprayed from a tank before its own litres and ground tell the rate, m².</summary>
    public const double RateFromSqM = 1_000;

    /// <summary>A tank with less than this used, L, was not sprayed from: a second press of the button, a value put
    /// right, leave the mark where it was.</summary>
    public const double UsedToMarkL = 5;

    // A count that moves by far less than the ground sprayed says is a meter that does not count (stuck, not wired): the
    // ground is believed. Ten litres and three times the step are let through (the first seconds, a short silence).
    private const double PendingAllowedL = 10, PendingAllowedTimes = 3;

    /// <summary>Litres gone since the fill.</summary>
    public double UsedL => MeasuredL + EstimatedL;

    /// <summary>Litres that can still be sprayed: what is left less what the pump can't reach, never under 0.</summary>
    public double LeftL(double unusableL) => Math.Max(0, StartL - UsedL - Math.Max(0, unusableL));

    /// <summary>
    /// One look on: the module's count now (null: not heard) and the ground sprayed since the last look, m². The count's
    /// steps are taken as they are; where nothing is counted (no flow meter, the module silent) the ground times the rate
    /// planned is, until the count moves again and covers that time itself. A count that goes down is one put back to 0 on
    /// the module: it starts from there. A meter that counted and stands still while a section is open is believed too:
    /// nothing comes out.
    /// </summary>
    public SprayTankState Step(double? moduleTotalL, double sprayedSqM, double plannedLha)
    {
        double ground = double.IsFinite(sprayedSqM) && sprayedSqM > 0 ? sprayedSqM : 0;
        double byGround = double.IsFinite(plannedLha) && plannedLha > 0 ? ground / 10_000 * plannedLha : 0;
        double measured = MeasuredL, estimated = EstimatedL, pending = PendingL;
        double? total = ModuleTotalL;
        bool metered = Metered;
        if (moduleTotalL is { } now && double.IsFinite(now))
        {
            double step = total is { } before ? now - before : 0;
            if (step > 0 && pending <= PendingAllowedL + PendingAllowedTimes * step)
            {
                measured += step;
                estimated -= pending;
                pending = 0;
                metered = true;
                byGround = 0;
            }
            else if (step == 0 && metered && pending == 0) byGround = 0;
            total = now;
        }
        return this with
        {
            MeasuredL = measured,
            EstimatedL = Math.Max(0, estimated + byGround),
            PendingL = pending + byGround,
            SprayedSqM = SprayedSqM + ground,
            ModuleTotalL = total,
            Metered = metered,
        };
    }

    /// <summary>The tank filled to <paramref name="litres"/>: counted afresh from here, with where the last tank stopped
    /// when it was sprayed from. A number under what the count says is one put right, not a refill: the mark stays as it
    /// was.</summary>
    public static SprayTankState Filled(SprayTankState? before, double litres, double? moduleTotalL, DateTime now) =>
        new(litres, now, ModuleTotalL: moduleTotalL ?? before?.ModuleTotalL,
            LastSprayed: before is not null && litres <= before.StartL - before.UsedL ? before.LastSprayed : null,
            Stopped: before is { LastSprayed: not null } && before.UsedL >= UsedToMarkL && litres > before.StartL - before.UsedL
                ? before.LastSprayed : before?.Stopped);

    /// <summary>The rate the tank goes down at, L/ha: its own litres over its own ground once it has
    /// <see cref="RateFromSqM"/> of it, else the module's target, else the rate planned; NaN with none.</summary>
    public double RateLha(double moduleTargetLha, double plannedLha)
    {
        if (SprayedSqM >= RateFromSqM && UsedL > 0) return UsedL / SprayedSqM * 10_000;
        if (double.IsFinite(moduleTargetLha) && moduleTargetLha > 0) return moduleTargetLha;
        return double.IsFinite(plannedLha) && plannedLha > 0 ? plannedLha : double.NaN;
    }
}
