// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;

namespace AgOpenWeb.Services.Exit;

/// <summary>What one look at the power says to do.</summary>
public enum PowerLook
{
    /// <summary>Nothing.</summary>
    Nothing,

    /// <summary>Show the seconds left (<see cref="PowerGone.Left"/>).</summary>
    Count,

    /// <summary>The count is over with the computer left on: take its box away.</summary>
    Stopped,

    /// <summary>The count got to its end: switch the computer off.</summary>
    SwitchOff,
}

/// <summary>
/// The computer switched off once the tractor's power is gone (fork only, Windows), as AgOpenGPS's setting for it, which
/// closes the moment the charger is unplugged: here nothing happens until the power has been gone for
/// <see cref="WaitS"/> s in a row, and then a count of <see cref="CountS"/> s is shown first.
/// <list type="bullet">
///   <item>Off until switched on (App Settings › This Computer), the choice this computer's own: a file in the data
///   folder, no setting of the host's, so a screen on another device neither sees it nor changes it.</item>
///   <item>Only after this run has seen the power there: opened on its battery, nothing is counted.</item>
///   <item>A second counts only once the page has said it showed the one before, so the computer is never switched off
///   without the whole count having been on its screen.</item>
///   <item>The power back, AutoSteer on or the tractor moving, a reading that says neither, or looks more than
///   <see cref="MostGapS"/> s apart (the computer slept) start it again from nothing.</item>
///   <item><see cref="Keep"/> leaves the computer on until the power has been back.</item>
/// </list>
/// Looked at, at 1 Hz, on the launcher window's thread, as every member.
/// </summary>
public sealed class PowerGone
{
    public const string FileName = "switch-off-without-power";
    public const double WaitS = 10;
    public const int CountS = 60;
    public const double MostGapS = 5;

    private bool _seenPower, _kept;
    private double _lastLook = double.NaN, _goneSince = double.NaN;

    /// <summary>The seconds left; 0 while nothing is counted.</summary>
    public int Left { get; private set; }

    /// <summary>One look at the power: <paramref name="nowS"/> a clock that goes on while the computer sleeps,
    /// <paramref name="onPower"/> null when it is not known, <paramref name="held"/> while the computer may not be switched
    /// off (<see cref="SwitchOffComputer.HoldFor"/>), <paramref name="shown"/> once the page has shown the last number.</summary>
    public PowerLook Look(double nowS, bool? onPower, bool held, bool shown)
    {
        double since = nowS - _lastLook;
        bool inTime = since >= 0 && since <= MostGapS; // false for the first look
        _lastLook = nowS;
        if (onPower == true) { _seenPower = true; _kept = false; }
        if (onPower != false || held || !inTime || !_seenPower || _kept)
        {
            bool counting = Left > 0;
            Left = 0;
            _goneSince = double.NaN;
            return counting ? PowerLook.Stopped : PowerLook.Nothing;
        }
        if (double.IsNaN(_goneSince)) _goneSince = nowS;
        if (Left == 0)
        {
            if (nowS - _goneSince < WaitS) return PowerLook.Nothing;
            Left = CountS;
            return PowerLook.Count;
        }
        if (shown) Left--;
        return Left > 0 ? PowerLook.Count : PowerLook.SwitchOff;
    }

    /// <summary>Leaves the computer on until the power has been back: the operator said so, or is closing AgOpenWeb.</summary>
    public void Keep()
    {
        _kept = true;
        Left = 0;
        _goneSince = double.NaN;
    }

    /// <summary>The choice kept in <paramref name="directory"/>: the file is there. One that can't be read is off.</summary>
    public static bool IsOn(string directory) => File.Exists(Path.Combine(directory, FileName));

    /// <summary>Keeps the choice; false when the disk refused it, and the choice is as it was.</summary>
    public static bool Set(string directory, bool on)
    {
        var path = Path.Combine(directory, FileName);
        bool was = File.Exists(path);
        try
        {
            if (on)
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(path, "AgOpenWeb switches this computer off when the power goes (App Settings, This Computer).\n");
            }
            else
            {
                File.Delete(path);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[launcher] Switch off when the power goes not saved: {ex.Message}");
            // A write refused part way (a full disk) leaves the file, which is the choice: said to be off, it was on at the
            // next start (Sourcery on fork #757).
            if (on && !was)
            {
                try { File.Delete(path); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            return false;
        }
    }
}
