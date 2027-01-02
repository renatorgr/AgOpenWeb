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
    /// Takes the vehicle type chosen (<c>vehicle.type</c>, the steer wizard's Vehicle Type step, a combine loaded with a
    /// tool that is not its header) and gives the machine its implement. A combine takes only a front implement
    /// (AgOpenGPS's ConfigTool, #111), drawn as the grain header unless it is the maize one. A sprayer's tool keeps its
    /// type, and a rear one is drawn as its boom. Every other vehicle's tool is left as it is. A picture chosen afterwards
    /// is kept, the same type chosen again too. Host loop: it changes the settings in use.
    /// </summary>
    public static void ChooseVehicle(ConfigurationStore store, VehicleType type)
    {
        var tool = store.Tool;
        var before = store.Vehicle.Type;
        store.Vehicle.Type = type;
        var another = store.Vehicle.Type != before; // a type that is none of them is refused, and the one before kept
        switch (store.Vehicle.Type)
        {
            case VehicleType.Harvester when another || !tool.IsToolFrontFixed:
                if (!tool.IsToolFrontFixed) tool.SetToolType("front");
                if (tool.Picture is not (ToolPicture.GrainHeader or ToolPicture.MaizeHeader))
                    tool.Picture = ToolPicture.GrainHeader;
                break;
            case VehicleType.Sprayer when another && tool.IsToolRearFixed:
                tool.Picture = ToolPicture.SprayerBoom;
                break;
        }
    }
}
