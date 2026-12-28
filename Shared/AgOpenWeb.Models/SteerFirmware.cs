// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AgOpenWeb.Models;

/// <summary>What the steer module's firmware does with the settings only the fork's own firmware takes: <i>Slow the Faster
/// Side</i> and a <i>Minimum To Move</i> for each side (PGN 251 bytes 10 and 11).</summary>
public enum SteerFirmwareSides : byte
{
    /// <summary>No module heard, or not known yet: nothing is locked.</summary>
    Unknown = 0,
    /// <summary>It takes them.</summary>
    Taken = 1,
    /// <summary>The fork's own firmware, built before it took them.</summary>
    TooOld = 2,
    /// <summary>Another firmware, which does not say it takes them.</summary>
    NotTaken = 3,
}

/// <summary>
/// The steer module's firmware as its own web page tells it (fork only): the fork's AiO_WEB (renatorgr/Boards) answers
/// <c>GET /api/status</c> with JSON that names it and its build (<c>"fw":"v4.5_AiO_WEB 4.5","built":"Dec 23 2026 05:56:25"</c>),
/// and its Wi-Fi add-on gives the same inside <c>/api/teensy</c>. Nothing the module sends on the bus says which firmware it
/// has. <b>Any other firmware can say that it takes them</b>: <see cref="SidesCode"/> in a list named <c>aow</c> in the same
/// answer (<c>"aow":["steerSides"]</c>), and they are unlocked (Docs/WEB_CLIENT.md); where there is that list it alone
/// decides. Pure: asking is <c>SteerFirmwareService</c>'s.
/// </summary>
/// <param name="Sides">What it does with the left / right settings.</param>
/// <param name="Name">Its name and build date for the page and the log, "" when it said none.</param>
public sealed record SteerFirmware(SteerFirmwareSides Sides, string Name)
{
    /// <summary>What a firmware that takes the left / right settings puts in its answer's <c>aow</c> list.</summary>
    public const string SidesCode = "steerSides";

    /// <summary>The fork's first build that takes them (it is known by its date, with no code).</summary>
    public static readonly DateOnly SidesSince = new(2026, 11, 30);

    public static readonly SteerFirmware Unknown = new(SteerFirmwareSides.Unknown, "");
    public static readonly SteerFirmware Another = new(SteerFirmwareSides.NotTaken, "");

    private const int LongestName = 40;

    /// <summary>A module's answer read: the first <c>fw</c>, <c>built</c> and <c>aow</c> in it, whole JSON or not. No
    /// <c>fw</c> is another firmware's page; not known are an AiO_WEB whose build date does not read, and the Wi-Fi add-on's
    /// answer while it has not heard its board (<c>"ago":-1</c> alone).</summary>
    public static SteerFirmware Read(string answer)
    {
        string name = Field(answer, "fw");
        if (name.Length > LongestName) name = name[..LongestName];
        var built = BuildDate(Field(answer, "built"));
        string named = built is { } date ? name + ", " + date.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : name;
        var codes = Regex.Match(answer, "\"aow\"\\s*:\\s*\\[([^\\]]*)\\]");
        if (codes.Success) // the firmware's own word, whatever its name and date
            return codes.Groups[1].Value.Contains('"' + SidesCode + '"', StringComparison.Ordinal)
                ? new(SteerFirmwareSides.Taken, $"{named} ({SidesCode})".Trim())
                : new(SteerFirmwareSides.NotTaken, named);
        if (name.Length == 0 && answer.Contains("\"ago\"", StringComparison.Ordinal)) return Unknown;
        if (!name.Contains("AiO_WEB", StringComparison.Ordinal)) return new(SteerFirmwareSides.NotTaken, named);
        return new(built == null ? SteerFirmwareSides.Unknown : built >= SidesSince ? SteerFirmwareSides.Taken : SteerFirmwareSides.TooOld, named);
    }

    private static string Field(string answer, string key) =>
        Regex.Match(answer, "\"" + key + "\"\\s*:\\s*\"([^\"\\\\\\p{Cc}]*)\"", RegexOptions.CultureInvariant).Groups[1].Value;

    // The compiler's __DATE__ and __TIME__: "Dec 23 2026 05:56:25", a day under 10 with a second space before it.
    private static DateOnly? BuildDate(string built) =>
        DateTime.TryParseExact(built, "MMM d yyyy HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var at)
            ? DateOnly.FromDateTime(at) : null;
}
