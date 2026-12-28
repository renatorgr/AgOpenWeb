// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

namespace AgOpenWeb.Models.Display;

/// <summary>
/// What Screen &amp; Alerts › Screen Brightness shows of this device (fork only; <c>ScreenBrightnessService.View</c>, the
/// Status frame's tail): one object replaced whole, read by the web server's threads.
/// </summary>
/// <param name="HasSensor">The device has a light sensor that reads.</param>
/// <param name="CanSet">The screen's brightness can be set from AgOpenWeb (a Windows tablet or laptop's own screen).</param>
/// <param name="SystemAutomatic">The system's own automatic brightness is on (Windows' "change brightness automatically
/// when lighting changes"), so it and AgOpenWeb would both move it; null when not known.</param>
/// <param name="Lux">The light the sensor reads now, lux; NaN with none.</param>
/// <param name="Percent">The screen's brightness now, percent: the one AgOpenWeb set last, else the one read; -1 not known.</param>
/// <param name="Active">AgOpenWeb sets the brightness now (another way than the system's chosen, and the brightness can be
/// set; with Follows Light, a sensor too).</param>
public sealed record ScreenBrightnessView(bool HasSensor, bool CanSet, bool? SystemAutomatic, double Lux, int Percent, bool Active)
{
    /// <summary>Nothing known: no sensor, nothing set (a head with no screen of its own, a host from before it).</summary>
    public static readonly ScreenBrightnessView None = new(false, false, null, double.NaN, -1, false);
}
