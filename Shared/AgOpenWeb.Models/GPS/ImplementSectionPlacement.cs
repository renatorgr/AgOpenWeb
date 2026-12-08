// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;

namespace AgOpenWeb.Models.GPS;

/// <summary>
/// The heading a trailed implement's sections and painted area are given, against the model's (fork only; Network IO ›
/// Implement GPS › <i>Sections and painting where it really is</i>, off by default). The model follows the pin and never
/// slides; on a slope a trailed drill slides downhill, and its own GPS measures where it really is
/// (<see cref="ImplementGpsGeometry"/>). Both turn about the same pin, the tractor's, so where the real implement works is
/// the model's turned about the pin by the difference of their headings (<see cref="ImplementGpsPose.HeadingDiffDeg"/>):
/// this keeps that difference, and the control tick turns the model's working centre and heading by it before the
/// sections are switched and the coverage is painted.
///
/// <para><b>When its GPS is followed.</b> Only a measure the caller trusts is taken (both receivers RTK fixed, the same
/// instant), and only within <see cref="MaxDiffDeg"/> of the model: further is not a slope's slip but a wrong measure or
/// a tight turn the model folds wrong in, and the model is used, as without the option. With no measure taken for
/// <see cref="FreshMs"/> of the tractor receiver's time (its receiver not RTK fixed, not heard) the model is used again.
/// The times are the tractor receiver's own, the time of day on its fixes (the implement's fixes are paired with them by
/// it): the age of a measure is how far the tractor's fixes went on since, whenever the host loop got to them, and the
/// day's end is taken across.</para>
///
/// <para><b>No step in the painted area.</b> The heading used moves to the one measured, or back to the model's, by at
/// most <see cref="RateDegPerM"/> for each metre driven (and no more than <see cref="RateStepM"/> metres' worth in one
/// fix), so starting, ending and every change between fixes leave no step in the coverage, and nothing changes while
/// the tractor stands. Plain numbers: no clock, no allocation; the caller steps it once per tractor fix.</para>
///
/// <para>Made for a tester's no-till drill (3 m, trailed, a dual-antenna GPS on it since 1 Dec 2026): on his slopes the
/// drill worked 4 to 6 cm off the model on average, 1 to 2 cm more for each degree of roll, and up to 15 cm, while the
/// map painted the model's strip (3 and 5 Dec 2026).</para>
/// </summary>
public sealed class ImplementSectionPlacement
{
    /// <summary>A heading difference larger than this is not taken: the model is used.</summary>
    public const double MaxDiffDeg = 15.0;

    /// <summary>The measure is followed while one was taken this recently (ms of the tractor receiver's time); then the
    /// model is used again.</summary>
    public const long FreshMs = 1000;

    private const long DayMs = 24L * 3600 * 1000;

    /// <summary>The heading used changes by at most this for each metre driven (3°: 13 cm a metre at the working centre
    /// of a drill whose discs are 2.5 m behind the pin, so the 5 cm of a slope's slip in under half a metre).</summary>
    public const double RateDegPerM = 3.0;

    /// <summary>One fix moves it by no more than this many metres driven allow, however far the tractor came since the fix
    /// before (fixes lost, the host held up). At 10 fixes a second a fix is this far apart only above 36 km/h.</summary>
    public const double RateStepM = 1.0;

    /// <summary>Below this speed (m/s) the tractor stands, and the way between two fixes is the receivers' noise, not a
    /// way driven: nothing moves (<see cref="Driven"/>). 0.2 m/s is 0.7 km/h; a drill sows at 5 to 10 km/h.</summary>
    public const double MovingMps = 0.2;

    /// <summary>Two places further apart than this (m) are not a way driven between two fixes or two ticks: another
    /// field's plane, the fix moved by hand (Offset Fix), the tractor's fixes lost for seconds (<see cref="Driven"/>).</summary>
    public const double JumpM = 5.0;

    private double _sumDeg;
    private int _count;
    private double _measuredDeg;
    private bool _hasMeasure;
    private long _measuredMs;
    private bool _hasTime;

    /// <summary>The implement's heading against the model's as the sections and the coverage use it, degrees, + clockwise
    /// (to the right of the model's); 0 = the model's.</summary>
    public double DiffDeg { get; private set; }

    /// <summary>The option is on and a measure is fresh: <see cref="DiffDeg"/> is going to, or is at, the one measured.</summary>
    public bool Following { get; private set; }

    /// <summary>The last measure (the mean of those taken between two steps), degrees; NaN with none.</summary>
    public double MeasuredDeg => _hasMeasure ? _measuredDeg : double.NaN;

    /// <summary>A trusted measure of the implement's heading against the model's (degrees, + clockwise), paired with the
    /// tractor's fix of <paramref name="timeMs"/> (the receiver's time of day, ms). Not a number, larger than
    /// <see cref="MaxDiffDeg"/> either way, or with no time, is not taken.</summary>
    /// <returns>It was taken.</returns>
    /// <remarks>The measure's time is the newest taken: a fix that came late (heard by a second link, its tractor fix
    /// waited for) is in the mean but does not make the measure older than one taken before it (Sourcery on fork #654).
    /// A time more than <see cref="FreshMs"/> older than the newest is a receiver's clock set back, and is taken.</remarks>
    public bool Take(double diffDeg, long timeMs)
    {
        if (!double.IsFinite(diffDeg) || Math.Abs(diffDeg) > MaxDiffDeg || timeMs < 0) return false;
        _sumDeg += diffDeg;
        _count++;
        long since = Since(timeMs, _measuredMs);
        if (!_hasTime || since >= 0 || since < -FreshMs)
        {
            _measuredMs = timeMs;
            _hasTime = true;
        }
        return true;
    }

    /// <summary>The way driven between two fixes (or two control ticks) that may move the heading used: nothing while the
    /// tractor stands (under <see cref="MovingMps"/>, the receivers' noise moves the fix a centimetre or two a fix) and
    /// nothing for a jump over <see cref="JumpM"/> (another plane, the fix moved by hand); not a number, negative: none
    /// (Sourcery on fork #654).</summary>
    /// <param name="stepM">How far apart the two places are, metres.</param>
    /// <param name="speedMps">The tractor's speed, m/s (either way).</param>
    public static double Driven(double stepM, double speedMps) =>
        double.IsFinite(stepM) && stepM > 0 && stepM <= JumpM && double.IsFinite(speedMps)
            && Math.Abs(speedMps) >= MovingMps ? stepM : 0;

    // a less b on the clock of the day, -half a day to half a day
    private static long Since(long a, long b)
    {
        long d = (a - b) % DayMs;
        if (d > DayMs / 2) d -= DayMs;
        if (d < -DayMs / 2) d += DayMs;
        return d;
    }

    /// <summary>Once per tractor fix: the measures taken since the last step become the one followed, and the heading used
    /// moves towards it (the option on and the measure fresh) or towards the model's (otherwise), by what the way driven
    /// since the last fix allows.</summary>
    /// <param name="stepM">How far the tractor drove since the last fix (metres, <see cref="Driven"/>); not a number or
    /// negative is nothing.</param>
    /// <param name="enabled">The option is on (and the implement's GPS).</param>
    /// <param name="timeMs">This tractor fix's time (the receiver's time of day, ms); negative: none, and no measure is
    /// fresh.</param>
    public void Step(double stepM, bool enabled, long timeMs)
    {
        if (_count > 0)
        {
            _measuredDeg = _sumDeg / _count;
            _hasMeasure = true;
            _sumDeg = 0;
            _count = 0;
        }
        long age = Since(timeMs, _measuredMs);   // the day's end between the measure and this fix taken across
        Following = enabled && _hasMeasure && timeMs >= 0 && age >= 0 && age <= FreshMs;
        double target = Following ? _measuredDeg : 0;
        double driven = double.IsFinite(stepM) && stepM > 0 ? Math.Min(stepM, RateStepM) : 0;
        double most = RateDegPerM * driven;
        DiffDeg += Math.Clamp(target - DiffDeg, -most, most);
        if (Math.Abs(DiffDeg) < 1e-9) DiffDeg = 0;
    }

    /// <summary>Back to the model at once, every measure forgotten: another implement, or one that is not trailed (its
    /// sections are not turned about a pin), whose measures were not this one's.</summary>
    public void Reset()
    {
        _sumDeg = 0;
        _count = 0;
        _measuredDeg = 0;
        _hasMeasure = false;
        _measuredMs = 0;
        _hasTime = false;
        DiffDeg = 0;
        Following = false;
    }

    /// <summary>The model's working centre and heading turned about the pin by <paramref name="diffRad"/> (clockwise,
    /// headings 0 north and clockwise, radians): where a trailed implement whose heading is that far from the model's
    /// works. Pure: the control tick's turn of the tool before the sections.</summary>
    public static (double E, double N, double HeadingRad) TurnAboutPin(double pinE, double pinN, double toolE, double toolN,
        double toolHeadingRad, double diffRad)
    {
        double dE = toolE - pinE, dN = toolN - pinN;
        double c = Math.Cos(diffRad), s = Math.Sin(diffRad);
        double heading = toolHeadingRad + diffRad;
        heading %= 2 * Math.PI;
        if (heading < 0) heading += 2 * Math.PI;
        return (pinE + dE * c + dN * s, pinN - dE * s + dN * c, heading);
    }
}
