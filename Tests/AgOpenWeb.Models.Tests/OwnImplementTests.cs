// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Tool;

namespace AgOpenWeb.Models.Tests;

/// <summary>The implement a self-propelled machine carries by definition (<see cref="OwnImplement"/>, fork only): a
/// combine shows its header and a self-propelled sprayer its boom as soon as the machine is chosen, and what the operator
/// picks afterwards stays.</summary>
[TestFixture]
public class OwnImplementTests
{
    [Test]
    public void A_combine_gets_a_front_tool_drawn_as_the_grain_header()
    {
        var store = Tractor("trailing", ToolPicture.SeedDrill);
        OwnImplement.ChooseVehicle(store, VehicleType.Harvester);
        Assert.That(store.Vehicle.Type, Is.EqualTo(VehicleType.Harvester));
        Assert.That(store.Tool.IsToolFrontFixed, Is.True);
        Assert.That(store.Tool.Picture, Is.EqualTo(ToolPicture.GrainHeader));
    }

    [Test]
    public void A_maize_header_stays_a_maize_header()
    {
        var store = Tractor("front", ToolPicture.MaizeHeader);
        OwnImplement.ChooseVehicle(store, VehicleType.Harvester);
        Assert.That(store.Tool.Picture, Is.EqualTo(ToolPicture.MaizeHeader));
    }

    [Test]
    public void A_sprayer_gets_its_boom_on_a_rear_tool()
    {
        var store = Tractor("rear", ToolPicture.MountedSprayer);
        OwnImplement.ChooseVehicle(store, VehicleType.Sprayer);
        Assert.That(store.Vehicle.Type, Is.EqualTo(VehicleType.Sprayer));
        Assert.That(store.Tool.IsToolRearFixed, Is.True);
        Assert.That(store.Tool.Picture, Is.EqualTo(ToolPicture.SprayerBoom));
    }

    [TestCase("trailing", ToolPicture.SeedDrill)]
    [TestCase("front", ToolPicture.FrontSprayer)]
    public void A_sprayers_tool_of_another_type_is_left_alone(string type, ToolPicture picture)
    {
        var store = Tractor(type, picture);
        OwnImplement.ChooseVehicle(store, VehicleType.Sprayer);
        Assert.That(store.Tool.IsToolRearFixed, Is.False);
        Assert.That(store.Tool.Picture, Is.EqualTo(picture));
    }

    [TestCase(VehicleType.Harvester)]
    [TestCase(VehicleType.Sprayer)]
    public void The_same_machine_chosen_again_keeps_Sections_only(VehicleType type)
    {
        var store = Tractor("rear", ToolPicture.None);
        OwnImplement.ChooseVehicle(store, type);
        store.Tool.Picture = ToolPicture.None; // the operator's choice
        OwnImplement.ChooseVehicle(store, type);
        Assert.That(store.Tool.Picture, Is.EqualTo(ToolPicture.None));
    }

    [TestCase(VehicleType.Tractor)]
    [TestCase(VehicleType.FourWD)]
    public void Any_other_vehicle_leaves_the_tool_as_it_is(VehicleType type)
    {
        var store = Tractor("rear", ToolPicture.Roller);
        store.Vehicle.Type = VehicleType.Sprayer;
        OwnImplement.ChooseVehicle(store, type);
        Assert.That(store.Vehicle.Type, Is.EqualTo(type));
        Assert.That(store.Tool.IsToolRearFixed, Is.True);
        Assert.That(store.Tool.Picture, Is.EqualTo(ToolPicture.Roller));
    }

    [Test]
    public void A_sprayers_boom_is_coupled_to_the_chassis_until_another_machine_is_chosen()
    {
        var store = Tractor("rear", ToolPicture.None);
        store.Vehicle.HitchType = 1;
        OwnImplement.ChooseVehicle(store, VehicleType.Sprayer);
        Assert.That((store.Vehicle.HitchType, store.Tool.HitchType), Is.EqualTo((OwnImplement.ChassisMounted, OwnImplement.ChassisMounted)));

        OwnImplement.ChooseVehicle(store, VehicleType.Tractor);
        Assert.That((store.Vehicle.HitchType, store.Tool.HitchType), Is.EqualTo((0, 0)), "the sprayer's coupling is not the tractor's");
    }

    [Test]
    public void Steering_with_all_four_wheels_is_forgotten_when_another_machine_is_chosen()
    {
        var store = Tractor("rear", ToolPicture.None);
        OwnImplement.ChooseVehicle(store, VehicleType.Sprayer);
        store.Vehicle.AllWheelSteering = true;
        OwnImplement.ChooseVehicle(store, VehicleType.Sprayer);
        Assert.That(store.Vehicle.SteersAllWheels, Is.True, "the same machine chosen again keeps it");

        OwnImplement.ChooseVehicle(store, VehicleType.Tractor);
        OwnImplement.ChooseVehicle(store, VehicleType.Sprayer);
        Assert.That(store.Vehicle.SteersAllWheels, Is.False, "a sprayer starts with its front wheels steering");
    }

    [TestCase(ToolPicture.GrainHeader)]
    [TestCase(ToolPicture.MaizeHeader)]
    public void A_sprayer_chosen_after_a_combine_has_its_boom_behind_not_the_header(ToolPicture header)
    {
        var store = Tractor("front", header);
        OwnImplement.ChooseVehicle(store, VehicleType.Harvester);
        OwnImplement.ChooseVehicle(store, VehicleType.Sprayer);
        Assert.That(store.Tool.IsToolRearFixed, Is.True);
        Assert.That(store.Tool.Picture, Is.EqualTo(ToolPicture.SprayerBoom));
        Assert.That(store.Vehicle.HitchType, Is.EqualTo(OwnImplement.ChassisMounted));
    }

    [Test]
    public void A_sprayer_with_a_trailed_tool_keeps_the_coupling_chosen()
    {
        var store = Tractor("trailing", ToolPicture.None);
        store.Vehicle.HitchType = store.Tool.HitchType = 1;
        OwnImplement.ChooseVehicle(store, VehicleType.Sprayer);
        Assert.That((store.Vehicle.HitchType, store.Tool.HitchType), Is.EqualTo((1, 1)));
    }

    [Test]
    public void The_booms_one_measure_is_where_the_nozzles_work()
    {
        var store = Tractor("rear", ToolPicture.None);
        store.Vehicle.ThreePointHitchLength = 1.2;
        store.Tool.WorkingPointFromHitch = 0.7;
        Assert.That(OwnImplement.BoomBehindAxle(store), Is.EqualTo(1.9).Within(1e-9));
        Assert.That(RigGeometry.AttachX(store.Vehicle, store.Tool), Is.EqualTo(-1.9).Within(1e-9));

        OwnImplement.SetBoomBehindAxle(store, 2.4);
        Assert.That(OwnImplement.BoomBehindAxle(store), Is.EqualTo(2.4).Within(1e-9));
        Assert.That(RigGeometry.AttachX(store.Vehicle, store.Tool), Is.EqualTo(-2.4).Within(1e-9));
    }

    private static ConfigurationStore Tractor(string toolType, ToolPicture picture)
    {
        var store = new ConfigurationStore();
        store.Vehicle.Type = VehicleType.Tractor;
        store.Tool.SetToolType(toolType);
        store.Tool.Picture = picture;
        return store;
    }
}
