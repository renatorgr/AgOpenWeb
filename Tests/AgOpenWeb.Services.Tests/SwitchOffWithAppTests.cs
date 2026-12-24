// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AgOpenWeb.Services;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The computer switched off as AgOpenWeb closes (fork only): the choice kept beside the window's place, off until
/// switched on, and Windows' own command, which another program with work not saved can still hold back.
/// </summary>
[TestFixture]
public class SwitchOffWithAppTests
{
    private string _dir = "";

    [SetUp]
    public void SetUp() => _dir = Path.Combine(Path.GetTempPath(), "aow-switchoff-" + Guid.NewGuid().ToString("N"));

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Test]
    public void Off_until_switched_on_and_kept_until_switched_off()
    {
        Assert.That(SwitchOffWithApp.IsOn(_dir), Is.False, "a new installation, its folder not made yet");

        Assert.That(SwitchOffWithApp.Set(_dir, true), Is.True);
        Assert.That(SwitchOffWithApp.IsOn(_dir), Is.True);
        Assert.That(SwitchOffWithApp.Set(_dir, true), Is.True, "pressed twice");
        Assert.That(SwitchOffWithApp.IsOn(_dir), Is.True);

        Assert.That(SwitchOffWithApp.Set(_dir, false), Is.True);
        Assert.That(SwitchOffWithApp.IsOn(_dir), Is.False);
    }

    [Test]
    public void A_choice_the_disk_refuses_leaves_it_as_it_was()
    {
        File.WriteAllText(_dir, "a file where the folder should be");
        try
        {
            Assert.That(SwitchOffWithApp.Set(_dir, true), Is.False);
            Assert.That(SwitchOffWithApp.IsOn(_dir), Is.False);
        }
        finally { File.Delete(_dir); }
    }

    [Test]
    public void Windows_is_asked_to_switch_off_now_and_never_to_force_other_programs_closed()
    {
        var command = SwitchOffWithApp.Command();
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
            Assert.That(SwitchOffWithApp.SwitchOff(c => { asked = c; return 0; }), Is.Null, "taken");
            Assert.That(asked?.ArgumentList.First(), Is.EqualTo("/s"));
            Assert.That(SwitchOffWithApp.SwitchOff(_ => null), Is.Null, "no answer: Windows is on its way down");
            Assert.That(SwitchOffWithApp.SwitchOff(_ => 5), Is.Not.Null, "access denied");
            Assert.That(SwitchOffWithApp.SwitchOff(_ => throw new InvalidOperationException("not there")), Is.Not.Null);
        });
    }

    [Test]
    public void Never_switched_off_over_work_not_saved()
    {
        int asked = 0;
        int? Run(ProcessStartInfo _) { asked++; return 0; }
        Assert.Multiple(() =>
        {
            Assert.That(SwitchOffWithApp.Finish(stopped: true, saved: false, Run), Does.Contain("could not save the open field"));
            Assert.That(SwitchOffWithApp.Finish(stopped: false, saved: false, Run), Does.Contain("still saving"));
            Assert.That(asked, Is.Zero, "Windows is not asked");
            Assert.That(SwitchOffWithApp.Finish(stopped: true, saved: true, Run), Is.Null);
            Assert.That(asked, Is.EqualTo(1), "stopped and saved: switched off");
            Assert.That(SwitchOffWithApp.Finish(true, true, _ => 5), Does.Contain("Switch it off yourself"));
        });
    }

    [Test]
    public void The_question_says_what_each_button_does()
    {
        var lines = SwitchOffWithApp.Question.Split('\n');
        Assert.Multiple(() =>
        {
            Assert.That(lines.Single(l => l.StartsWith("Yes:", StringComparison.Ordinal)), Does.Contain("switches off"));
            Assert.That(lines.Single(l => l.StartsWith("No:", StringComparison.Ordinal)), Does.Contain("only AgOpenWeb"));
            Assert.That(lines.Single(l => l.StartsWith("Cancel:", StringComparison.Ordinal)), Does.Contain("stays open"));
        });
    }
}
