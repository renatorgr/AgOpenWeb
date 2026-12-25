// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Sprayer;

namespace AgOpenWeb.Models.Tests.Sprayer;

/// <summary>The sprayer's tank (fork only; <see cref="SprayTankState"/>): what goes out of it, counted by the sprayer's
/// module or by the ground, and where the last one stopped.</summary>
[TestFixture]
public class SprayTankStateTests
{
    private static readonly DateTime Noon = new(2026, 12, 25, 12, 0, 0);
    private static SprayTankState Full(double? total = null) => SprayTankState.Filled(null, 600, total, Noon);

    [Test]
    public void The_modules_count_is_taken_off_and_the_ground_is_not_counted_beside_it()
    {
        var t = Full(1000);
        // One look with ground and a count that has not moved yet, then it moves by what went out in both.
        t = t.Step(1000, 100, 300);
        Assert.That(t.UsedL, Is.EqualTo(3).Within(1e-9), "until the count moves, the ground says it");
        t = t.Step(1005, 100, 300);
        for (int i = 1; i <= 10; i++) t = t.Step(1005 + 3 * i, 100, 300);
        Assert.Multiple(() =>
        {
            Assert.That(t.UsedL, Is.EqualTo(35).Within(1e-9));
            Assert.That(t.LeftL(20), Is.EqualTo(545).Within(1e-9), "less what the pump can't reach");
            Assert.That(t.Metered, Is.True);
            Assert.That(t.SprayedSqM, Is.EqualTo(1200).Within(1e-9));
            Assert.That(t.RateLha(200, 300), Is.EqualTo(35 / 0.12).Within(1e-6), "the tank's own rate");
        });
    }

    [Test]
    public void With_no_count_the_ground_and_the_planned_rate_say_it()
    {
        var t = Full();
        for (int i = 0; i < 100; i++) t = t.Step(null, 100, 300);
        Assert.Multiple(() =>
        {
            Assert.That(t.UsedL, Is.EqualTo(300).Within(1e-6), "1 ha at 300 L/ha");
            Assert.That(t.Metered, Is.False);
            Assert.That(Full().Step(null, 10_000, 0).UsedL, Is.Zero, "nothing planned: nothing counted");
        });
    }

    [Test]
    public void The_count_covers_the_time_the_module_was_silent()
    {
        var t = Full(1000).Step(1010, 300, 300);
        for (int i = 0; i < 10; i++) t = t.Step(null, 100, 300); // 30 L by the ground
        Assert.That(t.UsedL, Is.EqualTo(40).Within(1e-9));
        t = t.Step(1038, 0, 300);
        Assert.That(t.UsedL, Is.EqualTo(38).Within(1e-9), "28 L went out meanwhile, not 30 and 28");
    }

    [Test]
    public void A_meter_that_hardly_moves_does_not_take_the_ground_away()
    {
        var t = Full(1000);
        for (int i = 0; i < 100; i++) t = t.Step(1000, 100, 300);
        t = t.Step(1000.1, 100, 300);
        Assert.That(t.UsedL, Is.EqualTo(303).Within(1e-6));
    }

    [Test]
    public void A_count_put_back_to_nothing_goes_on_from_there_and_a_still_one_says_nothing_comes_out()
    {
        var t = Full(1000).Step(1050, 0, 300).Step(0, 0, 300).Step(20, 0, 300);
        Assert.That(t.UsedL, Is.EqualTo(70).Within(1e-9));
        t = t.Step(20, 5000, 300);
        Assert.That(t.UsedL, Is.EqualTo(70).Within(1e-9), "sections open with an empty tank");
    }

    [Test]
    public void Filled_again_it_starts_afresh_and_keeps_where_the_last_one_stopped()
    {
        var here = new SprayTankMark("Olival", 10, 20);
        var used = Full(1000).Step(1400, 0, 0) with { LastSprayed = here };
        var again = SprayTankState.Filled(used, 600, null, Noon);
        var twice = SprayTankState.Filled(again, 600, null, Noon);
        Assert.Multiple(() =>
        {
            Assert.That(again.LeftL(0), Is.EqualTo(600));
            Assert.That(again.Stopped, Is.EqualTo(here));
            Assert.That(again.ModuleTotalL, Is.EqualTo(1400), "the module off while filling: its count goes on from there");
            Assert.That(again.Step(1410, 0, 0).UsedL, Is.EqualTo(10));
            Assert.That(twice.Stopped, Is.EqualTo(here), "pressed twice, the mark stays");
            Assert.That(again.LeftL(700), Is.Zero, "never under nothing");
            var putRight = SprayTankState.Filled(used, 150, 1400, Noon); // 200 L by the count, 150 seen on the tank
            Assert.That((putRight.Stopped, putRight.LastSprayed, putRight.LeftL(0)), Is.EqualTo(((SprayTankMark?)null, here, 150.0)), "a number put right is no refill");
        });
    }
}
