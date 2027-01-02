// AgOpenWeb
// Copyright (C) 2024-2025 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

namespace AgOpenWeb.Models;

/// <summary>
/// Vehicle types supported by the guidance system
/// </summary>
public enum VehicleType
{
    Tractor = 0,
    Harvester = 1,
    FourWD = 2,

    /// <summary>A self-propelled sprayer (fork only): the cab at the front, the tank behind it, the boom at the back.
    /// Steered as a tractor: the front wheels steer and the pivot is the rear axle. One that steers all four wheels
    /// is driven with its rear axle straight while AutoSteer is on.</summary>
    Sprayer = 3
}

/// <summary>
/// Steering algorithm selection
/// </summary>
public enum SteeringAlgorithm
{
    PurePursuit,
    Stanley
}
