// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using NUnit.Framework;

namespace AgOpenWeb.FieldJobScenarios.Tests;

/// <summary>
/// Where the lap operator moves one pass in (<see cref="LapOperator.RunsBeside"/>): the next lap's
/// line beside the tractor, its way. Moved in at the narrow tip of Olival, where the next lap ends
/// short of the tractor, P1 went round its fifth lap the other way and never ended it.
/// </summary>
[TestFixture]
[Category("Unit")]
public class LapChangeTests
{
    private const double Spacing = 8;

    // A lap clockwise in a field that narrows to the north: up the west side, over the tip at
    // (0, 100), down the east side, along the south.
    private static readonly (double E, double N)[] Lap = { (-30, 0), (0, 100), (30, 0), (-30, 0) };

    private static double Deg(double d) => d * Math.PI / 180;

    [Test]
    public void Beside_the_next_lap_and_its_way_the_operator_moves_in()
    {
        // 8 m outside the east side, half way down it.
        double way = Math.Atan2(30, -100);
        var at = (15 + 8 * Math.Cos(way) * -1, 50 + 8 * Math.Sin(way));
        Assert.That(LapOperator.RunsBeside(Lap, at, way, Spacing), Is.True);
        Assert.That(LapOperator.RunsBeside(Lap, at, way + Deg(25), Spacing), Is.True, "a little turned");
    }

    [Test]
    public void Above_the_tip_where_the_next_lap_ends_short_of_the_tractor_he_drives_on()
    {
        Assert.That(LapOperator.RunsBeside(Lap, (0, 108), Deg(198), Spacing), Is.False);
    }

    [Test]
    public void Turned_across_the_lap_or_going_against_it_he_drives_on()
    {
        double way = Math.Atan2(30, -100);
        Assert.That(LapOperator.RunsBeside(Lap, (15, 50), way + Deg(40), Spacing), Is.False, "across");
        Assert.That(LapOperator.RunsBeside(Lap, (15, 50), way + Math.PI, Spacing), Is.False, "against");
    }

    [Test]
    public void Further_than_a_pass_and_a_half_he_drives_on()
    {
        Assert.That(LapOperator.RunsBeside(Lap, (0, -13), Deg(270), Spacing), Is.False);
        Assert.That(LapOperator.RunsBeside(Lap, (0, -11), Deg(270), Spacing), Is.True);
    }

    [Test]
    public void A_line_of_two_points_is_a_line()
    {
        var line = new[] { (0.0, 0.0), (0.0, 50.0) };
        Assert.That(LapOperator.RunsBeside(line, (8, 25), 0, Spacing), Is.True);
        Assert.That(LapOperator.RunsBeside(line, (8, 60), 0, Spacing), Is.False, "past its end");
    }
}
