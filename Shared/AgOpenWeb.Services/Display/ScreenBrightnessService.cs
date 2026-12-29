// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Display;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Display;

/// <summary>
/// The screen's brightness (Screen &amp; Alerts › Screen Brightness, #731), as AgOpenGPS's brightness setting and its − and +
/// buttons. Two ways (<see cref="DisplayConfig.ScreenBrightnessMode"/>):
/// <list type="bullet">
/// <item><b>System</b> (by definition): nothing is changed, as always.</item>
/// <item><b>Fixed</b>: the brightness set here (<see cref="DisplayConfig.ScreenBrightness"/>); set again only when it is
/// changed here, so the system's own slider still moves it in between.</item>
/// </list>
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
    /// <summary>The time between two looks, ms (2 Hz): a tap on − or + shows on the screen within it.</summary>
    public const int LookMs = 500;

    private const string Owner = "The screen's brightness";

    private readonly DisplayConfig _display;
    private readonly IScreenLight _light;
    private readonly IUiTimerFactory _timers;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<ScreenBrightnessService> _logger;
    private readonly object _gate = new();
    private IUiTimer? _timer;
    private volatile ScreenBrightnessView _view = ScreenBrightnessView.None;

    private bool _started, _stopped;
    private ScreenBrightnessMode _mode = ScreenBrightnessMode.System;
    private int _given = -1;          // the brightness asked last, percent; -1 none since the way was chosen
    private int _before = -1;         // the screen's brightness before AgOpenWeb first changed it; -1 not known
    private bool _changed;            // AgOpenWeb changed it since it was last put back
    private (bool CanSet, bool? Auto)? _device; // what the device can do, as last logged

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
        _light.Stop(); // idempotent, and nothing to stop when it was never started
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
        LogDevice();
        var mode = _display.ScreenBrightnessMode;
        if (mode != _mode)
        {
            _logger.LogInformation("[Brightness] Screen brightness: {Mode}", mode == ScreenBrightnessMode.Fixed ? "Fixed" : "System");
            _mode = mode;
            _given = -1;
            if (mode == ScreenBrightnessMode.System) PutBack("System chosen");
        }
        bool active = mode == ScreenBrightnessMode.Fixed && _light.CanSetBrightness;
        if (active && _display.ScreenBrightness != _given)
        {
            Give(_display.ScreenBrightness);
            _logger.LogInformation("[Brightness] Fixed at {Percent} %", _given);
        }
        _view = new ScreenBrightnessView(_light.CanSetBrightness, _light.SystemAutomatic,
            _changed && _given >= 0 ? _given : _light.Brightness, active);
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

    // What the device can do, logged when it is first known and when it changes (Windows' own automatic brightness
    // switched, the built-in screen gone).
    private void LogDevice()
    {
        var device = (_light.CanSetBrightness, _light.SystemAutomatic);
        if (_device == device) return;
        _device = device;
        _logger.LogInformation(
            "[Brightness] This device: brightness {CanSet}, the system's own automatic brightness {Auto}",
            device.CanSetBrightness ? "can be set" : "can't be set from AgOpenWeb",
            device.SystemAutomatic switch { true => "on", false => "off", _ => "not known" });
    }
}
