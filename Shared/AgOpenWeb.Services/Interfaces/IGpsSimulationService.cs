// AgOpenWeb
// Copyright (C) 2024-2025 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using AgOpenWeb.Models;
using AgOpenWeb.Models.GPS;

namespace AgOpenWeb.Services.Interfaces
{
    /// <summary>
    /// Event args for GPS simulation updates
    /// </summary>
    public class GpsSimulationEventArgs : EventArgs
    {
        public SimulatedGpsData Data { get; }

        public GpsSimulationEventArgs(SimulatedGpsData data)
        {
            Data = data;
        }
    }

    /// <summary>
    /// Service for simulating GPS position updates without real GPS hardware.
    /// Useful for testing and development.
    /// </summary>
    public interface IGpsSimulationService
    {
        /// <summary>
        /// Raised when simulated GPS data is updated
        /// </summary>
        event EventHandler<GpsSimulationEventArgs>? GpsDataUpdated;

        /// <summary>
        /// Current simulated WGS84 position
        /// </summary>
        Wgs84 CurrentPosition { get; }

        /// <summary>
        /// Current simulated heading in radians
        /// </summary>
        double HeadingRadians { get; }

        /// <summary>
        /// Current step distance (meters per tick)
        /// </summary>
        double StepDistance { get; set; }

        /// <summary>
        /// Current steer angle input (degrees)
        /// </summary>
        double SteerAngle { get; set; }

        /// <summary>
        /// Averaged/smoothed steer angle (degrees)
        /// </summary>
        double SteerAngleAverage { get; }

        /// <summary>
        /// The wheels' angle as the last step drove it (degrees, + right), read whole from any thread (fork only): the
        /// GPS cycle reads it to tell forwards from reverse by a bend while the simulator's own thread steps on.
        /// </summary>
        double WheelsDeg => SteerAngleAverage;

        /// <summary>
        /// A real steering's wheels in place of the simulated ones (fork only, <c>RealWheelsService</c>): asked at each step
        /// for their angle now (degrees, + right), which is held to the tractor's lock and put on at once, whatever angle the
        /// step is given. Null: the simulator's own. Set and asked on the thread that steps the simulator.
        /// </summary>
        Func<double>? RealWheels { get => null; set { } }

        /// <summary>
        /// Whether accelerating forward
        /// </summary>
        bool IsAcceleratingForward { get; set; }

        /// <summary>
        /// Whether accelerating backward
        /// </summary>
        bool IsAcceleratingBackward { get; set; }

        /// <summary>
        /// Initialize simulation with starting position
        /// </summary>
        void Initialize(Wgs84 startPosition);

        /// <summary>
        /// Process one simulation tick with given steer angle.
        /// Updates position, heading, and all simulated GPS values.
        /// </summary>
        /// <param name="steerAngleDegrees">Current steer angle command in degrees</param>
        void Tick(double steerAngleDegrees);

        /// <summary>
        /// Advance the simulation by <paramref name="dtSeconds"/> of driving at the speed set,
        /// whatever the real time between calls: the time-lapse's steps (fork only).
        /// </summary>
        void Tick(double steerAngleDegrees, double dtSeconds);

        /// <summary>
        /// Reset simulation to initial state
        /// </summary>
        void Reset();

        /// <summary>
        /// Set the heading directly (in radians)
        /// </summary>
        /// <param name="headingRadians">New heading in radians</param>
        void SetHeading(double headingRadians);
    }
}
