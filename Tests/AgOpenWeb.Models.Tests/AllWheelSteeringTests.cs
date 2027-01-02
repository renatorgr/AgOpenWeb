// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using AgOpenWeb.Models.Configuration;

namespace AgOpenWeb.Models.Tests;

/// <summary>A self-propelled sprayer set to steer with all four wheels (fork only): the rear wheels turn as far as the
/// front ones the other way, so it turns about its middle on half the wheelbase. Any other machine, and a sprayer steering
/// with its front wheels, is measured as before.</summary>
[TestFixture]
public class AllWheelSteeringTests
{
    [Test]
    public void A_sprayer_steering_with_all_four_wheels_turns_about_its_middle_on_half_the_wheelbase()
    {
        var v = new VehicleConfig { Type = VehicleType.Sprayer, Wheelbase = 3.3, MaxSteerAngle = 25, AntennaPivot = 2.9, AllWheelSteering = true };
        Assert.Multiple(() =>
        {
            Assert.That(v.SteersAllWheels, Is.True);
            Assert.That(v.TurningWheelbase, Is.EqualTo(1.65).Within(1e-9));
            Assert.That(v.PivotAheadOfRearAxle, Is.EqualTo(1.65).Within(1e-9));
            Assert.That(v.AntennaAheadOfPivot, Is.EqualTo(1.25).Within(1e-9));
            Assert.That(v.MinTurningRadius, Is.EqualTo(1.65 / Math.Tan(25 * Math.PI / 180)).Within(1e-9));
            Assert.That(v.Wheelbase, Is.EqualTo(3.3), "the measure itself stays");
            Assert.That(v.AntennaPivot, Is.EqualTo(2.9));
        });
    }

    [TestCase(VehicleType.Sprayer, false)]
    [TestCase(VehicleType.Tractor, true)]
    [TestCase(VehicleType.Harvester, true)]
    [TestCase(VehicleType.FourWD, true)]
    public void Any_other_steering_is_measured_as_before(VehicleType type, bool set)
    {
        var v = new VehicleConfig { Type = type, Wheelbase = 3.3, MaxSteerAngle = 25, AntennaPivot = 2.9, AllWheelSteering = set };
        Assert.Multiple(() =>
        {
            Assert.That(v.SteersAllWheels, Is.False);
            Assert.That(v.TurningWheelbase, Is.EqualTo(3.3));
            Assert.That(v.PivotAheadOfRearAxle, Is.Zero);
            Assert.That(v.AntennaAheadOfPivot, Is.EqualTo(2.9));
            Assert.That(v.MinTurningRadius, Is.EqualTo(3.3 / Math.Tan(25 * Math.PI / 180)).Within(1e-9));
        });
    }

    [Test]
    public void It_is_off_by_definition_and_a_change_says_the_turning_radius_changed_too()
    {
        var v = new VehicleConfig { Type = VehicleType.Sprayer };
        Assert.That(v.AllWheelSteering, Is.False);
        var said = new List<string?>();
        v.PropertyChanged += (_, e) => said.Add(e.PropertyName);
        v.AllWheelSteering = true;
        Assert.That(said, Is.SupersetOf(new[] { nameof(VehicleConfig.AllWheelSteering), nameof(VehicleConfig.MinTurningRadius) }));
        said.Clear();
        v.Type = VehicleType.Tractor;
        Assert.That(said, Does.Contain(nameof(VehicleConfig.MinTurningRadius)), "another machine turns on its whole wheelbase");
    }
}
