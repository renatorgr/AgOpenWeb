// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;

namespace AgOpenWeb.Services.Fields;

/// <summary>
/// A work rate that can be read while driving: the ground worked over the last <see cref="WindowSeconds"/> of work
/// divided by that time, not the speed of one instant times a width. On rough ground the receiver's speed goes up and
/// down with every jolt, and the field card's Rate with it (a tester's drill, 24 Dec 2026: it changed by up to
/// 0.44 ha/h from one second to the next, at a mean of 2.1 ha/h). Only time at work is in the window, never a stop or a
/// turn with nothing worked (the tester's rule), so after a U-turn it goes on from the pass before. A pause of up to
/// <see cref="HoldSeconds"/> (a work switch that drops out over a bump) keeps the rate shown; longer, the rate is 0:
/// nothing is being worked. Fork only.
/// <para>No lock and no thread of its own: its owner's (<see cref="FieldProgressService"/>: the host loop).</para>
/// </summary>
public sealed class SteadyRate
{
    /// <summary>The work the rate is the mean of, seconds: a change of speed takes this long to show whole.</summary>
    public const double WindowSeconds = 30;

    /// <summary>With no work for longer than this the rate is 0, seconds.</summary>
    public const double HoldSeconds = 5;

    private readonly Queue<(double Seconds, double SqM)> _steps = new();
    private double _seconds, _sqM;   // the steps' sums
    private double _pause;           // since the last work, seconds
    private bool _working;           // at the last step's end

    /// <summary>The rate, m² a second: the mean of the window while at work (and for <see cref="HoldSeconds"/> after);
    /// 0 with no work, and before the first whole step of it.</summary>
    public double SqMPerSecond =>
        _seconds > 0 && _sqM > 0 && (_working || _pause <= HoldSeconds) ? _sqM / _seconds : 0;

    /// <summary>One step: its length (0 for none: the first sample, a gap), the ground worked in it and whether work
    /// was going on at its end. A step in which work starts or ends is part work and part not, by an unknown share, so
    /// it is not taken: counted whole, every pass's ends pulled the rate down.</summary>
    public void Step(double seconds, double sqM, bool working)
    {
        bool whole = _working && working;
        _working = working;
        if (!(seconds > 0) || !double.IsFinite(seconds) || !double.IsFinite(sqM)) return;
        if (!working)
        {
            _pause += seconds;
            return;
        }
        _pause = 0;
        if (!whole) return;
        _steps.Enqueue((seconds, sqM));
        _seconds += seconds;
        _sqM += sqM;
        while (_steps.Count > 1 && _seconds - _steps.Peek().Seconds >= WindowSeconds)
        {
            var (s, a) = _steps.Dequeue();
            _seconds -= s;
            _sqM -= a;
        }
    }

    /// <summary>Nothing worked yet: another field or job, or another implement.</summary>
    public void Clear()
    {
        _steps.Clear();
        _seconds = _sqM = _pause = 0;
        _working = false;
    }
}
