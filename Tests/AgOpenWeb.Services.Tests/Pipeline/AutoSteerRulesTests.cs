// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Pipeline;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// The rules that take AutoSteer off by speed and by the fix, and the out of bounds told to the module: each setting, its
/// limit and its wait (the mutation run of 1 Jan 2027 found the minimum speed's wait and its message held by no test).
/// </summary>
[TestFixture]
public class AutoSteerRulesTests
{
    private ConfigurationStore _store = null!;
    private IAudioService _audio = null!;
    private AutoSteerRules _rules = null!;
    private long _now;

    [SetUp]
    public void SetUp()
    {
        _store = new ConfigurationStore();
        _audio = Substitute.For<IAudioService>();
        _now = 1_000_000;
        _rules = new AutoSteerRules(_store, _audio) { NowMs = () => _now };
    }

    [Test]
    public void Under_the_minimum_speed_for_eight_seconds_AutoSteer_goes_off()
    {
        (_store.AutoSteer.MinSteerSpeed, _store.AutoSteer.MaxSteerSpeed) = (2, 0);
        string? After(double seconds, double kmh) { _now += (long)(seconds * 1000); return _rules.CheckSteerSpeedLimits(kmh); }

        Assert.That(After(0, 1), Is.Null, "engaged standing: time to pull away");
        Assert.That(After(7.9, 1), Is.Null);
        Assert.That(After(0.1, 1), Does.Contain("below minimum steering speed (2 km/h)"));
        Assert.That(After(0.1, 1), Is.Null, "told once, the wait from the start again");

        Assert.That(After(7, 2), Is.Null, "at the limit is not under it");
        Assert.That(After(7.9, 1), Is.Null, "the wait began again");
        _rules.NotSteering();
        Assert.That(After(7.9, 1), Is.Null, "and with AutoSteer off");
        Assert.That(After(8, 1), Is.Not.Null);
    }

    [Test]
    public void Over_the_maximum_speed_AutoSteer_goes_off_at_once()
    {
        (_store.AutoSteer.MinSteerSpeed, _store.AutoSteer.MaxSteerSpeed) = (0, 15);
        Assert.Multiple(() =>
        {
            Assert.That(_rules.CheckSteerSpeedLimits(15), Is.Null);
            Assert.That(_rules.CheckSteerSpeedLimits(15.1), Does.Contain("above maximum steering speed (15 km/h)"));
        });
        _store.IsMetric = false;
        Assert.That(_rules.CheckSteerSpeedLimits(15.1), Does.Contain("(9.3 mph)"));
        _store.AutoSteer.MaxSteerSpeed = 0;
        Assert.That(_rules.CheckSteerSpeedLimits(60), Is.Null, "0 is no limit");
    }

    [TestCase(false, 1, false, false)]
    [TestCase(true, 0, true, false)]
    [TestCase(true, 1, true, true)]
    public void RTK_lost_sounds_and_stops_as_set(bool alarm, int action, bool sounds, bool stops)
    {
        (_store.Connections.RtkLostAlarm, _store.Connections.RtkLostAction) = (alarm, action);
        Assert.That(new[] { 1, 5, 4, 4 }.Select(_rules.CheckRtkQualityChange), Has.All.False, "coming to RTK fixed");
        _audio.ClearReceivedCalls();

        Assert.That(_rules.CheckRtkQualityChange(5), Is.EqualTo(stops), "float is lost too");
        _audio.Received(sounds ? 1 : 0).Play(SoundEffect.RtkLost);
        Assert.That(_rules.CheckRtkQualityChange(1), Is.False, "once");
        Assert.That(_rules.CheckRtkQualityChange(4), Is.False);
        _audio.Received(sounds ? 1 : 0).Play(SoundEffect.RtkLost);
    }

    private static BoundaryPolygon Box(double west, double south, double east, double north)
    {
        var p = new BoundaryPolygon { Points = new[] { (west, south), (east, south), (east, north), (west, north) }.Select(c => new BoundaryPoint(c.Item1, c.Item2, 0)).ToList() };
        p.UpdateBounds();
        return p;
    }

    [Test]
    public void Out_of_bounds_is_outside_the_field_or_in_a_hole_of_it()
    {
        var field = new Boundary { OuterBoundary = Box(-100, -100, 100, 100) };
        field.InnerBoundaries.Add(Box(20, 20, 40, 40));
        var turnLine = new List<Vec3> { new(-90, -90, 0), new(90, -90, 0), new(90, 90, 0), new(-90, 90, 0) };
        bool Out(double e, double n, bool uTurns = false, bool turning = false, Boundary? b = null) =>
            _rules.UpdateOutOfBounds(b ?? field, turnLine, uTurns, turning, e, n);
        Assert.Multiple(() =>
        {
            Assert.That(Out(500, 0, b: new Boundary()), Is.False, "no boundary");
            Assert.That(Out(0, 0), Is.False);
            Assert.That(Out(101, 0), Is.True);
            Assert.That(_rules.IsOutOfBounds, Is.True);
            Assert.That(Out(30, 30), Is.True, "in a hole");
            Assert.That(Out(30, 30, uTurns: true), Is.True, "with U-turns on too");
            Assert.That(Out(0, 0, uTurns: true), Is.False);
            Assert.That(Out(101, 0, uTurns: true, turning: true), Is.False, "a turn keeps the last answer");
            Assert.That(Out(101, 0, uTurns: true), Is.True);
            Assert.That(Out(95, 0, uTurns: true, turning: true), Is.True, "a turn keeps the last answer");
            Assert.That(Out(95, 0, uTurns: true), Is.False, "between the turn line and the fence");
        });
    }
}
