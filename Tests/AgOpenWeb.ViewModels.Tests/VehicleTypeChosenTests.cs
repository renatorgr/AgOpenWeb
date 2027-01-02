// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.ViewModels.Wizards.SteerWizard;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>A self-propelled sprayer chosen on the Vehicle page (<c>config.set|vehicle.type:3</c>) or in the steer wizard's
/// Vehicle Type step (fork only): the vehicle is kept and its boom is on the map at once, by the one rule both use
/// (<see cref="OwnImplement"/>).</summary>
[TestFixture]
public class VehicleTypeChosenTests
{
    [TestCase("3", VehicleType.Sprayer, ToolPicture.SprayerBoom, null)]
    [TestCase("1", VehicleType.Harvester, ToolPicture.GrainHeader, "Implement set to front: a combine takes only a front implement")]
    [TestCase("0", VehicleType.Tractor, ToolPicture.None, null)]
    public void The_Vehicle_page(string sent, VehicleType type, ToolPicture picture, string? told)
    {
        var store = Store();
        Assert.That(RemoteServerWiring.ApplyCheckedConfigSet(store, Substitute.For<IConfigurationService>(), "vehicle.type", sent),
            Is.EqualTo(told));
        Assert.That((store.Vehicle.Type, store.Tool.Picture), Is.EqualTo((type, picture)));
    }

    [Test]
    public void The_steer_wizards_step()
    {
        var store = Store();
        var cfg = Substitute.For<IConfigurationService>();
        cfg.Store.Returns(store);
        var step = new VehicleTypeStepViewModel(cfg);
        step.IsActive = true;
        step.SelectSprayer();
        Assert.That(step.IsSprayerSelected, Is.True);
        Assert.That(store.Vehicle.Type, Is.EqualTo(VehicleType.FourWD), "kept as the step is left");
        step.IsActive = false;
        Assert.That((store.Vehicle.Type, store.Tool.Picture), Is.EqualTo((VehicleType.Sprayer, ToolPicture.SprayerBoom)));
    }

    private static ConfigurationStore Store()
    {
        var store = new ConfigurationStore();
        store.Vehicle.Type = VehicleType.FourWD;
        store.Tool.SetToolType("rear");
        store.Tool.Picture = ToolPicture.None;
        return store;
    }
}
