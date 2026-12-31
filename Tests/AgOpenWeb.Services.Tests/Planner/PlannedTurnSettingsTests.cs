// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Track;
using AgOpenWeb.Services.YouTurn;
using AgOpenWeb.Services.YouTurn.Planner;

namespace AgOpenWeb.Services.Tests.Planner;

/// <summary>
/// A turn of the search planner and what changes while it waits to be driven: planned up to a pass ahead, it was kept and
/// driven when the U-turn radius, the distance from the boundary, the implement or the fence had changed since (the
/// planner is made again for each, the turn was not). The planner's turns were also not held to what AutoSteer steers
/// (Max Steer Angle on the wheelbase), a turn left for contour was driven again as contour went off, and a manual turn
/// asked for on one pass was driven after a lateral move to another. Through the app's GPS pipeline
/// (<see cref="PlannedTurnRig"/>).
/// </summary>
[TestFixture]
public class PlannedTurnSettingsTests
{
    private ConfigurationStore _config = null!;

    private PlannedTurnRig OnPassBeforeItsEnd(int fixesToAnswer = 0, bool inline = true)
    {
        var rig = new PlannedTurnRig(PlannerCorpus.Cases().Single(c => c.Id == "Olival|AB 159 deg|6m-r6|hard|normal"),
            inline: inline, configure: c => _config = c, fixesToAnswer: fixesToAnswer);
        var start = rig.Planner!.Stretches(-6)[^1];
        rig.PutOn(-6, start.Entry(Along.WithTrack) + 5, Along.WithTrack);
        return rig;
    }

    // Where the planner has a turn to either side, its answers two fixes after they are asked.
    private PlannedTurnRig InTheMiddleOfAPass()
    {
        var rig = OnPassBeforeItsEnd(fixesToAnswer: 2);
        rig.PutOn(-4, rig.Planner!.Stretches(-4).MaxBy(s => s.Length)!.Exit(Along.WithTrack) - 100, Along.WithTrack);
        for (int i = 0; i < 10; i++) rig.Fix();
        return rig;
    }

    [Test]
    public void A_turn_planned_before_a_setting_changed_is_planned_again_for_it()
    {
        using var rig = OnPassBeforeItsEnd();
        Assert.That(rig.DriveUntil(r => r.YouTurn?.TurnPath is { Count: > 2 }, 4000), Is.True, "a turn is planned");
        var old = rig.Last!.YouTurn!.TurnPath!;
        Assume.That(rig.Last.YouTurn.IsExecuting, Is.False, "not yet driven");
        Assume.That(FrontToolLine.TightestBend(old), Is.LessThan(8));

        _config.Guidance.UTurnRadius = 10;
        Assert.That(rig.DriveUntil(r => r.YouTurn?.IsExecuting == true, 4000), Is.True, "a turn is driven");

        Assert.That(FrontToolLine.TightestBend(rig.Last.YouTurn!.TurnPath!), Is.GreaterThan(9.5), "on the radius set now");
    }

    [Test]
    public void A_radius_tighter_than_AutoSteer_steers_gets_no_turn_and_says_the_radius_that_does()
    {
        using var rig = OnPassBeforeItsEnd();
        Assert.That(rig.DriveUntil(r => r.YouTurn?.TurnPath is { Count: > 2 }, 4000), Is.True, "a turn is planned");

        _config.Vehicle.MaxSteerAngle = 15; // on the rig's wheelbase well over 6 m
        rig.Fix();
        Assert.That(rig.Last!.YouTurn?.TurnPath, Is.Null, "the turn planned goes");
        for (int i = 0; i < 10; i++) rig.Fix();
        Assert.That(rig.Notices.Select(n => n.Text), Has.Exactly(1).Contains("tighter than AutoSteer steers"));
        rig.Manual(left: true);
        rig.Fix();
        Assert.That(rig.Last!.YouTurn?.IsExecuting, Is.Not.True, "nor by the button");
        Assert.That(rig.Notices.Select(n => n.Text), Has.Exactly(2).Contains("tighter than AutoSteer steers"));

        _config.Vehicle.MaxSteerAngle = 40; // put right: a turn again, with nothing else touched
        Assert.That(rig.DriveUntil(r => r.YouTurn?.TurnPath is { Count: > 2 }, 10), Is.True);

        _config.Vehicle.MaxSteerAngle = 15;
        Assert.That(rig.DriveUntil(r => r.YouTurn?.IsExecuting == true || !rig.AutoSteerOn, 4000), Is.True);
        Assert.That((rig.Last!.YouTurn?.IsExecuting, rig.AutoSteerOn), Is.EqualTo(((bool?)false, false)), "AutoSteer off at the end of the pass, as with no turn there");
    }

    /// <summary>A setting touched and put back while the turn waits: the planner is the one there was, and so is the turn.
    /// Dropped as the planner was looked at again, it could be too late to plan another before the end of the pass.</summary>
    [Test]
    public void A_turn_waits_while_a_setting_is_changed_and_put_back()
    {
        using var rig = OnPassBeforeItsEnd(inline: false);
        // The answers come on the planner's own worker: the tractor all but stands while one is asked for. At a fix every
        // 5 ms it was at the end of its pass before a slow computer had answered.
        for (int i = 0; i < 2000 && rig.Last?.YouTurn?.TurnPath is not { Count: > 2 }; i++)
        {
            rig.Fix();
            Thread.Sleep(rig.Planner == null || rig.Pipeline.PlannerDrive?.End == EndOutcome.Asking ? 200 : 5);
        }
        Assert.That(rig.Last!.YouTurn?.TurnPath, Has.Count.GreaterThan(2), "a turn is planned");
        var planned = rig.Last!.YouTurn!.TurnPath;
        double was = _config.Guidance.UTurnExtension;

        rig.Service.HoldWorker(); // or the planner for the changed setting could be ready before it is put back
        _config.Guidance.UTurnExtension = was + 3;
        rig.Fix();
        _config.Guidance.UTurnExtension = was;
        rig.Fix();
        Assert.That(rig.Last!.YouTurn?.TurnPath, Is.SameAs(planned), "while the planner is made");
        rig.Service.ReleaseWorker();
        rig.Service.WaitIdle();
        rig.Fix();

        Assert.That(rig.Last!.YouTurn?.TurnPath, Is.SameAs(planned));
    }

    [TestCase(false, false, TestName = "A_manual_turn_asked_in_the_middle_of_a_pass_is_driven_as_it_is_answered")]
    [TestCase(true, false, TestName = "A_manual_turn_answered_after_the_steering_changed_is_not_driven")]
    [TestCase(true, true, TestName = "Nor_is_the_one_pressed_first_when_the_second_press_is_refused")]
    public void Manual_turn_asked_before_the_steering_changed(bool changed, bool pressedAgain)
    {
        using var rig = InTheMiddleOfAPass();
        rig.Manual(left: true);
        rig.Fix();
        Assert.That(rig.Pipeline.PlannerDrive!.ManualAsked, Is.True, "not answered yet");

        if (changed) _config.Vehicle.MaxSteerAngle = 15;
        if (pressedAgain) rig.Manual(left: true);

        Assert.That(rig.DriveUntil(r => r.YouTurn?.IsExecuting == true, 12), Is.EqualTo(!changed));
        Assert.That(rig.Notices.Select(n => n.Text), changed ? Has.Some.Contains("tighter than AutoSteer steers") : Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void A_turn_left_for_contour_leaves_the_tractor_on_the_nearer_of_its_two_passes(bool pastTheMiddle)
    {
        using var rig = OnPassBeforeItsEnd();
        Assert.That(rig.DriveUntil(r => r.YouTurn?.IsExecuting == true, 4000), Is.True, "a turn is driven");
        var path = rig.Last!.YouTurn!.TurnPath!;
        int from = rig.Last.Guidance!.HowManyPathsAway, to = rig.Last.YouTurn.ReturnPassTargetPath!.Value;
        var middle = path[path.Count * (pastTheMiddle ? 6 : 3) / 10];
        Assert.That(rig.DriveUntil(_ => GeometryMath.Distance(rig.Position, new Vec2(middle.Easting, middle.Northing)) < 1, 400), Is.True);

        rig.Pipeline.SetContourMode(true);
        rig.Fix();

        Assert.That(rig.Last!.Guidance!.HowManyPathsAway, Is.EqualTo(pastTheMiddle ? to : from));
    }

    [Test]
    public void A_turn_left_for_contour_is_not_driven_again_when_contour_goes_off()
    {
        using var rig = OnPassBeforeItsEnd();
        Assert.That(rig.DriveUntil(r => r.YouTurn?.IsExecuting == true, 4000), Is.True, "a turn is driven");
        for (int i = 0; i < 20; i++) rig.Fix();

        rig.Pipeline.SetContourMode(true);
        rig.Fix();
        Assert.That(rig.Last!.YouTurn?.IsExecuting, Is.Not.True);
        rig.Pipeline.SetContourMode(false);
        rig.Fix();
        Assert.That(rig.Last!.YouTurn?.IsExecuting, Is.Not.True);
    }

    [Test]
    public void A_manual_turn_asked_for_is_called_off_when_the_line_is_moved_to_another_pass()
    {
        using var rig = InTheMiddleOfAPass();
        rig.Manual(left: true);
        rig.Fix();
        Assert.That(rig.Pipeline.PlannerDrive!.ManualAsked, Is.True, "not answered yet");

        rig.MoveOver(left: false);
        rig.Fix();

        Assert.That(rig.Pipeline.PlannerDrive!.ManualAsked, Is.False);
        Assert.That(rig.Notices.Select(n => n.Text), Has.Some.Contains("moved to another pass"));
        Assert.That(rig.DriveUntil(r => r.YouTurn?.IsExecuting == true, 12), Is.False);
    }
}
