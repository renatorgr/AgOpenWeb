// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Track;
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

    private PlannedTurnRig OnPassBeforeItsEnd(int fixesToAnswer = 0)
    {
        var rig = new PlannedTurnRig(PlannerCorpus.Cases().Single(c => c.Id == "Olival|AB 159 deg|6m-r6|hard|normal"),
            configure: c => _config = c, fixesToAnswer: fixesToAnswer);
        var start = rig.Planner!.Stretches(-6)[^1];
        rig.PutOn(-6, start.Entry(Along.WithTrack) + 5, Along.WithTrack);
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
        using var rig = OnPassBeforeItsEnd(fixesToAnswer: 6);
        for (int i = 0; i < 20; i++) rig.Fix();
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
