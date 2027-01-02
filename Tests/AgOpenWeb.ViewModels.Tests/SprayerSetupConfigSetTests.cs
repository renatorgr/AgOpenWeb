// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Configuration;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>A self-propelled sprayer's own settings sent by a screen (fork only): the boom behind the rear axle, which is
/// kept in the rear hitch and the tool's working point, and the tank's colour. What is out of range is refused by the
/// name the page gives it, and the values kept stay.</summary>
[TestFixture]
public class SprayerSetupConfigSetTests
{
    [Test]
    public void The_booms_measure_replaces_both_numbers_it_was_made_of()
    {
        var store = Sprayer();
        Assert.That(Set(store, "vehicle.boomBehindAxle", "2.35"), Is.Null);
        Assert.That(store.Vehicle.ThreePointHitchLength, Is.EqualTo(2.35).Within(1e-9));
        Assert.That(store.Tool.WorkingPointFromHitch, Is.Zero);
    }

    [TestCase("-1")]
    [TestCase("25")]
    [TestCase("NaN")]
    public void A_measure_out_of_range_is_refused_by_its_own_name_and_the_boom_stays(string sent)
    {
        var store = Sprayer();
        Assert.That(Set(store, "vehicle.boomBehindAxle", sent), Does.Contain("Boom behind the rear axle"));
        Assert.That(OwnImplement.BoomBehindAxle(store), Is.EqualTo(1.9).Within(1e-9));
    }

    [Test]
    public void What_is_no_number_changes_nothing()
    {
        var store = Sprayer();
        Set(store, "vehicle.boomBehindAxle", "far");
        Assert.That(OwnImplement.BoomBehindAxle(store), Is.EqualTo(1.9).Within(1e-9));
    }

    [Test]
    public void The_tanks_colour_is_taken_as_hex()
    {
        var store = Sprayer();
        Assert.That(store.Vehicle.TankColor, Is.EqualTo(VehicleConfig.DefaultTankColor));
        Assert.That(Set(store, "vehicle.tankColor", "2d7a32"), Is.Null);
        Assert.That(store.Vehicle.TankColor, Is.EqualTo(0x2D7A32u));
    }

    [Test]
    public void The_wheels_it_steers_with_are_taken_from_the_page()
    {
        var store = Sprayer();
        store.Vehicle.Type = AgOpenWeb.Models.VehicleType.Sprayer;
        Assert.That(Set(store, "vehicle.allWheelSteering", "1"), Is.Null);
        Assert.That(store.Vehicle.SteersAllWheels, Is.True);
        Assert.That(Set(store, "vehicle.allWheelSteering", "0"), Is.Null);
        Assert.That(store.Vehicle.SteersAllWheels, Is.False);
    }

    private static string? Set(ConfigurationStore store, string key, string value) =>
        RemoteServerWiring.ApplyCheckedConfigSet(store, Substitute.For<IConfigurationService>(), key, value);

    private static ConfigurationStore Sprayer()
    {
        var store = new ConfigurationStore();
        store.Tool.SetToolType("rear");
        store.Vehicle.ThreePointHitchLength = 1.2;
        store.Tool.WorkingPointFromHitch = 0.7;
        return store;
    }
}
