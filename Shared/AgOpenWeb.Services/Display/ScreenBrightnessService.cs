// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Display;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Display;

/// <summary>
/// The screen's brightness (Screen &amp; Alerts › Screen Brightness; fork only; Renato, 28 Dec 2026: AgOpenGPS had only its
/// + and − buttons, no light sensor). Three ways (<see cref="DisplayConfig.ScreenBrightnessMode"/>):
/// <list type="bullet">
/// <item><b>System</b> (by definition): nothing is changed, as always.</item>
/// <item><b>Fixed</b>: the brightness set here (<see cref="DisplayConfig.ScreenBrightness"/>), as AgOpenGPS's buttons; set
/// again only when it is changed here, so the system's own slider still moves it in between.</item>
/// <item><b>Follows Light</b>: by the device's light sensor, between <see cref="DisplayConfig.ScreenBrightnessLow"/> in the
/// dark and <see cref="DisplayConfig.ScreenBrightnessHigh"/> in daylight (<see cref="LightFollower"/>).</item>
/// </list>
/// A way the device can't do (Follows Light with no light sensor, any way on a screen that can't be set) works as System,
/// the brightness from before put back, and the page doesn't show it (Renato, 29 Dec 2026: the setting only where it
/// works): a way saved on another device, or before a sensor was lost, never stays on unseen. The one saved is kept, so
/// a sensor found again takes it up again.
/// The brightness the screen had before AgOpenWeb first changed it is put back when System is chosen again and when the
/// backend stops (AgOpenWeb closed), as AgOpenGPS puts back the system's at its exit. What the device can do is
/// <see cref="IScreenLight"/>'s (the desktop head's on Windows; none elsewhere).
/// <para><b>Thread.</b> The host loop owns its state: the look on its own timer (<see cref="LookMs"/>) and <see cref="Start"/>
/// (<see cref="OwnerThread"/> checks in debug and test builds). <see cref="Stop"/> comes from the backend's stop, on its own
/// thread: it and a look take the same gate, so the brightness put back is never crossed by a look. The device reads and
/// sets on its own thread; the brightness asked crosses by <see cref="IScreenLight.SetBrightness"/>, the reading by its
/// properties. What the web server's threads read is one object replaced whole (<see cref="View"/>).</para>
/// </summary>
public sealed class ScreenBrightnessService
{
    /// <summary>The time between two looks, ms (2 Hz).</summary>
    public const int LookMs = 500;
    /// <summary>The least time between two log lines of the brightness following the light, s.</summary>
    public const double LogEverySeconds = 60;

    private const string Owner = "The screen's brightness";

    private readonly DisplayConfig _display;
    private readonly IScreenLight _light;
    private readonly IUiTimerFactory _timers;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<ScreenBrightnessService> _logger;
    private readonly LightFollower _follower = new();
    private readonly object _gate = new();
    private IUiTimer? _timer;
    private volatile ScreenBrightnessView _view = ScreenBrightnessView.None;

    private bool _started, _stopped;
    private ScreenBrightnessMode _mode = ScreenBrightnessMode.System; // the way saved, as last seen
    private ScreenBrightnessMode _way = ScreenBrightnessMode.System;  // the way gone by: the saved one or System
    private int _given = -1;          // the brightness asked last, percent; -1 none since the way was chosen
    private int _before = -1;         // the screen's brightness before AgOpenWeb first changed it; -1 not known
    private bool _changed;            // AgOpenWeb changed it since it was last put back
    private double _lastLook = double.NaN, _loggedAt = double.NegativeInfinity;
    private (bool Sensor, bool CanSet, bool? Auto)? _device; // what the device can do, as last logged

    public ScreenBrightnessService(ConfigurationStore store, IScreenLight light, IUiTimerFactory timers, IUiDispatcher dispatcher,
        ILogger<ScreenBrightnessService> logger)
    {
        _display = store.Display;
        _light = light;
        _timers = timers;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    /// <summary>What Screen &amp; Alerts shows (any thread).</summary>
    public ScreenBrightnessView View => _view;

    /// <summary>The clock, s. The tests give their own.</summary>
    internal Func<double> Now { get; init; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>Starts the device and the looks (host loop).</summary>
    public void Start()
    {
        OwnerThread.Assert(_dispatcher, Owner);
        if (_started || _stopped) return;
        _started = true;
        _light.Start();
        _timer = _timers.Create();
        _timer.Interval = TimeSpan.FromMilliseconds(LookMs);
        _timer.Tick += (_, _) => Look();
        _timer.Start();
    }

    /// <summary>The backend stops (AgOpenWeb closed): the brightness from before is put back, then the device stops, after
    /// setting it (the backend's stop, any thread).</summary>
    public void Stop()
    {
        lock (_gate)
        {
            if (_stopped) return;
            _stopped = true;
            PutBack("AgOpenWeb closed");
        }
        if (_started) _light.Stop();
    }

    /// <summary>One look (host loop, the timer's; the tests call it).</summary>
    internal void Look()
    {
        OwnerThread.Assert(_dispatcher, Owner);
        lock (_gate) LookUnderGate();
    }

    private void LookUnderGate()
    {
        if (_stopped)
        {
            _timer?.Stop(); // the host loop's own timer, stopped on its thread
            return;
        }
        double now = Now(), seconds = double.IsNaN(_lastLook) ? 0 : now - _lastLook;
        _lastLook = now;
        LogDevice();
        var mode = _display.ScreenBrightnessMode;
        var way = Way(mode, out string? cannot);
        if (mode != _mode || way != _way)
        {
            if (cannot == null) _logger.LogInformation("[Brightness] Screen brightness: {Mode}", Name(mode));
            else _logger.LogInformation("[Brightness] Screen brightness: {Mode}, as System on this device: {Why}", Name(mode), cannot);
            _mode = mode;
            _way = way;
            _given = -1;
            _follower.Reset();
            if (way == ScreenBrightnessMode.System)
                PutBack(cannot == null ? "System chosen" : "Not on this device");
        }
        bool active = false;
        switch (way)
        {
            case ScreenBrightnessMode.Fixed:
                active = true;
                if (_display.ScreenBrightness != _given)
                {
                    Give(_display.ScreenBrightness);
                    _logger.LogInformation("[Brightness] Fixed at {Percent} %", _given);
                }
                break;
            case ScreenBrightnessMode.FollowsLight:
                active = true;
                int percent = _follower.Step(_light.Lux, seconds, _display.ScreenBrightnessLow, _display.ScreenBrightnessHigh);
                if (percent >= 0 && percent != _given)
                {
                    Give(percent);
                    if (now - _loggedAt >= LogEverySeconds)
                    {
                        _loggedAt = now;
                        _logger.LogInformation("[Brightness] Light {Lux:0} lux: screen {Percent} %", _follower.SmoothedLux, percent);
                    }
                }
                break;
        }
        _view = new ScreenBrightnessView(_light.HasSensor, _light.CanSetBrightness, _light.SystemAutomatic, _light.Lux,
            _changed && _given >= 0 ? _given : _light.Brightness, active);
    }

    // The way this device can go by: the one saved, or System with why not.
    private ScreenBrightnessMode Way(ScreenBrightnessMode mode, out string? cannot)
    {
        cannot = null;
        if (mode == ScreenBrightnessMode.System) return mode;
        if (!_light.CanSetBrightness) cannot = "its brightness can't be set from AgOpenWeb";
        else if (mode == ScreenBrightnessMode.FollowsLight && !_light.HasSensor) cannot = "no light sensor";
        return cannot == null ? mode : ScreenBrightnessMode.System;
    }

    // The brightness asked of the device; the one from before kept the first time.
    private void Give(int percent)
    {
        if (!_changed)
        {
            _before = _light.Brightness;
            _changed = true;
        }
        _given = percent;
        _light.SetBrightness(percent);
    }

    // The brightness from before AgOpenWeb changed it, put back.
    private void PutBack(string why)
    {
        if (!_changed) return;
        _changed = false;
        _given = -1;
        if (_before < 0 || !_light.CanSetBrightness) return;
        _light.SetBrightness(_before);
        _logger.LogInformation("[Brightness] {Why}: the screen's {Percent} % from before put back", why, _before);
    }

    // What the device can do, logged when it is first known and when it changes (a sensor unplugged, Windows' own
    // automatic brightness switched).
    private void LogDevice()
    {
        var device = (_light.HasSensor, _light.CanSetBrightness, _light.SystemAutomatic);
        if (_device == device) return;
        _device = device;
        _logger.LogInformation(
            "[Brightness] This device: light sensor {Sensor}, brightness {CanSet}, the system's own automatic brightness {Auto}",
            device.HasSensor ? "yes" : "none", device.CanSetBrightness ? "can be set" : "can't be set from AgOpenWeb",
            device.SystemAutomatic switch { true => "on", false => "off", _ => "not known" });
    }

    private static string Name(ScreenBrightnessMode mode) => mode switch
    {
        ScreenBrightnessMode.Fixed => "Fixed",
        ScreenBrightnessMode.FollowsLight => "Follows Light",
        _ => "System",
    };
}
