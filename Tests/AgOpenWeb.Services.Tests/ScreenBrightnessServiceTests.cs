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
/// The screen's brightness (Screen &amp; Alerts › Screen Brightness; fork only; Renato, 28 Dec 2026): System changes
/// nothing, Fixed holds one level, Follows Light goes by the light sensor; the brightness from before is put back when
/// System is chosen again and when AgOpenWeb closes; a device that can't is never asked.
/// </summary>
[TestFixture]
public class ScreenBrightnessServiceTests
{
    /// <summary>A pretend device: a light sensor and a screen, what was asked of it kept.</summary>
    private sealed class FakeLight : IScreenLight
    {
        public bool HasSensor { get; set; } = true;
        public double Lux { get; set; } = 300;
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

    private ConfigurationStore _store = null!;
    private FakeLight _light = null!;
    private Lines _log = null!;
    private ManualUiTimer _timer = null!;
    private ScreenBrightnessService _service = null!;
    private double _now;

    [SetUp]
    public void SetUp()
    {
        _store = new ConfigurationStore();
        _light = new FakeLight();
        _log = new Lines();
        _timer = new ManualUiTimer();
        _now = 1000;
        _service = new ScreenBrightnessService(_store, _light, new OneTimer(_timer), new InlineUiDispatcher(), _log)
        {
            Now = () => _now,
        };
        _service.Start();
    }

    private sealed class OneTimer(ManualUiTimer timer) : IUiTimerFactory
    {
        public IUiTimer Create() => timer;
    }

    private void Look(double seconds = 0.5)
    {
        _now += seconds;
        _timer.Fire();
    }

    [Test]
    public void System_by_definition_changes_nothing()
    {
        Assert.That(_store.Display.ScreenBrightnessMode, Is.EqualTo(ScreenBrightnessMode.System));
        Assert.That(_light.Starts, Is.EqualTo(1));
        Assert.That(_timer.IsEnabled, Is.True);
        Assert.That(_timer.Interval, Is.EqualTo(TimeSpan.FromMilliseconds(ScreenBrightnessService.LookMs)));
        for (int i = 0; i < 10; i++) Look();
        Assert.That(_light.Asked, Is.Empty);
        Assert.That(_service.View, Is.EqualTo(new ScreenBrightnessView(true, true, false, 300, 55, false)));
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
        _store.Display.ScreenBrightness = 100;
        Look();
        Assert.That(_light.Asked, Is.EqualTo(new[] { 60, 100 }));
        Assert.That(_service.View.Active, Is.True);
        Assert.That(_service.View.Percent, Is.EqualTo(100));
        Assert.That(_log.All, Has.Some.EqualTo("[Brightness] Fixed at 100 %"));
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
    public void Follows_light_goes_by_the_sensor_between_its_two_levels()
    {
        _store.Display.ScreenBrightnessLow = 20;
        _store.Display.ScreenBrightnessHigh = 100;
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.FollowsLight;
        _light.Lux = 5;
        Look();
        Assert.That(_light.Asked, Is.EqualTo(new[] { 20 }), "at night: the darkest");
        _light.Lux = 20_000;
        for (int i = 0; i < 20; i++) Look();
        Assert.That(_light.Asked[^1], Is.EqualTo(100), "in the sun: the brightest within seconds");
        Assert.That(_light.Asked.Count, Is.LessThan(12), "in steps of a few percent, not every look");
        Assert.That(_service.View.Active, Is.True);
        Assert.That(_service.View.Lux, Is.EqualTo(20_000));
        Assert.That(_log.All.Count(l => l.StartsWith("[Brightness] Light ", StringComparison.Ordinal)), Is.EqualTo(1),
            "one line a minute at most");
        _service.Stop();
        Assert.That(_light.Asked[^1], Is.EqualTo(55), "the brightness from before put back");
    }

    [Test]
    public void With_no_light_sensor_follows_light_leaves_the_screen_as_it_is()
    {
        _light.HasSensor = false;
        _light.Lux = double.NaN;
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.FollowsLight;
        for (int i = 0; i < 5; i++) Look();
        Assert.That(_light.Asked, Is.Empty);
        Assert.That(_service.View.Active, Is.False);
        Assert.That(_service.View.HasSensor, Is.False);
        Assert.That(_log.All, Has.Some.EqualTo(
            "[Brightness] This device: light sensor none, brightness can be set, the system's own automatic brightness off"));
        Assert.That(_log.All, Has.Some.EqualTo(
            "[Brightness] Screen brightness: Follows Light, as System on this device: no light sensor"));
    }

    [Test]
    public void A_way_the_device_can_no_longer_do_works_as_System_and_comes_back_when_it_can()
    {
        // Renato, 29 Dec 2026: the setting only where it works, so a way hidden on the page never stays on.
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.FollowsLight;
        _light.Lux = 5;
        Look();
        Assert.That(_light.Asked, Is.EqualTo(new[] { 20 }), "the dark level");

        _light.HasSensor = false; // the sensor lost
        _light.Lux = double.NaN;
        Look();
        Assert.That(_light.Asked, Is.EqualTo(new[] { 20, 55 }), "the brightness from before put back");
        Assert.That(_service.View.Active, Is.False);
        Assert.That(_store.Display.ScreenBrightnessMode, Is.EqualTo(ScreenBrightnessMode.FollowsLight), "the way saved is kept");
        Assert.That(_log.All, Has.Some.EqualTo("[Brightness] Not on this device: the screen's 55 % from before put back"));
        for (int i = 0; i < 5; i++) Look();
        Assert.That(_light.Asked, Has.Count.EqualTo(2), "nothing more while it can't");

        _light.HasSensor = true; // found again
        _light.Lux = 5;
        Look();
        Assert.That(_light.Asked, Is.EqualTo(new[] { 20, 55, 20 }), "following the light again");
        Assert.That(_service.View.Active, Is.True);

        _light.CanSetBrightness = false; // a screen that can no longer be set: nothing asked, nothing to put back
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.Fixed;
        Look();
        Assert.That(_light.Asked, Has.Count.EqualTo(3));
        Assert.That(_service.View.Active, Is.False);
        Assert.That(_log.All[^1], Is.EqualTo(
            "[Brightness] Screen brightness: Fixed, as System on this device: its brightness can't be set from AgOpenWeb"));
    }

    [Test]
    public void A_screen_that_cannot_be_set_is_never_asked()
    {
        _light.CanSetBrightness = false;
        _light.Brightness = -1;
        _light.SystemAutomatic = null;
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.Fixed;
        Look();
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.FollowsLight;
        Look();
        _service.Stop();
        Assert.That(_light.Asked, Is.Empty);
        Assert.That(_service.View, Is.EqualTo(new ScreenBrightnessView(true, false, null, 300, -1, false)));
        Assert.That(_log.All, Has.Some.EqualTo(
            "[Brightness] This device: light sensor yes, brightness can't be set from AgOpenWeb, the system's own automatic brightness not known"));
    }

    [Test]
    public void A_way_changed_starts_the_light_afresh_and_the_device_is_logged_when_it_changes()
    {
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.FollowsLight;
        _light.Lux = 5000;
        Look();
        _store.Display.ScreenBrightness = 40;
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.Fixed;
        Look();
        _store.Display.ScreenBrightnessMode = ScreenBrightnessMode.FollowsLight;
        _light.Lux = 5;
        Look();
        Assert.That(_light.Asked, Is.EqualTo(new[] { 100, 40, 20 }), "the dark taken whole, not eased from the sun of before");

        _light.SystemAutomatic = true;
        Look();
        Assert.That(_log.All.Count(l => l.StartsWith("[Brightness] This device:", StringComparison.Ordinal)), Is.EqualTo(2));
        Assert.That(_service.View.SystemAutomatic, Is.True);
        Assert.That(_log.All, Has.Some.EqualTo("[Brightness] Screen brightness: Follows Light"));
    }
}
