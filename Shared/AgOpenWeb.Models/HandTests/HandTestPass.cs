// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace AgOpenWeb.Models.HandTests;

/// <summary>A setting a step can ask for (<see cref="HandTestWant"/>): the app reads it and says when it is not so. It
/// never changes one.</summary>
public enum HandTestSetting
{
    /// <summary>Tool › Implement GPS on.</summary>
    ImplementGps,
    /// <summary><i>Its WORK input is the work switch</i>, with the work switch on.</summary>
    ImplementWorkSwitch,
    /// <summary><i>Move the line so the implement stays on it</i>.</summary>
    MoveLineForImplement,
    /// <summary>Automatic U-turns on.</summary>
    AutoUTurn,
    /// <summary>The headland on.</summary>
    Headland,
    /// <summary>The U-turn radius, metres.</summary>
    UTurnRadius,
    /// <summary>The U-turn's distance from the boundary, metres.</summary>
    UTurnDistance,
    /// <summary>The settling distance after a turn, metres.</summary>
    SettlingDistance,
    /// <summary>The U-turn skip: this many rows, in the Normal mode.</summary>
    SkipRows,
}

/// <summary>A setting as a step wants it: a switch as 1 or 0, a number in its own unit.</summary>
public readonly record struct HandTestWant(HandTestSetting Setting, double Value)
{
    /// <summary>Whether <paramref name="now"/> is what is asked for (NaN, not known, is not).</summary>
    public bool Is(double now) => Math.Abs(now - Value) < 0.005;

    /// <summary>What to put right, for the operator: the setting by the name on the screen and what it should be.</summary>
    public string Fix(double now) => Name(Setting) is var name && IsSwitch(Setting)
        ? $"turn {name} {(Value != 0 ? "ON" : "OFF")}"
        : string.Create(CultureInfo.InvariantCulture, $"set {name} to {Value:0.##}{Unit(Setting)}{(double.IsFinite(now) ? $" (it is {now:0.##})" : "")}");

    public static bool IsSwitch(HandTestSetting s) => s <= HandTestSetting.Headland;

    private static string Unit(HandTestSetting s) => s == HandTestSetting.SkipRows ? "" : " m";

    /// <summary>The setting by the name it has on the screen.</summary>
    public static string Name(HandTestSetting s) => s switch
    {
        HandTestSetting.ImplementGps => "Implement GPS",
        HandTestSetting.ImplementWorkSwitch => "«Its WORK input is the work switch» and the Work switch",
        HandTestSetting.MoveLineForImplement => "«Move the line so the implement stays on it»",
        HandTestSetting.AutoUTurn => "automatic U-turns",
        HandTestSetting.Headland => "the headland",
        HandTestSetting.UTurnRadius => "U-turn radius",
        HandTestSetting.UTurnDistance => "Distance from boundary",
        HandTestSetting.SettlingDistance => "Settling distance",
        _ => "the U-turn skip (Normal) rows",
    };

    private static readonly Dictionary<string, HandTestSetting> Keys = new()
    {
        ["implementGps"] = HandTestSetting.ImplementGps,
        ["implementWorkSwitch"] = HandTestSetting.ImplementWorkSwitch,
        ["moveLineForImplement"] = HandTestSetting.MoveLineForImplement,
        ["autoUTurn"] = HandTestSetting.AutoUTurn,
        ["headland"] = HandTestSetting.Headland,
        ["uTurnRadius"] = HandTestSetting.UTurnRadius,
        ["uTurnDistance"] = HandTestSetting.UTurnDistance,
        ["settlingDistance"] = HandTestSetting.SettlingDistance,
        ["skipRows"] = HandTestSetting.SkipRows,
    };

    /// <summary>A step's <c>settings</c>, or why it is refused. One the app does not know is refused: it could not say
    /// whether it is right.</summary>
    internal static (IReadOnlyList<HandTestWant>? Wants, string? Refusal) Read(JsonElement o)
    {
        if (o.ValueKind != JsonValueKind.Object) return (null, "settings that are not a list of settings");
        var list = new List<HandTestWant>();
        foreach (var p in o.EnumerateObject())
        {
            if (!Keys.TryGetValue(p.Name, out var s)) return (null, $"a setting this AgOpenWeb does not check ({p.Name})");
            if (list.Any(w => w.Setting == s)) return (null, $"the setting {p.Name} twice");
            double v;
            if (IsSwitch(s) && p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False) v = p.Value.ValueKind == JsonValueKind.True ? 1 : 0;
            else if (IsSwitch(s) || p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetDouble(out v) || !double.IsFinite(v))
                return (null, $"the setting {p.Name} with a value it cannot have");
            list.Add(new HandTestWant(s, v));
        }
        return (list, null);
    }
}

/// <summary>
/// The pass a step is driven on (pack version 2, a step's <c>pass</c>): its line on the ground in the way it is driven,
/// and along it, in metres from the first point, where the implement is lowered, the part that is measured and where the
/// implement is lifted. The guide (<see cref="HandTestPassGuide"/>) tells the operator each of them as the tractor comes
/// to it, and at the end whether the pass counts. All of them are for the tractor's own point (the rear axle).
/// </summary>
/// <param name="Name">The pass as the app names it on this line, "2L".</param>
/// <param name="Path">Its points, field metres (east, north of the field's origin), in the way driven.</param>
/// <param name="LowerFrom">From where the implement may go down.</param>
/// <param name="LowerBy">The furthest it may be when it goes down.</param>
/// <param name="From">Where the measured part begins.</param>
/// <param name="To">Where it ends; the implement is lifted after it.</param>
/// <param name="LiftBy">The furthest it may be when it is lifted.</param>
/// <param name="NextTurnLeft">The side of the U-turn after it, to the next pass: left or right; null when it does not
/// matter (the last pass).</param>
public sealed record HandTestPass(string Name, IReadOnlyList<(double E, double N)> Path, double LowerFrom, double LowerBy,
    double From, double To, double LiftBy, bool? NextTurnLeft = null)
{
    public const int MaxPoints = 500;

    /// <summary>The same pass (the points too).</summary>
    public bool SameAs(HandTestPass o) => this with { Path = o.Path } == o && Path.SequenceEqual(o.Path);

    /// <summary>Where a point is on the pass: metres along it from its first point (less than 0 before it, more than its
    /// length past it), metres to the right of it, and the way the pass runs there, degrees from north, clockwise.</summary>
    public (double Along, double Right, double HeadingDeg) At(double e, double n)
    {
        double best = double.PositiveInfinity, along = 0, right = 0, heading = 0, before = 0;
        for (int i = 0; i + 1 < Path.Count; i++)
        {
            var (ae, an) = Path[i];
            double de = Path[i + 1].E - ae, dn = Path[i + 1].N - an, len = Math.Sqrt(de * de + dn * dn);
            double ue = de / len, un = dn / len;
            double t = (e - ae) * ue + (n - an) * un;
            // The first piece runs on back from its start and the last one on past its end.
            double on = Math.Clamp(t, i == 0 ? double.NegativeInfinity : 0, i + 2 == Path.Count ? double.PositiveInfinity : len);
            double oe = e - (ae + on * ue), oN = n - (an + on * un), d = Math.Sqrt(oe * oe + oN * oN);
            if (d < best)
            {
                best = d;
                along = before + on;
                right = Math.CopySign(d, oe * un - oN * ue);
                heading = (Math.Atan2(ue, un) * 180 / Math.PI + 360) % 360;
            }
            before += len;
        }
        return (along, right, heading);
    }

    private static readonly string[] PassKeys = { "name", "path", "lower", "measure", "liftBy", "nextTurn" };

    /// <summary>A step's <c>pass</c>, or why it is refused.</summary>
    internal static (HandTestPass? Pass, string? Refusal) Read(JsonElement o)
    {
        if (o.ValueKind != JsonValueKind.Object) return (null, "a pass that is not a pass");
        foreach (var p in o.EnumerateObject())
            if (!PassKeys.Contains(p.Name)) return (null, $"a pass that asks for something this AgOpenWeb does not do ({p.Name})");
        if (!o.TryGetProperty("name", out var nm) || nm.ValueKind != JsonValueKind.String
            || nm.GetString()!.Trim() is not { Length: > 0 and <= 20 } name || !HandTestPack.IsOneLine(name))
            return (null, "a pass without a name");
        if (!o.TryGetProperty("path", out var ps) || !HandTestSetup.Points(ps, 2, MaxPoints, out var path))
            return (null, string.Create(CultureInfo.InvariantCulture, $"a pass without its path (2 to {MaxPoints} points, each [east, north] in metres)"));
        double length = 0;
        for (int i = 1; i < path.Count; i++)
        {
            double de = path[i].Item1 - path[i - 1].Item1, dn = path[i].Item2 - path[i - 1].Item2, d = Math.Sqrt(de * de + dn * dn);
            if (d < 0.1) return (null, "a pass with two points of its path in one place");
            length += d;
        }
        if (!o.TryGetProperty("lower", out var lo) || !HandTestSetup.Numbers(lo, 2, out var lower)
            || !o.TryGetProperty("measure", out var me) || !HandTestSetup.Numbers(me, 2, out var measure)
            || !o.TryGetProperty("liftBy", out var li) || li.ValueKind != JsonValueKind.Number || !li.TryGetDouble(out var liftBy))
            return (null, "a pass without where the implement is lowered (lower: [from, by]), what is measured (measure: [from, to]) and where it is lifted by (liftBy), in metres along its path");
        if (lower[0] < 0 || lower[1] <= lower[0] || measure[0] < lower[0] || measure[1] <= measure[0] || lower[1] >= measure[1]
            || liftBy <= measure[1] || liftBy > length + 100)
            return (null, "a pass with its places along the path out of order (lower from, lower by, measure to, lift by)");
        bool? left = null;
        if (o.TryGetProperty("nextTurn", out var turn))
        {
            left = turn.ValueKind != JsonValueKind.String ? null : turn.GetString() switch { "left" => true, "right" => false, _ => null };
            if (left is null) return (null, "a pass whose next U-turn is neither left nor right");
        }
        return (new HandTestPass(name, path, lower[0], lower[1], measure[0], measure[1], liftBy, left), null);
    }
}
