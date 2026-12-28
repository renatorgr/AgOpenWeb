// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

namespace AgOpenWeb.Models.Configuration;

/// <summary>
/// Who sets the screen's brightness (Screen &amp; Alerts › Screen Brightness, <see cref="DisplayConfig.ScreenBrightnessMode"/>;
/// fork only). The values are saved in appsettings.json and sent on the wire: keep them.
/// </summary>
public enum ScreenBrightnessMode
{
    /// <summary>The system, as always: AgOpenWeb changes nothing.</summary>
    System = 0,

    /// <summary>One brightness set here (<see cref="DisplayConfig.ScreenBrightness"/>), as AgOpenGPS's + and − buttons.</summary>
    Fixed = 1,

    /// <summary>Brighter in daylight, dimmer at night, by the device's light sensor, between
    /// <see cref="DisplayConfig.ScreenBrightnessLow"/> and <see cref="DisplayConfig.ScreenBrightnessHigh"/>.</summary>
    FollowsLight = 2,
}
