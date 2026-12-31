// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// Sections switched on with a machine module heard, but some sections have no relay in the pin
/// map (PGN 236; the default has sections 1 to 6): the operator is told which, once, and where to
/// set them. Those sections show on and paint coverage while no valve opens (the machine module
/// harness's SECTION-WITHOUT-RELAY).
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class SectionWithoutRelayTests
{
    private MainViewModel _vm = null!;
    private MainViewModelBuilder _builder = null!;
    private readonly List<string> _said = new();

    private void Build(int sections, bool moduleHeard)
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        var store = ConfigurationStore.Instance;
        store.NumSections = sections;
        for (int i = 0; i < sections; i++) store.Tool.SetSectionWidth(i, 100);
        _builder = new MainViewModelBuilder();
        _vm = _builder.Build();
        _vm.IsFieldOpen = true; // the section buttons need a field (fork: SectionButtonsNeedAFieldTests)
        _said.Clear();
        _vm.FailureReported += m => _said.Add(m);
        _vm.State.Connections.IsMachineDataOk = moduleHeard;
    }

    [Test]
    public void Eight_sections_on_the_default_pins_are_told_once()
    {
        Build(8, moduleHeard: true);
        _vm.ToggleSectionMasterCommand!.Execute(null);
        Assert.That(_said, Has.Count.EqualTo(1));
        Assert.That(_said[0], Does.Contain("section(s) 7, 8").And.Contain("Pin Config"));

        _vm.ToggleSectionMasterCommand!.Execute(null);   // off
        _vm.ToggleSectionMasterCommand!.Execute(null);   // on again: said already
        Assert.That(_said, Has.Count.EqualTo(1));
    }

    // Switched on from a rate controller or a switch box (PGN 234), the same sections opened no valve and nothing said so.
    [Test]
    public void Switched_on_by_a_remote_switch_they_are_told_too()
    {
        Build(8, moduleHeard: true);
        var states = Enumerable.Range(0, 8).Select(_ => new SectionControlState()).ToList();
        _builder.SectionControlService.SectionStates.Returns(states);
        void Remote(SectionButtonState to)
        {
            _builder.ModuleCommunicationService.CheckRemoteSwitches(Arg.Any<byte[]>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<SectionControlState>>())
                .Returns(new RemoteSwitchDecision(RemoteMasterCommand.None, Enumerable.Repeat(to, 8).ToArray()));
            _vm.ApplyRemoteSwitches(new byte[9]);
        }

        Remote(SectionButtonState.Off);
        Assert.That(_said, Is.Empty);
        Remote(SectionButtonState.Auto);
        Remote(SectionButtonState.Auto);
        Assert.That(_said, Has.Count.EqualTo(1));
        Assert.That(_said[0], Does.Contain("section(s) 7, 8"));
    }

    [Test]
    public void Every_section_with_a_relay_says_nothing()
    {
        Build(6, moduleHeard: true);
        _vm.ToggleSectionMasterCommand!.Execute(null);
        Assert.That(_said, Is.Empty);
    }

    [Test]
    public void No_machine_module_heard_says_nothing()
    {
        Build(8, moduleHeard: false);   // the sections may go by the PGN 239/229 bits, not the pin map
        _vm.ToggleSectionMasterCommand!.Execute(null);
        Assert.That(_said, Is.Empty);
    }

    [Test]
    public void A_changed_pin_map_is_checked_again()
    {
        Build(8, moduleHeard: true);
        _vm.ToggleSectionMasterCommand!.Execute(null);
        ConfigurationStore.Instance.Machine.SetPinAssignment(6, PinFunction.Section7);
        _vm.ToggleSectionMasterCommand!.Execute(null);
        _vm.ToggleSectionMasterCommand!.Execute(null);
        Assert.That(_said, Has.Count.EqualTo(2));
        Assert.That(_said[1], Does.Contain("section(s) 8").And.Not.Contain("7,"));
    }
}
