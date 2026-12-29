// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Display;
using AgOpenWeb.Services.Display;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The screen's brightness (Screen &amp; Alerts › Screen Brightness, #731), as AgOpenGPS's brightness setting and its − and +
/// buttons: System changes nothing, Fixed holds the level set here; the brightness from before is put back when System is
/// chosen again and when AgOpenWeb closes, as AgOpenGPS does at its exit; a screen that can't be set is never asked.
/// </summary>
[TestFixture]
public class ScreenBrightnessServiceTests
{
    /// <summary>A pretend screen, what was asked of it kept.</summary>
    private sealed class FakeLight : IScreenLight
    {
        public bool CanSetBrightness { get; set; } = true;
        public int Brightness { get; set; } = 55;
        public bool? SystemAutomatic { get; set; } = false;
        public List<int> Asked { get; } = new();
        public int Starts, Stops;
        public void SetBrightness(int percent)
        {
            if (!CanSetBrightness) return;
            Asked.Add(percent);
            Brightness = percent;
        }
        public void Start() => Starts++;
        public void Stop() => Stops++;
    }

    private sealed class Lines : ILogger<ScreenBrightnessService>
    {
        public List<string> All { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => All.Add(formatter(state, exception));
    }

    private sealed class OneTimer(ManualUiTimer timer) : IUiTimerFactory
    {
        public IUiTimer Create() => timer;
    }

    private ConfigurationStore _store = null!;
    private FakeLight _light = null!;
    private Lines _log = null!;
    private ManualUiTimer _timer = null!;
    private ScreenBrightnessService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _store = new ConfigurationStore();
        _light = new FakeLight();
        _log = new Lines();
        _timer = new ManualUiTimer();
        _service = new ScreenBrightnessService(_store, _light, new OneTimer(_timer), new InlineUiDispatcher(), _log);
        _service.Start();
    }

    private void Look() => _timer.Fire();

    [Test]
    public void System_by_definition_changes_nothing()
    {
        Assert.That(_store.Display.ScreenBrightnessMode, Is.EqualTo(ScreenBrightnessMode.System));
        Assert.That(_store.Display.ScreenBrightness, Is.EqualTo(DisplayConfig.DefaultScreenBrightness));
        Assert.That(_light.Starts, Is.EqualTo(1));
        Assert.That(_timer.IsEnabled, Is.True);
        Assert.That(_timer.Interval, Is.EqualTo(TimeSpan.FromMilliseconds(ScreenBrightnessService.LookMs)));
        for (int i = 0; i < 10; i++) Look();
        Assert.That(_light.Asked, Is.Empty);
        Assert.That(_service.View, Is.EqualTo(new ScreenBrightnessView(true, false, 55, false)));
        _service.Stop();
        Assert.That(_light.Asked, Is.Empty, "nothing to put back");
        Assert.That(_light.Stops, Is.EqualTo(1));
    }

    [Test]
    public void Fixed_sets_the_level_once_and_again_only_when_it_is_changed_here()
    {
        _store.Display.ScreenBrightness = 60;
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.Fixed;
        Look();
        Assert.That(_light.Asked, Is.EqualTo(new[] { 60 }));
        _light.Brightness = 35; // the system's own slider moved it
        Look();
        Look();
        Assert.That(_light.Asked, Is.EqualTo(new[] { 60 }), "not set again over the system's own slider");
        _store.Display.ScreenBrightness = 70; // + pressed
        Look();
        Assert.That(_light.Asked, Is.EqualTo(new[] { 60, 70 }));
        Assert.That(_service.View, Is.EqualTo(new ScreenBrightnessView(true, false, 70, true)));
        Assert.That(_log.All, Has.Some.EqualTo("[Brightness] Screen brightness: Fixed"));
        Assert.That(_log.All, Has.Some.EqualTo("[Brightness] Fixed at 70 %"));
    }

    [Test]
    public void System_chosen_again_and_AgOpenWeb_closed_put_back_the_brightness_from_before()
    {
        _store.Display.ScreenBrightness = 80;
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.Fixed;
        Look();
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.System;
        Look();
        Assert.That(_light.Asked, Is.EqualTo(new[] { 80, 55 }), "the screen's 55 % from before");
        Assert.That(_log.All, Has.Some.EqualTo("[Brightness] System chosen: the screen's 55 % from before put back"));
        Assert.That(_service.View.Active, Is.False);

        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.Fixed;
        Look();
        _service.Stop();
        Assert.That(_light.Asked, Is.EqualTo(new[] { 80, 55, 80, 55 }));
        Assert.That(_log.All, Has.Some.EqualTo("[Brightness] AgOpenWeb closed: the screen's 55 % from before put back"));
        Assert.That(_light.Stops, Is.EqualTo(1));

        Look();
        Assert.That(_timer.IsEnabled, Is.False, "a look after the stop stops its timer and sets nothing");
        Assert.That(_light.Asked, Has.Count.EqualTo(4));
        _service.Stop();
        Assert.That(_light.Stops, Is.EqualTo(1), "once");
    }

    [Test]
    public void A_screen_that_cannot_be_set_is_never_asked()
    {
        _light.CanSetBrightness = false;
        _light.Brightness = -1;
        _light.SystemAutomatic = null;
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.Fixed;
        Look();
        _store.Display.ScreenBrightness = 30;
        Look();
        _service.Stop();
        Assert.That(_light.Asked, Is.Empty);
        Assert.That(_service.View, Is.EqualTo(new ScreenBrightnessView(false, null, -1, false)));
        Assert.That(_log.All, Has.Some.EqualTo(
            "[Brightness] This device: brightness can't be set from AgOpenWeb, the system's own automatic brightness not known"));
    }

    [Test]
    public void The_device_is_logged_when_it_is_first_known_and_when_it_changes()
    {
        Look();
        Look();
        _light.SystemAutomatic = true;
        Look();
        Look();
        var device = _log.All.Where(l => l.StartsWith("[Brightness] This device:", StringComparison.Ordinal)).ToList();
        Assert.That(device, Is.EqualTo(new[]
        {
            "[Brightness] This device: brightness can be set, the system's own automatic brightness off",
            "[Brightness] This device: brightness can be set, the system's own automatic brightness on",
        }));
        Assert.That(_service.View.SystemAutomatic, Is.True);
    }

    [Test]
    public void A_stop_before_the_start_stops_the_device_and_sets_nothing()
    {
        var light = new FakeLight();
        var service = new ScreenBrightnessService(_store, light, new OneTimer(new ManualUiTimer()), new InlineUiDispatcher(), _log);
        service.Stop();
        service.Start();
        Assert.That((light.Starts, light.Stops, light.Asked.Count), Is.EqualTo((0, 1, 0)), "not started after its stop");
    }
}
