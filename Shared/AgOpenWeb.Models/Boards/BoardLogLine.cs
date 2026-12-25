// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.Text;

namespace AgOpenWeb.Models.Boards;

/// <summary>
/// One line of a board's own log as it sends it (fork only; renatorgr/Boards, "The Messages in AgOpenWeb's day log"): a UDP
/// datagram of text, its fields parted by tabs: <c>AOWLOG 1 name number now-ms line-ms text</c>. The two times are the
/// board's own since it started, so the line's time is the datagram's less the difference.
/// </summary>
/// <param name="Name">The board: "AiO tractor", "AiO implement", "Sprayer", "Seed drill".</param>
/// <param name="Number">The line's number since the board started, from 1.</param>
/// <param name="NowMs">The board's time as it was sent, ms since it started.</param>
/// <param name="LineMs">The board's time as it was written.</param>
/// <param name="Text">The line.</param>
public readonly record struct BoardLogLine(string Name, uint Number, uint NowMs, uint LineMs, string Text)
{
    /// <summary>The longest name and text kept, characters: a board's are 13 and 200 at most.</summary>
    public const int MaxName = 24, MaxText = 240;

    /// <summary>How long before it was sent the line was written, ms (the board's 32-bit time may have gone round).</summary>
    public uint AgeMs => unchecked(NowMs - LineMs);

    /// <summary>Reads a datagram; false for anything else on the port. What a board sends is text for the log: a control
    /// character in it becomes a space.</summary>
    public static bool TryParse(ReadOnlySpan<byte> datagram, out BoardLogLine line)
    {
        line = default;
        if (datagram.Length is < 16 or > 600 || !datagram.StartsWith("AOWLOG\t1\t"u8)) return false;
        var fields = Encoding.UTF8.GetString(datagram).Split('\t', 7);
        if (fields.Length != 7) return false;
        string name = Clean(fields[2], MaxName);
        if (name.Length == 0 || !Whole(fields[3], out uint number) || number == 0
            || !Whole(fields[4], out uint now) || !Whole(fields[5], out uint at)) return false;
        line = new BoardLogLine(name, number, now, at, Clean(fields[6], MaxText));
        return true;
    }

    private static bool Whole(string s, out uint v) => uint.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v);

    private static string Clean(string s, int most)
    {
        if (s.Length > most) s = s[..most];
        return string.Create(s.Length, s, static (to, from) =>
        {
            for (int i = 0; i < to.Length; i++) to[i] = char.IsControl(from[i]) ? ' ' : from[i];
        }).Trim();
    }
}
