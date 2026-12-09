// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;

namespace AgOpenWeb.Models.Tool
{
    /// <summary>What the work switch says for the steering, as Smart WAS reads it (fork only).</summary>
    public enum SteerWork : byte
    {
        /// <summary>Not told apart: the steer trim is off (Fork Extras) or the tool has no work switch. Every reading
        /// is the tractor's, as before.</summary>
        NotSplit = 0,

        /// <summary>The implement lifted for long enough: a reading is the tractor's own straight.</summary>
        Lifted = 1,

        /// <summary>The implement in work for long enough: a reading is the straight with the implement's pull.</summary>
        InWork = 2,

        /// <summary>Just lowered or lifted: the pull on the tractor is still changing, a reading is neither.</summary>
        Settling = 3,
    }

    /// <summary>
    /// The steer angle an implement needs in work (fork only; <see cref="Configuration.ToolConfig.SteerTrimInWork"/>),
    /// added to what the guidance asks while the work switch says in work. A no-till drill pulls the tractor's rear to
    /// one side: on a tester's Maxxum the wheels went straight at 0.15° lifted and at 1.4° sowing, so a WAS zero set
    /// either way left the tractor about 9 cm beside its line the other way (Monte, 9 Dec 2026). The WAS zero stays the
    /// tractor's; each tool profile keeps its own angle, and this rule says how much of it is added now.
    /// <para><b>Short drops are not followed</b>: the work switch must say the other thing for <see cref="HoldSeconds"/>
    /// before the state changes (the same drill's sensor, at the edge of its range, dropped to lifted five times for a
    /// tenth of a second at 5.5 km/h). The angle then moves to its new value at <see cref="RampDegPerSecond"/>, as the
    /// pull builds while the coulters go in, so the wheels never jump.</para>
    /// <para><b>Settling</b>: for <see cref="SettleSeconds"/> after a change the pull is still changing, and Smart WAS
    /// keeps no reading (<see cref="Work"/>).</para>
    /// <para>Pure: the caller gives the time between steps, so a step is the same in a test as on the host loop.</para>
    /// </summary>
    public sealed class SteerTrim
    {
        /// <summary>How long the work switch must say the other thing before the state changes.</summary>
        public const double HoldSeconds = 0.5;

        /// <summary>How fast the angle added moves to its new value, degrees per second.</summary>
        public const double RampDegPerSecond = 1.0;

        /// <summary>How long after a change of state a reading is neither lifted nor in work (7.5 m at 5.4 km/h).</summary>
        public const double SettleSeconds = 5.0;

        /// <summary>The longest step taken as time passed: a host loop held up longer does not jump the angle.</summary>
        public const double MaxStepSeconds = 0.5;

        private double _differs;  // seconds the work switch has said the other thing
        private double _steady;   // seconds since the state last changed, up to SettleSeconds
        private bool _splits;

        /// <summary>The implement in work, after the hold.</summary>
        public bool InWork { get; private set; }

        /// <summary>The angle added to the guidance's now, degrees (+ as the steer angle).</summary>
        public double AppliedDeg { get; private set; }

        /// <summary>What a Smart WAS reading taken now is.</summary>
        public SteerWork Work =>
            !_splits ? SteerWork.NotSplit
            : _steady < SettleSeconds ? SteerWork.Settling
            : InWork ? SteerWork.InWork : SteerWork.Lifted;

        /// <summary>
        /// One step. <paramref name="splits"/>: the trim is on and the tool has its work switch on; with it off the
        /// state is lifted at once and the angle eases back to 0. <paramref name="inWorkInput"/>: the work switch says
        /// in work now. <paramref name="settingDeg"/>: the tool's angle in work (one that is no number is 0).
        /// <paramref name="dtSeconds"/>: the time since the last step (none, negative or no number is no time; more
        /// than <see cref="MaxStepSeconds"/> is that much).
        /// </summary>
        public void Step(bool splits, bool inWorkInput, double settingDeg, double dtSeconds)
        {
            double dt = double.IsFinite(dtSeconds) && dtSeconds > 0 ? Math.Min(dtSeconds, MaxStepSeconds) : 0;
            if (splits != _splits)
            {
                _splits = splits;
                _steady = 0;
            }
            bool input = splits && inWorkInput;
            if (!splits)
            {
                InWork = false;
                _differs = 0;
            }
            else if (input == InWork)
            {
                _differs = 0;
            }
            else
            {
                _differs += dt;
                if (_differs >= HoldSeconds)
                {
                    InWork = input;
                    _differs = 0;
                    _steady = 0;
                }
            }
            if (_differs == 0 && _steady < SettleSeconds) _steady = Math.Min(SettleSeconds, _steady + dt);

            double target = InWork && double.IsFinite(settingDeg) ? settingDeg : 0;
            double step = RampDegPerSecond * dt;
            AppliedDeg += Math.Clamp(target - AppliedDeg, -step, step);
        }
    }
}
