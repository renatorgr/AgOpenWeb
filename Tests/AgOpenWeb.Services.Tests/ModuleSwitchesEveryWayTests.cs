// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Communication;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.AutoSteer;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The work switch and the steer switch on the module, in every set-up of Tool › Switches and AutoSteer › steer switch or
/// button, moved at random: what the sections' master and AutoSteer must be after each look is worked out here from the
/// settings' own words, and only a switch that moved changes anything. The mutation run of 1 Jan 2027 found little of it held
/// by a test of its own.
/// </summary>
[TestFixture]
public class ModuleSwitchesEveryWayTests
{
    private static IEnumerable<TestCaseData> SetUps() =>
        from work in new[] { false, true } from activeLow in new[] { false, true } from workManual in new[] { false, true }
        from steer in new[] { false, true } from steerManual in new[] { false, true } from engages in new[] { false, true }
        select new TestCaseData(work, activeLow, workManual, steer, steerManual, engages);

    [TestCaseSource(nameof(SetUps))]
    public void The_sections_and_AutoSteer_follow_the_switches(bool work, bool activeLow, bool workManual, bool steer, bool steerManual, bool engages)
    {
        var store = new ConfigurationStore();
        (store.Tool.IsWorkSwitchEnabled, store.Tool.IsWorkSwitchActiveLow, store.Tool.IsWorkSwitchManualSections) = (work, activeLow, workManual);
        (store.Tool.IsSteerSwitchEnabled, store.Tool.IsSteerSwitchManualSections) = (steer, steerManual);
        var mc = new ModuleCommunicationService(store) { IsRemoteWorkSystemOn = work || steer };

        // The screen's buttons, as a press changes them; AutoSteer may refuse to go on.
        bool auto = false, manual = false, autoSteer = false, refuses = false;
        mc.SectionMasterToggleRequested += (_, e) =>
        {
            if (e.Button == SectionMasterToggleEventArgs.SectionMasterButton.Manual) (manual, auto) = (!manual, false);
            else (auto, manual) = (!auto, false);
        };
        mc.AutoSteerToggleRequested += (_, e) => { autoSteer = !autoSteer && !refuses; e.IsAutoSteerOnAfter = autoSteer; };

        var random = new Random(7);
        bool workWas = false, steerWas = false; // as the service starts
        string master = "off";
        for (int look = 0; look < 400; look++)
        {
            if (random.Next(3) == 0) mc.WorkSwitchHigh = !mc.WorkSwitchHigh;
            if (random.Next(3) == 0) mc.SteerSwitchHigh = !mc.SteerSwitchHigh;
            if (random.Next(6) == 0) autoSteer = !autoSteer;              // on the screen
            if (random.Next(6) == 0) (auto, manual) = (!auto, false);
            else if (random.Next(6) == 0) (auto, manual) = (false, !manual);
            refuses = random.Next(5) == 0;
            master = auto ? "auto" : manual ? "manual" : "off";

            // What the settings say: a switch that did not move says nothing.
            bool steerMoved = mc.SteerSwitchHigh != steerWas, workMoved = mc.WorkSwitchHigh != workWas;
            bool steers = autoSteer;
            if (engages && steerMoved) steers = !mc.SteerSwitchHigh && (autoSteer || !refuses);   // closed to ground: on
            if (work && workMoved) master = mc.WorkSwitchHigh == activeLow ? "off" : workManual ? "manual" : "auto";
            if (steer && steerMoved) master = !(engages ? steers : !mc.SteerSwitchHigh) ? "off" : steerManual ? "manual" : "auto";
            (steerWas, workWas) = (mc.SteerSwitchHigh, mc.WorkSwitchHigh);

            mc.CheckSwitches(new ModuleSwitchState
            {
                IsAutoSteerOn = autoSteer,
                IsAutoSteerAuto = engages,
                AutoButtonState = auto ? ButtonStates.Auto : ButtonStates.Off,
                ManualButtonState = manual ? ButtonStates.On : ButtonStates.Off,
            });

            Assert.That((auto ? "auto" : manual ? "manual" : "off", autoSteer), Is.EqualTo((master, steers)),
                $"look {look}: work {(mc.WorkSwitchHigh ? "high" : "low")}, steer {(mc.SteerSwitchHigh ? "high" : "low")}{(refuses ? ", AutoSteer refuses" : "")}");
        }
    }

    [Test]
    public void The_sections_widths_go_to_the_modules_in_centimetres()
    {
        var store = new ConfigurationStore();
        double[] widths = { 300, 25, 256, 511, 50 };
        for (int i = 0; i < widths.Length; i++) store.Tool.SetSectionWidth(i, widths[i]);
        var pgn = PgnBuilder.BuildSectionDimensionsPgn(store.Tool, 4);
        Assert.Multiple(() =>
        {
            for (int i = 0; i < 16; i++)
                Assert.That(pgn[5 + 2 * i] + 256 * pgn[6 + 2 * i], Is.EqualTo(i < 4 ? widths[i] : 0), $"section {i + 1}");
            Assert.That(pgn[37], Is.EqualTo(4));
        });
    }

    [TestCase(false, false, 0)]
    [TestCase(true, false, 1)]
    [TestCase(false, true, 2)]
    [TestCase(true, true, 3)]
    public void The_machine_settings_bits(bool invertRelay, bool lift, int bits)
    {
        var pgn = PgnBuilder.BuildMachineConfigPgn(new MachineConfig { InvertRelay = invertRelay, HydraulicLiftEnabled = lift, RaiseTime = 7, LowerTime = 9 });
        Assert.That((pgn[5], pgn[6], pgn[7], pgn[8]), Is.EqualTo(((byte)7, (byte)9, (byte)(lift ? 1 : 0), (byte)bits)));
    }

    [TestCase(-31.25)]
    [TestCase(12.5)]
    public void Free_Drive_sends_its_angle_and_a_speed_the_module_steers_at(double angle)
    {
        var state = new VehicleState { IsInFreeDriveMode = true, FreeDriveSteerAngle = angle };
        var pgn = PgnBuilder.BuildAutoSteerPgn(ref state);
        Assert.That((BitConverter.ToUInt16(pgn, 5), pgn[7], BitConverter.ToInt16(pgn, 8)), Is.EqualTo(((ushort)80, (byte)1, (short)(angle * 100))));
    }
}
