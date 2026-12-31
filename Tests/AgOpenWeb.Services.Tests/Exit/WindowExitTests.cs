// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using AgOpenWeb.Services.Exit;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The app's own window closing on Windows (fork only): Exit, Switch Off the Computer and Cancel, asked once more before
/// the computer is switched off, never with AutoSteer on or the tractor moving, and never over work not saved. The window
/// here is a stand-in that keeps what it was asked to do, in order.
/// </summary>
[TestFixture]
public class WindowExitTests
{
    [Test]
    public void The_X_asks_and_Cancel_stays()
    {
        var w = new FakeWindow();
        Assert.That(w.Exit.OnClosing(), Is.True, "it stays while it asks");
        w.Press("exit|shown", "exit|cancel");
        w.LetTimePass();
        Assert.That(w.Did, Is.EqualTo(new[] { "raise", "exit|ask", "exit|gone" }));
        Assert.That(w.Exit.OnClosing(), Is.True, "asked again the next time");
        Assert.That(w.Did.Last(), Is.EqualTo("exit|ask"));
    }

    [Test]
    public void Exit_saves_and_closes_and_the_computer_stays_on()
    {
        var w = new FakeWindow();
        w.Exit.OnClosing();
        w.Press("exit|shown", "exit|close");
        Assert.That(w.Did.Skip(2), Is.EqualTo(new[] { "exit|saving", "stop 5 s" }));
        Assert.That(w.Exit.OnClosing(), Is.True, "it stays until it has stopped");
        w.Stopped(true, true);
        Assert.That(w.Did.Skip(4), Is.EqualTo(new[] { "close" }), "no program run, nothing told");
        Assert.That(w.Exit.OnClosing(), Is.False);
    }

    [Test]
    public void The_computer_is_switched_off_only_when_asked_twice_and_after_the_stop()
    {
        var w = new FakeWindow();
        w.Exit.OnClosing();
        w.Press("exit|shown", "exit|canoff");
        Assert.That(w.Did.Last(), Is.EqualTo("exit|confirm"));
        w.Press("exit|off");
        Assert.That(w.Did.Skip(3), Is.EqualTo(new[] { "exit|saving|off", "stop 30 s" }));
        w.Stopped(true, true);
        Assert.That(w.Did.Skip(5), Is.EqualTo(new[] { "shutdown.exe", "close" }));
    }

    [Test]
    public void The_X_pressed_again_and_again_only_asks_again()
    {
        var w = new FakeWindow();
        w.Exit.OnClosing();
        w.Press("exit|shown", "exit|canoff");
        for (int i = 0; i < 5; i++)
        {
            Assert.That(w.Exit.OnClosing(), Is.True);
            Assert.That(w.Did.Last(), Is.EqualTo("exit|ask"), "the first box, each time");
        }
        w.Press("exit|off");
        w.LetTimePass(pageAnswers: true);
        Assert.That(w.Did.Count(d => d is "shutdown.exe" or "close" || d.StartsWith("stop", StringComparison.Ordinal)), Is.Zero,
            "back at the first box, where Switch Off is not the answer");
    }

    [Test]
    public void An_answer_to_a_box_that_is_not_up_does_nothing()
    {
        var w = new FakeWindow();
        w.Press("exit|close", "exit|canoff", "exit|off", "exit|keep", "exit|back", "exit|cancel");
        w.Exit.OnClosing();
        w.Press("exit|shown", "exit|off", "exit|keep", "exit|back");
        Assert.That(w.Did, Is.EqualTo(new[] { "raise", "exit|ask" }), "the first box's answers are Exit, Switch Off and Cancel");
        w.Press("exit|canoff", "exit|close", "exit|canoff");
        Assert.That(w.Did.Skip(2), Is.EqualTo(new[] { "exit|confirm" }));
        w.Press("exit|back", "exit|cancel", "exit|close");
        Assert.That(w.Did.Skip(3), Is.EqualTo(new[] { "raise", "exit|ask", "exit|gone" }));
        Assert.That(w.Exit.OnMessage("fullscreen|toggle"), Is.False, "another message is not for this");
    }

    [TestCase(SwitchOffHold.AutoSteer, "exit|blocked|autosteer")]
    [TestCase(SwitchOffHold.Moving, "exit|blocked|moving")]
    public void With_AutoSteer_on_or_the_tractor_moving_it_is_refused_at_both_boxes(SwitchOffHold hold, string said)
    {
        var w = new FakeWindow { Held = hold };
        w.Exit.OnClosing();
        w.Press("exit|shown", "exit|canoff");
        Assert.That(w.Did.Last(), Is.EqualTo(said));

        w.Held = SwitchOffHold.None;
        w.Press("exit|canoff");
        w.Held = hold; // since the first box
        w.Press("exit|off");
        Assert.That(w.Did.Skip(3), Is.EqualTo(new[] { "exit|confirm", said }));
        w.Press("exit|off");
        Assert.That(w.Did.Last(), Is.EqualTo(said), "back at the first box");

        w.Press("exit|close");
        Assert.That(w.Did.Last(), Is.EqualTo("stop 5 s"), "Exit closes as before");
    }

    [TestCase(true, false, "could not save")]
    [TestCase(false, false, "still saving")]
    public void Work_not_saved_keeps_the_computer_on_and_says_so(bool stopped, bool saved, string why)
    {
        var w = new FakeWindow();
        w.Exit.OnClosing();
        w.Press("exit|shown", "exit|canoff", "exit|off");
        w.Stopped(stopped, saved);
        Assert.That(w.Did.Skip(5).Select(d => d.Split(':')[0]), Is.EqualTo(new[] { "tell", "close" }));
        Assert.That(w.Did[5], Does.Contain(why));
    }

    [Test]
    public void A_page_that_does_not_answer_is_asked_by_the_systems_own_box()
    {
        var w = new FakeWindow();
        w.Exit.OnClosing();
        w.LetTimePass();
        Assert.That(w.Did.Skip(2), Is.EqualTo(new[] { "exit|gone", "ask natively" }));
        Assert.That(w.Exit.OnClosing(), Is.True, "No: it stays, and the X asks again");

        w.NativeYes = true;
        w.LetTimePass();
        w.Stopped(true, true);
        Assert.That(w.Did.TakeLast(4), Is.EqualTo(new[] { "ask natively", "exit|saving", "stop 5 s", "close" }));
    }

    [Test]
    public void The_wait_of_an_earlier_box_does_not_end_a_later_one()
    {
        var w = new FakeWindow();
        w.Exit.OnClosing();
        w.Press("exit|shown", "exit|cancel");
        w.Exit.OnClosing();
        w.LetTimePass(only: 1); // the first box's wait, the second not shown yet
        Assert.That(w.Did, Does.Not.Contain("ask natively"));
        w.LetTimePass();
        Assert.That(w.Did, Does.Contain("ask natively"));
    }

    [Test]
    public void The_power_gone_counts_down_then_saves_closes_and_switches_off()
    {
        var w = new FakeWindow();
        w.PowerSeconds(3, onPower: true);
        w.PowerSeconds(71, onPower: false);
        Assert.That(w.Did.Count(d => d == "raise"), Is.EqualTo(1), "put in front once, not every second");
        Assert.That(w.Did.Where(d => d.StartsWith("exit|power", StringComparison.Ordinal)),
            Is.EqualTo(Enumerable.Range(1, 60).Reverse().Select(n => $"exit|power|{n}")));
        Assert.That(w.Did.TakeLast(2), Is.EqualTo(new[] { "exit|saving|off", "stop 30 s" }));
        w.PowerSeconds(5, onPower: false);
        w.Stopped(true, true);
        Assert.That(w.Did.TakeLast(2), Is.EqualTo(new[] { "shutdown.exe", "close" }));
    }

    [Test]
    public void The_power_back_while_it_saves_leaves_the_computer_on_and_says_so()
    {
        // the count ended, the save takes up to 30 s, and the key is turned on again meanwhile (Sourcery on fork #757)
        var w = Counting();
        w.PowerSeconds(60, onPower: false);
        Assert.That(w.Did.Last(), Is.EqualTo("stop 30 s"));
        w.PowerSeconds(2, onPower: true);
        w.Stopped(true, true);
        Assert.That(w.Did.TakeLast(2), Is.EqualTo(new[] { "tell: " + SwitchOffComputer.PowerBack, "close" }));

        // asked for by the operator, the power there makes no difference
        var asked = new FakeWindow();
        asked.Exit.OnClosing();
        asked.Press("exit|shown", "exit|canoff", "exit|off");
        asked.PowerSeconds(2, onPower: true);
        asked.Stopped(true, true);
        Assert.That(asked.Did.TakeLast(2), Is.EqualTo(new[] { "shutdown.exe", "close" }));
    }

    [Test]
    public void The_power_back_takes_the_count_away()
    {
        var w = Counting();
        w.PowerSeconds(1, onPower: true);
        Assert.That(w.Did.Last(), Is.EqualTo("exit|gone"));
        w.Press("exit|keep");
        Assert.That(w.Did.Last(), Is.EqualTo("exit|gone"), "no box is up");
    }

    [Test]
    public void Keep_It_On_leaves_it_on()
    {
        var w = Counting();
        w.Press("exit|keep");
        int did = w.Did.Count;
        w.PowerSeconds(200, onPower: false);
        Assert.That(w.Did, Has.Count.EqualTo(did), "nothing more until the power has been back");
    }

    [Test]
    public void The_X_during_the_count_ends_it_and_asks()
    {
        var w = Counting();
        w.Exit.OnClosing();
        Assert.That(w.Did.Last(), Is.EqualTo("exit|ask"));
        w.Press("exit|shown", "exit|cancel");
        int did = w.Did.Count;
        w.PowerSeconds(200, onPower: false);
        Assert.That(w.Did, Has.Count.EqualTo(did));
    }

    [Test]
    public void AutoSteer_on_or_the_tractor_moving_ends_the_count()
    {
        var w = Counting();
        w.Held = SwitchOffHold.Moving;
        w.PowerSeconds(200, onPower: false);
        Assert.That(w.Did.Last(), Is.EqualTo("exit|gone"));
    }

    [Test]
    public void A_box_nobody_answered_gives_its_place_to_the_count()
    {
        var w = new FakeWindow();
        w.PowerSeconds(3, onPower: true);
        w.Exit.OnClosing();
        w.Press("exit|shown", "exit|canoff");
        w.PowerSeconds(12, onPower: false);
        Assert.That(w.Did.Last(), Does.StartWith("exit|power|"));
        w.Press("exit|off");
        Assert.That(w.Did.Last(), Does.StartWith("exit|power|"), "the box it answers is no longer up");
    }

    [Test]
    public void A_page_that_stopped_answering_is_never_switched_off_under()
    {
        var w = Counting();
        w.PageAnswers = false;
        w.PowerSeconds(600, onPower: false);
        Assert.That(w.Did.Last(), Does.StartWith("exit|power|"), "the count stands still");
    }

    [Test]
    public void Every_step_and_every_answer_is_in_the_log_taken_or_not()
    {
        var w = new FakeWindow();
        w.Press("exit|cancel");
        w.Exit.OnClosing();
        w.Press("exit|shown", "exit|off", "exit|canoff", "exit|back", "exit|cancel");
        w.Exit.OnClosing();
        w.LetTimePass();
        w.Press("exit|shown", "exit|close");
        Assert.That(w.Logged.Select(l => Regex.Replace(l, @"\d+\.\d s", "n s")), Is.EqualTo(new[]
        {
            "The page answered exit|cancel while no box up: no box of that answer is up, nothing done",
            "Closing asked (the window's X, Alt+F4 or the taskbar): the box asks",
            "The page shows the box, n s after it was asked",
            "The page answered exit|off while the first box is up (Exit, Switch Off the Computer, Cancel): no box of that answer is up, nothing done",
            "The page answered exit|canoff: the second box is up (Back, Switch Off)",
            "The page answered exit|back: the first box is up (Exit, Switch Off the Computer, Cancel)",
            "The page answered exit|cancel: no box up",
            "Closing asked (the window's X, Alt+F4 or the taskbar): the box asks",
            "The page did not say it showed the box in n s: the system's own box asks (Yes / No)",
            "The system's box: No, AgOpenWeb stays open",
            "The page answered exit|close while no box up: no box of that answer is up, nothing done",
        }), "the page's late answer after the system's box is not taken: no box of the page's is up");
    }

    [Test]
    public void A_refused_switch_off_and_the_power_count_are_in_the_log()
    {
        var w = new FakeWindow { Held = SwitchOffHold.AutoSteer };
        w.Exit.OnClosing();
        w.Press("exit|shown", "exit|canoff");
        Assert.That(w.Logged, Does.Contain("Switch off refused: AutoSteer is on"));
        w.Press("exit|cancel");
        w.Held = SwitchOffHold.None;
        w.PowerSeconds(3, onPower: true);
        w.PowerSeconds(12, onPower: false);
        w.PowerSeconds(1, onPower: true);
        Assert.That(w.Logged.TakeLast(3), Is.EqualTo(new[]
        {
            "The page answered exit|cancel: no box up",
            "The power has been gone 10 s: the count of 60 s starts",
            "The power-gone count stopped (the power back, AutoSteer on, the tractor moving or a gap in the readings)",
        }));
    }

    private static FakeWindow Counting()
    {
        var w = new FakeWindow();
        w.PowerSeconds(3, onPower: true);
        w.PowerSeconds(30, onPower: false);
        Assert.That(w.Did.Last(), Does.StartWith("exit|power|"));
        return w;
    }

    private sealed class FakeWindow : IExitWindow
    {
        private readonly List<Action> _waits = new();
        private Action<bool, bool>? _done;
        private double _now;

        public FakeWindow() => Exit = new WindowExit(this);

        public WindowExit Exit { get; }
        public List<string> Did { get; } = new();
        public SwitchOffHold Held { get; set; }
        public bool NativeYes { get; set; }
        public bool PageAnswers { get; set; } = true;

        public void Press(params string[] messages)
        {
            foreach (var m in messages) Assert.That(Exit.OnMessage(m), Is.True, m);
        }

        public void LetTimePass(int only = int.MaxValue, bool pageAnswers = false)
        {
            if (pageAnswers) Press("exit|shown");
            var due = _waits.Take(only).ToList();
            _waits.RemoveRange(0, due.Count);
            foreach (var act in due) act();
        }

        public void PowerSeconds(int seconds, bool onPower)
        {
            for (int s = 0; s < seconds; s++)
            {
                int before = Did.Count;
                Exit.OnPowerLook(++_now, onPower);
                if (PageAnswers && Did.Skip(before).Any(d => d.StartsWith("exit|power", StringComparison.Ordinal))) Press("exit|shown");
            }
        }

        public void Stopped(bool stopped, bool saved) => _done!(stopped, saved);

        public void Send(string message) => Did.Add(message);
        public void Raise() => Did.Add("raise");
        public bool AskNatively() { Did.Add("ask natively"); return NativeYes; }
        public void After(TimeSpan wait, Action act) => _waits.Add(act);
        public SwitchOffHold Hold() => Held;
        public void StopApp(TimeSpan most, Action<bool, bool> done) { Did.Add($"stop {most.TotalSeconds} s"); _done = done; }
        public int? Run(ProcessStartInfo start) { Did.Add(start.FileName.Split('\\', '/').Last()); return 0; }
        public void Tell(string why) => Did.Add("tell: " + why);
        public void Close() => Did.Add("close");
        public void Log(string line) => Logged.Add(line);
        public List<string> Logged { get; } = new();
    }
}
