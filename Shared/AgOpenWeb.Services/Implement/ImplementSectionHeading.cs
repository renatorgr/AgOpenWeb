// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using AgOpenWeb.Models.GPS;
using AgOpenWeb.Models.Base;

namespace AgOpenWeb.Services.Implement;

/// <summary>
/// How far a trailed implement's sections and painted area are turned about the pin from the model's, as
/// <see cref="ImplementGpsService"/> last set it (fork only; Network IO › Implement GPS › <i>Sections and painting where
/// it really is</i>, off by default): the heading its own GPS measures against the model's
/// (<see cref="ImplementSectionPlacement"/>). <c>ControlTick</c> turns the model's working centre and heading by it before
/// the sections are switched and the coverage is painted; nothing else reads it, so the guidance, the U-turns, the
/// guards and the map's implement stay the model's.
///
/// <para><b>Thread.</b> Written on the host loop (<see cref="ImplementGpsService"/>, once per tractor fix and when the
/// implement is forgotten), read on the control loop's tick at 100 Hz. One object replaced whole (volatile): a read
/// takes the turn, the time it was set and its generation together, and the tick allocates nothing. The turn the tick
/// places by (<see cref="Place"/>) is the tick's own: only the control tick calls it.</para>
///
/// <para><b>No step on the tick either.</b> The host loop eases its turn as the tractor drives; the tick follows it at
/// the same rate (<see cref="ImplementSectionPlacement.RateDegPerM"/> for each metre the pin goes, nothing standing,
/// <see cref="ImplementSectionPlacement.Driven"/>), a fix behind at most. A turn not set again for <see cref="StaleMs"/>
/// (the host loop held up, the tractor's GPS silent) is eased back to the model's the same way as the pin goes on: put
/// back at once, the painted strip jumped by the slip (Sourcery on fork #654). Only another implement, or one that is
/// not trailed (<see cref="Forget"/>), goes back at once: its turn was not this implement's.</para>
/// </summary>
public sealed class ImplementSectionHeading
{
    /// <summary>A turn set longer ago than this is not followed (ms, <see cref="System.Environment.TickCount64"/>): the
    /// sections are eased back to the model's place as the pin goes on.</summary>
    public const long StaleMs = 2000;

    private const double RateRadPerM = ImplementSectionPlacement.RateDegPerM * Math.PI / 180.0;

    private sealed record Turn(double DiffRad, long SetMs, int Generation);

    private volatile Turn? _turn;
    private int _generation;      // the host loop's
    private Turn _none = new(0, 0, 0);

    // the control tick's own
    private double _placedRad;
    private int _placedGeneration = -1;
    private double _lastPinE = double.NaN, _lastPinN = double.NaN;

    /// <summary>The turn from the model's heading (radians, + clockwise), at <paramref name="nowMs"/>; 0 = the model's.
    /// On the host loop; no allocation for 0.</summary>
    public void Set(double diffRad, long nowMs) =>
        _turn = double.IsFinite(diffRad) && diffRad != 0 ? new Turn(diffRad, nowMs, _generation) : _none;

    /// <summary>Another implement, or one that is not trailed: the sections back on the model's place at once, not
    /// eased. On the host loop.</summary>
    public void Forget()
    {
        _generation++;
        _none = new Turn(0, 0, _generation);
        _turn = _none;
    }

    /// <summary>The turn the host loop asks for at <paramref name="nowMs"/> (radians, + clockwise); 0 with none, or with
    /// one older than <see cref="StaleMs"/>. Any thread; no allocation.</summary>
    public double DiffRadAt(long nowMs) => Asked(_turn, nowMs);

    private static double Asked(Turn? t, long nowMs)
    {
        if (t == null) return 0;
        long age = nowMs - t.SetMs;
        return age >= 0 && age <= StaleMs ? t.DiffRad : 0;
    }

    /// <summary>The model's working centre and heading turned about the pin by the turn the tick is at: where the
    /// sections are placed. That turn goes to the one the host loop asks for (<see cref="DiffRadAt"/>), or back to the
    /// model's once that is stale, by <see cref="ImplementSectionPlacement.RateDegPerM"/> for each metre the pin went
    /// since the last tick (<see cref="ImplementSectionPlacement.Driven"/>, at the tractor's
    /// <paramref name="speedMps"/>). Unchanged at no turn. The control tick's only.</summary>
    public (Vec3 Position, double Heading) Place(Vec3 pin, Vec3 toolPosition, double toolHeading, double speedMps,
        long nowMs)
    {
        double moved = double.IsFinite(_lastPinE)
            ? Math.Sqrt((pin.Easting - _lastPinE) * (pin.Easting - _lastPinE)
                + (pin.Northing - _lastPinN) * (pin.Northing - _lastPinN))
            : 0;
        _lastPinE = pin.Easting;
        _lastPinN = pin.Northing;
        var t = _turn;
        double target = Asked(t, nowMs);
        int generation = t?.Generation ?? -1;
        if (generation != _placedGeneration)
        {
            _placedGeneration = generation;
            _placedRad = target;
        }
        else
        {
            double most = RateRadPerM * Math.Min(ImplementSectionPlacement.Driven(moved, speedMps),
                ImplementSectionPlacement.RateStepM);
            _placedRad += Math.Clamp(target - _placedRad, -most, most);
            if (Math.Abs(_placedRad) < 1e-12) _placedRad = 0;
        }
        if (_placedRad == 0) return (toolPosition, toolHeading);
        var (e, n, h) = ImplementSectionPlacement.TurnAboutPin(pin.Easting, pin.Northing,
            toolPosition.Easting, toolPosition.Northing, toolHeading, _placedRad);
        return (new Vec3(e, n, h), h);
    }
}

/// <summary>Where a trailed implement's sections and painted area are placed, for Network IO (fork only; read off the
/// host loop: one object replaced whole).</summary>
/// <param name="On"><i>Sections and painting where it really is</i> is on (and Implement GPS).</param>
/// <param name="Following">Its GPS is followed: a fix of both receivers RTK fixed at the same instant in the last second.</param>
/// <param name="DiffDeg">The heading the sections are given against the model's, degrees, + clockwise; 0 the model's.</param>
/// <param name="AcrossM">Where that puts the working centre against the model's, metres, + right.</param>
public sealed record ImplementSectionsView(bool On, bool Following, double DiffDeg, double AcrossM)
{
    public static readonly ImplementSectionsView Off = new(false, false, 0, 0);
}
