// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AgOpenWeb.Services.Exit;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The computer switched off once AgOpenWeb has closed (fork only): Windows' own command, which another program with work
/// not saved can still hold back, never over AgOpenWeb's own work not saved, and never with AutoSteer on or the tractor
/// moving.
/// </summary>
[TestFixture]
public class SwitchOffComputerTests
{
    [Test]
    public void Windows_is_asked_to_switch_off_now_and_never_to_force_other_programs_closed()
    {
        var command = SwitchOffComputer.Command();
        Assert.Multiple(() =>
        {
            Assert.That(Path.GetFileName(command.FileName), Is.EqualTo("shutdown.exe"));
            // A wait over 0 means /f too, which closes a program with work not saved.
            Assert.That(command.ArgumentList.ToArray(), Is.EqualTo(new[] { "/s", "/t", "0" }));
        });
    }

    [Test]
    public void The_operator_is_told_when_Windows_did_not_take_it()
    {
        ProcessStartInfo? asked = null;
        Assert.Multiple(() =>
        {
            Assert.That(SwitchOffComputer.Finish(true, true, c => { asked = c; return 0; }), Is.Null, "taken");
            Assert.That(asked?.ArgumentList.First(), Is.EqualTo("/s"));
            Assert.That(SwitchOffComputer.Finish(true, true, _ => null), Is.Null, "no answer: Windows is on its way down");
            Assert.That(SwitchOffComputer.Finish(true, true, _ => 5), Does.Contain("Switch it off yourself"), "access denied");
            Assert.That(SwitchOffComputer.Finish(true, true, _ => throw new InvalidOperationException("not there")),
                Does.Contain("Switch it off yourself"));
        });
    }

    [Test]
    public void Never_switched_off_over_work_not_saved()
    {
        int asked = 0;
        int? Run(ProcessStartInfo _) { asked++; return 0; }
        Assert.Multiple(() =>
        {
            Assert.That(SwitchOffComputer.Finish(stopped: true, saved: false, Run), Does.Contain("could not save the open field"));
            Assert.That(SwitchOffComputer.Finish(stopped: false, saved: false, Run), Does.Contain("still saving"));
            Assert.That(asked, Is.Zero, "Windows is not asked");
            Assert.That(SwitchOffComputer.Finish(stopped: true, saved: true, Run), Is.Null);
            Assert.That(asked, Is.EqualTo(1), "stopped and saved: switched off");
        });
    }

    [TestCase(true, true, 0.0, SwitchOffHold.AutoSteer)]
    [TestCase(true, false, 0.0, SwitchOffHold.AutoSteer)]
    [TestCase(false, true, 0.27, SwitchOffHold.None, Description = "under 1 km/h: a receiver's noise standing still")]
    [TestCase(false, true, 0.29, SwitchOffHold.Moving)]
    [TestCase(false, true, -1.0, SwitchOffHold.Moving, Description = "backwards")]
    [TestCase(false, true, double.NaN, SwitchOffHold.Moving, Description = "a speed that is no number")]
    [TestCase(false, false, 5.0, SwitchOffHold.None, Description = "the GPS gone: its last speed says nothing")]
    public void AutoSteer_on_or_the_tractor_moving_holds_it_back(bool autoSteer, bool gps, double speedMps, SwitchOffHold hold)
        => Assert.That(SwitchOffComputer.HoldFor(autoSteer, gps, speedMps), Is.EqualTo(hold));
}
