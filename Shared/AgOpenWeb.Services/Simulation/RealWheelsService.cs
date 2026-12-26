// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Simulation;

/// <summary>
/// The simulated tractor steered by the real wheels (the sim bar's <i>Wheel</i>, <c>sim.realWheels|1|0</c>; fork only): an
/// installer takes a steering motor to a show with no GPS, and wanted the wheels on the screen to move as the steering
/// wheel is turned (26 Dec 2026). On, the simulator's wheels are the angle the steer module sends (PGN 253: a wheel angle
/// sensor, a Keya's own position, whatever the module reads), held to the tractor's lock as its own are.
/// <list type="bullet">
/// <item>Turned by hand, the tractor on the screen is steered by it. With <i>Bench</i> on too, AutoSteer turns the real
/// motor and the simulated tractor follows the line only as well as the motor does.</item>
/// <item>It moves nothing real: leaving the steering to move is Bench's alone.</item>
/// <item>While it is on, the roll shown is the real IMU's (<see cref="IAutoSteerService.RollNowDeg"/>), a receiver with no
/// fix too. Shown only: the simulated tractor never rolls, so no fix is moved by it.</item>
/// <item>Never saved, and off again when the simulator is turned off, 10x is on (the motor cannot turn ten times
/// faster) or the module has been silent for <see cref="SilentSeconds"/>: the next module heard may be a tractor's.</item>
/// </list>
/// <para>Registered in <c>BackendServices</c>, its command routed by <c>RemoteServerWiring</c>, stopped by
/// <c>WebBackend.StopServices</c>; the view model has no part in it.</para>
/// <para><b>Thread.</b> The host loop owns its state: the command, the look on its own timer (only while it is on) and the
/// simulator's step, which asks for the angle, all run there (<see cref="OwnerThread"/> checks in debug and test builds).
/// The module's reading is taken whole from the AutoSteer service (<see cref="IAutoSteerService.LastSteerReading"/>), and
/// what the web server's threads read is one flag (<see cref="SimulatorState.WheelsAreReal"/>).</para>
/// </summary>
public sealed class RealWheelsService
{
    /// <summary>The module silent this long ends it, s.</summary>
    public const double SilentSeconds = 2;

    /// <summary>The time between two looks while it is on, ms.</summary>
    public const int LookMs = 250;

    private readonly IGpsSimulationService _simulator;
    private readonly IAutoSteerService _autoSteer;
    private readonly SimulatorState _state;
    private readonly IUiTimerFactory _timers;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<RealWheelsService> _logger;
    private IUiTimer? _timer;
    private bool _stopped;

    public RealWheelsService(IGpsSimulationService simulator, IAutoSteerService autoSteer, SimulatorState state,
        IUiTimerFactory timers, IUiDispatcher dispatcher, ILogger<RealWheelsService> logger)
    {
        _simulator = simulator;
        _autoSteer = autoSteer;
        _state = state;
        _timers = timers;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    /// <summary>It ended by itself, and why (host loop): a toast.</summary>
    public event Action<string>? Notice;

    /// <summary>The Wheel button's choice from a screen (host loop). Taken with the simulator on, 10x off and a steer
    /// module heard just now; else the answer says why not. Off is always taken.</summary>
    public string? Request(bool on)
    {
        OwnerThread.Assert(_dispatcher, "The simulator steered by the real wheels");
        if (!on) { Set(false, "from a screen"); return null; }
        if (_stopped) return null;
        if (!_state.IsEnabled) return "Turn the simulator on first";
        if (_state.Is10x) return "Turn 10x off first: the real wheels cannot turn ten times faster";
        if (!Heard()) return "No steer module is answering";
        Set(true, "from a screen");
        return null;
    }

    /// <summary>The backend stops: the simulator's own wheels again, and nothing is taken any more (host loop, or the
    /// thread that stops it once the host loop has stopped).</summary>
    public void Stop()
    {
        _stopped = true;
        Set(false, "the app stops");
    }

    /// <summary>One look: whether it still can be on (host loop, the timer's; the tests call it).</summary>
    internal void Look()
    {
        OwnerThread.Assert(_dispatcher, "The simulator steered by the real wheels");
        if (!_state.WheelsAreReal) return;
        if (!_state.IsEnabled) Set(false, "the simulator is off");
        else if (_state.Is10x) End("10x is on", "The simulator's own wheels steer again: the real ones cannot turn ten times faster");
        else if (!Heard()) End("the steer module is silent", "The simulator's own wheels steer again: the steer module stopped answering");
    }

    private void End(string why, string say)
    {
        Set(false, why);
        Notice?.Invoke(say);
    }

    private void Set(bool on, string why)
    {
        if (_state.WheelsAreReal == on) return;
        _state.WheelsAreReal = on;
        _simulator.RealWheels = on ? WheelsDeg : null;
        if (on)
        {
            if (_timer == null)
            {   // one for every time it is on: the host loop keeps each timer it makes until the backend goes
                _timer = _timers.Create();
                _timer.Interval = TimeSpan.FromMilliseconds(LookMs);
                _timer.Tick += (_, _) => Look();
            }
            _timer.Start();
        }
        else _timer?.Stop();
        _logger.LogInformation("[Simulator] The simulated tractor is steered by {What} ({Why})",
            on ? "the real wheels" : "its own wheels", why);
    }

    // Between two readings, and for the time a module may be silent, the wheels stay where they were last read.
    private double WheelsDeg() => _autoSteer.LastSteerReading.Data.ActualSteerAngle;

    private bool Heard()
    {
        long at = _autoSteer.LastSteerReading.ReceivedTicks;
        return at != long.MinValue && Stopwatch.GetElapsedTime(at).TotalSeconds <= SilentSeconds;
    }
}
