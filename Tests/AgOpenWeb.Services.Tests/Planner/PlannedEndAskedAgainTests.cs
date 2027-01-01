// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Services.YouTurn;
using AgOpenWeb.Services.YouTurn.Planner;

namespace AgOpenWeb.Services.Tests.Planner;

/// <summary>
/// What changes while the planner is still being asked for the turn at the end ahead: the rows skipped, the U-turn arrow.
/// The answer to the question before was driven (CodeRabbit's reading of the planned drive, 1 January
/// 2027); and a turn driven wide near its end was taken as driven.
/// </summary>
[TestFixture]
public class PlannedEndAskedAgainTests
{
    private const string Olival = "Olival|AB 159 deg|6m-r6|soft|normal";

    private static PlannedTurnRig OnThePass(int fixesToAnswer)
    {
        var rig = new PlannedTurnRig(PlannerCorpus.Cases().Single(c => c.Id == Olival), fixesToAnswer: fixesToAnswer);
        var start = rig.Planner!.Stretches(-6)[^1];
        rig.PutOn(-6, start.Entry(Along.WithTrack) + 5, Along.WithTrack);
        return rig;
    }

    private static PlannedTurnRig Asking()
    {
        var rig = OnThePass(fixesToAnswer: 12);
        Assert.That(rig.DriveUntil(_ => rig.Pipeline.PlannerDrive!.End == EndOutcome.Asking && rig.Pipeline.PlannerLink!.Waiting > 0, 200), Is.True, "the end is being asked");
        for (int i = 0; i < 3; i++) rig.Fix();
        Assume.That(rig.Last!.YouTurn?.TurnPath, Is.Null, "no answer yet");
        return rig;
    }

    private static int FirstPassPlanned(PlannedTurnRig rig)
    {
        Assert.That(rig.DriveUntil(r => r.YouTurn?.TurnPath is { Count: > 2 }, 2000), Is.True, "a turn is planned");
        return rig.Last!.YouTurn!.ReturnPassTargetPath!.Value;
    }

    [Test]
    public void The_rows_skipped_changed_while_the_end_is_asked_the_turn_goes_by_the_new_ones()
    {
        using var as_it_is = Asking();
        int before = FirstPassPlanned(as_it_is);
        Assume.That(Math.Abs(before + 6), Is.EqualTo(1), "no row skipped: the pass beside");

        using var rig = Asking();
        rig.Pipeline.SetYouTurnConfig(2, false, 0, 0);
        int planned = FirstPassPlanned(rig);

        Assert.That(Math.Abs(planned + 6), Is.EqualTo(3), "two rows skipped");
    }

    /// <summary>While a turn is driven the end of the pass it leads to is asked ahead and told when it has no turn. The rows
    /// skipped changed then, nobody asked again, and it was told only on that pass (CodeRabbit on fork #906).</summary>
    [Test]
    public void The_rows_skipped_changed_in_a_turn_the_end_it_leads_to_is_asked_ahead_again()
    {
        using var rig = OnThePass(fixesToAnswer: 12);
        Assert.That(rig.DriveUntil(r => r.YouTurn?.IsExecuting == true && rig.Pipeline.PlannerLink!.Waiting > 0, 4000), Is.True, "asked ahead in the turn");
        Assert.That(rig.DriveUntil(_ => rig.Pipeline.PlannerLink!.Waiting == 0, 200), Is.True, "answered");

        rig.Pipeline.SetYouTurnConfig(2, false, 0, 0);
        rig.Fix();
        rig.Fix();

        Assert.That((rig.Last!.YouTurn?.IsExecuting, rig.Pipeline.PlannerLink!.Waiting > 0), Is.EqualTo(((bool?)true, true)), "asked again, still in the turn");
    }

    [Test]
    public void The_arrow_pressed_while_the_end_is_asked_no_turn_to_the_other_side_is_planned()
    {
        using var as_it_is = Asking();
        int before = FirstPassPlanned(as_it_is);

        using var rig = Asking();
        // with the track, left is the lower passes: the other side than the work's
        rig.Pipeline.SetNextUTurnDirectionLeftOverride(before > -6);
        int planned = FirstPassPlanned(rig);

        Assert.That(planned - -6, Is.EqualTo(-(before - -6)), "the first turn planned is the arrow's");
    }

    /// <summary>6 m beside the last metres of its path the turn was taken as driven, and AutoSteer steered back to the next pass
    /// from there. It is lost, as anywhere else along the path: AutoSteer goes off (GuidanceStep, IsTurnLost).</summary>
    [Test]
    public void Far_beside_the_end_of_its_path_a_turn_is_lost_not_driven()
    {
        using var rig = OnThePass(fixesToAnswer: 0);
        Assert.That(rig.DriveUntil(r => r.YouTurn?.IsExecuting == true, 4000), Is.True, "the turn is driven");
        var path = rig.Last!.YouTurn!.TurnPath!;
        double Left()
        {
            int near = 0;
            for (int i = 1; i < path.Count; i++)
                if (Distance(path[i]) < Distance(path[near])) near = i;
            double left = 0;
            for (int i = near; i < path.Count - 1; i++) left += Math.Sqrt(Math.Pow(path[i + 1].Easting - path[i].Easting, 2) + Math.Pow(path[i + 1].Northing - path[i].Northing, 2));
            return left;
        }
        double Distance(Models.Base.Vec3 p) => Math.Sqrt(Math.Pow(p.Easting - rig.Position.Easting, 2) + Math.Pow(p.Northing - rig.Position.Northing, 2));
        Assert.That(rig.DriveUntil(r => r.YouTurn?.IsExecuting != true || Left() < 7, 4000), Is.True);
        Assume.That(rig.Last!.YouTurn?.IsExecuting, Is.True, "7 m of it left");

        rig.Shift(ahead: 4, right: 6);
        rig.Fix();
        rig.Fix();

        Assert.Multiple(() =>
        {
            Assert.That(rig.AutoSteerOn, Is.False, "AutoSteer goes off");
            Assert.That(rig.Turns, Is.Empty, "not counted as driven");
        });
    }
}
