// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;

namespace AgOpenWeb.Services.Tests.YouTurn;

/// <summary>
/// One message to slow down before a U-turn (Renato, 31 Dec 2026, hand test 79). Two things can ask the operator to slow
/// down for the same turn: the fork's warning, from a model of the steering ("Slow down to N km/h for the U-turn", with
/// a sound, some 8 s before the turn), and the official app's turn-speed notice, from the U-turn radius ("Slow to N
/// km/h for the turn.", 20 m before it). The robot read both on the screen at once. Now, when both are due, the
/// operator reads one, with the lower of the two speeds; each alone is told as before. Driven on the closed-loop
/// obstacle rig of <see cref="UTurnSpeedRigTests"/>: the real GPS cycle steering a tractor whose wheels turn at a set
/// speed. Fork only.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class UTurnOneSlowDownMessageTests
{
    /// <summary>What the operator read before the U-turn at the north end: the warnings to slow down (with their
    /// sound) and the U-turn toasts, the official turn-speed notice among them.</summary>
    private sealed record Told(List<string> SlowDown, List<string> YouTurn, bool Turned, List<string> Log)
    {
        public List<string> All => SlowDown.Concat(YouTurn).ToList();
        public List<string> AboutSpeed => All.Where(t => t.StartsWith("Slow", StringComparison.Ordinal)).ToList();
    }

    private static Told Drive(double kmh, double wheelDegS, double radius = 6, ForkExtra extrasOff = ForkExtra.None)
    {
        using var rig = new ObstacleScenarioRig(UTurnSpeedRigTests.Field(), "rear", 8, logLines: true);
        var c = ConfigurationStore.Instance;
        c.Guidance.UTurnRadius = radius;
        c.Guidance.UTurnDistanceFromBoundary = 2;
        c.Guidance.IsPurePursuit = true;
        c.Vehicle.MaxSteerAngle = ObstacleScenarioRig.MaxSteerDeg;
        c.AutoSteer.WheelSpeedDegS = wheelDegS;
        c.ForkExtras.Off = extrasOff;
        rig.SteerRate = wheelDegS;
        rig.SteerDelay = 0.2;
        rig.Speed = kmh / 3.6;
        rig.UseTrack(Models.Track.Track.FromABLine("AB", new Models.Base.Vec3(0, -300, 0), new Models.Base.Vec3(0, 300, 0)), 0);
        rig.Place(4, 200, 0); // on the pass: an 8 m implement's first pass is 4 m right of the line
        rig.Engage();
        bool turned = false;
        for (int i = 0; i < 1200 && rig.Engaged; i++)
        {
            rig.Fix();
            if (rig.Executing) turned = true;
            if (turned && !rig.Executing && rig.N < 200) break;
        }
        return new Told(rig.SpeedNotices.Select(x => x.Text).ToList(), rig.YouTurnNotices.Select(x => x.Text).ToList(), turned,
            rig.Log.Where(l => l.Contains("[U-turn]", StringComparison.Ordinal)).ToList());
    }

    private static int SpeedOf(string text)
    {
        int at = text.IndexOf(" to ", StringComparison.Ordinal) + 4;
        return int.Parse(text.Substring(at, text.IndexOf(' ', at) - at), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Test]
    public void Both_due_and_the_warnings_speed_lower_the_operator_reads_it_once()
    {
        // Wheels at 10°/s and a 6 m radius at 14 km/h: the model drives the turn well at 9 km/h, and the turn is
        // comfortable up to 11. One message, the warning's, with its sound some 8 s before the turn.
        var t = Drive(14, 10);
        Assert.That(t.Turned, Is.True);
        Assert.That(t.AboutSpeed, Is.EqualTo(new[] { "Slow down to 9 km/h for the U-turn" }), string.Join(" | ", t.All));
        Assert.That(t.Log, Has.Some.Contains("comfortable up to 11 km/h (one message for both)"));
        Assert.That(t.Log, Has.Some.Contains("Not told again: Slow to 11 km/h for the turn."), "the official notice, left out");
    }

    [Test]
    public void Both_due_and_the_official_speed_lower_the_operator_reads_it_once()
    {
        // Wheels at 13°/s: the model drives the turn well at 13 km/h, but the turn is comfortable only up to 11.
        // One message, with 11, at the warning's time and with its sound.
        var t = Drive(14, 13);
        Assert.That(t.AboutSpeed, Is.EqualTo(new[] { "Slow down to 11 km/h for the U-turn" }), string.Join(" | ", t.All));
        Assert.That(t.Log, Has.Some.Contains("at 13 km/h").And.Contains("comfortable up to 11 km/h, the lower: told"));

        // A tighter radius: comfortable only up to 10, the model 12.
        var tight = Drive(14, 13, radius: 5);
        Assert.That(tight.AboutSpeed, Is.EqualTo(new[] { "Slow down to 10 km/h for the U-turn" }), string.Join(" | ", tight.All));
    }

    [Test]
    public void The_same_speed_from_both_is_one_message()
    {
        // The robot's case (13 Dec 2026): both said 10 or 11 for the same turn, two messages on the screen at once.
        var t = Drive(12, 12);
        Assert.That(t.AboutSpeed, Has.Count.EqualTo(1), string.Join(" | ", t.All));
        Assert.That(SpeedOf(t.AboutSpeed[0]), Is.EqualTo(11));
    }

    [Test]
    public void The_warning_alone_is_told_as_before()
    {
        // An 8 m radius is comfortable up to 12.5 km/h: at 13 km/h the official notice is not due, and wheels at 8°/s
        // would lose the turn. The warning alone, as before.
        var t = Drive(13, 8, radius: 8);
        Assert.That(t.AboutSpeed, Is.EqualTo(new[] { "Slow down to 7 km/h for the U-turn" }), string.Join(" | ", t.All));
        Assert.That(t.Log, Has.None.Contains("comfortable up to"));
    }

    [Test]
    public void The_official_notice_alone_is_told_as_before()
    {
        // Quick wheels drive the turn well at 14 km/h: only the official notice, as the official app tells it.
        var t = Drive(14, 25);
        Assert.That(t.SlowDown, Is.Empty);
        Assert.That(t.AboutSpeed, Is.EqualTo(new[] { "Slow to 11 km/h for the turn." }), string.Join(" | ", t.All));
    }

    [Test]
    public void With_the_warning_switched_off_the_official_notice_is_told_as_the_official_app_tells_it()
    {
        var t = Drive(12, 12, extrasOff: ForkExtra.UTurnSlowDownWarning);
        Assert.That(t.SlowDown, Is.Empty);
        Assert.That(t.AboutSpeed, Is.EqualTo(new[] { "Slow to 11 km/h for the turn." }), string.Join(" | ", t.All));
    }
}
