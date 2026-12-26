// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.HandTests;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services.HandTests;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// The hand test's step followed as it is driven (<see cref="HandTestPassRunner"/>, Docs/HAND_TESTS.md): the guide's line
/// goes to the page, a pass driven shows the next step by itself, and it runs only while such a step is shown. Fork only.
/// </summary>
public class HandTestPassRunnerTests
{
    private const string Pack = """
        { "format": "agopenweb-hand-tests", "version": 2, "tests": [ { "id": 7, "title": "Slope", "steps": [
          { "do": "Look at the settings", "settings": { "uTurnRadius": 8, "headland": false } },
          { "do": "Drive 2L", "settings": { "moveLineForImplement": false },
            "pass": { "name": "2L", "path": [[0, 0], [0, 150]], "lower": [0, 22], "measure": [40, 120], "liftBy": 138 } },
          { "do": "Look at the map" } ] },
          { "id": 8, "title": "Words", "steps": [ { "do": "Look" } ] } ] }
        """;

    private string _folder = "";
    private HandTestService _tests = null!;
    private HandTestPassRunner _runner = null!;
    private IUiTimer _timer = null!;
    private bool _running;
    private HandTestPassFix _fix;
    private readonly Dictionary<HandTestSetting, double> _settings = new();
    private readonly List<string> _sent = new(), _toasts = new();
    private readonly List<SoundEffect> _sounds = new();

    [SetUp]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), "aow-htpass-" + Guid.NewGuid().ToString("N"));
        _sent.Clear(); _toasts.Clear(); _sounds.Clear(); _settings.Clear();
        _tests = new HandTestService(new InlineUiDispatcher(), null, _folder);
        _tests.ReadFolder();
        _timer = Substitute.For<IUiTimer>();
        _running = false;
        _timer.IsEnabled.Returns(_ => _running);
        _timer.When(t => t.Start()).Do(_ => _running = true);
        _timer.When(t => t.Stop()).Do(_ => _running = false);
        var timers = Substitute.For<IUiTimerFactory>();
        timers.Create().Returns(_timer);
        _runner = new HandTestPassRunner(_tests, () => _fix, s => _settings.GetValueOrDefault(s, double.NaN),
            _sent.Add, _toasts.Add, _sounds.Add, timers);
        Assert.That(_tests.Load(Pack), Is.Null);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // Drives the pass north, the drill down from 10 m to 124 m.
    private void Drive(Func<double, bool> autoSteer)
    {
        for (double n = 2; n < 145 && _tests.Running!.Step == 1; n += 0.36)
        {
            _fix = new HandTestPassFix(0, n, 0, 6.5, autoSteer(n), n is > 10 and < 124, 0, "", "");
            _runner.Look();
        }
    }

    [Test]
    public void It_runs_only_while_a_step_it_follows_is_shown()
    {
        Assert.That(_running, Is.False);
        _tests.Begin(7);
        Assert.That(_running, Is.True);
        _runner.Look();
        _tests.Begin(8);
        Assert.That(_running, Is.False, "a test of words alone");
        Assert.That(_sent[^1], Is.EqualTo("{\"text\":\"\",\"cue\":\"\",\"count\":null}"), "its line goes off the window");
        _tests.Begin(7);
        Assert.That(_running, Is.True);
        _tests.Stop();
        Assert.That(_running, Is.False);
    }

    [Test]
    public void A_step_with_settings_says_what_to_put_right_and_moves_on_by_the_operator_only()
    {
        _settings[HandTestSetting.UTurnRadius] = 10;
        _settings[HandTestSetting.Headland] = 0;
        _tests.Begin(7);
        _runner.Look();
        Assert.That(_sent[^1], Does.Contain("Set U-turn radius to 8 m (it is 10)").And.Contain("warn"));
        _settings[HandTestSetting.UTurnRadius] = 8;
        _runner.Look();
        Assert.That(_sent[^1], Does.Contain("good"));
        Assert.That(_tests.Running!.Step, Is.EqualTo(0));
        Assert.That(_toasts, Is.Empty);
    }

    [Test]
    public void A_pass_that_counts_is_marked_and_the_next_step_is_shown()
    {
        _settings[HandTestSetting.MoveLineForImplement] = 0;
        _tests.Begin(7);
        _tests.GoTo(1);
        Drive(_ => true);
        Assert.Multiple(() =>
        {
            Assert.That(_tests.Running!.Step, Is.EqualTo(2));
            Assert.That(_tests.Running.Marks[1], Is.EqualTo(HandTestMark.AsExpected));
            Assert.That(_toasts, Is.EqualTo(new[] { "Lower the implement now", "✓ Pass 2L is good. Lift the implement now" }));
            Assert.That(_sounds, Is.EqualTo(new[] { SoundEffect.HydraulicLiftDown, SoundEffect.HydraulicLiftUp }));
        });
    }

    [Test]
    public void A_pass_that_does_not_count_is_marked_so_and_the_step_after_the_passes_says_to_drive_it_again()
    {
        _settings[HandTestSetting.MoveLineForImplement] = 0;
        _tests.Begin(7);
        _tests.GoTo(1);
        Drive(n => n is < 70 or > 75);
        Assert.Multiple(() =>
        {
            Assert.That(_tests.Running!.Step, Is.EqualTo(2), "the tractor is on its way to the next pass");
            Assert.That(_tests.Running.Marks[1], Is.EqualTo(HandTestMark.NotAsExpected));
            Assert.That(_toasts[^1], Is.EqualTo("✗ Pass 2L does not count: AutoSteer was off at 30 m into the measured part. "
                + "Go on, and drive it again at the end. Lift the implement now"));
        });
        _runner.Look();
        Assert.That(_sent[^1], Does.Contain("Still to drive: 2L"));

        _tests.GoTo(1);
        Drive(_ => true);
        _runner.Look();
        Assert.Multiple(() =>
        {
            Assert.That(_tests.Running!.Step, Is.EqualTo(2));
            Assert.That(_tests.Running.Marks[1], Is.EqualTo(HandTestMark.AsExpected), "driven again, and it counts");
            Assert.That(_sent[^1], Does.Contain("The pass is good"));
            Assert.That(_sent[^1], Does.Contain("AutoSteer is still ON"));
            _fix = _fix with { AutoSteer = false };
            _runner.Look();
            Assert.That(_sent[^1], Does.Contain("The pass is good").And.Not.Contain("AutoSteer"));
        });
    }

    [Test]
    public void A_setting_the_pass_wants_otherwise_is_said_before_it()
    {
        _settings[HandTestSetting.MoveLineForImplement] = 1;
        _tests.Begin(7);
        _tests.GoTo(1);
        _fix = new HandTestPassFix(0, -40, 0, 6.5, true, false, 0, "", "");
        _runner.Look();
        Assert.That(_toasts, Is.EqualTo(new[] { "Before pass 2L: turn «Move the line so the implement stays on it» OFF" }));
    }
}
