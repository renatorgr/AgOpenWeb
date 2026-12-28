// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Display;

namespace AgOpenWeb.Models.Tests;

/// <summary>
/// The screen's brightness by the light the device's sensor reads (Screen &amp; Alerts › Screen Brightness › Follows
/// Light; fork only): by the light's logarithm between the dark and daylight, more light followed within seconds and less
/// slowly, no small steps, and no reading changes nothing.
/// </summary>
[TestFixture]
public class LightFollowerTests
{
    [Test]
    public void The_brightness_goes_by_the_lights_logarithm_between_the_dark_and_daylight()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LightFollower.PercentFor(0, 20, 100), Is.EqualTo(20), "no light: the darkest");
            Assert.That(LightFollower.PercentFor(LightFollower.DarkLux, 20, 100), Is.EqualTo(20));
            Assert.That(LightFollower.PercentFor(LightFollower.DaylightLux, 20, 100), Is.EqualTo(100));
            Assert.That(LightFollower.PercentFor(100_000, 20, 100), Is.EqualTo(100), "the sun: the brightest");
            // 5 to 5000 lux is three decades: 50 lux one third of the way, 500 two thirds.
            Assert.That(LightFollower.PercentFor(50, 20, 100), Is.EqualTo(47));
            Assert.That(LightFollower.PercentFor(500, 20, 100), Is.EqualTo(73));
            Assert.That(LightFollower.PercentFor(300, 20, 100), Is.EqualTo(67), "an office: about 60 % of the way");
            Assert.That(LightFollower.PercentFor(500, 100, 20), Is.EqualTo(73), "either way round");
            Assert.That(LightFollower.PercentFor(double.NaN, 20, 100), Is.EqualTo(100));
        });
    }

    [Test]
    public void The_first_reading_is_taken_whole_and_the_same_light_changes_nothing()
    {
        var f = new LightFollower();
        Assert.That(f.Step(500, 0, 20, 100), Is.EqualTo(73));
        Assert.That(f.Percent, Is.EqualTo(73));
        Assert.That(f.Step(500, 0.5, 20, 100), Is.EqualTo(-1), "nothing to change");
        Assert.That(f.SmoothedLux, Is.EqualTo(500).Within(1e-9));
    }

    [Test]
    public void More_light_is_followed_within_seconds_and_less_light_slowly()
    {
        var up = new LightFollower();
        up.Step(5, 0, 20, 100);
        int brightAfter = Run(up, 5000, seconds: 3 * LightFollower.RiseSeconds);
        Assert.That(brightAfter, Is.GreaterThanOrEqualTo(95), "into the sun: nearly the brightest in three time constants");

        var down = new LightFollower();
        down.Step(5000, 0, 20, 100);
        int afterTheSameTime = Run(down, 5, seconds: 3 * LightFollower.RiseSeconds);
        Assert.That(afterTheSameTime, Is.GreaterThan(60), "into the shade: still bright after the same time");
        int afterLong = Run(down, 5, seconds: 5 * LightFollower.FallSeconds);
        Assert.That(afterLong, Is.EqualTo(20), "and the darkest at last");
    }

    [Test]
    public void A_shadow_passing_over_the_tablet_does_not_dim_it()
    {
        var f = new LightFollower();
        f.Step(20_000, 0, 20, 100);
        // A cab pillar's or a tree's shadow: 200 lux for a second.
        Assert.That(f.Step(200, 0.5, 20, 100), Is.EqualTo(-1));
        Assert.That(f.Step(200, 0.5, 20, 100), Is.EqualTo(-1));
        Assert.That(f.Step(20_000, 0.5, 20, 100), Is.EqualTo(-1));
        Assert.That(f.Percent, Is.EqualTo(100));
    }

    [Test]
    public void No_step_smaller_than_the_least_but_the_ends_are_always_reached()
    {
        var f = new LightFollower();
        Assert.That(f.Step(300, 0, 20, 100), Is.EqualTo(67));
        Assert.That(f.Step(330, 60, 20, 100), Is.EqualTo(-1), "a step of 2 % is not made");
        Assert.That(f.Step(600, 60, 20, 100), Is.EqualTo(75), "one of 8 % is");

        var end = new LightFollower();
        Assert.That(end.Step(4300, 0, 20, 100), Is.EqualTo(98));
        Assert.That(end.Step(6000, 60, 20, 100), Is.EqualTo(100), "the brightest is reached even by 2 %");
    }

    [Test]
    public void No_reading_changes_nothing_and_a_reset_takes_the_next_reading_whole()
    {
        var f = new LightFollower();
        f.Step(5000, 0, 20, 100);
        Assert.That(f.Step(double.NaN, 0.5, 20, 100), Is.EqualTo(-1), "the sensor silent");
        Assert.That(f.Step(-1, 0.5, 20, 100), Is.EqualTo(-1), "a reading under 0");
        Assert.That(f.Step(double.PositiveInfinity, 0.5, 20, 100), Is.EqualTo(-1));
        Assert.That(f.Percent, Is.EqualTo(100));

        f.Reset();
        Assert.That(double.IsNaN(f.SmoothedLux), Is.True);
        Assert.That(f.Step(5, 0.5, 20, 100), Is.EqualTo(20), "taken whole, not smoothed from the last light");
    }

    [Test]
    public void A_long_gap_is_counted_as_a_minute_at_most()
    {
        var f = new LightFollower();
        f.Step(5000, 0, 20, 100);
        // A minute is four of the fall's time constants: nearly the darkest, and an hour counts no further.
        int afterAnHour = f.Step(5, 3600, 20, 100);
        var g = new LightFollower();
        g.Step(5000, 0, 20, 100);
        Assert.That(afterAnHour, Is.EqualTo(g.Step(5, LightFollower.MaxGapSeconds, 20, 100)));
        Assert.That(new LightFollower().Step(5, double.NaN, 20, 100), Is.EqualTo(20), "a first reading with no time");
    }

    private static int Run(LightFollower f, double lux, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.5) f.Step(lux, 0.5, 20, 100);
        return f.Percent;
    }
}
