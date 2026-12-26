// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.HandTests;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services.HandTests;
using AgOpenWeb.Services.Implement;
using AgOpenWeb.Services.Interfaces;

namespace AgOpenWeb.RemoteWiring;

/// <summary>
/// Follows the hand test's step being done when it has a pass or settings to check (fork only, pack version 2,
/// <see cref="HandTestStep.Guided"/>): reads the tractor, the implement and the settings at 5 Hz, has
/// <see cref="HandTestPassGuide"/> say what to do next, and shows it on the test's window (the HandTestGuide frame), with
/// a toast and a sound where something is to be done now. A pass driven marks its step, as expected or not (the reason is
/// in the test's results), and shows the next one, so the operator does not leave the wheel for it: the tractor is on its
/// way to the next pass by then. The step after the passes says which ones are still to be driven again.
/// <para>It only reads: it steers nothing, lowers nothing and changes no setting.</para>
/// <para>Thread: the host loop only. Its timer runs only while such a step is shown.</para>
/// </summary>
internal sealed class HandTestPassRunner
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(200);

    /// <summary>The line is sent again this often even when it is the same: a page opened meanwhile gets it.</summary>
    private const int SendAgainEvery = 10;

    private readonly HandTestService _tests;
    private readonly Func<HandTestPassFix> _read;
    private readonly Func<HandTestSetting, double> _setting;
    private readonly Action<string> _send;
    private readonly Action<string> _toast;
    private readonly Action<SoundEffect> _sound;
    private readonly IUiTimer _timer;

    private (int Test, int Step, DateTimeOffset Started)? _on;
    private HandTestStep? _step;
    private HandTestPassGuide? _guide;
    private string _sent = "";
    private int _same;

    /// <param name="tests">The test being done.</param>
    /// <param name="read">The tractor and the implement now; its <see cref="HandTestPassFix.ToFix"/> is filled in here.</param>
    /// <param name="setting">A setting as it is now (a switch 1 or 0; NaN not known).</param>
    /// <param name="send">Sends the guide's line to the page, as JSON.</param>
    public HandTestPassRunner(HandTestService tests, Func<HandTestPassFix> read, Func<HandTestSetting, double> setting,
        Action<string> send, Action<string> toast, Action<SoundEffect> sound, IUiTimerFactory timers)
    {
        _tests = tests;
        _read = read;
        _setting = setting;
        _send = send;
        _toast = toast;
        _sound = sound;
        _timer = timers.Create();
        _timer.Interval = Interval;
        _timer.Tick += (_, _) => Look();
        tests.StateChanged += Follow;
    }

    // The step shown changed (a test started or ended, the next step, Back): followed from nothing when it has a pass or
    // settings, else the line goes off the window.
    private void Follow()
    {
        var run = _tests.Running;
        var step = run is not null && HandTestService.StepsShown(run) && _tests.Pack?.Find(run.Id) is { } t && run.Step < t.Steps.Count
            ? t.Steps[run.Step] : null;
        if (run is null || step is null || !(step.Guided || Passes(run).Count > 0))
        {
            if (_on is null) return;
            _on = null;
            _step = null;
            _guide = null;
            _timer.Stop();
            Show(null);
            return;
        }
        var key = (run.Id, run.Step, run.Started);
        if (_on == key) return;
        _on = key;
        _step = step;
        _guide = step.Pass is { } pass ? new HandTestPassGuide(pass) : null;
        if (!_timer.IsEnabled) _timer.Start();
    }

    /// <summary>One look; the tests drive it.</summary>
    internal void Look()
    {
        if (_on is not { } on || _step is not { } step || _tests.Running is not { } run) { _timer.Stop(); return; }
        if (!step.Guided)
        {
            // After the last pass AutoSteer goes on into the next U-turn, onto ground the test has no pass on.
            var left = Left(Passes(run));
            Show(_read().AutoSteer ? left with { Text = left.Text + ". AutoSteer is still ON" } : left);
            return;
        }
        var toFix = step.Settings.Where(w => !w.Is(_setting(w.Setting))).Select(w => w.Fix(_setting(w.Setting))).ToList();
        if (_guide is not { } guide)
        {
            Show(toFix.Count == 0 ? new HandTestGuideLine(HandTestCue.Good, "✓ The settings are as this test needs them")
                : new HandTestGuideLine(HandTestCue.Warn, Capital(string.Join("\n", toFix))));
            return;
        }
        bool? before = guide.Counts;
        var line = guide.Step(_read() with { ToFix = string.Join(", ", toFix) }, Interval.TotalSeconds);
        Show(line);
        if (line.Tell != HandTestTell.None)
        {
            _toast(line.TellText);
            _sound(line.Tell switch
            {
                HandTestTell.Lower => SoundEffect.HydraulicLiftDown,
                HandTestTell.Good => SoundEffect.HydraulicLiftUp,
                _ => SoundEffect.UTurnTooClose,
            });
        }
        // It does not count: marked at once, so it is in the results whatever is done next. The next step only once the
        // implement is up, so "lift now" is not lost under the next pass's words.
        if (before is null && guide.Counts == false) _tests.Mark(on.Step, HandTestMark.NotAsExpected);
        if (!guide.Finished) return;
        // Driven again after the others: the ones that count already are not shown again.
        var steps = _tests.Pack!.Find(on.Test)!.Steps;
        int next = on.Step + 1;
        while (next < steps.Count && steps[next].Pass is not null && run.Marks[next] == HandTestMark.AsExpected) next++;
        _tests.GoTo(next); // none after the last: it stays
        if (guide.Counts == true) _tests.Mark(on.Step, HandTestMark.AsExpected);
    }

    // The test's passes before the step shown, each with its mark.
    private List<(string Name, HandTestMark Mark)> Passes(HandTestRun run) =>
        _tests.Pack?.Find(run.Id) is not { } t ? new()
            : t.Steps.Take(run.Step).Select((s, i) => (s.Pass, Mark: run.Marks[i])).Where(x => x.Pass is not null)
                .Select(x => (x.Pass!.Name, x.Mark)).ToList();

    private static HandTestGuideLine Left(List<(string Name, HandTestMark Mark)> passes)
    {
        var left = passes.Where(p => p.Mark != HandTestMark.AsExpected).Select(p => p.Name).ToList();
        return left.Count == 0
            ? new(HandTestCue.Good, passes.Count == 1 ? "✓ The pass is good" : $"✓ All {passes.Count} passes are good")
            : new(HandTestCue.Warn, $"Still to drive: {string.Join(", ", left)}. Press ◀ Back to it and drive it from its beginning");
    }

    private void Show(HandTestGuideLine? line)
    {
        string json = JsonSerializer.Serialize(new
        {
            text = line?.Text ?? "",
            cue = line?.Cue.ToString().ToLowerInvariant() ?? "",
            // What is counted down and its metres, to the decimetre: the page's bar moves with them. No metres: now.
            count = line?.Count is { } c
                ? new { what = c.What, m = double.IsFinite(c.Metres) ? Math.Round(c.Metres, 1) : (double?)null } : null,
        });
        if (json == _sent && ++_same < SendAgainEvery) return;
        _sent = json;
        _same = 0;
        _send(json);
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>The tractor and the implement as the guide reads them.</summary>
    public static HandTestPassFix Read(ApplicationState state, ConfigurationStore store, bool autoSteer, ImplementGpsService? implement,
        IModuleCommunicationService modules, IToolPositionService tool, ISectionControlService sections)
    {
        var v = state.Vehicle;
        var view = implement?.View ?? ImplementGpsView.Off;
        // In work as Tool › Switches › Work switch reads it; with no work switch, the sections (the simulator).
        bool? inWork = !store.Tool.IsWorkSwitchEnabled ? sections.IsAnySectionOn
            : implement is { OwnsWorkSwitch: true, WorkInputHeard: false } ? null
            : modules.WorkSwitchHigh != store.Tool.IsWorkSwitchActiveLow;
        var pose = tool.Pose;
        double angle = !pose.HasPosition ? double.NaN
            : pose.Heading * 180 / Math.PI + (view.HasPose ? view.HeadingDiffDeg : 0) - v.Heading;
        // The implement's own receiver counts only with Implement GPS on.
        string rtk = v.FixQuality != 4 ? "the tractor" : view.Enabled && !(view.Heard && view.FixQuality == 4) ? "the implement" : "";
        // The next turn's side as its arrow on the map shows it: the operator's pick first, then the turn planned.
        var turn = state.YouTurn;
        bool? left = turn.IsExecuting ? null : turn.NextUTurnDirectionLeftOverride ?? (turn.DistanceToTrigger > 0 ? turn.IsTurnLeft : null);
        return new HandTestPassFix(v.Easting, v.Northing, v.Heading, Math.Abs(v.Speed) * 3.6, autoSteer, inWork, angle, rtk, "", left, turn.IsExecuting);
    }

    /// <summary>A setting as it is now, for <see cref="HandTestWant"/>.</summary>
    public static double Setting(HandTestSetting s, ApplicationState state, ConfigurationStore store)
    {
        static double On(bool b) => b ? 1 : 0;
        return s switch
        {
            HandTestSetting.ImplementGps => On(store.Connections.ImplementGpsEnabled),
            HandTestSetting.ImplementWorkSwitch => On(store.Connections.ImplementGpsWorkSwitch && store.Tool.IsWorkSwitchEnabled),
            HandTestSetting.MoveLineForImplement => On(store.Connections.ImplementGpsSteer),
            HandTestSetting.AutoUTurn => On(state.Operation.IsYouTurnEnabled),
            HandTestSetting.Headland => On(state.FieldTools.IsHeadlandOn),
            HandTestSetting.UTurnRadius => store.Guidance.UTurnRadius,
            HandTestSetting.UTurnDistance => store.Guidance.UTurnDistanceFromBoundary,
            HandTestSetting.SettlingDistance => store.Guidance.UTurnExtension,
            HandTestSetting.SkipRows => state.FieldTools.UTurnSkipMode == 0 ? state.FieldTools.UTurnSkipRows : double.NaN,
            _ => double.NaN,
        };
    }
}
