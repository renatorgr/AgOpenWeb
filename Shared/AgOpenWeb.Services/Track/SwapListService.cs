// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using AgOpenWeb.Models.State;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Track;

/// <summary>
/// The swap buttons' list (fork only): the lines of the open field, each switched on or off for the swap buttons and Auto
/// Track without going through the Tracks list. An installer asked for it (30 Dec 2026): a field can have four to eight
/// lines along its headland, and the ones not wanted in this job are in the way of a swap. A line off is
/// <see cref="Models.Track.Track.LeftOut"/>: nothing is saved, its tick in the Tracks list stays, and every line is on
/// again when the field is opened next. The line in use is never off: it is refused, and a line chosen by any way is on.
///
/// <para><b>Thread.</b> The host loop owns the flag: the web command that calls <see cref="Apply"/> runs there, as does the
/// line chosen. The cycle's thread never reads it; a scene built on another thread reads one flag per line.</para>
/// </summary>
public sealed class SwapListService
{
    private readonly FieldState _field;
    private readonly ILogger<SwapListService> _logger;

    public SwapListService(FieldState field, ILogger<SwapListService> logger)
    {
        _field = field;
        _logger = logger;
    }

    /// <summary>
    /// What a screen asked: <c>index,1</c> or <c>index,0</c> for one line, <c>all</c> for every line on. Anything else, and
    /// a row that is no guidance line, changes nothing. Returns what to tell the operator when it is refused, else null.
    /// </summary>
    public string? Apply(string arg)
    {
        if (arg == "all")
        {
            int off = 0;
            foreach (var t in _field.Tracks)
                if (t.LeftOut) { t.LeftOut = false; off++; }
            if (off > 0) _logger.LogInformation("[Swap list] All lines on again ({Count} were off)", off);
            return null;
        }

        var part = arg.Split(',');
        if (part.Length != 2 || part[1] is not ("0" or "1")
            || !int.TryParse(part[0], NumberStyles.None, CultureInfo.InvariantCulture, out int index)
            || index >= _field.Tracks.Count)
            return null;
        var line = _field.Tracks[index];
        bool leftOut = part[1] == "0";
        if (!line.IsGuidanceTrack || line.LeftOut == leftOut) return null;
        if (leftOut && (line.IsActive || ReferenceEquals(line, _field.ActiveTrack)))
            return $"'{line.Name}' is in use: swap to another line first";
        line.LeftOut = leftOut;
        _logger.LogInformation("[Swap list] '{Line}' {What}", line.Name,
            leftOut ? "off for the swap buttons and Auto Track until the field closes" : "on");
        return null;
    }
}
