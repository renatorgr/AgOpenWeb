// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>A field's tracks are read after the saves queued for it, and refused when the disk holds those up for 10 s. The
/// list of fields with tracks is in what a screen gets as it connects: refused there, no screen could connect
/// (a reviewer, 1 January 2027).</summary>
public class FieldToolsHeldUpTests
{
    [Test]
    public void The_fields_list_goes_to_the_screens_while_the_disk_holds_a_save_up()
    {
        var fields = Substitute.For<IFieldService>();
        fields.GetAvailableFields("fields").Returns(new List<string> { "North", "South", "West" });
        fields.PeekTracks(Path.Combine("fields", "North")).Returns(new List<Models.Track.Track> { new() });
        fields.PeekTracks(Path.Combine("fields", "South")).Returns(_ => throw new IOException("still being written"));
        var settings = Substitute.For<ISettingsService>();
        settings.Settings.Returns(new AppSettings { FieldsDirectory = "fields" });
        using var projector = new SceneProjector(new ApplicationState(), Substitute.For<ISectionControlService>(),
            Substitute.For<IToolPositionService>(), new ConfigurationStore(), Substitute.For<ICoverageMapService>(),
            Substitute.For<IJobService>(), Substitute.For<IConfigurationService>(), Substitute.For<IAutoSteerService>(),
            Substitute.For<ISmartWasCalibrationService>(), Substitute.For<IUdpCommunicationService>(),
            Substitute.For<INtripProfileService>(), fields, settings,
            Substitute.For<IVehicleProfileService>(), Substitute.For<IPersistentStateService>());

        Assert.That(projector.BuildFieldTools().ImportFields, Is.EqualTo(new[] { "North" }));
        fields.DidNotReceive().PeekTracks(Path.Combine("fields", "West"));   // (each would wait its 10 s too)
    }
}
