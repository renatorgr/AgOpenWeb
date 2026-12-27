// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.Desktop.Services;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Exit;
using Photino.NET;

namespace AgOpenWeb.Desktop.Launcher;

/// <summary>
/// The app's own window closing on Windows (fork only): <see cref="WindowExit"/> has the steps, this does them on the
/// Photino window. Also App Settings › This Computer › Switch Off When the Power Goes (<see cref="PowerGone"/>), asked and
/// set by the page with <c>poweroff|state</c>, <c>|1</c> and <c>|0</c>, each answered <c>poweroff|1</c> or <c>|0</c>, the
/// choice kept; a computer that does not say whether it is on its charger gives no answer, and the page keeps it hidden.
/// Made and called on the window's thread; the waits and the stop run beside it and come back with
/// <see cref="OnWindow"/>.
/// </summary>
internal sealed class LauncherExit : IExitWindow
{
    private readonly PhotinoWindow _window;
    private readonly BackendHost _backend;
    private readonly Func<bool> _maximized;
    private readonly WindowExit _exit;
    private readonly Timer _powerTimer;
    private bool _offWithoutPower;
    private volatile bool _gone; // the window is closing: nothing more goes to it
    private int _looking;

    /// <param name="maximized">Whether the window was maximized before it went to the taskbar.</param>
    public LauncherExit(PhotinoWindow window, BackendHost backend, Func<bool> maximized)
    {
        _window = window;
        _backend = backend;
        _maximized = maximized;
        _exit = new WindowExit(this);
        _offWithoutPower = PowerGone.IsOn(AppDataRoot.Documents);
        _powerTimer = new Timer(_ => LookAtPower(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    /// <summary>The window's closing handler: true while it stays.</summary>
    public bool OnClosing()
    {
        if (_exit.OnClosing()) return true;
        _gone = true;
        _powerTimer.Dispose();
        return false;
    }

    /// <summary>A message from the page; false when it is not for this.</summary>
    public bool OnMessage(string message)
    {
        if (_exit.OnMessage(message)) return true;
        if (message is not ("poweroff|state" or "poweroff|1" or "poweroff|0")) return false;
        if (DesktopBatteryService.OnPower() is null) return true;
        if (message != "poweroff|state" && PowerGone.Set(AppDataRoot.Documents, message == "poweroff|1"))
            _offWithoutPower = message == "poweroff|1";
        Send(_offWithoutPower ? "poweroff|1" : "poweroff|0");
        return true;
    }

    // On a pool thread. One at a time: the window's thread may be busy (a box of the system's, the stop).
    private void LookAtPower()
    {
        if (Interlocked.Exchange(ref _looking, 1) == 1) return;
        try
        {
            bool? onPower = DesktopBatteryService.OnPower();
            // Stopwatch's clock goes on while the computer sleeps, so a sleep is seen as a gap.
            OnWindow(() => _exit.OnPowerLook(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency,
                _offWithoutPower ? onPower : null));
        }
        finally { Volatile.Write(ref _looking, 0); }
    }

    /// <summary>Does <paramref name="act"/> on the window's thread and waits for it; from any other thread. Never once the
    /// window is closing: Photino would wait for a window that is gone.</summary>
    private void OnWindow(Action act)
    {
        if (_gone) return;
        try
        {
            _window.Invoke(() =>
            {
                try { act(); }
                catch (Exception ex) { Console.WriteLine($"[launcher] closing the window: {ex}"); }
            });
        }
        catch (Exception ex) { Console.WriteLine($"[launcher] the window did not answer: {ex.Message}"); }
    }

    public void Send(string message)
    {
        try { _window.SendWebMessage(message); } catch { /* window going away */ }
    }

    public void Raise()
    {
        try
        {
            if (_window.Minimized)
            {
                if (_maximized()) _window.SetMaximized(true);
                else _window.SetMinimized(false);
            }
            // In front of the other windows, then an ordinary window again.
            _window.SetTopMost(true);
            _window.SetTopMost(false);
        }
        catch (Exception ex) { Console.WriteLine($"[launcher] raising the window: {ex.Message}"); }
    }

    // Same words as the Android head's Back prompt
    public bool AskNatively() =>
        _window.ShowMessage("Exit AgOpenWeb?", "Guidance stops, and other devices lose the web view.",
            PhotinoDialogButtons.YesNo, PhotinoDialogIcon.Question) == PhotinoDialogResult.Yes;

    public void After(TimeSpan wait, Action act) => Task.Run(async () =>
    {
        await Task.Delay(wait);
        OnWindow(act);
    });

    public SwitchOffHold Hold() => _backend.SwitchOffHold;

    public void StopApp(TimeSpan most, Action<bool, bool> done) => Task.Run(async () =>
    {
        bool stopped = false;
        try
        {
            var stop = _backend.StopAsync();
            stopped = await Task.WhenAny(stop, Task.Delay(most)) == stop;
            if (stopped) await stop;
            else Log($"The backend is still stopping after {most.TotalSeconds} s: closing anyway");
        }
        catch (Exception ex) { Log($"The backend's stop failed: {ex.Message}"); }
        bool saved = stopped && _backend.WorkSaved;
        OnWindow(() => done(stopped, saved));
    });

    public int? Run(ProcessStartInfo start) => SwitchOffComputer.Run(start);

    public void Tell(string why) =>
        _window.ShowMessage("The computer is still on", why, PhotinoDialogButtons.Ok, PhotinoDialogIcon.Warning);

    public void Close() => _window.Close();

    // In AgOpenWeb's log while the backend runs; the console only once it has stopped (a box of the system's then).
    public void Log(string line)
    {
        if (!_backend.LogExit(line)) Console.WriteLine($"[launcher] {line}");
    }
}
