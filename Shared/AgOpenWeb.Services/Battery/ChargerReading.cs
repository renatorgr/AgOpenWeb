// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;

namespace AgOpenWeb.Services.Battery;

/// <summary>
/// Whether a device is on its charger, from what its system says of its battery (fork only): the status bar's sign goes
/// red without one, so the question is whether the charger is there, not whether the battery is taking charge. One that
/// is full, or that the system holds at 80 or 85 % to spare it, takes none with the charger in. Pure; any thread.
/// </summary>
public static class ChargerReading
{
    /// <summary>macOS, the text of <c>pmset -g batt</c>: a full battery reads "charged" and one held "AC attached; not
    /// charging". Only on the battery does it say it is discharging, or drawing from 'Battery Power'.</summary>
    public static bool FromPmset(string output)
        => !output.Contains("discharging", StringComparison.OrdinalIgnoreCase)
           && !output.Contains("'Battery Power'", StringComparison.OrdinalIgnoreCase);

    /// <summary>Linux, a battery's <c>status</c>: Charging, Full, Not charging and Unknown are all told with the charger
    /// in; without one it is Discharging.</summary>
    public static bool FromLinuxStatus(string? status)
        => !string.Equals(status?.Trim(), "Discharging", StringComparison.OrdinalIgnoreCase);

    /// <summary>Android, the battery broadcast's <c>EXTRA_PLUGGED</c> (0 on the battery, else what feeds it: 1 mains,
    /// 2 USB, 4 wireless, 8 a dock; -1 not told) and its <c>EXTRA_STATUS</c>, used only when the first is not told
    /// (2 charging, 5 full).</summary>
    public static bool FromAndroid(int plugged, int status)
        => plugged >= 0 ? plugged != 0 : status is 2 or 5;
}
