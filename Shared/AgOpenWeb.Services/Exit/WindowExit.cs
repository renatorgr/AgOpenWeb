// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;

namespace AgOpenWeb.Services.Exit;

/// <summary>What <see cref="WindowExit"/> needs of the window it closes. Every member is called on the window's thread,
/// and so is every action given to it.</summary>
public interface IExitWindow
{
    /// <summary>Sends a message to the page in the window (<c>js/exit-box.js</c>).</summary>
    void Send(string message);

    /// <summary>Puts the window in sight: up from the taskbar, in front of the others.</summary>
    void Raise();

    /// <summary>The system's own box, for a page that does not answer: exit, or stay. True to exit.</summary>
    bool AskNatively();

    /// <summary>Does <paramref name="act"/> after <paramref name="wait"/>.</summary>
    void After(TimeSpan wait, Action act);

    /// <summary>What holds the switch-off back now.</summary>
    SwitchOffHold Hold();

    /// <summary>Stops AgOpenWeb off the window's thread, waited for <paramref name="most"/> at most, then says whether it
    /// stopped and saved its work.</summary>
    void StopApp(TimeSpan most, Action<bool, bool> done);

    /// <summary>Runs a program and gives its exit code, null when it does not end.</summary>
    int? Run(ProcessStartInfo start);

    /// <summary>Tells the operator the computer stays on, and why, in a box of the system's.</summary>
    void Tell(string why);

    /// <summary>Closes the window: <see cref="WindowExit.OnClosing"/> is asked again and lets it go.</summary>
    void Close();

    /// <summary>A line in AgOpenWeb's log: each step of the closing and each answer, taken or not, so a bug report says
    /// what the box did (on the FZ-G1 its buttons did nothing, and nothing in the log said so).</summary>
    void Log(string line);
}

/// <summary>
/// AgOpenWeb's own window closing on Windows (fork only), as AgOpenGPS's: a box with Exit, Switch Off the Computer and
/// Cancel, its buttons named for what they do. The box is the page's, as the system's own has only Yes, No and Cancel; the
/// steps are here, and the page shows what it is told and sends what was pressed:
/// <list type="bullet">
///   <item><c>exit|ask</c> shows the box, answered <c>exit|shown</c>. With no answer in <see cref="PageAnswers"/> (the page
///   hung or not loaded) the system's own box asks instead, which only closes.</item>
///   <item><c>exit|canoff</c> asks for the switch-off: <c>exit|confirm</c> asks once more, or <c>exit|blocked|autosteer</c>
///   / <c>|moving</c> says what to do first. Only that second box's <c>exit|off</c> switches the computer off, looked at
///   again then.</item>
///   <item><c>exit|close</c> closes AgOpenWeb only, <c>exit|back</c> shows the first box again, <c>exit|cancel</c> stays.</item>
///   <item><c>exit|power|n</c> is the count once the power is gone (<see cref="PowerGone"/>), each number answered
///   <c>exit|shown</c>; <c>exit|keep</c> leaves the computer on.</item>
///   <item><c>exit|saving</c> (<c>|off</c>) shows that it is closing, <c>exit|gone</c> takes the box away.</item>
/// </list>
/// An answer to a box that is not up does nothing. The window's X never answers: it shows the first box again. The computer
/// is switched off only once AgOpenWeb has stopped and saved (<see cref="SwitchOffComputer.Finish"/>). No Photino here, so
/// it can be tested. Every member is called on the launcher window's thread, which owns the state.
/// </summary>
public sealed class WindowExit
{
    /// <summary>How long the page has to say the box is up.</summary>
    public static readonly TimeSpan PageAnswers = TimeSpan.FromSeconds(1.5);

    private enum Step { Open, Asking, Confirming, AskingNatively, Counting, Stopping, Closed }

    private readonly IExitWindow _window;
    private readonly PowerGone _power = new();
    private Step _step;
    private bool _shown;
    private bool _powerBack; // the power came back while it saved to switch the computer off for want of it
    private int _asked; // which time it asked: a wait of an earlier one does nothing
    private long _askedAt; // when, for the log

    public WindowExit(IExitWindow window) => _window = window;

    /// <summary>The window is asked to close (its X, Alt+F4, the taskbar). True when it stays, false once AgOpenWeb has stopped.</summary>
    public bool OnClosing()
    {
        if (_step == Step.Closed) return false;
        if (_step is Step.Stopping or Step.AskingNatively)
        {
            _window.Log($"Closing asked again while {Doing(_step)}: nothing more to do");
            return true;
        }
        _window.Log(_step == Step.Open ? "Closing asked (the window's X, Alt+F4 or the taskbar): the box asks"
            : $"Closing asked again while {Doing(_step)}: the first box asks again");
        // Somebody is there: the count is over, and what they press decides.
        if (_step == Step.Counting) _power.Keep();
        Ask();
        return true;
    }

    /// <summary>A message from the page. False when it is not one of these.</summary>
    public bool OnMessage(string message)
    {
        if (!message.StartsWith("exit|", StringComparison.Ordinal)) return false;
        switch (message)
        {
            case "exit|shown":
                if (!_shown && _step is Step.Asking or Step.AskingNatively)
                    _window.Log($"The page shows the box, {Stopwatch.GetElapsedTime(_askedAt).TotalSeconds:0.0} s after it was asked"
                        + (_step == Step.AskingNatively ? ": too late, the system's own box asks" : ""));
                _shown = true;
                return true;
            case "exit|cancel" when _step is Step.Asking or Step.Confirming:
                Stay();
                break;
            case "exit|back" when _step == Step.Confirming:
                Ask();
                break;
            case "exit|close" when _step == Step.Asking:
                Stop(switchOff: false);
                break;
            case "exit|canoff" when _step == Step.Asking:
                if (Blocked()) break;
                _step = Step.Confirming;
                _window.Send("exit|confirm");
                break;
            case "exit|off" when _step == Step.Confirming:
                if (!Blocked()) Stop(switchOff: true);
                break;
            case "exit|keep" when _step == Step.Counting:
                _power.Keep();
                Stay();
                break;
            default:
                _window.Log($"The page answered {message} while {Doing(_step)}: no box of that answer is up, nothing done");
                return true;
        }
        _window.Log($"The page answered {message}: {Doing(_step)}");
        return true;
    }

    // What the window is doing, for the log.
    private static string Doing(Step step) => step switch
    {
        Step.Open => "no box up",
        Step.Asking => "the first box is up (Exit, Switch Off the Computer, Cancel)",
        Step.Confirming => "the second box is up (Back, Switch Off)",
        Step.AskingNatively => "the system's own box asks",
        Step.Counting => "the power-gone count is up",
        Step.Stopping => "saving and closing",
        _ => "closed",
    };

    /// <summary>One look at the power, at 1 Hz while the operator has that switched on (<see cref="PowerGone.Look"/>).</summary>
    public void OnPowerLook(double nowS, bool? onPower)
    {
        if (_step == Step.Stopping) _powerBack |= onPower == true;
        if (_step is Step.AskingNatively or Step.Stopping or Step.Closed) return;
        switch (_power.Look(nowS, onPower, _window.Hold() != SwitchOffHold.None, _step == Step.Counting && _shown))
        {
            case PowerLook.Count:
                // It takes the place of a box left up: nobody answered it.
                if (_step != Step.Counting)
                {
                    _window.Log($"The power has been gone {PowerGone.WaitS:0} s: the count of {PowerGone.CountS} s starts");
                    _window.Raise();
                }
                _step = Step.Counting;
                _shown = false;
                _window.Send($"exit|power|{_power.Left}");
                break;
            case PowerLook.Stopped when _step == Step.Counting:
                _window.Log("The power-gone count stopped (the power back, AutoSteer on, the tractor moving or a gap in the readings)");
                Stay();
                break;
            case PowerLook.SwitchOff:
                _window.Log("The power-gone count ended");
                Stop(switchOff: true, forPower: true);
                break;
        }
    }

    private void Ask()
    {
        _step = Step.Asking;
        _shown = false;
        _askedAt = Stopwatch.GetTimestamp();
        int asked = ++_asked;
        _window.Raise();
        _window.Send("exit|ask");
        _window.After(PageAnswers, () =>
        {
            if (_step != Step.Asking || _shown || asked != _asked) return;
            _step = Step.AskingNatively;
            _window.Log($"The page did not say it showed the box in {PageAnswers.TotalSeconds:0.0} s: the system's own box asks (Yes / No)");
            _window.Send("exit|gone"); // one that comes to later does not show the box too
            bool yes = _window.AskNatively();
            _window.Log(yes ? "The system's box: Yes" : "The system's box: No, AgOpenWeb stays open");
            if (yes) Stop(switchOff: false);
            else _step = Step.Open;
        });
    }

    private bool Blocked()
    {
        var hold = _window.Hold();
        if (hold == SwitchOffHold.None) return false;
        _window.Log(hold == SwitchOffHold.AutoSteer ? "Switch off refused: AutoSteer is on" : "Switch off refused: the tractor is moving");
        _step = Step.Asking;
        _window.Send(hold == SwitchOffHold.AutoSteer ? "exit|blocked|autosteer" : "exit|blocked|moving");
        return true;
    }

    private void Stay()
    {
        _step = Step.Open;
        _window.Send("exit|gone");
    }

    private void Stop(bool switchOff, bool forPower = false)
    {
        _step = Step.Stopping;
        _powerBack = false;
        _window.Send(switchOff ? "exit|saving|off" : "exit|saving");
        // With the computer switched off next, a slow disk gets longer.
        _window.StopApp(TimeSpan.FromSeconds(switchOff ? 30 : 5), (stopped, saved) =>
        {
            // The key turned on again while it saved: somebody is there, and the count was for want of power (Sourcery on
            // fork #757). Asked for by the operator, the power makes no difference.
            var stillOn = !switchOff ? null
                : forPower && _powerBack && stopped && saved ? SwitchOffComputer.PowerBack
                : SwitchOffComputer.Finish(stopped, saved, _window.Run);
            if (stillOn != null) _window.Tell(stillOn);
            _step = Step.Closed;
            _window.Close();
        });
    }
}
