// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.YouTurn.Planner;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests.Planner;

/// <summary>
/// A planner turn stopped by AutoSteer off is taken up again when AutoSteer is engaged on it (official #1077,
/// <see cref="TurnStoppedByAutoSteerOffTests"/>), beside what the fork does as AutoSteer is engaged in the headland and
/// beside its guards (fork only).
/// </summary>
[TestFixture]
public class StoppedTurnBesideTheForkTests
{
    private static CorpusCase Hard() => PlannerCorpus.Cases().Single(c => c.Id == "Olival|AB 159 deg|6m-r6|soft|normal") with { Hard = true };

    private static PlannedTurnRig InTheTurn(int into, LineEntryMode mode)
    {
        var rig = new PlannedTurnRig(Hard(), configure: c => c.Guidance.LineEntryMode = mode);
        var start = rig.Planner!.Stretches(-6)[^1];
        rig.PutOn(-6, start.Entry(Along.WithTrack) + 5, Along.WithTrack);
        Assert.That(rig.DriveUntil(r => r.YouTurn?.IsExecuting == true, 40000), Is.True, "the turn at the end of the pass is driven");
        for (int i = 0; i < into; i++) rig.Fix();
        Assert.That(rig.Last!.YouTurn!.IsExecuting, Is.True, "still in the turn");
        return rig;
    }

    /// <summary>Engaged in the headland of a hard fence, AutoSteer joins a line: a way to the start of the pass, an S beside
    /// the fence, and off at once when the line ahead runs out of the field. Half way round a turn it has one: the turn.</summary>
    [Test]
    public void Engaged_again_on_a_turn_no_line_is_joined([Values(10, 25, 40, 60)] int into,
        [Values(LineEntryMode.Nearest, LineEntryMode.PassStart, LineEntryMode.Ask)] LineEntryMode mode)
    {
        using var rig = InTheTurn(into, mode);
        rig.Pipeline.SetAutoSteerEngaged(false);
        for (int i = 0; i < 10; i++) rig.Fix();
        Assert.That(rig.Pipeline.PlannerDrive!.TurnKept, Is.True);

        rig.Pipeline.SetAutoSteerEngaged(true);
        var r = rig.Fix();

        Assert.Multiple(() =>
        {
            Assert.That(r.YouTurn?.IsExecuting, Is.True, "the turn is taken up at once");
            Assert.That(rig.AutoSteerOn, Is.True, r.DisengageReason);
            Assert.That(r.LineEntryPath, Is.Null, "no way onto a line, no S");
            Assert.That(r.LineEntryOfferPass, Is.Null, "nothing offered");
        });
        Assert.That(rig.DriveUntil(_ => rig.Turns.Count > 0 || !rig.AutoSteerOn, 4000), Is.True);
        Assert.That(rig.AutoSteerOn, Is.True, rig.Last!.DisengageReason);
        Assert.That(rig.Turns[0].To, Is.EqualTo(-7).Or.EqualTo(-5), "it lands on the pass next to the one it left");
        Assert.That(rig.CycleErrors, Is.Empty);
    }

    /// <summary>The turn kept is let go on the very fix AutoSteer is engaged (the tractor no longer on it): that engagement
    /// joins a line as any other, a fix later.</summary>
    [Test]
    public void Engaged_off_the_turn_a_line_is_joined_as_ever()
    {
        using var rig = InTheTurn(25, LineEntryMode.PassStart);
        rig.Pipeline.SetAutoSteerEngaged(false);
        for (int i = 0; i < 5; i++) rig.Fix();
        Assert.That(rig.Pipeline.PlannerDrive!.TurnKept, Is.True);

        rig.Shift(-7, 0); // put down behind, further from the turn than its radius
        rig.Pipeline.SetAutoSteerEngaged(true);
        var first = rig.Fix();
        Assert.That(first.YouTurn?.IsExecuting ?? false, Is.False);
        Assert.That(rig.Pipeline.PlannerDrive!.TurnKept, Is.False, "dropped");
        var second = rig.Fix();
        Assert.That(second.LineEntryPath != null || second.LineEntryNotice != null || !rig.AutoSteerOn, Is.True,
            "the way to the start of the pass is looked for, or AutoSteer is off facing the fence");
    }

    /// <summary>A guard stopped it: the turn was taking the tractor into something, and the operator was told to steer by
    /// hand. It is not waiting to be taken up again.</summary>
    [Test]
    public void A_turn_a_guard_stopped_is_dropped()
    {
        using var rig = InTheTurn(15, LineEntryMode.Nearest);
        var path = rig.Last!.YouTurn!.TurnPath!;
        var p = path[path.Count * 2 / 3];
        rig.MarkObstacle(new Vec2(p.Easting, p.Northing), 2);

        Assert.That(rig.DriveUntil(_ => !rig.AutoSteerOn, 400), Is.True, "a guard takes AutoSteer off");
        Assert.That(rig.Last!.DisengageReason, Does.Contain("Steer by hand"));
        Assert.That(rig.Pipeline.PlannerDrive!.TurnKept, Is.False);

        rig.Pipeline.SetAutoSteerEngaged(true);
        Assert.That(rig.Fix().YouTurn?.IsExecuting ?? false, Is.False, "engaged again, the turn into it is not driven on");
    }
}
