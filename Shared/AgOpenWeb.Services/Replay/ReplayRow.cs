// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace AgOpenWeb.Services.Replay;

/// <summary>
/// One moment of a recorded day, as the replay needs it: the tractor, the pass it was on and, where a GPS on the implement
/// was heard, the implement. Metres on the field's plane; a number that was not recorded is NaN.
/// </summary>
public struct ReplayRow
{
    /// <summary><see cref="Pass"/> with no pass: a U-turn, a way onto a line, no line chosen.</summary>
    public const int NoPass = int.MinValue;

    /// <summary>Seconds since the day's local midnight.</summary>
    public double T;
    /// <summary>The tractor's pivot.</summary>
    public double E, N;
    public double HeadingDeg, SpeedKmh, RollDeg;
    public int Fix;
    public bool AutoSteer, InTurn;
    /// <summary>A place of the simulator's, not a receiver's.</summary>
    public bool Simulator;
    /// <summary>The pass, 0 = 1R, -1 = 1L.</summary>
    public int Pass;
    /// <summary>The tractor's distance from its pass, + right of travel. With the line moved so the implement stays on it,
    /// from the pass itself, not from the line moved.</summary>
    public double OffM;
    /// <summary>How far the line steered was moved, + right.</summary>
    public double LineShiftM;

    /// <summary>The implement's working centre, by its own GPS.</summary>
    public double ImplementE, ImplementN;
    public double ImplementHeadingDeg, ImplementRollDeg;
    /// <summary>The implement's working centre from the pass, + right of travel (<see cref="ReplayAnalysis.FillImplementOffLine"/>).</summary>
    public double ImplementOffM;
    /// <summary>Its board's WORK input: 1 closed, 0 open, -1 not known.</summary>
    public int WorkInput;

    public static ReplayRow Empty => new()
    {
        T = double.NaN, E = double.NaN, N = double.NaN, HeadingDeg = double.NaN, SpeedKmh = double.NaN, RollDeg = double.NaN,
        Pass = NoPass, OffM = double.NaN, LineShiftM = double.NaN,
        ImplementE = double.NaN, ImplementN = double.NaN, ImplementHeadingDeg = double.NaN, ImplementRollDeg = double.NaN,
        ImplementOffM = double.NaN, WorkInput = -1,
    };

    /// <summary>"12R" or "3L" as the files write a pass, or <see cref="NoPass"/>.</summary>
    public static int ParsePass(ReadOnlySpan<byte> label)
    {
        if (label.Length < 2 || !System.Buffers.Text.Utf8Parser.TryParse(label[..^1], out int n, out int used)
            || used != label.Length - 1 || n < 1) return NoPass;
        return label[^1] switch { (byte)'R' => n - 1, (byte)'L' => -n, _ => NoPass };
    }
}

/// <summary>Which of the day's records a stretch was read from.</summary>
public enum ReplaySource
{
    /// <summary><c>DayLogs/gps_*.csv</c>: every GPS cycle (Fork Extras › Whole day's logs).</summary>
    Gps,
    /// <summary><c>ImplementGps/ImplementGps_*.csv</c>: every fix of the implement's GPS, with the tractor's beside it.</summary>
    Implement,
}

/// <summary>
/// A piece of the day driven without a break: where it lies in its file, and what the list shows of it.
/// </summary>
/// <param name="Source">The record it is read from.</param>
/// <param name="File">The file's place in the day's list of that source.</param>
/// <param name="From">Byte offset of its first row.</param>
/// <param name="To">Byte offset after its last row.</param>
public sealed record ReplayStretch(ReplaySource Source, int File, long From, long To, double StartS, double EndS,
    double Metres, double SteeredMetres, bool Simulator)
{
    /// <summary>Its name in the web address: the source and the second it starts at.</summary>
    public string Id => (Source == ReplaySource.Gps ? "g" : "i")
        + ((long)(StartS * 1000)).ToString(CultureInfo.InvariantCulture);
}

/// <summary>What one pass came to: a row of the replay's table. Distances + right of travel; NaN where not known.</summary>
/// <param name="CountedFromS">Where the numbers start: after the first metres, with the implement in behind the tractor.</param>
/// <param name="Metres">The way the numbers are worked out from.</param>
public sealed record ReplayPass(int Pass, double StartS, double EndS, double CountedFromS, double Metres, double SpeedKmh,
    double TractorMeanM, double TractorFurthestM, double TractorWithin5,
    double ImplementMeanM, double ImplementFurthestM, double ImplementWithin5,
    double TractorRollDeg, double ImplementRollDeg, bool ImplementLifted);
