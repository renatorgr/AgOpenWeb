// AgOpenWeb
// Copyright (C) 2024-2025 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.Threading.Tasks;
using AgOpenWeb.Services;
using Photino.NET;

namespace AgOpenWeb.Desktop.Launcher;

/// <summary>
/// Entry for the in-process launcher mode (Windows and macOS default; <c>--launcher</c> on any
/// OS). The window is a Photino.NET <see cref="PhotinoWindow"/>: WebView2 on Windows, WKWebView on
/// macOS, WebKitGTK on Linux. The default window is the all-in-one app — the guidance backend
/// (<see cref="BackendHost"/>) in this process and the web UI filling the window. <c>--console</c>
/// instead shows the small supervisor page (<see cref="ConsolePage"/>) for a box that only serves
/// other devices. Distinct from <see cref="HeadlessHost"/> (display-less daemon).
/// </summary>
internal static class LauncherEntry
{
    /// <summary>The window's title. Fork only: it says this is Renato's fork, as the web page's
    /// title, About and the Android app's name do (renatorgr/AgOpenWeb): nothing in the app told it
    /// from the official build once it was open (Renato, 9 Dec 2026). At a sync keep the fork's.</summary>
    public const string WindowTitle = "AgOpenWeb (fork)";

    public static void Run(string[] args)
    {
        bool console = Array.IndexOf(args, "--console") >= 0;
        var window = new PhotinoWindow()
            .SetTitle(WindowTitle)
            .SetUseOsDefaultLocation(false)
            .SetUseOsDefaultSize(false)
            .SetLogVerbosity(0);
        var icon = IconPath();
        if (icon != null) window.SetIconFile(icon);

        if (console) new ConsolePage(window, args).Show();
        else new WebViewLauncher(window, args).Show();
        window.WaitForClose();
    }

    /// <summary>The window icon file, next to the executable (Windows and Linux; the macOS
    /// bundle carries its own).</summary>
    private static string? IconPath()
    {
        if (OperatingSystem.IsMacOS()) return null;
        var p = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "agopenweb.ico");
        return System.IO.File.Exists(p) ? p : null;
    }

    public static void OpenUrl(string url)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS()) Process.Start("open", url);
            else Process.Start("xdg-open", url);
        }
        catch { /* no browser available */ }
    }

    /// <summary>A start failure is written to a temp log (a WinExe has no console) and returned
    /// as a one-line message for the window.</summary>
    public static string LogStartFailure(Exception ex)
    {
        var log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "agopenweb-launcher-error.log");
        try { System.IO.File.WriteAllText(log, ex.ToString()); } catch { }
        return $"{ex.Message} (details: {log})";
    }

    /// <summary>Closing the window must stop the backend first so its save runs. Photino asks
    /// before closing: confirm (a stray click on X mid-job, #348), then stop the backend before
    /// letting the window go. The stop is waited for here rather than cancelling the close and
    /// closing again afterwards: on macOS the window closes (and the app quits) even when the
    /// handler cancels, which cut the stop short and left the VT stack's native thread running
    /// as the process exited. The stop runs off the UI thread; a stuck one gets 5 s.
    /// <paramref name="offerSwitchOff"/> (fork only): the box also offers to switch the computer off, done once the
    /// backend has stopped, so everything is saved first.</summary>
    public static bool StopThenClose(PhotinoWindow window, BackendHost? backend, ref bool closing, bool offerSwitchOff = false)
    {
        if (backend is not { IsRunning: true } || closing) return false; // let it close
        var answer = AskExit(window, offerSwitchOff);
        if (answer == ExitAnswer.Stay) return true; // stay open
        closing = true;
        var stop = Task.Run(async () =>
        {
            try { await backend.StopAsync(); } catch (Exception ex) { Console.WriteLine($"[launcher] backend stop failed: {ex.Message}"); }
        });
        // With the computer switched off next, a slow disk gets longer.
        int seconds = answer == ExitAnswer.ExitAndSwitchOff ? 30 : 5;
        bool stopped = stop.Wait(TimeSpan.FromSeconds(seconds));
        if (!stopped) Console.WriteLine($"[launcher] backend still stopping after {seconds} s; closing anyway");
        // Never switched off over work not saved: the box says so and the computer stays on.
        if (answer == ExitAnswer.ExitAndSwitchOff &&
            SwitchOffWithApp.Finish(stopped, stopped && backend.WorkSaved, SwitchOffWithApp.Run) is { } stillOn)
            window.ShowMessage("The computer is still on", stillOn, PhotinoDialogButtons.Ok, PhotinoDialogIcon.Warning);
        return false; // now let it close
    }

    /// <summary>The box shown on closing. With <paramref name="offerSwitchOff"/> (fork only, Windows:
    /// <see cref="SwitchOffWithApp"/>) it also offers to switch the computer off; a box closed any other way stays.</summary>
    private static ExitAnswer AskExit(PhotinoWindow window, bool offerSwitchOff)
    {
        if (offerSwitchOff)
            return window.ShowMessage("Exit AgOpenWeb?", SwitchOffWithApp.Question,
                    PhotinoDialogButtons.YesNoCancel, PhotinoDialogIcon.Question) switch
                {
                    PhotinoDialogResult.Yes => ExitAnswer.ExitAndSwitchOff,
                    PhotinoDialogResult.No => ExitAnswer.Exit,
                    _ => ExitAnswer.Stay,
                };
        // Same wording as the Android head's Back prompt
        return window.ShowMessage("Exit AgOpenWeb?", "Guidance stops, and other devices lose the web view.",
            PhotinoDialogButtons.YesNo, PhotinoDialogIcon.Question) == PhotinoDialogResult.Yes ? ExitAnswer.Exit : ExitAnswer.Stay;
    }

    /// <summary>The window's page until the web UI is up: the app's logo above the text, as on Android
    /// and iOS (<see cref="AgOpenWeb.RemoteServer.StartupSplash"/>); a start that failed shows its reason
    /// without the logo (<paramref name="showLogo"/> false), so the text stays on the screen.</summary>
    public static string SplashHtml(string text, bool showLogo = true) => AgOpenWeb.RemoteServer.StartupSplash.Html(text, showLogo);
}
