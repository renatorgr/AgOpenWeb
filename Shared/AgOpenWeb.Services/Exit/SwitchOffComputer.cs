// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;

namespace AgOpenWeb.Services.Exit;

/// <summary>Why the computer is not switched off now.</summary>
public enum SwitchOffHold
{
    /// <summary>Nothing holds it.</summary>
    None,

    /// <summary>AutoSteer is on.</summary>
    AutoSteer,

    /// <summary>The tractor is moving.</summary>
    Moving,
}

/// <summary>
/// Switching the computer off as AgOpenWeb closes (fork only, Windows; <see cref="WindowExit"/>): when it may be done,
/// Windows' own command, and what the operator reads when the computer stays on. No state; called on the launcher
/// window's thread.
/// </summary>
public static class SwitchOffComputer
{
    /// <summary>Faster than this the tractor is moving, as a hand test's setup has it: a receiver's noise standing still is less.</summary>
    public const double MovingKmh = 1.0;

    /// <summary>What holds the switch-off back: AutoSteer on, or the tractor moving. A speed is the tractor's only while its
    /// GPS is heard (<paramref name="gpsHeard"/>: the last one stays when the receiver goes silent with the ignition), and
    /// one that is no number counts as moving. The simulator's counts too.</summary>
    public static SwitchOffHold HoldFor(bool autoSteerOn, bool gpsHeard, double speedMps) =>
        autoSteerOn ? SwitchOffHold.AutoSteer
        : gpsHeard && !(Math.Abs(speedMps) * 3.6 <= MovingKmh) ? SwitchOffHold.Moving
        : SwitchOffHold.None;

    /// <summary>Windows' own command, as AgOpenGPS: switch off now. Never with <c>/f</c> or a wait (which means <c>/f</c>):
    /// another program with work not saved then still gets to say so.</summary>
    public static ProcessStartInfo Command()
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("/s");
        start.ArgumentList.Add("/t");
        start.ArgumentList.Add("0");
        return start;
    }

    /// <summary>The end of a close that switches the computer off: done only once AgOpenWeb has stopped
    /// (<paramref name="stopped"/>) and saved its work (<paramref name="saved"/>). Null when Windows took it, else what
    /// the operator reads: the computer stays on.</summary>
    public static string? Finish(bool stopped, bool saved, Func<ProcessStartInfo, int?> run)
    {
        if (!stopped) return "AgOpenWeb was still saving after 30 seconds, so this computer was not switched off. " + CheckTheField;
        if (!saved) return "AgOpenWeb could not save the open field or its settings, so this computer was not switched off. " + CheckTheField;
        try
        {
            // No answer in the time given: Windows is on its way down, this program among the first it closes.
            if (run(Command()) is null or 0) return null;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[launcher] Switching the computer off failed: {ex.Message}");
        }
        return "AgOpenWeb is closed, but this computer could not be switched off: Windows did not take it. Switch it off yourself.";
    }

    /// <summary>What the operator reads when the power came back while AgOpenWeb saved and closed for want of it.</summary>
    public const string PowerBack = "The power is back, so this computer was not switched off. AgOpenWeb saved its work and is closed: open it again.";

    private const string CheckTheField = "Open AgOpenWeb again and check the field before you switch it off.";

    /// <summary>Runs <paramref name="start"/> and gives its exit code, or null when it has not ended after 10 s.</summary>
    public static int? Run(ProcessStartInfo start)
    {
        using var p = Process.Start(start) ?? throw new InvalidOperationException("shutdown.exe did not start");
        return p.WaitForExit(10_000) ? p.ExitCode : null;
    }
}
