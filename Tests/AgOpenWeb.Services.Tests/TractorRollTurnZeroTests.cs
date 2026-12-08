// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Calibration;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.GPS;
using AgOpenWeb.Services.AutoSteer;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using AgOpenWeb.ViewModels.Wizards.SteerWizard;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The steer wizard's Roll step: the tractor's roll zero by turning round (fork only; a tester's yard that looks level and
/// is not, 8 Dec 2026). The tractor's fixes as the GPS service gives them (the roll already calibrated by the parser:
/// invert, then less the zero), the first way measured standing still, the tractor turned round with its rear wheels on
/// the same marks, the second way, and the zero kept in the step and the live setting, told and kept in the calibration
/// history. The rule itself is <c>ImplementRollTurnZeroTests</c> (Models).
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton.
public class TractorRollTurnZeroTests
{
    // a place of no one's
    private const double Lat0 = 40.0, Lon0 = -8.0, R = 6_371_000;
    // the receiver mounted 1.1° off, on ground that tilts 2.4° right side down the first way; its antenna 1.5 m ahead of
    // the rear axle and 0.3 m right of the centre
    private const double Mount = 1.1, Ground = 2.4, Ahead = 1.5, Right = 0.3;

    private ConfigurationStore _store = null!;
    private IGpsService _gps = null!;
    private ManualUiTimer _timer = null!;
    private TractorRollTurnZeroService _service = null!;
    private RollCalibrationStepViewModel _step = null!;
    private long _now;

    private sealed class OneTimerFactory(ManualUiTimer timer) : IUiTimerFactory
    {
        public IUiTimer Create() => timer;
    }

    [SetUp]
    public void SetUp()
    {
        _store = new ConfigurationStore();
        ConfigurationStore.SetInstance(_store);
        _store.ActiveVehicleProfileName = "Maxxum 135";
        _store.Ahrs.RollZero = -0.4;   // the zero from before, on ground that looked level
        _store.Vehicle.AntennaPivot = Ahead;
        _store.Vehicle.AntennaOffset = Right;
        _gps = Substitute.For<IGpsService>();
        _timer = new ManualUiTimer();
        _now = 1_000_000;
        Build(new InlineUiDispatcher());
    }

    private void Build(IUiDispatcher host, ILogger<TractorRollTurnZeroService>? logger = null)
    {
        _service = new TractorRollTurnZeroService(_gps, _store, host, new OneTimerFactory(_timer),
            logger ?? NullLogger<TractorRollTurnZeroService>.Instance) { NowMs = () => _now };
        _service.Start();
        var config = Substitute.For<IConfigurationService>();
        config.Store.Returns(_store);
        _step = new RollCalibrationStepViewModel(config) { RollTurn = _service };
        _step.IsActive = true;
    }

    // One fix of the tractor's: its rear axle's middle at (e, n) metres, its roll as sent, as the GPS service gives it
    // (calibrated with the settings in use, as the parser does).
    private GpsData Fix(double e, double n, double headingDeg, double sentRoll, int quality = 4, double speedMps = 0.01,
        bool dual = true, bool rollRead = true)
    {
        double h = headingDeg * Math.PI / 180;
        double ae = e + Right * Math.Cos(h) + Ahead * Math.Sin(h);
        double an = n - Right * Math.Sin(h) + Ahead * Math.Cos(h);
        double r = _store.Ahrs.IsRollInvert ? -sentRoll : sentRoll;
        return new GpsData
        {
            CurrentPosition = new Position
            {
                Latitude = Lat0 + an / R * 180 / Math.PI,
                Longitude = Lon0 + ae / (R * Math.Cos(Lat0 * Math.PI / 180)) * 180 / Math.PI,
                Heading = headingDeg - _store.Connections.DualHeadingOffset,   // as the receiver sends it
                Speed = speedMps,
            },
            FixQuality = quality,
            HasDualHeading = dual,
            ImuRoll = rollRead ? r - _store.Ahrs.RollZero : 0,
            RollRead = rollRead,
        };
    }

    // The tractor standing: fixes at 10 Hz for 10 s and a tenth, heard as the GPS service raises them.
    private void Stand(double sentRoll, double headingDeg, double e = 0, double n = 0, int fixes = 101,
        Func<int, GpsData, GpsData>? spoil = null, double noise = 0.04)
    {
        for (int i = 0; i < fixes; i++)
        {
            var fix = Fix(e, n, headingDeg, sentRoll + noise * Math.Sin(i * 1.7));
            if (spoil != null) fix = spoil(i, fix);
            _gps.GpsDataUpdated += Raise.Event<EventHandler<GpsData>>(_gps, fix);
            _now += 100;
        }
        _now -= 100;
    }

    private void Press(string command)
    {
        var c = (System.Windows.Input.ICommand)_step.GetType().GetProperty(command + "Command")!.GetValue(_step)!;
        c.Execute(null);
        _now += 50;
    }

    [Test]
    public void Turned_round_on_the_rear_wheels_marks_the_zero_is_the_mean_of_the_two_ways_and_the_step_s()
    {
        Press("TurnRoundStart");
        Assert.That(_step.TestResult, Does.StartWith("Measuring the first way"));
        Stand(Ground + Mount, 95);
        Assert.Multiple(() =>
        {
            Assert.That(_service.View.Step, Is.EqualTo(RollTurnStep.TurnRound));
            Assert.That(_service.View.FirstDeg, Is.EqualTo(Ground + Mount).Within(0.02), "the roll as sent, not as shown");
            Assert.That(_step.TestResult, Does.StartWith("First way"));
        });

        // turned round, the rear wheels on the marks swapped: the antenna 3 m along and 0.6 m across from where it was
        _now += 30_000;
        _gps.GpsDataUpdated += Raise.Event<EventHandler<GpsData>>(_gps, Fix(0.05, -0.1, 275, -Ground + Mount));
        _timer.Fire();
        var v = _service.View;
        Assert.Multiple(() =>
        {
            Assert.That(v.Checks.HasFlag(RollTurnChecks.TurnedRound | RollTurnChecks.SameSpot), Is.True, v.Checks.ToString());
            Assert.That(v.OffRoundDeg, Is.EqualTo(0).Within(1e-6));
            Assert.That(Math.Abs(v.AcrossM), Is.LessThan(0.15), "the rear axle, not the antenna");
            Assert.That(Math.Abs(v.AlongM), Is.LessThan(0.15));
        });

        Press("TurnRoundSecond");
        Assert.That(_step.TestResult, Does.StartWith("Measuring the second way"));
        Stand(-Ground + Mount, 275, 0.05, -0.1);

        var rec = _store.Calibrations.Latest(CalibrationKinds.RollZeroTurned);
        Assert.Multiple(() =>
        {
            Assert.That(_store.Ahrs.RollZero, Is.EqualTo(Mount).Within(0.02), "the live setting the parser takes off");
            Assert.That(_step.RollZero, Is.EqualTo(_store.Ahrs.RollZero), "the step's own zero");
            Assert.That(_step.ZeroDone, Is.True, "the Finish page counts it");
            Assert.That(_step.TestResult, Does.Contain("kept").And.Contain("was -0.40"));
            Assert.That(_service.View.Step, Is.EqualTo(RollTurnStep.Idle));
            Assert.That(rec, Is.Not.Null);
            Assert.That(rec!.Outcome, Is.EqualTo(CalibrationOutcomes.Set));
            Assert.That(rec.Vehicle, Is.EqualTo("Maxxum 135"));
            Assert.That(rec.Values["zeroDeg"], Is.EqualTo(Mount).Within(0.02));
            Assert.That(rec.Values["groundRollDeg"], Is.EqualTo(Ground).Within(0.02));
            Assert.That(rec.Values["zeroBeforeDeg"], Is.EqualTo(-0.4).Within(1e-9));
            Assert.That(rec.Values["antennaAheadM"], Is.EqualTo(Ahead));
            Assert.That(rec.Values["firstWayRollDeg"], Is.EqualTo(Ground + Mount).Within(0.02));
            Assert.That(rec.Values["secondWayRollDeg"], Is.EqualTo(-Ground + Mount).Within(0.02));
            Assert.That(rec.Values.Keys, Has.None.Contains("Lat").And.None.Contains("Lon"), "never the place");
        });
    }

    [Test]
    public void With_invert_roll_the_zero_is_the_inverted_mean_and_the_dual_heading_offset_is_taken()
    {
        _store.Ahrs.IsRollInvert = true;
        _step.IsActive = false;
        _step.IsActive = true;   // the step reads the settings as it opens
        _store.Connections.DualHeadingOffset = 90;   // antennas side by side: the receiver's heading is 90° less
        Press("TurnRoundStart");
        Stand(Ground + Mount, 10);
        Press("TurnRoundSecond");
        Stand(-Ground + Mount, 190);
        Assert.Multiple(() =>
        {
            Assert.That(_store.Ahrs.RollZero, Is.EqualTo(-Mount).Within(0.02), "(invert: -sent) less the zero reads 0 when level");
            Assert.That(_store.Calibrations.Latest(CalibrationKinds.RollZeroTurned)!.Values["groundRollDeg"],
                Is.EqualTo(-Ground).Within(0.02));
        });
    }

    [Test]
    public void Invert_roll_or_the_zero_changed_under_it_stops_it_with_what_it_measured()
    {
        Press("TurnRoundStart");
        Stand(Ground + Mount, 95, fixes: 40);
        _step.IsRollInvert = true;   // the step's own switch: the fixes now come back inverted
        Stand(Ground + Mount, 95, fixes: 5);
        var rec = _store.Calibrations.Latest(CalibrationKinds.RollZeroTurned);
        Assert.Multiple(() =>
        {
            Assert.That(_service.View.Step, Is.EqualTo(RollTurnStep.Idle));
            Assert.That(_step.TestResult, Does.Contain("stopped").And.Contain("Invert roll or the roll zero was changed"));
            Assert.That(_store.Ahrs.RollZero, Is.EqualTo(-0.4), "the zero as it was");
            Assert.That(rec!.Outcome, Is.EqualTo(CalibrationOutcomes.Stopped));
            Assert.That(rec.Values["partialCount"], Is.EqualTo(40), "the fixes taken by then");
        });
    }

    [Test]
    public void Zero_Roll_waits_while_it_is_under_way()
    {
        _gps.GpsDataUpdated += Raise.Event<EventHandler<GpsData>>(_gps, Fix(0, 0, 95, 2));
        Press("TurnRoundStart");
        _step.HasLiveData = true;
        _step.LiveRoll = 3;
        Press("ZeroRoll");
        Assert.Multiple(() =>
        {
            Assert.That(_step.TestResult, Does.Contain("under way"));
            Assert.That(_store.Ahrs.RollZero, Is.EqualTo(-0.4));
        });
        Press("TurnRoundCancel");
        Assert.That(_service.UnderWay, Is.False);
    }

    [Test]
    public void A_fix_with_no_roll_read_refuses_the_way_and_the_card_says_so()
    {
        _gps.GpsDataUpdated += Raise.Event<EventHandler<GpsData>>(_gps, Fix(0, 0, 95, 2, rollRead: false));
        _timer.Fire();
        var c = _service.View.Checks;
        Assert.That(c.HasFlag(RollTurnChecks.Heard | RollTurnChecks.RtkFixed | RollTurnChecks.DualHeading | RollTurnChecks.Still),
            Is.True, c.ToString());
        Assert.That(c.HasFlag(RollTurnChecks.RollRead), Is.False, "the 0 a fix with no roll carries is no roll");

        Press("TurnRoundStart");
        Stand(2, 95, fixes: 3, spoil: (_, f) => { f.RollRead = false; return f; });
        Assert.Multiple(() =>
        {
            Assert.That(_step.TestResult, Does.Contain("sends no roll"));
            Assert.That(_service.View.Step, Is.EqualTo(RollTurnStep.Idle));
        });
    }

    [Test]
    public void The_rear_wheels_off_their_marks_keep_the_first_way_and_say_where()
    {
        Press("TurnRoundStart");
        Stand(Ground + Mount, 0);
        Press("TurnRoundSecond");
        Stand(-Ground + Mount, 180, n: 1.4);   // the rear axle 1.4 m ahead of where it stood
        Assert.Multiple(() =>
        {
            Assert.That(_step.TestResult, Does.Contain("not on the same marks").And.Contain("The first way is kept"));
            Assert.That(_service.View.Step, Is.EqualTo(RollTurnStep.TurnRound));
            Assert.That(_store.Ahrs.RollZero, Is.EqualTo(-0.4));
        });
    }

    [Test]
    public void Leaving_the_step_stops_it_but_a_zero_found_before_is_taken_first()
    {
        // the host loop held up: what the receive thread found waits for it
        var held = new HeldDispatcher();
        _step.IsActive = false;
        _service.Stop(TimeSpan.Zero);
        Build(held);
        Press("TurnRoundStart");
        Stand(Ground + Mount, 95);
        held.RunAll();
        Press("TurnRoundSecond");
        Stand(-Ground + Mount, 275);
        Assert.That(held.Waiting, Is.GreaterThan(0), "the end found, not told yet");
        _step.IsActive = false;   // Next, before the host loop told it
        Assert.Multiple(() =>
        {
            Assert.That(_store.Ahrs.RollZero, Is.EqualTo(Mount).Within(0.02), "kept, and written back by the step");
            Assert.That(_store.Calibrations.Latest(CalibrationKinds.RollZeroTurned)!.Outcome, Is.EqualTo(CalibrationOutcomes.Set));
            Assert.That(_service.View, Is.EqualTo(TractorRollTurnView.None));
        });
    }

    [Test]
    public void Nothing_is_looked_at_while_the_step_is_not_shown_and_AgOpenWeb_closing_records_a_run_under_way()
    {
        _step.IsActive = false;
        _gps.GpsDataUpdated += Raise.Event<EventHandler<GpsData>>(_gps, Fix(0, 0, 95, 2));
        _timer.Fire();
        Assert.That(_service.View, Is.EqualTo(TractorRollTurnView.None));

        _step.IsActive = true;
        Press("TurnRoundStart");
        Stand(Ground + Mount, 95);
        _service.Stop(TimeSpan.FromSeconds(1));
        var rec = _store.Calibrations.Latest(CalibrationKinds.RollZeroTurned);
        Assert.Multiple(() =>
        {
            Assert.That(rec!.Outcome, Is.EqualTo(CalibrationOutcomes.Stopped));
            Assert.That(rec.Summary, Does.Contain("AgOpenWeb closed"));
            Assert.That(rec.Values["firstWayRollDeg"], Is.EqualTo(Ground + Mount).Within(0.02), "the first way kept");
        });
        int records = _store.Calibrations.Records.Count;
        Press("TurnRoundStart");
        Assert.Multiple(() =>
        {
            Assert.That(_step.TestResult, Does.Contain("closing"));
            Assert.That(_store.Calibrations.Records, Has.Count.EqualTo(records));
        });
    }

    // After Sourcery's review of fork #656: the run's last fix finds its zero on the receive thread, and the host loop
    // tells it after.

    // The first way measured and the tractor turned round, the second way's fixes heard, and its zero not told yet.
    private HeldDispatcher FoundNotTold()
    {
        var held = new HeldDispatcher();
        _step.IsActive = false;
        _service.Stop(TimeSpan.Zero);
        Build(held);
        Press("TurnRoundStart");
        Stand(Ground + Mount, 95);
        held.RunAll();
        Press("TurnRoundSecond");
        Stand(-Ground + Mount, 275);
        Assert.That(held.Waiting, Is.GreaterThan(0), "the end found, not told yet");
        return held;
    }

    [Test]
    public void A_zero_found_and_told_after_another_vehicle_profile_was_loaded_is_not_kept()
    {
        var held = FoundNotTold();
        CalibrationRecord? rec = null;   // filed under the Maxxum, not kept in the Puma's history shown
        _store.Calibrations.Recorded += r => rec = r;
        _store.ActiveVehicleProfileName = "Puma 180";
        held.RunAll();
        Assert.Multiple(() =>
        {
            Assert.That(_store.Ahrs.RollZero, Is.EqualTo(-0.4), "the zero as it was: the Puma's is not the Maxxum's");
            Assert.That(_step.RollZero, Is.EqualTo(-0.4));
            Assert.That(_step.TestResult, Does.Contain("stopped").And.Contain("another vehicle profile is in use (Puma 180)"));
            Assert.That(rec!.Outcome, Is.EqualTo(CalibrationOutcomes.Stopped));
            Assert.That(rec.Vehicle, Is.EqualTo("Maxxum 135"));
            Assert.That(rec.Values["zeroDeg"], Is.EqualTo(Mount).Within(0.02), "what it measured, recorded all the same");
        });
    }

    [Test]
    public void A_zero_found_and_told_after_the_zero_was_changed_is_not_kept()
    {
        var held = FoundNotTold();
        _store.Ahrs.RollZero = 0.7;   // a settings reset, another screen
        held.RunAll();
        Assert.Multiple(() =>
        {
            Assert.That(_store.Ahrs.RollZero, Is.EqualTo(0.7));
            Assert.That(_step.TestResult, Does.Contain("Invert roll or the roll zero was changed"));
        });
    }

    [Test]
    public void Zero_Roll_pressed_before_a_zero_found_is_told_tells_it_first_and_takes_no_roll()
    {
        FoundNotTold();
        Assert.That(_service.UnderWay, Is.True, "what it came to waits: still under way for Zero Roll");
        _step.HasLiveData = true;
        _step.LiveRoll = 3;
        Press("ZeroRoll");
        Assert.Multiple(() =>
        {
            Assert.That(_store.Ahrs.RollZero, Is.EqualTo(Mount).Within(0.02), "the zero by turning round, not 3° more");
            Assert.That(_step.TestResult, Does.Contain("kept"));
            Assert.That(_service.UnderWay, Is.False);
        });
    }

    [Test]
    public void A_zero_the_same_as_the_one_before_still_counts_as_done()
    {
        // numbers a double holds exactly, with no noise: the mean of the two ways is 1.0, the zero already in use
        _store.Ahrs.RollZero = 1.0;
        _step.IsActive = false;
        _step.IsActive = true;
        Assert.That(_step.RollZero, Is.EqualTo(1.0));
        Press("TurnRoundStart");
        Stand(3.5, 95, noise: 0);
        Press("TurnRoundSecond");
        Stand(-1.5, 275, noise: 0);
        Assert.Multiple(() =>
        {
            Assert.That(_store.Calibrations.Latest(CalibrationKinds.RollZeroTurned)!.Values["zeroDeg"], Is.EqualTo(1.0));
            Assert.That(_step.TestResult, Does.Contain("kept"));
            Assert.That(_step.ZeroDone, Is.True, "the Finish page counts it");
        });
    }

    [Test]
    public void A_stop_whose_end_the_host_loop_never_began_records_nothing_after_it_and_logs_what_was_measured()
    {
        var host = new StuckDispatcher();
        var log = new Lines();
        _step.IsActive = false;
        _service.Stop(TimeSpan.Zero);
        Build(host, log);
        Press("TurnRoundStart");
        Stand(Ground + Mount, 95);
        int records = _store.Calibrations.Records.Count;

        host.Access = false;   // the stop, from another thread, with the host loop held up
        _service.Stop(TimeSpan.FromMilliseconds(20));
        host.Access = true;
        host.RunAll();         // the host loop free again: the end it was handed comes after the stop went on
        Assert.Multiple(() =>
        {
            Assert.That(_store.Calibrations.Records, Has.Count.EqualTo(records), "nothing after the history stopped");
            Assert.That(_store.Ahrs.RollZero, Is.EqualTo(-0.4));
            Assert.That(log.All, Has.Some.Contains("not ended within").And.Contains($"first way {(Ground + Mount).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}"));
        });
    }

    // A host loop that is not this thread while Access is off; what it is handed waits until run.
    private sealed class StuckDispatcher : IUiDispatcher
    {
        private readonly Queue<Action> _waiting = new();
        public bool Access { get; set; } = true;
        public bool CheckAccess() => Access;
        public void Post(Action action, UiDispatcherPriority priority = UiDispatcherPriority.Default) => _waiting.Enqueue(action);
        public Task InvokeAsync(Action action, UiDispatcherPriority priority = UiDispatcherPriority.Default)
        {
            var done = new TaskCompletionSource();
            _waiting.Enqueue(() => { action(); done.SetResult(); });
            return done.Task;
        }
        public void RunAll()
        {
            while (_waiting.TryDequeue(out var a)) a();
        }
    }

    private sealed class Lines : ILogger<TractorRollTurnZeroService>
    {
        public List<string> All { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => All.Add(formatter(state, exception));
    }

    // The host loop's posts held until run, as when it is busy; the commands still run on it (CheckAccess).
    private sealed class HeldDispatcher : IUiDispatcher
    {
        private readonly Queue<Action> _posted = new();
        public int Waiting => _posted.Count;
        public bool CheckAccess() => true;
        public void Post(Action action, UiDispatcherPriority priority = UiDispatcherPriority.Default) => _posted.Enqueue(action);
        public Task InvokeAsync(Action action, UiDispatcherPriority priority = UiDispatcherPriority.Default)
        {
            action();
            return Task.CompletedTask;
        }
        public void RunAll()
        {
            while (_posted.TryDequeue(out var a)) a();
        }
    }
}
