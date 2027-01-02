// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>The makers' colours the Vehicle page offers for each vehicle type (fork only, VEHICLE_COLOURS in
/// settings-panels.js). The profile keeps the colour, not the name: the page shows the first line with it, so two makers
/// with one colour would show the other's name.</summary>
[TestFixture]
public class VehicleColourListTests
{
    private static readonly List<(string Name, string Color, int[] Types)> Lines = ReadLines();

    [Test]
    public void Every_vehicle_type_has_makers_and_every_line_a_type_there_is()
    {
        var types = Enum.GetValues<VehicleType>().Select(t => (int)t).ToArray();
        Assert.That(Lines.SelectMany(l => l.Types).Distinct().Order(), Is.EqualTo(types));
        Assert.That(Lines.Select(l => l.Types), Has.All.Not.Empty);
    }

    [Test]
    public void No_two_makers_of_one_type_have_the_same_colour_or_name([Values] VehicleType type)
    {
        var lines = Lines.Where(l => l.Types.Contains((int)type)).ToList();
        Assert.That(lines.Select(l => l.Color), Is.Unique);
        Assert.That(lines.Select(l => l.Name), Is.Unique);
        Assert.That(lines.Select(l => l.Color), Has.None.EqualTo("ffffff"), "white is No brand");
    }

    [Test]
    public void The_makers_are_in_the_order_of_their_names()
    {
        Assert.That(Lines.Select(l => l.Name), Is.Ordered.Using((IComparer<string>)StringComparer.Ordinal));
    }

    private static List<(string, string, int[])> ReadLines()
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "settings-panels.js"));
        var list = Regex.Match(js, @"const VEHICLE_COLOURS = \[\n(.*?)\n\];", RegexOptions.Singleline).Groups[1].Value;
        var rows = list.Split('\n').Where(l => l.TrimStart().StartsWith('{')).ToList();
        var read = rows.Select(l => Regex.Match(l, @"^  \{ name: '([^']+)', color: '([0-9a-f]{6})', types: \[([\d, ]+)\] \},\s+// \S"))
            .Where(m => m.Success)
            .Select(m => (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value.Split(',').Select(int.Parse).ToArray()))
            .ToList();
        Assert.That(read, Has.Count.EqualTo(rows.Count).And.Not.Empty, "a line not as the others, or with no word on where its colour is from");
        return read;
    }

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
