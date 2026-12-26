// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.HandTests;

namespace AgOpenWeb.Models.Tests;

/// <summary>
/// The guide of a hand test's pass (<see cref="HandTestPassGuide"/>, Docs/HAND_TESTS.md): what it says as the tractor
/// drives it, and whether the pass counts. Fork only.
/// </summary>
public class HandTestPassGuideTests
{
    // 150 m north: the measured part 40 to 120, lift by 138. EARLY: down from 0, by 22. LATE: down from 40, by 46.
    private static HandTestPass Pass(bool late = false) => new("2L", new (double, double)[] { (0, 0), (0, 70), (0, 150) },
        late ? 40 : 0, late ? 46 : 22, 40, 120, 138);

    private const double Kmh = 6.5, Dt = 0.2;

    private sealed class Drive(HandTestPass pass)
    {
        public readonly HandTestPassGuide Guide = new(pass, "the drill");
        public readonly List<string> Told = new();
        public HandTestGuideLine Line;

        /// <summary>Drives north from <paramref name="from"/> to <paramref name="to"/>; what it reads there by <paramref name="at"/>.</summary>
        public Drive Go(double from, double to, Func<double, HandTestPassFix> at)
        {
            for (double n = from; n < to; n += Kmh / 3.6 * Dt)
            {
                Line = Guide.Step(at(n), Dt);
                if (Line.Tell != HandTestTell.None) Told.Add($"{Line.Tell} at {n:0}: {Line.TellText}");
            }
            return this;
        }
    }

    private static HandTestPassFix At(double n, bool? down, double e = 0, double heading = 0, bool steer = true, double angle = 0,
        string rtk = "", string fix = "", bool? turnLeft = null) => new(e, n, heading, Kmh, steer, down, angle, rtk, fix, turnLeft);

    [Test]
    public void An_early_pass_done_right_counts_and_is_told_when_to_lower_and_to_lift()
    {
        var d = new Drive(Pass()).Go(2, 150, n => At(n, n is > 10 and < 124));
        Assert.Multiple(() =>
        {
            Assert.That(d.Guide.Counts, Is.True, d.Guide.Why);
            Assert.That(d.Guide.Finished, Is.True);
            Assert.That(d.Guide.LoweredAt, Is.EqualTo(10).Within(0.5));
            Assert.That(d.Told, Is.EqualTo(new[]
            {
                "Lower at 3: Lower the drill now", "Good at 120: ✓ Pass 2L is good. Lift the drill now",
            }));
        });
    }

    [Test]
    public void A_late_pass_says_to_keep_it_up_until_its_place()
    {
        var d = new Drive(Pass(late: true)).Go(5, 20, n => At(n, false));
        Assert.That(d.Line.Text, Is.EqualTo("Keep the drill UP until NOW shows"));
        Assert.That(d.Line.Count!.Value.What, Is.EqualTo("LOWER IN"));
        Assert.That(d.Line.Count!.Value.Metres, Is.EqualTo(20).Within(0.5));
        d.Go(20, 150, n => At(n, n is > 41 and < 122));
        Assert.That(d.Guide.Counts, Is.True, d.Guide.Why);
        Assert.That(d.Told[0], Is.EqualTo("Lower at 38: Lower the drill now"));
    }

    [Test]
    public void The_metres_to_what_is_to_be_done_are_counted_down()
    {
        // Each run of one countdown: its words, the first and the last metres; it never goes up. Metres always mean wait:
        // what is to be done at once has none (NaN), as the tester waited for the zero of the leeway shown under "LOWER
        // now" (26 Dec 2026).
        var runs = new List<(string What, double First, double Last)>();
        var guide = new HandTestPassGuide(Pass(late: true), "the drill");
        for (double n = 5; n < 150; n += Kmh / 3.6 * Dt)
        {
            if (guide.Step(At(n, n is > 41 and < 122), Dt).Count is not { } c) continue;
            if (runs.Count == 0 || runs[^1].What != c.What) runs.Add((c.What, c.Metres, c.Metres));
            Assert.That(c.Metres, double.IsNaN(runs[^1].Last) ? Is.NaN : Is.LessThanOrEqualTo(runs[^1].Last));
            runs[^1] = runs[^1] with { Last = c.Metres };
        }
        Assert.That(runs.Select(r => (r.What, Math.Round(r.First), Math.Round(r.Last))), Is.EqualTo(new[]
        {
            ("LOWER IN", 35.0, 2.0),    // up to the second before its place, when it is told
            ("LOWER", double.NaN, double.NaN), // until it is down
            ("LIFT IN", 78.0, 0.0),
            ("LIFT", double.NaN, double.NaN), // until it is known to be up
        }));
    }

    [Test]
    public void Lowered_out_of_its_place_does_not_count()
    {
        var early = new Drive(Pass(late: true)).Go(5, 150, n => At(n, n is > 25 and < 122));
        var late = new Drive(Pass()).Go(5, 150, n => At(n, n is > 30 and < 122));
        var never = new Drive(Pass()).Go(5, 150, n => At(n, false));
        Assert.Multiple(() =>
        {
            Assert.That((early.Guide.Counts, early.Guide.Why), Is.EqualTo(((bool?)false, "the drill was lowered 15 m too soon")));
            Assert.That((late.Guide.Counts, late.Guide.Why), Is.EqualTo(((bool?)false, "the drill was lowered 8 m too late")));
            Assert.That((never.Guide.Counts, never.Guide.Why), Is.EqualTo(((bool?)false, "the drill was not lowered in its place")));
        });
    }

    [Test]
    public void The_drill_still_turned_after_the_turn_is_waited_for()
    {
        var d = new Drive(Pass()).Go(2, 8, n => At(n, false, angle: -24));
        Assert.That(d.Line.Text, Is.EqualTo("Keep the drill UP until NOW shows: it is still turned 24°"));
        Assert.That(d.Line.Count, Is.Null, "no metres to wait for: it is told when it is straight");
        // The end of the U-turn: it swings through straight to the other side, growing, and is not told yet.
        d.Go(8, 9, n => At(n, false, angle: 24 - 16 * (n - 8), heading: 12));
        d.Go(9, 11, n => At(n, false, angle: 8 + 5 * (n - 9)));
        Assert.That(d.Line.Text, Does.StartWith("Keep the drill UP until NOW shows: it is still turned 1"));
        Assert.That(d.Told, Is.Empty);
        // Coming straighter: told as it is within 15 degrees.
        d.Go(11, 14, n => At(n, false, angle: 19 - 4 * (n - 11)));
        Assert.That(d.Told, Is.EqualTo(new[] { "Lower at 12: Lower the drill now" }));
        // Told: a little more does not take it back.
        d.Go(14, 15, n => At(n, false, angle: 17));
        Assert.That(d.Line.Text, Does.StartWith("LOWER the drill at once"));
        Assert.That(d.Told, Has.Count.EqualTo(1));
        // Not straight by the last place it may go down: told all the same.
        Assert.That(new Drive(Pass()).Go(2, 21, n => At(n, false, angle: 24)).Told, Is.EqualTo(new[] { "Lower at 20: Lower the drill now" }));
    }

    [Test]
    public void A_setting_not_as_asked_is_said_before_the_pass_and_spoils_it_when_left()
    {
        const string fix = "turn «Move the line so the implement stays on it» ON";
        var d = new Drive(Pass()).Go(-60, 45, n => At(n, n > 10, fix: n < 20 ? fix : ""));
        Assert.That(d.Told[0], Is.EqualTo("Warn at -60: Before pass 2L: " + fix));
        d.Go(45, 125, n => At(n, true));
        Assert.That(d.Guide.Counts, Is.True, d.Guide.Why);

        var left = new Drive(Pass()).Go(2, 125, n => At(n, n > 10, fix: n > 60 ? fix : ""));
        Assert.That((left.Guide.Counts, left.Guide.Why), Is.EqualTo(((bool?)false, $"a setting was not right ({fix})")));
    }

    [Test]
    public void AutoSteer_off_RTK_lost_and_the_pass_left_are_kept()
    {
        var steer = new Drive(Pass()).Go(2, 125, n => At(n, n > 10, steer: n is < 70 or > 75));
        var rtk = new Drive(Pass()).Go(2, 125, n => At(n, n > 10, rtk: n is > 80 and < 90 ? "the implement" : ""));
        var left = new Drive(Pass()).Go(2, 125, n => At(n, n > 10, e: n is > 90 and < 95 ? 1.5 : 0));
        var up = new Drive(Pass()).Go(2, 125, n => At(n, n is > 10 and < 100));
        Assert.Multiple(() =>
        {
            Assert.That(steer.Guide.Why, Is.EqualTo("AutoSteer was off at 30 m into the measured part"));
            Assert.That(rtk.Guide.Why, Is.EqualTo("no RTK fixed on the implement at 40 m into the measured part"));
            Assert.That(left.Guide.Why, Is.EqualTo("the tractor left the pass at 50 m into the measured part"));
            Assert.That(up.Guide.Why, Is.EqualTo("the drill came up at 60 m into the measured part"));
        });
    }

    [Test]
    public void A_work_switch_that_drops_out_for_a_moment_and_a_short_RTK_loss_do_not_spoil_it()
    {
        var d = new Drive(Pass()).Go(2, 125, n => At(n, n > 10 && n is not (> 60 and < 61), rtk: n is > 80 and < 81.5 ? "the tractor" : ""));
        Assert.That(d.Guide.Counts, Is.True, d.Guide.Why);
    }

    // A tester's drill, 24 Dec 2026: its sensor went on and off as the drill came down (12:49:19), and with the discs down
    // it dropped out for 0.9, 0.5 and 0.6 s in a row (13:35:26) and for 1.5 s (13:29:22), the drill's antenna no higher.
    [Test]
    public void A_sensor_at_the_edge_of_its_reach_neither_spoils_the_pass_nor_moves_the_place_it_was_lowered()
    {
        static bool Down(double n)
        {
            double s = n / (Kmh / 3.6), down = 10 / (Kmh / 3.6), drop = 60 / (Kmh / 3.6);
            if (s < down || n > 124) return false;
            if (s < down + 2.6) return s - down is < 0.4 or (> 1.0 and < 1.3) or (> 1.8 and < 2.2);
            return !((s - drop) is (> 0 and < 0.9) or (> 1.2 and < 1.7) or (> 2.7 and < 3.3) or (> 9 and < 10.5));
        }
        var d = new Drive(Pass()).Go(2, 150, n => At(n, Down(n)));
        Assert.Multiple(() =>
        {
            Assert.That(d.Guide.Counts, Is.True, d.Guide.Why);
            Assert.That(d.Guide.Finished, Is.True);
            Assert.That(d.Guide.LoweredAt, Is.EqualTo(10).Within(0.5));
        });
    }

    [Test]
    public void A_pass_beside_it_the_other_way_and_one_joined_in_its_middle_are_not_it()
    {
        var beside = new Drive(Pass()).Go(10, 60, n => At(n, false, e: 2.956));
        var back = new Drive(Pass()).Go(10, 60, n => At(n, false, heading: 180));
        var middle = new Drive(Pass()).Go(60, 130, n => At(n, false));
        Assert.Multiple(() =>
        {
            Assert.That(new Drive(Pass()).Go(10, 11, n => At(n, false, e: 2.956, steer: false)).Line.Text, Is.EqualTo("Pass 2L is 3.0 m to your left"));
            Assert.That(beside.Line.Text, Is.EqualTo("This is not pass 2L: it is 3 m to your left"));
            Assert.That(beside.Told, Is.EqualTo(new[] { "Warn at 10: This is not pass 2L" }));
            // The end of the U-turn, nearly in line with the pass and not on it yet, is not another pass.
            Assert.That(new Drive(Pass()).Go(2, 10, n => At(n, false, e: 7) with { Turning = true }).Told, Is.Empty);
            Assert.That(beside.Guide.Counts, Is.Null);
            Assert.That(back.Guide.Counts, Is.Null);
            Assert.That(middle.Guide.Counts, Is.Null);
            Assert.That(middle.Told[0], Does.Contain("This is past the start of pass 2L"));
        });
    }

    [Test]
    public void A_U_turn_planned_to_the_wrong_side_is_said_in_time_and_does_not_spoil_the_pass()
    {
        var pass = Pass() with { NextTurnLeft = false };
        var d = new Drive(pass).Go(2, 60, n => At(n, n > 10, turnLeft: n < 20 ? null : true));
        Assert.That(d.Told, Is.EqualTo(new[]
        {
            "Lower at 3: Lower the drill now", "Warn at 20: The next U-turn must go RIGHT: tap its arrow, at the top right of the map",
        }));
        d.Go(60, 150, n => At(n, n < 124, turnLeft: false));
        Assert.That(d.Guide.Counts, Is.True, d.Guide.Why);

        // Not in the place of what is to be done with the implement.
        Assert.That(new Drive(pass).Go(2, 8, n => At(n, false, turnLeft: true)).Line.Text, Does.StartWith("LOWER the drill at once"));
        Assert.That(new Drive(Pass()).Go(2, 60, n => At(n, n > 10, turnLeft: true)).Told, Has.Count.EqualTo(1));
    }

    [Test]
    public void A_pass_that_does_not_count_can_be_driven_again()
    {
        var d = new Drive(Pass()).Go(2, 150, n => At(n, n is > 10 and < 124, steer: n < 70));
        Assert.That(d.Guide.Counts, Is.False);
        Assert.That(d.Line.Text, Does.EndWith("Go on, and drive it again at the end."));
        d.Go(2, 150, n => At(n, n is > 10 and < 124));
        Assert.That(d.Guide.Counts, Is.True, d.Guide.Why);
    }

    [Test]
    public void A_place_is_told_along_a_bent_path_and_past_its_ends()
    {
        var p = new HandTestPass("1R", new (double, double)[] { (0, 0), (0, 100), (100, 100) }, 0, 10, 20, 150, 170);
        Assert.Multiple(() =>
        {
            Assert.That(p.At(2, -5), Is.EqualTo((-5.0, 2.0, 0.0)));
            Assert.That(p.At(50, 97), Is.EqualTo((150.0, 3.0, 90.0)));
            Assert.That(p.At(110, 101), Is.EqualTo((210.0, -1.0, 90.0)));
        });
    }

    private static string PackWith(string step, int version = 2) => "{ \"format\": \"" + HandTestPack.Format + "\", \"version\": " + version
        + ", \"tests\": [ { \"id\": 1, \"title\": \"t\", \"steps\": [ { \"do\": \"x\", " + step + " } ] } ] }";

    private const string GoodPass = "\"pass\": { \"name\": \"2L\", \"path\": [[0, 0], [0, 150]], \"lower\": [0, 22], \"measure\": [40, 120], \"liftBy\": 138 }";

    [Test]
    public void A_pack_gives_a_step_its_pass_and_settings()
    {
        string step = GoodPass + ", \"settings\": { \"moveLineForImplement\": false, \"uTurnRadius\": 8 }";
        var (pack, refusal) = HandTestPack.Parse(PackWith(step));
        Assert.That(refusal, Is.Null);
        var s = pack!.Tests[0].Steps[0];
        Assert.Multiple(() =>
        {
            Assert.That(s.Guided, Is.True);
            Assert.That(s.Pass!.NextTurnLeft, Is.Null);
            Assert.That(HandTestPack.Parse(PackWith(GoodPass.Replace("138", "138, \"nextTurn\": \"left\""))).Pack!.Tests[0].Steps[0].Pass!.NextTurnLeft, Is.True);
            Assert.That(s.Pass!.SameAs(new HandTestPass("2L", new (double, double)[] { (0, 0), (0, 150) }, 0, 22, 40, 120, 138)), Is.True);
            Assert.That(s.Settings, Is.EqualTo(new[] { new HandTestWant(HandTestSetting.MoveLineForImplement, 0), new HandTestWant(HandTestSetting.UTurnRadius, 8) }));
            Assert.That(s.Settings[0].Fix(1), Is.EqualTo("turn «Move the line so the implement stays on it» OFF"));
            Assert.That(s.Settings[1].Fix(10), Is.EqualTo("set U-turn radius to 8 m (it is 10)"));
            // The same pack read again is the same test: one being done goes on.
            Assert.That(pack.Tests[0].DoneAs(HandTestPack.Parse(PackWith(step)).Pack!.Tests[0]), Is.True);
            Assert.That(pack.Tests[0].DoneAs(HandTestPack.Parse(PackWith(step.Replace("138", "139"))).Pack!.Tests[0]), Is.False);
        });
    }

    [TestCase(GoodPass, 1, "version 2")]
    [TestCase("\"settings\": { \"turnAutoSteerOn\": true }", 2, "does not check (turnAutoSteerOn)")]
    [TestCase("\"settings\": { \"uTurnRadius\": true }", 2, "a value it cannot have")]
    [TestCase("\"pass\": { \"name\": \"2L\" }", 2, "without its path")]
    [TestCase("\"pass\": { \"name\": \"2L\", \"path\": [[0, 0], [0, 150]], \"lower\": [0, 22], \"measure\": [40, 120], \"liftBy\": 138, \"nextTurn\": \"up\" }", 2, "neither left nor right")]
    [TestCase("\"pass\": { \"name\": \"2L\", \"path\": [[0, 0], [0, 150]], \"lower\": [0, 22], \"measure\": [120, 40], \"liftBy\": 138 }", 2, "out of order")]
    [TestCase("\"pass\": { \"name\": \"2L\", \"path\": [[0, 0], [0, 0], [0, 150]], \"lower\": [0, 22], \"measure\": [40, 120], \"liftBy\": 138 }", 2, "in one place")]
    [TestCase("\"pass\": { \"name\": \"2L\", \"path\": [[0, 0], [0, 150]], \"steer\": true, \"lower\": [0, 22], \"measure\": [40, 120], \"liftBy\": 138 }", 2, "does not do (steer)")]
    public void A_pass_or_a_setting_that_cannot_be_followed_refuses_the_pack(string step, int version, string why)
    {
        var (pack, refusal) = HandTestPack.Parse(PackWith(step, version));
        Assert.That(pack, Is.Null);
        Assert.That(refusal, Does.Contain(why));
    }
}
