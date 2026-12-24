// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using AgOpenWeb.Services.Exit;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// App Settings › Switch Off When the Power Goes (fork only): the choice, off until switched on, and the count, which only
/// goes on while its last number was on the screen and starts again from nothing for anything that makes it unsure.
/// </summary>
[TestFixture]
public class PowerGoneTests
{
    private string _dir = "";
    private double _now;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "aow-powergone-" + Guid.NewGuid().ToString("N"));
        _now = 1000;
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Test]
    public void Off_until_switched_on_and_kept_until_switched_off()
    {
        Assert.That(PowerGone.IsOn(_dir), Is.False, "a new installation, its folder not made yet");

        Assert.That(PowerGone.Set(_dir, true), Is.True);
        Assert.That(PowerGone.IsOn(_dir), Is.True);
        Assert.That(PowerGone.Set(_dir, true), Is.True, "pressed twice");
        Assert.That(PowerGone.IsOn(_dir), Is.True);

        Assert.That(PowerGone.Set(_dir, false), Is.True);
        Assert.That(PowerGone.IsOn(_dir), Is.False);
    }

    [Test]
    public void A_choice_the_disk_refuses_leaves_it_as_it_was()
    {
        File.WriteAllText(_dir, "a file where the folder should be");
        try
        {
            Assert.That(PowerGone.Set(_dir, true), Is.False);
            Assert.That(PowerGone.IsOn(_dir), Is.False);
        }
        finally { File.Delete(_dir); }
    }

    [Test]
    public void The_power_gone_for_10_s_starts_a_count_of_60_s_to_the_switch_off()
    {
        var power = new PowerGone();
        Assert.That(Look(power, on: true), Is.EqualTo(PowerLook.Nothing));
        for (int s = 0; s < 10; s++) Assert.That(Look(power, on: false), Is.EqualTo(PowerLook.Nothing), $"{s} s gone");
        Assert.That(Look(power, on: false), Is.EqualTo(PowerLook.Count));
        Assert.That(power.Left, Is.EqualTo(60));
        for (int left = 59; left > 0; left--)
        {
            Assert.That(Look(power, on: false), Is.EqualTo(PowerLook.Count));
            Assert.That(power.Left, Is.EqualTo(left));
        }
        Assert.That(Look(power, on: false), Is.EqualTo(PowerLook.SwitchOff));
    }

    [Test]
    public void Opened_on_its_battery_nothing_is_counted()
    {
        var power = new PowerGone();
        for (int s = 0; s < 200; s++) Assert.That(Look(power, on: false), Is.EqualTo(PowerLook.Nothing));
    }

    [Test]
    public void A_number_not_shown_on_the_screen_is_not_counted_down()
    {
        var power = Counting(left: 30);
        for (int s = 0; s < 200; s++)
        {
            Assert.That(Look(power, on: false, shown: false), Is.EqualTo(PowerLook.Count));
            Assert.That(power.Left, Is.EqualTo(30));
        }
        Look(power, on: false);
        Assert.That(power.Left, Is.EqualTo(29), "shown again");
    }

    [Test]
    public void The_power_back_AutoSteer_on_or_the_tractor_moving_no_reading_or_the_computer_slept_start_it_again()
    {
        foreach (var (why, look) in new (string, Func<PowerGone, PowerLook>)[]
        {
            ("the power back", p => Look(p, on: true)),
            ("AutoSteer on or the tractor moving", p => Look(p, on: false, held: true)),
            ("no reading", p => Look(p, on: null)),
            ("the computer slept", p => { _now += 3600; return Look(p, on: false); }),
            ("a clock set back", p => { _now -= 3600; return Look(p, on: false); }),
        })
        {
            var power = Counting(left: 2);
            Assert.That(look(power), Is.EqualTo(PowerLook.Stopped), why);
            Assert.That(power.Left, Is.Zero, why);
            for (int s = 0; s < 10; s++) Assert.That(Look(power, on: false), Is.EqualTo(PowerLook.Nothing), why);
            Assert.That(Look(power, on: false), Is.EqualTo(PowerLook.Count), why);
            Assert.That(power.Left, Is.EqualTo(60), why + ": the whole count again");
        }
    }

    [Test]
    public void Kept_on_nothing_is_counted_until_the_power_has_been_back()
    {
        var power = Counting(left: 2);
        power.Keep();
        for (int s = 0; s < 200; s++) Assert.That(Look(power, on: false), Is.EqualTo(PowerLook.Nothing));
        Look(power, on: true);
        for (int s = 0; s < 10; s++) Assert.That(Look(power, on: false), Is.EqualTo(PowerLook.Nothing));
        Assert.That(Look(power, on: false), Is.EqualTo(PowerLook.Count));
    }

    private PowerLook Look(PowerGone power, bool? on, bool held = false, bool shown = true) => power.Look(_now += 1, on, held, shown);

    private PowerGone Counting(int left)
    {
        var power = new PowerGone();
        Look(power, on: true);
        while (power.Left != left) Look(power, on: false);
        return power;
    }
}
