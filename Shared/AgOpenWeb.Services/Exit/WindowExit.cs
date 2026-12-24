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
    private int _asked; // which time it asked: a wait of an earlier one does nothing

    public WindowExit(IExitWindow window) => _window = window;

    /// <summary>The window is asked to close (its X, Alt+F4, the taskbar). True when it stays, false once AgOpenWeb has stopped.</summary>
    public bool OnClosing()
    {
        if (_step == Step.Closed) return false;
        if (_step is Step.Stopping or Step.AskingNatively) return true;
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
                _shown = true;
                break;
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
        }
        return true;
    }

    /// <summary>One look at the power, once a second while the operator has that switched on (<see cref="PowerGone.Look"/>).</summary>
    public void OnPowerLook(double nowS, bool? onPower)
    {
        if (_step is Step.AskingNatively or Step.Stopping or Step.Closed) return;
        switch (_power.Look(nowS, onPower, _window.Hold() != SwitchOffHold.None, _step == Step.Counting && _shown))
        {
            case PowerLook.Count:
                // It takes the place of a box left up: nobody answered it.
                if (_step != Step.Counting) _window.Raise();
                _step = Step.Counting;
                _shown = false;
                _window.Send($"exit|power|{_power.Left}");
                break;
            case PowerLook.Stopped when _step == Step.Counting:
                Stay();
                break;
            case PowerLook.SwitchOff:
                Stop(switchOff: true);
                break;
        }
    }

    private void Ask()
    {
        _step = Step.Asking;
        _shown = false;
        int asked = ++_asked;
        _window.Raise();
        _window.Send("exit|ask");
        _window.After(PageAnswers, () =>
        {
            if (_step != Step.Asking || _shown || asked != _asked) return;
            _step = Step.AskingNatively;
            _window.Send("exit|gone"); // one that comes to later does not show the box too
            if (_window.AskNatively()) Stop(switchOff: false);
            else _step = Step.Open;
        });
    }

    private bool Blocked()
    {
        var hold = _window.Hold();
        if (hold == SwitchOffHold.None) return false;
        _step = Step.Asking;
        _window.Send(hold == SwitchOffHold.AutoSteer ? "exit|blocked|autosteer" : "exit|blocked|moving");
        return true;
    }

    private void Stay()
    {
        _step = Step.Open;
        _window.Send("exit|gone");
    }

    private void Stop(bool switchOff)
    {
        _step = Step.Stopping;
        _window.Send(switchOff ? "exit|saving|off" : "exit|saving");
        // With the computer switched off next, a slow disk gets longer.
        _window.StopApp(TimeSpan.FromSeconds(switchOff ? 30 : 5), (stopped, saved) =>
        {
            var stillOn = switchOff ? SwitchOffComputer.Finish(stopped, saved, _window.Run) : null;
            if (stillOn != null) _window.Tell(stillOn);
            _step = Step.Closed;
            _window.Close();
        });
    }
}
