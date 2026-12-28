// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AgOpenWeb.RemoteServer;

/// <summary>
/// One line in the app's log for each report a browser sends about how it draws the map (<c>diag.client</c>, every
/// minute; fork only). The diagnostics line under the status bar shows FPS, LINK, CTRL and TICK only while it is open,
/// and the bug report keeps only the last report (<see cref="ClientDiagnostics"/>); written to the log, the day's log
/// (<c>DayLogs/log_&lt;day&gt;.txt</c>) has them minute by minute, so a stretch with Moving Parts on can be compared
/// with one with them off on the same tablet (Renato, 28 Dec 2026). About 250 bytes a minute for each screen.
/// The numbers are the page's (<c>js/perf-log.js</c>, <c>js/alerts.js</c>), each "average / largest" over the stretch:
/// <c>[Perf] 3f2a1c (in control), avg / max: FPS 29.6 over 60 s; draw 12.3 / 41.0 ms; frame to frame 33.8 / 120.4 ms,
/// 3 over 100, 0 over 500; held 0; LINK 3.2 / 9.8 ms; CTRL 1.2 / 3.4 ms; TICK 99.8 / 97.1 of 100 Hz, worst gap 14.2 ms;
/// Moving Parts on; moving 92 %, working 64 %</c>. Pure: the hub writes it.
/// </summary>
public static class PerfLogLine
{
    /// <summary>A browser's report counts for one line at most this often; a closer one is in the dump only.</summary>
    public const long MinGapMs = 5000;

    /// <summary>The longest part taken from a report: any browser may send one, an observer too.</summary>
    private const int MaxPart = 80;

    // The page's "frames": "29.6/s over 60 s", ", page hidden in it" after (" Hz" taken too).
    private static readonly Regex Frames = new(@"^\s*(?<rate>\d+(?:\.\d+)?)\s*(?:Hz|/s)\s+over\s+(?<secs>\d+)\s*s",
        RegexOptions.CultureInvariant);

    /// <summary>The line's text after the browser's name and role; null when the report covers no stretch (the
    /// page's first half second, a report with no frames counted).</summary>
    public static string? Text(string report)
    {
        var f = ClientDiagnostics.Parse(report);
        if (!f.TryGetValue("frames", out var frames) || Frames.Match(frames) is not { Success: true } m) return null;

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(260);
        sb.Append(inv, $"FPS {m.Groups["rate"].Value} over {m.Groups["secs"].Value} s");
        if (frames.Contains("hidden", System.StringComparison.Ordinal)) sb.Append(", page hidden in it");
        Part(sb, f, "drawMs", "draw ", " ms");
        Part(sb, f, "frameGapMs", "frame to frame ", " ms");
        Part(sb, f, "longTasks", "held ", "");
        Part(sb, f, "link", "LINK ", " ms");
        Part(sb, f, "ctrl", "CTRL ", " ms");
        Part(sb, f, "tick", "TICK ", "");
        Part(sb, f, "parts", "Moving Parts ", "");
        if (f.TryGetValue("moving", out var moving) && moving.Length > 0)
        {
            sb.Append("; moving ").Append(Cut(moving));
            if (f.TryGetValue("working", out var working) && working.Length > 0) sb.Append(", working ").Append(Cut(working));
        }
        return sb.ToString();
    }

    private static void Part(StringBuilder sb, IReadOnlyDictionary<string, string> f, string key, string label, string unit)
    {
        if (!f.TryGetValue(key, out var v) || v.Length == 0) return;
        v = Cut(v);
        sb.Append("; ").Append(label);
        // The frame gaps carry counts after the numbers ("33.8 / 120.4, 3 over 100, 0 over 500"): the unit goes
        // after the numbers it belongs to.
        var comma = key == "frameGapMs" ? v.IndexOf(',') : -1;
        if (comma > 0) sb.Append(v, 0, comma).Append(" ms").Append(v, comma, v.Length - comma);
        else sb.Append(v).Append(unit);
    }

    private static string Cut(string v) => v.Length > MaxPart ? v[..MaxPart] : v;
}
