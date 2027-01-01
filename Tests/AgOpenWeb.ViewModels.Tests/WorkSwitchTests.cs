// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// #106: the work / steer switch settings were read by nothing — nothing fed PGN 253's switch
/// bits to ModuleCommunicationService or called its CheckSwitches. Now each GPS cycle does,
/// like AgOpenGPS (CModuleComm.CheckWorkAndSteerSwitch). Edge-triggered, as there.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore singleton.
public class WorkSwitchTests
{
    private MainViewModelBuilder _builder = null!;
    private MainViewModel _vm = null!;

    [SetUp]
    public void SetUp()
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        _builder = new MainViewModelBuilder();
        _builder.ModuleCommunicationService = new ModuleCommunicationService(ConfigurationStore.Instance);
        _vm = _builder.Build();
        _vm.IsFieldOpen = true; // the section buttons the switches click need an open field
    }

    // PGN 253 byte 11 bit 0 is the work switch, active low: closed → bit 0 = 0, which the
    // parser stores as WorkSwitchActive = true.
    private void WorkSwitch(bool closed) => Module(workClosed: closed, moduleSteering: false);

    // PGN 253 byte 11 bit 1 is the module's steer-switch state: 1 = not steering. The parser
    // stores the raw bit as SteerSwitchActive.
    private void ModuleSteering(bool steering) => Module(workClosed: false, moduleSteering: steering);

    private void Module(bool workClosed, bool moduleSteering)
    {
        Reports(workClosed, moduleSteering);
        typeof(MainViewModel).GetMethod("UpdateModuleSwitches", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(_vm, null);
    }

    private void Reports(bool workClosed, bool moduleSteering) => _builder.AutoSteerService.LastSteerData.Returns(new SteerModuleData(
            ActualSteerAngle: 0, ImuHeading: 0, ImuRoll: 0, WorkSwitchActive: workClosed,
            SteerSwitchActive: !moduleSteering, RemoteButtonPressed: false, VwasFusionActive: false, PwmDisplay: 0));

    private void WithTrack() => _vm.SelectedTrack = new AgOpenWeb.Models.Track.Track
    {
        Name = "AB",
        Points = new List<AgOpenWeb.Models.Base.Vec3> { new(0, 0, 0), new(0, 100, 0) },
    };

    [Test]
    public void WorkSwitch_TurnsAutoSectionsOnAndOff()
    {
        var tool = ConfigurationStore.Instance.Tool;
        tool.IsWorkSwitchEnabled = true;
        tool.IsWorkSwitchActiveLow = true;
        tool.IsWorkSwitchManualSections = false;

        WorkSwitch(closed: false);
        Assert.That(_vm.IsSectionMasterOn, Is.False);

        WorkSwitch(closed: true);
        Assert.That(_vm.IsSectionMasterOn, Is.True, "closing the work switch turns auto sections on");

        WorkSwitch(closed: false);
        Assert.That(_vm.IsSectionMasterOn, Is.False, "opening it turns them off");
    }

    /// <summary>The switches were looked at with each GPS cycle only: one put on with no position coming did nothing, and
    /// AutoSteer went on by itself as the GPS came back, however long after (the review of 1 January 2027).</summary>
    [Test]
    public void A_steer_switch_put_on_with_no_position_is_refused_then_and_not_taken_as_the_GPS_comes_back()
    {
        ConfigurationStore.Instance.AutoSteer.ExternalEnable = 1;
        _vm.IsAutoSteerAvailable = true;
        var told = new List<string>();
        _vm.FailureReported += told.Add;
        ModuleSteering(false);

        _builder.GpsService.IsPositionStale.Returns(true);
        Reports(workClosed: false, moduleSteering: true);
        _vm.CheckModules(hello: false);
        Assert.That(_vm.IsAutoSteerEngaged, Is.False);
        Assert.That(told, Has.Some.EqualTo("AutoSteer not available - no position from the receiver"));
        told.Clear();
        _vm.CheckModules(hello: false);
        Assert.That(told, Is.Empty, "once");

        _builder.GpsService.IsPositionStale.Returns(false);
        ModuleSteering(true);
        Assert.That(_vm.IsAutoSteerEngaged, Is.False, "the GPS is back: not by itself");
        ModuleSteering(false);
        ModuleSteering(true);
        Assert.That(_vm.IsAutoSteerEngaged, Is.True, "off and on again: the driver's");
    }

    [Test]
    public void The_work_switch_moved_with_no_position_is_taken_as_the_GPS_comes_back()
    {
        var tool = ConfigurationStore.Instance.Tool;
        tool.IsWorkSwitchEnabled = true;
        tool.IsWorkSwitchActiveLow = true;
        WorkSwitch(closed: false);

        _builder.GpsService.IsPositionStale.Returns(true);
        Reports(workClosed: true, moduleSteering: false);
        _vm.CheckModules(hello: false);
        Assert.That(_vm.IsSectionMasterOn, Is.False, "no sections where nobody knows where the implement is");

        _builder.GpsService.IsPositionStale.Returns(false);
        WorkSwitch(closed: true);
        Assert.That(_vm.IsSectionMasterOn, Is.True);
    }

    [Test]
    public void WorkSwitch_ManualSectionsMode_UsesTheManualButton()
    {
        var tool = ConfigurationStore.Instance.Tool;
        tool.IsWorkSwitchEnabled = true;
        tool.IsWorkSwitchActiveLow = true;
        tool.IsWorkSwitchManualSections = true;

        WorkSwitch(closed: false);
        WorkSwitch(closed: true);

        Assert.That(_vm.IsManualSectionMode, Is.True);
        Assert.That(_vm.IsSectionMasterOn, Is.False);
    }

    [Test]
    public void WorkSwitch_Disabled_DoesNothing()
    {
        ConfigurationStore.Instance.Tool.IsWorkSwitchEnabled = false;

        WorkSwitch(closed: false);
        WorkSwitch(closed: true);

        Assert.That(_vm.IsSectionMasterOn, Is.False);
    }

    [TestCase(1)] // switch
    [TestCase(2)] // button
    public void SteerSwitchOrButton_EngagesAndDisengagesAutoSteer(int externalEnable)
    {
        ConfigurationStore.Instance.AutoSteer.ExternalEnable = externalEnable;
        WithTrack();

        ModuleSteering(false);                 // module idle
        Assert.That(_vm.IsAutoSteerEngaged, Is.False);

        ModuleSteering(true);                  // button pressed / switch on at the module
        Assert.That(_vm.IsAutoSteerEngaged, Is.True, "the module switch engages AutoSteer");

        ModuleSteering(false);                 // switch off, button again, or a sensor kickout
        Assert.That(_vm.IsAutoSteerEngaged, Is.False, "the module stopping disengages AutoSteer");
    }

    [Test]
    public void TabletEngage_IsNotUndoneByTheModuleFollowing()
    {
        ConfigurationStore.Instance.AutoSteer.ExternalEnable = 2;
        WithTrack();
        ModuleSteering(false);

        _vm.ToggleAutoSteerCommand!.Execute(null); // engaged from the screen
        ModuleSteering(true);                      // the module follows (steer bit clears)

        Assert.That(_vm.IsAutoSteerEngaged, Is.True);
    }

    // Tool config → Steer switch with a module switch/button: the press engages AutoSteer and
    // the sections follow it. The section check used to read the AutoSteer state from before
    // the press (the engage was only queued), so engaging turned sections off and
    // disengaging turned them on.
    [TestCase(1)] // switch
    [TestCase(2)] // button
    public void SteerSwitchSections_FollowTheModuleButton(int externalEnable)
    {
        ConfigurationStore.Instance.AutoSteer.ExternalEnable = externalEnable;
        var tool = ConfigurationStore.Instance.Tool;
        tool.IsSteerSwitchEnabled = true;
        tool.IsSteerSwitchManualSections = false;
        WithTrack();

        ModuleSteering(false);
        Assert.That(_vm.IsSectionMasterOn, Is.False);

        ModuleSteering(true);
        Assert.That(_vm.IsAutoSteerEngaged, Is.True);
        Assert.That(_vm.IsSectionMasterOn, Is.True, "engaging from the module turns auto sections on");

        ModuleSteering(false);
        Assert.That(_vm.IsAutoSteerEngaged, Is.False);
        Assert.That(_vm.IsSectionMasterOn, Is.False, "disengaging turns them off");
    }

    [Test]
    public void SteerSwitchSections_ManualMode_UsesTheManualButton()
    {
        ConfigurationStore.Instance.AutoSteer.ExternalEnable = 2;
        var tool = ConfigurationStore.Instance.Tool;
        tool.IsSteerSwitchEnabled = true;
        tool.IsSteerSwitchManualSections = true;
        WithTrack();

        ModuleSteering(false);
        ModuleSteering(true);

        Assert.That(_vm.IsManualSectionMode, Is.True);
        Assert.That(_vm.IsSectionMasterOn, Is.False);
    }

    [Test]
    public void SteerSwitchSections_EngageRefused_LeavesSectionsOff()
    {
        // No track: ToggleAutoSteer refuses, so (as in AgOpenGPS) the sections stay off.
        ConfigurationStore.Instance.AutoSteer.ExternalEnable = 2;
        ConfigurationStore.Instance.Tool.IsSteerSwitchEnabled = true;

        ModuleSteering(false);
        ModuleSteering(true);

        Assert.That(_vm.IsAutoSteerEngaged, Is.False);
        Assert.That(_vm.IsSectionMasterOn, Is.False);
    }

    [Test]
    public void NoSteerSwitch_TheDefault_IgnoresTheModule()
    {
        Assert.That(ConfigurationStore.Instance.AutoSteer.ExternalEnable, Is.EqualTo(0), "default is no switch/button");
        WithTrack();

        ModuleSteering(false);
        ModuleSteering(true);

        Assert.That(_vm.IsAutoSteerEngaged, Is.False);
    }

    /// <summary>The host loop with work of its own queued: what is posted runs later.</summary>
    private sealed class BusyHostLoop : AgOpenWeb.Services.Interfaces.IUiDispatcher
    {
        public readonly Queue<Action> Later = new();
        public bool CheckAccess() => true;
        public void Post(Action action, AgOpenWeb.Services.Interfaces.UiDispatcherPriority priority = default) => Later.Enqueue(action);
        public Task InvokeAsync(Action action, AgOpenWeb.Services.Interfaces.UiDispatcherPriority priority = default) { action(); return Task.CompletedTask; }
    }

    [Test]
    public void The_work_switch_on_and_off_again_leaves_the_sections_off_with_the_host_loop_busy()
    {
        // Two looks in a row before what the first one asked for ran: the second read the master as off, asked for nothing,
        // and the press then turned the sections on with the switch off (CodeRabbit, 31 Dec 2026).
        var loop = new BusyHostLoop();
        _builder.Dispatcher = loop;
        _vm = _builder.Build();
        _vm.IsFieldOpen = true;
        var tool = ConfigurationStore.Instance.Tool;
        (tool.IsWorkSwitchEnabled, tool.IsWorkSwitchActiveLow, tool.IsWorkSwitchManualSections) = (true, true, false);
        WorkSwitch(closed: false);
        while (loop.Later.TryDequeue(out var first)) first();

        WorkSwitch(closed: true);
        WorkSwitch(closed: false);
        while (loop.Later.TryDequeue(out var next)) next();

        Assert.That(_vm.IsSectionMasterOn, Is.False);
    }
}
