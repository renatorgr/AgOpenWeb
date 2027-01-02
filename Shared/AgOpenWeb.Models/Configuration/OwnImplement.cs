// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

namespace AgOpenWeb.Models.Configuration;

/// <summary>
/// The implement a self-propelled machine carries by definition (fork only). A combine works with its header and a
/// self-propelled sprayer with its boom, so choosing the machine puts that picture on the map at once, where it showed
/// the section bars until one was picked on the tool's page.
/// </summary>
public static class OwnImplement
{
    /// <summary>
    /// The ISO 11783 coupling type of an implement mounted on a self-propelled machine's chassis, as the coupling lists
    /// have it. Only the field's ISOXML job file reads it.
    /// </summary>
    public const int ChassisMounted = 9;

    /// <summary>The setting's key on a screen: no property of its own, but the two the boom's place is made of.</summary>
    public const string BoomBehindAxleKey = "vehicle.boomBehindAxle";

    /// <summary>
    /// How far behind the rear axle a self-propelled sprayer's nozzles are (m). Its boom has no linkage, so the operator
    /// measures one distance, where a tractor has the rear 3-point hitch and the tool's working point from it
    /// (<see cref="Tool.RigGeometry"/> reads the two added up).
    /// </summary>
    public static double BoomBehindAxle(ConfigurationStore store) =>
        Math.Abs(store.Vehicle.ThreePointHitchLength) + store.Tool.WorkingPointFromHitch;

    /// <summary>Puts the whole distance in the vehicle's measure and none in the tool's. Host loop.</summary>
    public static void SetBoomBehindAxle(ConfigurationStore store, double metres)
    {
        store.Vehicle.ThreePointHitchLength = metres;
        if (store.Vehicle.ThreePointHitchLength == metres) store.Tool.WorkingPointFromHitch = 0;
    }

    /// <summary>
    /// Takes the vehicle type chosen (<c>vehicle.type</c>, the steer wizard's Vehicle Type step, a combine loaded with a
    /// tool that is not its header) and gives the machine its implement. A combine takes only a front implement
    /// (AgOpenGPS's ConfigTool, #111), drawn as the grain header unless it is the maize one. A sprayer's tool keeps its
    /// type, but for the header of the combine chosen before, which makes way for the boom behind; a rear one is drawn as
    /// its boom and coupled to the chassis (the coupling type is then not asked). Every other vehicle's tool is left as it
    /// is. A picture chosen afterwards is kept, the same type chosen again too. Host loop: it changes the settings in use.
    /// </summary>
    public static void ChooseVehicle(ConfigurationStore store, VehicleType type)
    {
        var tool = store.Tool;
        var before = store.Vehicle.Type;
        store.Vehicle.Type = type;
        var another = store.Vehicle.Type != before; // a type that is none of them is refused, and the one before kept
        if (another && before == VehicleType.Sprayer)
        {
            // The sprayer's coupling is not the next machine's: unknown, as by definition.
            if (store.Vehicle.HitchType == ChassisMounted) store.Vehicle.HitchType = 0;
            if (tool.HitchType == ChassisMounted) tool.HitchType = 0;
            // Nor its steering with all four wheels: kept, it came back unseen with the next sprayer chosen.
            store.Vehicle.AllWheelSteering = false;
        }
        if (another && store.Vehicle.Type == VehicleType.Sprayer && tool.Picture is (ToolPicture.GrainHeader or ToolPicture.MaizeHeader))
            tool.SetToolType("rear");
        switch (store.Vehicle.Type)
        {
            case VehicleType.Harvester when another || !tool.IsToolFrontFixed:
                if (!tool.IsToolFrontFixed) tool.SetToolType("front");
                if (tool.Picture is not (ToolPicture.GrainHeader or ToolPicture.MaizeHeader))
                    tool.Picture = ToolPicture.GrainHeader;
                break;
            case VehicleType.Sprayer when another && tool.IsToolRearFixed:
                tool.Picture = ToolPicture.SprayerBoom;
                store.Vehicle.HitchType = tool.HitchType = ChassisMounted;
                break;
        }
    }
}
