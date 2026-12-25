// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using AgOpenWeb.Services.Fields;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The rate over the last 30 s of work (<see cref="SteadyRate"/>, fork only): a 3 m drill at 7 km/h, a step a
/// second. Only time at work is in it, never a stop or a turn with nothing worked.
/// </summary>
[TestFixture]
public class SteadyRateTests
{
    private const double Width = 3;
    private const double Speed = 7 / 3.6;
    private const double Steady = Width * Speed; // m²/s

    private SteadyRate _rate = null!;

    [SetUp]
    public void SetUp() => _rate = new SteadyRate();

    private void Work(int seconds, double speed = Speed)
    {
        for (int i = 0; i < seconds; i++) _rate.Step(1, Width * speed, working: true);
    }

    private void Idle(int seconds)
    {
        for (int i = 0; i < seconds; i++) _rate.Step(1, 0, working: false);
    }

    [Test]
    public void On_rough_ground_it_hardly_moves_where_the_instant_rate_jumps()
    {
        // The speed up and down by up to 15 % from one second to the next, as on the tester's field.
        var random = new Random(7);
        Work(31);
        double most = 0, mostInstant = 0, last = _rate.SqMPerSecond, lastInstant = Steady;
        for (int i = 0; i < 300; i++)
        {
            double instant = Steady * (0.85 + 0.30 * random.NextDouble());
            _rate.Step(1, instant, working: true);
            most = Math.Max(most, Math.Abs(_rate.SqMPerSecond - last));
            mostInstant = Math.Max(mostInstant, Math.Abs(instant - lastInstant));
            last = _rate.SqMPerSecond;
            lastInstant = instant;
        }
        Assert.Multiple(() =>
        {
            Assert.That(mostInstant, Is.GreaterThan(0.2 * Steady), "what the card showed");
            Assert.That(most, Is.LessThan(0.012 * Steady), "from one second to the next");
            Assert.That(last, Is.EqualTo(Steady).Within(0.04 * Steady));
        });
    }

    [Test]
    public void A_stop_or_a_turn_is_never_in_it()
    {
        Work(31);
        Idle(20); // the U-turn, the drill lifted
        Assert.That(_rate.SqMPerSecond, Is.Zero, "nothing is being worked");

        Work(1);
        Assert.That(_rate.SqMPerSecond, Is.EqualTo(Steady).Within(1e-9), "at once the rate of the pass before");
        for (int i = 0; i < 60; i++)
        {
            Work(1);
            Assert.That(_rate.SqMPerSecond, Is.EqualTo(Steady).Within(1e-9));
        }
    }

    [Test]
    public void A_work_switch_that_drops_out_over_a_bump_keeps_the_rate_and_is_not_in_it()
    {
        Work(31);
        for (int bump = 0; bump < 10; bump++)
        {
            Idle(3);
            Assert.That(_rate.SqMPerSecond, Is.EqualTo(Steady).Within(1e-9), "held");
            Work(4);
            Assert.That(_rate.SqMPerSecond, Is.EqualTo(Steady).Within(1e-9), "only the time at work counts");
        }
    }

    [Test]
    public void Held_for_five_seconds_then_nothing()
    {
        Work(31);
        Idle(5);
        Assert.That(_rate.SqMPerSecond, Is.EqualTo(Steady).Within(1e-9));
        Idle(1);
        Assert.That(_rate.SqMPerSecond, Is.Zero);
    }

    [Test]
    public void The_step_a_pass_starts_or_ends_in_is_not_taken()
    {
        Work(31);
        // The pass ends 0.2 s into a step and the next one starts 0.3 s before the end of another.
        _rate.Step(1, 0.2 * Steady, working: false);
        Idle(15);
        _rate.Step(1, 0.3 * Steady, working: true);
        Work(5);
        Assert.That(_rate.SqMPerSecond, Is.EqualTo(Steady).Within(1e-9));
    }

    [Test]
    public void Another_speed_shows_whole_after_thirty_seconds_of_work()
    {
        Work(60);
        Work(15, 2 * Speed);
        Assert.That(_rate.SqMPerSecond, Is.EqualTo(1.5 * Steady).Within(1e-9), "half the window at the new speed");
        Work(15, 2 * Speed);
        Assert.That(_rate.SqMPerSecond, Is.EqualTo(2 * Steady).Within(1e-9));
    }

    [Test]
    public void It_starts_with_the_first_whole_second_and_again_when_cleared()
    {
        Assert.That(_rate.SqMPerSecond, Is.Zero);
        Work(1);
        Assert.That(_rate.SqMPerSecond, Is.Zero, "the step work starts in");
        Work(1);
        Assert.That(_rate.SqMPerSecond, Is.EqualTo(Steady).Within(1e-9));
        _rate.Clear();
        Assert.That(_rate.SqMPerSecond, Is.Zero);
        Work(2, 2 * Speed);
        Assert.That(_rate.SqMPerSecond, Is.EqualTo(2 * Steady).Within(1e-9), "nothing of before");
    }

    [Test]
    public void A_step_with_no_time_or_no_number_is_left_out()
    {
        Work(31);
        _rate.Step(0, 0, working: true);             // a gap: the host held up
        _rate.Step(double.NaN, 5, working: true);
        _rate.Step(1, double.NaN, working: true);
        _rate.Step(1, double.PositiveInfinity, working: true);
        Assert.That(_rate.SqMPerSecond, Is.EqualTo(Steady).Within(1e-9));
        Work(40);
        Assert.That(_rate.SqMPerSecond, Is.EqualTo(Steady).Within(1e-9));
    }
}
