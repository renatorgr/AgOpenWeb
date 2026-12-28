// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

namespace AgOpenWeb.Services.Interfaces;

/// <summary>
/// The light sensor and the screen's brightness of the device AgOpenWeb runs on (fork only; Screen &amp; Alerts › Screen
/// Brightness, <c>ScreenBrightnessService</c>). Each head brings its own (the desktop head on Windows: the light sensor and
/// the screen's brightness as Windows sets them); <c>NullScreenLight</c> where there is none. Every member may be read
/// from any thread; the work is done on the device's own.
/// </summary>
public interface IScreenLight
{
    /// <summary>The device has a light sensor that reads.</summary>
    bool HasSensor { get; }

    /// <summary>The light the sensor read last, lux; NaN with no sensor or no reading in the last few seconds.</summary>
    double Lux { get; }

    /// <summary>The screen's brightness can be set from here.</summary>
    bool CanSetBrightness { get; }

    /// <summary>The screen's brightness now, percent, as last read; -1 not known.</summary>
    int Brightness { get; }

    /// <summary>The system's own automatic brightness is on; null when not known.</summary>
    bool? SystemAutomatic { get; }

    /// <summary>Asks the screen for a brightness, percent (0 to 100). Done on the device's own thread, the last asked
    /// first; nothing with <see cref="CanSetBrightness"/> false.</summary>
    void SetBrightness(int percent);

    /// <summary>Starts reading. Idempotent.</summary>
    void Start();

    /// <summary>Sets what was asked last, then stops. Idempotent.</summary>
    void Stop();
}
