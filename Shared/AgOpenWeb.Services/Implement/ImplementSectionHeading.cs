// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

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
/// takes the turn and the time it was set together, and the tick allocates nothing. A turn not set again for
/// <see cref="StaleMs"/> is none (the host loop held up, the tractor's GPS silent): the sections go back to the model's
/// place.</para>
/// </summary>
public sealed class ImplementSectionHeading
{
    /// <summary>A turn set longer ago than this is not used (ms, <see cref="System.Environment.TickCount64"/>).</summary>
    public const long StaleMs = 2000;

    private sealed record Turn(double DiffRad, long SetMs);

    private volatile Turn? _turn;

    /// <summary>The turn from the model's heading (radians, + clockwise), at <paramref name="nowMs"/>; 0 = the model's.
    /// On the host loop.</summary>
    public void Set(double diffRad, long nowMs) =>
        _turn = double.IsFinite(diffRad) && diffRad != 0 ? new Turn(diffRad, nowMs) : null;

    /// <summary>The turn to give the sections at <paramref name="nowMs"/> (radians, + clockwise); 0 with none, or with
    /// one older than <see cref="StaleMs"/>. Any thread; no allocation.</summary>
    public double DiffRadAt(long nowMs)
    {
        var t = _turn;
        if (t == null) return 0;
        long age = nowMs - t.SetMs;
        return age >= 0 && age <= StaleMs ? t.DiffRad : 0;
    }

    /// <summary>The model's working centre and heading turned about the pin by the turn in force at
    /// <paramref name="nowMs"/>: where the sections are placed. Unchanged with none. The control tick's.</summary>
    public (Vec3 Position, double Heading) Place(Vec3 pin, Vec3 toolPosition, double toolHeading, long nowMs)
    {
        double diff = DiffRadAt(nowMs);
        if (diff == 0) return (toolPosition, toolHeading);
        var (e, n, h) = ImplementSectionPlacement.TurnAboutPin(pin.Easting, pin.Northing,
            toolPosition.Easting, toolPosition.Northing, toolHeading, diff);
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
