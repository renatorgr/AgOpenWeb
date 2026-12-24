// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;

namespace AgOpenWeb.Services;

/// <summary>What the operator answered as the desktop window closes.</summary>
public enum ExitAnswer
{
    /// <summary>AgOpenWeb stays open.</summary>
    Stay,

    /// <summary>AgOpenWeb closes, the computer stays on.</summary>
    Exit,

    /// <summary>AgOpenWeb closes, then the computer is switched off.</summary>
    ExitAndSwitchOff,
}

/// <summary>
/// The computer switched off as AgOpenWeb closes (fork only), as AgOpenGPS's exit window offers: on a tablet in a cab
/// that is one step at the end of the day in place of two. Windows only, and off until switched on in App Settings ›
/// This Computer: the box shown on closing then has three answers, where Yes also switches the computer off. With it off
/// Yes only closes the app, so nobody used to that box switches a computer off by habit. The choice is this computer's
/// own (a file beside the window's place, <see cref="WindowPlacement"/>), made in its own window: no setting of the
/// host's, so a screen on another device neither sees it nor changes it. No Photino here, so it can be tested; the
/// launcher shows the box and waits for the app's save before <see cref="SwitchOff"/>. Every member is called on the
/// launcher window's thread.
/// </summary>
public static class SwitchOffWithApp
{
    public const string FileName = "switch-off-with-app";

    /// <summary>The choice kept in <paramref name="directory"/>: the file is there. One that can't be read is off.</summary>
    public static bool IsOn(string directory) => File.Exists(Path.Combine(directory, FileName));

    /// <summary>Keeps the choice; false when the disk refused it, and the choice is as it was.</summary>
    public static bool Set(string directory, bool on)
    {
        var path = Path.Combine(directory, FileName);
        try
        {
            if (on)
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(path, "AgOpenWeb asks on closing whether to switch this computer off (App Settings, This Computer).\n");
            }
            else
            {
                File.Delete(path);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[launcher] Switch off with AgOpenWeb not saved: {ex.Message}");
            return false;
        }
    }

    /// <summary>The question on closing, with the choice on: the box has Yes, No and Cancel, so its words say what each does.</summary>
    public const string Question =
        "Switch this computer off too?\n\n" +
        "Yes: AgOpenWeb saves and closes, then the computer switches off.\n" +
        "No: only AgOpenWeb closes.\n" +
        "Cancel: AgOpenWeb stays open.\n\n" +
        "Closed, guidance stops and other devices lose the web view.";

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

    /// <summary>The end of a close the operator asked to switch the computer off with: switched off only once AgOpenWeb has
    /// stopped (<paramref name="stopped"/>) and saved its work (<paramref name="saved"/>). Null when Windows took it,
    /// else what the operator reads: the computer stays on.</summary>
    public static string? Finish(bool stopped, bool saved, Func<ProcessStartInfo, int?> run)
    {
        if (!stopped) return "AgOpenWeb was still saving after 30 seconds, so this computer was not switched off. " + CheckTheField;
        if (!saved) return "AgOpenWeb could not save the open field or its settings, so this computer was not switched off. " + CheckTheField;
        return SwitchOff(run) is { } why
            ? $"AgOpenWeb is closed, but this computer could not be switched off: {why} Switch it off yourself."
            : null;
    }

    private const string CheckTheField = "Open AgOpenWeb again and check the field before you switch it off.";

    /// <summary>Switches the computer off. Null when Windows took it, else why not, in words for the operator.</summary>
    public static string? SwitchOff(Func<ProcessStartInfo, int?> run)
    {
        try
        {
            // No answer in the time given: Windows is on its way down, this program among the first it closes.
            return run(Command()) is null or 0 ? null : "Windows did not take it.";
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[launcher] Switching the computer off failed: {ex.Message}");
            return "Windows did not take it.";
        }
    }

    /// <summary>Runs <paramref name="start"/> and gives its exit code, or null when it has not ended after 10 s.</summary>
    public static int? Run(ProcessStartInfo start)
    {
        using var p = Process.Start(start) ?? throw new InvalidOperationException("shutdown.exe did not start");
        return p.WaitForExit(10_000) ? p.ExitCode : null;
    }
}
