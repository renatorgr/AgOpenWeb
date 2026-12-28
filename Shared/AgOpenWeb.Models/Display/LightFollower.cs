// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;

namespace AgOpenWeb.Models.Display;

/// <summary>
/// The screen's brightness by the light the device's sensor reads (Screen &amp; Alerts › Screen Brightness › Follows Light;
/// fork only; <c>ScreenBrightnessService</c> looks at it at 2 Hz). Pure: no clock, no device.
/// <list type="bullet">
/// <item>The eye judges light by its ratio, not its difference, so the brightness goes by the light's logarithm: the darkest
/// brightness at <see cref="DarkLux"/> or less (a cab at night), the brightest at <see cref="DaylightLux"/> or more (daylight
/// through a cab's glass), in a straight line between them on a log scale (an office's 300 lux is about 60 % of the
/// way).</item>
/// <item>The light is smoothed before it is used: more light is followed within seconds (<see cref="RiseSeconds"/>, the
/// screen must be read in the sun at once), less light slowly (<see cref="FallSeconds"/>), so a tree's or the cab pillar's
/// shadow passing over the tablet does not dim it.</item>
/// <item>A change smaller than <see cref="StepPercent"/> is not made (each one is a step on the screen), but the darkest and
/// the brightest are always reached.</item>
/// <item>No reading (the sensor silent, a reading that is no number) changes nothing: the screen stays as it is.</item>
/// </list>
/// </summary>
public sealed class LightFollower
{
    /// <summary>At or under this light, lux: the darkest brightness.</summary>
    public const double DarkLux = 5;
    /// <summary>At or over this light, lux: the brightest.</summary>
    public const double DaylightLux = 5000;
    /// <summary>How fast more light is followed: the time constant of the smoothing, s.</summary>
    public const double RiseSeconds = 2;
    /// <summary>How fast less light is followed, s.</summary>
    public const double FallSeconds = 15;
    /// <summary>The least change made, percent, but to reach the darkest or the brightest.</summary>
    public const int StepPercent = 4;
    /// <summary>A gap between two looks counted at most as this, s (a host loop held up).</summary>
    public const double MaxGapSeconds = 60;

    // The light under which nothing changes any more, lux: its logarithm keeps a reading of 0 a number.
    private const double Floor = 0.5;

    private double _level = double.NaN; // the smoothed light, log10(lux)
    private int _percent = -1;          // the brightness given last, percent; -1 none yet

    /// <summary>The light smoothed, lux; NaN before the first reading.</summary>
    public double SmoothedLux => double.IsNaN(_level) ? double.NaN : Math.Pow(10, _level);

    /// <summary>The brightness given last, percent; -1 none yet.</summary>
    public int Percent => _percent;

    /// <summary>The brightness for a light, percent, between <paramref name="low"/> and <paramref name="high"/> (either
    /// way round).</summary>
    public static int PercentFor(double lux, int low, int high)
    {
        if (low > high) (low, high) = (high, low);
        if (!double.IsFinite(lux)) return high;
        double t = (Math.Log10(Math.Max(lux, DarkLux)) - Math.Log10(DarkLux)) / (Math.Log10(DaylightLux) - Math.Log10(DarkLux));
        return (int)Math.Round(low + (high - low) * Math.Clamp(t, 0, 1), MidpointRounding.AwayFromZero);
    }

    /// <summary>One look: the light read now, lux (NaN with none), and the seconds since the last look. Returns the
    /// brightness to set now, percent, or -1 when nothing is to change.</summary>
    public int Step(double lux, double seconds, int low, int high)
    {
        if (!double.IsFinite(lux) || lux < 0) return -1;
        double level = Math.Log10(Math.Max(lux, Floor));
        if (double.IsNaN(_level)) _level = level; // the first reading taken whole
        else
        {
            double dt = double.IsFinite(seconds) ? Math.Clamp(seconds, 0, MaxGapSeconds) : 0;
            double tau = level > _level ? RiseSeconds : FallSeconds;
            _level += (level - _level) * (1 - Math.Exp(-dt / tau));
        }
        int target = PercentFor(Math.Pow(10, _level), low, high);
        if (target == _percent) return -1;
        bool atEnd = target == Math.Min(low, high) || target == Math.Max(low, high);
        if (_percent >= 0 && Math.Abs(target - _percent) < StepPercent && !atEnd) return -1;
        _percent = target;
        return target;
    }

    /// <summary>Forgets the light and the brightness given: the next reading is taken whole (another way chosen, the
    /// sensor back after a silence).</summary>
    public void Reset()
    {
        _level = double.NaN;
        _percent = -1;
    }
}
