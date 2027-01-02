// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Calibration;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using AgOpenWeb.ViewModels.Wizards;
using AgOpenWeb.ViewModels.Wizards.SteerWizard;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The motor test and the maximum steering angle test move the wheels and keep a setting from what the module says of them:
/// a module that goes quiet or lets go stops them, what it said last is never read as the wheels standing still, and nothing
/// of a test is written once its step was left (CodeRabbit's read of the wizard, 1 January 2027).
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore singleton.
public class WizardTestStopsTests
{
    private IConfigurationService _config = null!;
    private ConfigurationStore _store = null!;
    private IAutoSteerService _autoSteer = null!;
    private bool _freeDrive;
    private double _asked;

    [SetUp]
    public void SetUp()
    {
        _store = new ConfigurationStore();
        ConfigurationStore.SetInstance(_store);
        (_store.AutoSteer.ProportionalGain, _store.AutoSteer.MinPwm, _store.AutoSteer.MaxPwm, _store.AutoSteer.InvertMotor) = (17, 40, 180, false);
        _store.Vehicle.MaxSteerAngle = 33;
        _config = Substitute.For<IConfigurationService>();
        _config.Store.Returns(_store);
        _freeDrive = false;
        _asked = 0;
        _autoSteer = Substitute.For<IAutoSteerService>();
        _autoSteer.When(a => a.EnableFreeDrive()).Do(_ => _freeDrive = true);
        _autoSteer.When(a => a.DisableFreeDrive()).Do(_ => _freeDrive = false);
        _autoSteer.When(a => a.SetFreeDriveAngle(Arg.Any<double>())).Do(c => _asked = c.Arg<double>());
        _autoSteer.IsInFreeDriveMode.Returns(_ => _freeDrive);
    }

    private static SteerModuleData Module(double angle, int pwm, bool steering = true) =>
        SteerModuleData.Empty with { ActualSteerAngle = angle, PwmDisplay = (byte)pwm, SteerSwitchActive = !steering };

    private static void SetActive(WizardStepViewModel step, bool active) =>
        typeof(WizardStepViewModel).GetProperty("IsActive")!.SetValue(step, active);

    private void TheOperatorsValues(bool minimumToo = true)
    {
        Assert.That((_store.AutoSteer.ProportionalGain, _store.AutoSteer.InvertMotor), Is.EqualTo((17, false)));
        if (minimumToo) Assert.That(_store.AutoSteer.MinPwm, Is.EqualTo(40));
        Assert.That(_freeDrive, Is.False, "the module is let go");
    }

    // ------------------------------------------------------------ the motor test

    private AutoMotorCalibrationStepViewModel Motor(Func<int, SteerModuleData> module) =>
        new(_config, new InlineUiDispatcher(), _autoSteer)
        {
            DelayFunc = (_, _) => Task.CompletedTask,
            ReadModuleData = () => module(_store.AutoSteer.ProportionalGain),
        };

    [Test]
    public async Task A_wait_that_ended_just_before_the_step_was_left_writes_nothing()
    {
        bool moved = false;
        var step = Motor(_ => Module(moved ? -2 : 0, 20)); // the wheels the wrong way: Invert Motor is turned round
        var waiting = new TaskCompletionSource();
        step.DelayFunc = (_, _) => (moved |= _store.AutoSteer.ProportionalGain >= 30) && !waiting.Task.IsCompleted
            ? waiting.Task : Task.CompletedTask; // no token looked at: the wait had ended
        SetActive(step, true);
        var ramp = step.RunKpRampAsync();
        Assert.That(ramp.IsCompleted, Is.False);

        SetActive(step, false);
        waiting.SetResult();
        await ramp;

        TheOperatorsValues();
    }

    [Test]
    public async Task The_motor_test_stops_when_the_module_goes_quiet()
    {
        var step = Motor(_ => Module(0, 40)); // its last answer: the wheels still, the motor at 40
        double age = 0;
        int most = 0;
        step.DelayFunc = (ms, _) =>
        {
            most = Math.Max(most, _store.AutoSteer.ProportionalGain);
            if (_store.AutoSteer.ProportionalGain >= 30) age += ms;
            return Task.CompletedTask;
        };
        step.ReadFeedbackAge = () => age;

        await step.RunKpRampAsync();

        Assert.That(step.PhaseResult, Is.EqualTo(SwitchGatedWizardStep.ModuleSilentText));
        Assert.That(most, Is.LessThan(60), "the gain went on no further than a second");
        Assert.That(_store.Calibrations.Latest(CalibrationKinds.MotorTest)!.Outcome, Is.EqualTo(CalibrationOutcomes.Stopped));
        TheOperatorsValues();
    }

    [Test]
    public async Task The_motor_test_stops_when_the_module_lets_go()
    {
        var step = Motor(kp => Module(0, 40, steering: kp < 30));
        await step.RunKpRampAsync();
        Assert.That(step.PhaseResult, Is.EqualTo(SwitchGatedWizardStep.ModuleStoppedText));
        Assert.That(step.CurrentKp, Is.EqualTo(30));
        TheOperatorsValues();
    }

    [Test]
    public async Task Nothing_is_turned_on_for_a_module_that_never_answered()
    {
        _autoSteer.LastSteerReading.Returns((SteerModuleData.Empty, DateTime.MinValue, long.MinValue)); // as the service starts
        var motor = new AutoMotorCalibrationStepViewModel(_config, new InlineUiDispatcher(), _autoSteer) { DelayFunc = (_, _) => Task.CompletedTask };
        var lockStep = new MaxSteeringAngleStepViewModel(_config, new InlineUiDispatcher(), _autoSteer) { DelayFunc = (_, _) => Task.CompletedTask };

        await motor.RunKpRampAsync();
        await lockStep.RunMaxAngleMeasurementAsync();

        Assert.That(motor.PhaseResult, Is.EqualTo(SwitchGatedWizardStep.ModuleSilentText));
        Assert.That(lockStep.PhaseResult, Does.Contain(SwitchGatedWizardStep.ModuleSilentText));
        _autoSteer.DidNotReceive().EnableFreeDrive();
        TheOperatorsValues();
    }

    [Test]
    public async Task Wheels_that_run_on_while_waited_for_to_rest_are_a_runaway()
    {
        int waits = 0;
        var step = Motor(_ => Module(waits == 0 ? 0 : waits == 1 ? 2 : 20, 50)); // 2°, then 20° and still there
        step.DelayFunc = (_, _) => { if (_store.AutoSteer.ProportionalGain >= 30) waits++; return Task.CompletedTask; };
        await step.RunKpRampAsync();
        Assert.That(step.PhaseResult, Does.StartWith("Runaway detected"));
        TheOperatorsValues();
    }

    [Test]
    public async Task The_same_answer_read_again_is_no_rest()
    {
        // The wheels move at the ramp's first steps with PWM 44, and come to rest at 28. The module's answers stop for three
        // looks as they start to move (a Wi-Fi burst): read again, 44 was taken for the minimum.
        long stamp = 0;
        int waits = 0;
        var answers = new (double Angle, int Pwm)[] { (2.0, 44), (2.0, 44), (2.0, 44), (2.0, 44), (3.5, 33), (4.0, 28), (4.0, 28) };
        var step = Motor(_ => waits == 0 ? Module(0, 20) : Module(answers[Math.Min(waits, answers.Length) - 1].Angle, answers[Math.Min(waits, answers.Length) - 1].Pwm));
        step.DelayFunc = (_, _) =>
        {
            if (_store.AutoSteer.ProportionalGain >= 30) waits++;
            if (waits is < 2 or > 4) stamp++;
            return Task.CompletedTask;
        };
        step.ReadFeedbackStamp = () => stamp;

        await step.RunKpRampAsync();

        Assert.That(_store.AutoSteer.MinPwm, Is.EqualTo(28), step.PhaseResult);
    }

    [Test]
    public async Task Wheels_that_never_come_to_rest_give_no_minimum()
    {
        double angle = 0;
        var step = Motor(kp => Module(kp < 30 ? 0 : angle = angle == 0 ? 1.5 : angle + 0.15, 80));
        await step.RunKpRampAsync();
        Assert.That(step.PhaseResult, Does.Contain("did not come to rest"));
        TheOperatorsValues();
    }

    // ------------------------------------------------------------ the maximum steering angle

    /// <summary>Wheels that go where they are asked by 6° a look, as far as their locks.</summary>
    private MaxSteeringAngleStepViewModel Lock(double right, double left, Func<double>? held = null)
    {
        double wheels = 0;
        var step = new MaxSteeringAngleStepViewModel(_config, new InlineUiDispatcher(), _autoSteer);
        step.DelayFunc = (_, _) => { if (_freeDrive) wheels = Math.Clamp(wheels + Math.Clamp(_asked - wheels, -6, 6), left, right); return Task.CompletedTask; };
        step.ReadWasAngle = () => held?.Invoke() ?? wheels;
        return step;
    }

    private void NothingSet(MaxSteeringAngleStepViewModel step)
    {
        Assert.That(step.CalibrationCompleted, Is.False, step.PhaseResult);
        SetActive(step, false);
        Assert.That(_store.Vehicle.MaxSteerAngle, Is.EqualTo(33));
        Assert.That(_freeDrive, Is.False);
    }

    [Test]
    public async Task The_same_answer_read_again_is_no_lock()
    {
        // The module goes quiet at 22° left of the 36° there is: read five times, that was the lock, and 90 % of it was kept.
        long stamp = 0;
        double age = 0, last = 0, right = 0;
        var step = Lock(36, -36);
        var wheels = step.ReadWasAngle!;
        bool quiet = false;
        step.ReadWasAngle = () => last;
        var delay = step.DelayFunc;
        step.DelayFunc = (ms, t) =>
        {
            var done = delay(ms, t);
            age += ms;
            if (!quiet) { last = wheels(); right = Math.Max(right, last); stamp++; age = 0; quiet = last <= -22; } // the module's answer
            return done;
        };
        step.ReadFeedbackAge = () => age;
        step.ReadFeedbackStamp = () => stamp;
        SetActive(step, true);

        await step.RunMaxAngleMeasurementAsync();

        Assert.That((quiet, right), Is.EqualTo((true, 36.0)), "the right lock was read, and the answers stopped on the way left");
        Assert.That(step.PhaseResult, Does.Contain(SwitchGatedWizardStep.ModuleSilentText));
        Assert.That(_store.Calibrations.Latest(CalibrationKinds.MaxSteeringAngle)!.Get("rightDeg"), Is.EqualTo(36));
        NothingSet(step);
    }

    [Test]
    public async Task A_module_that_lets_go_on_the_way_to_the_lock_sets_nothing()
    {
        double last = 0;
        var step = Lock(36, -36, () => last);
        double wheels = 0;
        bool stopped = false;
        step.DelayFunc = (_, _) =>
        {
            if (_freeDrive && !stopped) wheels += Math.Clamp(Math.Clamp(_asked, -36, 36) - wheels, -6, 6);
            stopped |= wheels <= -22; // a kickout
            last = wheels;
            return Task.CompletedTask;
        };
        _autoSteer.LastSteerData.Returns(_ => Module(last, 0, steering: !stopped));
        SetActive(step, true);

        await step.RunMaxAngleMeasurementAsync();

        Assert.That(step.PhaseResult, Does.Contain(SwitchGatedWizardStep.ModuleStoppedText).And.Contain("The wheels were at -24.0°"));
        var record = _store.Calibrations.Latest(CalibrationKinds.MaxSteeringAngle)!;
        Assert.That((record.Outcome, record.Get("rightDeg")), Is.EqualTo((CalibrationOutcomes.Stopped, (double?)36)));
        NothingSet(step);
    }

    [Test]
    public async Task Left_while_the_wheels_come_back_to_the_middle_sets_nothing()
    {
        var step = Lock(36, -36);
        var run = step.DelayFunc;
        bool centring = false;
        step.DelayFunc = (ms, t) =>
        {
            if (!centring && _asked == 0 && step.Progress >= 1) { centring = true; SetActive(step, false); SetActive(step, true); }
            return run(ms, t);
        };
        SetActive(step, true);

        await step.RunMaxAngleMeasurementAsync();

        Assert.That(centring, Is.True);
        Assert.That(_store.Calibrations.Latest(CalibrationKinds.MaxSteeringAngle)!.Outcome, Is.EqualTo(CalibrationOutcomes.Stopped));
        NothingSet(step);
    }

    [Test]
    public async Task A_test_still_centring_lets_nothing_go_under_the_next_one()
    {
        // Left while the wheels came back to the middle, come back to and started again before that wait was over.
        var step = Lock(36, -36);
        var run = step.DelayFunc;
        var late = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        int part = 0;
        step.DelayFunc = (ms, t) =>
        {
            if (part == 2) return second.Task;
            if (part == 0 && _asked == 0 && step.Progress >= 1) { part = 1; return late.Task; }
            return run(ms, t);
        };
        SetActive(step, true);
        var first = step.RunMaxAngleMeasurementAsync();
        Assume.That((part, first.IsCompleted), Is.EqualTo((1, false)));
        SetActive(step, false);
        SetActive(step, true);
        part = 2;
        var again = step.RunMaxAngleMeasurementAsync();
        Assume.That(_freeDrive, Is.True);

        late.SetResult();
        await first;

        Assert.That(_freeDrive, Is.True, "the second test goes on");
        SetActive(step, false);
        second.SetResult();
        await again;
        Assert.That(_freeDrive, Is.False);
    }

    [Test]
    public async Task Two_readings_on_one_side_are_no_locks()
    {
        // From 30°: right to 40°, and back they come only as far as 20°, still right of the middle.
        double wheels = 30;
        var step = Lock(40, 20, () => wheels);
        step.DelayFunc = (_, _) => { if (_freeDrive) wheels = Math.Clamp(wheels + Math.Clamp(_asked - wheels, -6, 6), 20, 40); return Task.CompletedTask; };
        SetActive(step, true);
        await step.RunMaxAngleMeasurementAsync();
        NothingSet(step);
    }

    [Test]
    public async Task The_locks_are_still_read()
    {
        var step = Lock(36, -31);
        SetActive(step, true);
        await step.RunMaxAngleMeasurementAsync();
        Assert.That((step.CalibrationCompleted, step.MaxSteerAngle), Is.EqualTo((true, 27)), step.PhaseResult);
    }
}
