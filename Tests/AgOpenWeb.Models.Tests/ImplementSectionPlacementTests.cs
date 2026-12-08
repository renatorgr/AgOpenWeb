// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using AgOpenWeb.Models.GPS;

namespace AgOpenWeb.Models.Tests;

/// <summary>
/// The heading a trailed implement's sections and painted area are given against the model's (fork only;
/// <see cref="ImplementSectionPlacement"/>). Fixes every 0.1 m and 100 ms: 10 Hz at 3.6 km/h.
/// </summary>
[TestFixture]
public class ImplementSectionPlacementTests
{
    private const double Step = 0.1;

    // Drives `metres`, a fix every 0.1 m and 100 ms from `startMs`, each with `diffDeg` measured (NaN: none); the time after.
    private static long Drive(ImplementSectionPlacement p, double metres, double diffDeg, bool enabled, long startMs = 1000)
    {
        long t = startMs;
        int steps = (int)Math.Round(metres / Step);
        for (int i = 0; i < steps; i++)
        {
            t += 100;
            if (!double.IsNaN(diffDeg)) p.Take(diffDeg, t);
            p.Step(Step, enabled, t);
        }
        return t;
    }

    [Test]
    public void A_drill_measured_two_degrees_off_is_followed_at_three_degrees_a_metre()
    {
        var p = new ImplementSectionPlacement();
        Drive(p, 0.5, 2.0, enabled: true);
        Assert.Multiple(() =>
        {
            Assert.That(p.Following, Is.True);
            Assert.That(p.DiffDeg, Is.EqualTo(1.5).Within(1e-9), "half a metre: 1.5 of the 2 degrees");
        });
        Drive(p, 1, 2.0, enabled: true, startMs: 1500);
        Assert.That(p.DiffDeg, Is.EqualTo(2.0).Within(1e-9));
        Assert.That(p.MeasuredDeg, Is.EqualTo(2.0).Within(1e-9));
    }

    [Test]
    public void Standing_still_nothing_moves()
    {
        var p = new ImplementSectionPlacement();
        for (long t = 1100; t < 5000; t += 100)
        {
            p.Take(3.0, t);
            p.Step(0, true, t);
        }
        Assert.Multiple(() =>
        {
            Assert.That(p.Following, Is.True);
            Assert.That(p.DiffDeg, Is.EqualTo(0));
        });
    }

    [Test]
    public void One_fix_after_a_gap_moves_no_more_than_a_metre_allows()
    {
        var p = new ImplementSectionPlacement();
        p.Take(10, 1100);
        p.Step(25, true, 1100);
        Assert.That(p.DiffDeg, Is.EqualTo(ImplementSectionPlacement.RateDegPerM * ImplementSectionPlacement.RateStepM).Within(1e-9));
    }

    [Test]
    public void The_mean_of_the_fixes_between_two_steps_is_followed()
    {
        var p = new ImplementSectionPlacement();
        p.Take(1.0, 1100);
        p.Take(2.0, 1150);
        p.Take(3.0, 1190);
        p.Step(Step, true, 1200);
        Assert.That(p.MeasuredDeg, Is.EqualTo(2.0).Within(1e-9));
    }

    [TestCase(15.5)]
    [TestCase(-20)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void A_measure_past_fifteen_degrees_or_no_number_is_not_taken(double diffDeg)
    {
        var p = new ImplementSectionPlacement();
        Assert.That(p.Take(diffDeg, 1100), Is.False);
        p.Step(Step, true, 1100);
        Assert.Multiple(() =>
        {
            Assert.That(p.Following, Is.False);
            Assert.That(p.MeasuredDeg, Is.NaN);
            Assert.That(p.DiffDeg, Is.EqualTo(0));
        });
    }

    [Test]
    public void With_no_measure_for_a_second_it_eases_back_to_the_model_as_the_tractor_drives()
    {
        var p = new ImplementSectionPlacement();
        long t = Drive(p, 2, 2.0, enabled: true);
        Assert.That(p.DiffDeg, Is.EqualTo(2.0).Within(1e-9));

        // the implement's receiver drops out of RTK fixed: nothing taken, still followed for a second
        t = Drive(p, 0.9, double.NaN, enabled: true, startMs: t);
        Assert.That(p.Following, Is.True, "0.9 s after the last measure");
        Assert.That(p.DiffDeg, Is.EqualTo(2.0).Within(1e-9));
        t = Drive(p, 0.2, double.NaN, enabled: true, startMs: t);
        Assert.That(p.Following, Is.False, "1.1 s after the last measure");
        Drive(p, 1, double.NaN, enabled: true, startMs: t);
        Assert.That(p.DiffDeg, Is.EqualTo(0), "eased back over two thirds of a metre");
    }

    [Test]
    public void Switched_off_it_eases_back_to_the_model_and_does_not_jump()
    {
        var p = new ImplementSectionPlacement();
        long t = Drive(p, 2, -2.4, enabled: true);
        Assert.That(p.DiffDeg, Is.EqualTo(-2.4).Within(1e-9));
        Drive(p, 0.4, -2.4, enabled: false, startMs: t);
        Assert.Multiple(() =>
        {
            Assert.That(p.Following, Is.False);
            Assert.That(p.DiffDeg, Is.EqualTo(-1.2).Within(1e-9));
        });
    }

    [Test]
    public void A_fix_with_no_receiver_time_is_not_taken_and_follows_nothing()
    {
        var p = new ImplementSectionPlacement();
        Assert.That(p.Take(2.0, -10), Is.False, "no time: not paired by the receiver's time");
        Drive(p, 1, 2.0, enabled: true);
        Assume.That(p.DiffDeg, Is.EqualTo(2.0).Within(1e-9));
        p.Step(Step, true, -10);
        Assert.That(p.Following, Is.False, "a tractor fix with no time: no measure is fresh");
        Assert.That(p.DiffDeg, Is.EqualTo(1.7).Within(1e-9), "eased back as the tractor drives");
    }

    [Test]
    public void The_days_end_between_a_measure_and_the_next_fix_is_taken_across()
    {
        const long day = 24L * 3600 * 1000;
        var p = new ImplementSectionPlacement();
        p.Take(2.0, day - 200);
        p.Step(Step, true, 300);   // 0.5 s later, past midnight
        Assert.That(p.Following, Is.True);
        p.Step(Step, true, 900);   // 1.1 s later
        Assert.That(p.Following, Is.False);
    }

    [Test]
    public void A_reset_is_the_model_at_once_with_every_measure_forgotten()
    {
        var p = new ImplementSectionPlacement();
        Drive(p, 2, 2.0, enabled: true);
        p.Take(2.0, 3100);
        p.Reset();
        p.Step(Step, true, 3200);
        Assert.Multiple(() =>
        {
            Assert.That(p.DiffDeg, Is.EqualTo(0));
            Assert.That(p.Following, Is.False);
            Assert.That(p.MeasuredDeg, Is.NaN);
        });
    }

    [TestCase(0.0, 2.0)]
    [TestCase(45.0, -3.0)]
    [TestCase(300.0, 1.2)]
    [TestCase(359.0, 2.5)]
    public void Turned_about_the_pin_it_is_where_the_implement_s_own_gps_puts_it(double modelHeadingDeg, double diffDeg)
    {
        const double behind = 4.15;
        double h = modelHeadingDeg * Math.PI / 180, d = diffDeg * Math.PI / 180;
        double pinE = 12.0, pinN = -7.0;
        double modelE = pinE - Math.Sin(h) * behind, modelN = pinN - Math.Cos(h) * behind;
        // an antenna on the implement's centre line, 2 m behind the pin, the implement turned by diffDeg
        double antennaE = pinE - Math.Sin(h + d) * 2.0, antennaN = pinN - Math.Cos(h + d) * 2.0;
        var pose = ImplementGpsGeometry.Solve(antennaE, antennaN, double.NaN, double.NaN, pinE, pinN, behind, 0, 0,
            modelE, modelN, h)!.Value;

        var (e, n, heading) = ImplementSectionPlacement.TurnAboutPin(pinE, pinN, modelE, modelN, h, d);
        Assert.Multiple(() =>
        {
            Assert.That(pose.HeadingDiffDeg, Is.EqualTo(diffDeg).Within(1e-9));
            Assert.That(e, Is.EqualTo(pose.WorkE).Within(1e-9));
            Assert.That(n, Is.EqualTo(pose.WorkN).Within(1e-9));
            Assert.That(heading, Is.EqualTo(pose.HeadingRad).Within(1e-9));
            Assert.That(heading, Is.InRange(0, 2 * Math.PI));
        });
    }

    // Sourcery on fork #654: the receivers' noise moves a standing tractor's fix a centimetre or two a fix, and the
    // painted strip crept; a fix moved by another plane or by hand counted as up to a metre driven.
    [TestCase(0.02, 0.03, 0.0, TestName = "Standing_still_the_receivers_noise_is_no_way_driven")]
    [TestCase(0.02, 0.19, 0.0, TestName = "Under_0_2_m_a_second_the_tractor_stands")]
    [TestCase(0.2, 2.0, 0.2, TestName = "Driving_the_way_between_two_fixes_is_driven")]
    [TestCase(0.2, -2.0, 0.2, TestName = "Reversing_is_driven_too")]
    [TestCase(4.9, 2.0, 4.9, TestName = "A_way_of_fixes_lost_is_driven")]
    [TestCase(5.1, 2.0, 0.0, TestName = "A_jump_of_more_than_5_m_is_no_way_driven")]
    [TestCase(double.NaN, 2.0, 0.0, TestName = "No_way_is_no_way_driven")]
    [TestCase(0.2, double.NaN, 0.0, TestName = "No_speed_is_standing")]
    public void The_way_driven(double stepM, double speedMps, double driven) =>
        Assert.That(ImplementSectionPlacement.Driven(stepM, speedMps), Is.EqualTo(driven));

    // Sourcery on fork #654: a fix that came late was taken after a newer one and made the measure older, and its GPS
    // stopped being followed with a measure of the last second there.
    [Test]
    public void A_fix_that_came_late_does_not_make_the_measure_older()
    {
        var p = new ImplementSectionPlacement();
        p.Take(1.0, 10_000);
        p.Take(1.0, 9_400);   // heard late, after the newer one
        p.Step(0.1, enabled: true, 10_900);
        Assert.That(p.Following, Is.True, "the newest measure is 0.9 s old");
        p.Step(0.1, enabled: true, 11_100);
        Assert.That(p.Following, Is.False, "1.1 s");
    }

    [Test]
    public void A_receivers_clock_set_back_is_taken()
    {
        var p = new ImplementSectionPlacement();
        p.Take(1.0, 60_000);
        p.Step(0.1, enabled: true, 60_000);
        p.Take(1.0, 50_000);   // ten seconds back: not a late fix
        p.Step(0.1, enabled: true, 50_100);
        Assert.That(p.Following, Is.True);
    }

    [Test]
    public void Turned_clockwise_the_working_centre_behind_the_pin_goes_left()
    {
        // heading north, the drill 2.5 m behind the pin, turned 1 degree clockwise: 4.4 cm left
        var (e, n, _) = ImplementSectionPlacement.TurnAboutPin(0, 0, 0, -2.5, 0, Math.PI / 180);
        Assert.Multiple(() =>
        {
            Assert.That(e, Is.EqualTo(-2.5 * Math.Sin(Math.PI / 180)).Within(1e-12));
            Assert.That(e, Is.LessThan(-0.04));
            Assert.That(n, Is.EqualTo(-2.5 * Math.Cos(Math.PI / 180)).Within(1e-12));
        });
    }
}
