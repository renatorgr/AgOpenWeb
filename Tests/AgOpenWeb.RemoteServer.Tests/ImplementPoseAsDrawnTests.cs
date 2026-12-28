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

/// <summary>
/// The Tick's real implement (the dashed line its own GPS puts on the map) is told against the Tick's own tool. While
/// the sections are placed by that GPS the tool is drawn turned about the pin with them, so what the service measures
/// against the model is told against the turned one: the line lies on the drawn implement, not the slip beside it again.
/// </summary>
[TestFixture]
public class ImplementPoseAsDrawnTests
{
    private static TickDto Tick(double turnDeg, ImplementPoseDto? pose)
    {
        var state = new ApplicationState();
        state.Vehicle.RenderToolTurnRad = turnDeg * Math.PI / 180;
        var config = new ConfigurationStore();
        config.Tool.TrailingHitchLength = 4.15;
        config.Tool.TrailingToolToPivotLength = -1.6;
        var settings = Substitute.For<ISettingsService>();
        settings.Settings.Returns(new AppSettings { FieldsDirectory = "" });
        var autoSteer = Substitute.For<IAutoSteerService>();
        autoSteer.LastSteerData.Returns(new SteerModuleData(0, 0, 0, false, false, false, false, 0));
        return new SceneProjector(state, Substitute.For<ISectionControlService>(),
            Substitute.For<IToolPositionService>(), config, Substitute.For<ICoverageMapService>(),
            Substitute.For<IJobService>(), Substitute.For<IConfigurationService>(), autoSteer,
            Substitute.For<ISmartWasCalibrationService>(), Substitute.For<IUdpCommunicationService>(),
            Substitute.For<INtripProfileService>(), Substitute.For<IFieldService>(), settings,
            Substitute.For<IVehicleProfileService>(), Substitute.For<IPersistentStateService>())
        { ImplementPoseProvider = () => pose }.BuildTick(1);
    }

    // 9 cm left of the model, 2.03 degrees clockwise, as on the tester's slope: the working centre 2.55 m behind the pin
    private static ImplementPoseDto Slid(double deg)
    {
        double a = deg * Math.PI / 180;
        return new(1, -2.55 * Math.Sin(a), 2.55 - 2.55 * Math.Cos(a), deg, 1.02, -1.10, 0.05);
    }

    [Test]
    public void Drawn_by_its_GPS_the_measured_line_lies_on_the_implement()
    {
        var p = Tick(2.03, Slid(2.03)).ImplementPose!;
        Assert.Multiple(() =>
        {
            Assert.That(p.AcrossM, Is.Zero.Within(1e-9));
            Assert.That(p.AlongM, Is.Zero.Within(1e-9));
            Assert.That(p.HeadingDiffDeg, Is.Zero.Within(1e-9));
            Assert.That(p.AntennaAcrossM, Is.EqualTo(1.15).Within(0.01), "the antenna on its place on the implement");
        });
    }

    [Test]
    public void Drawn_by_the_model_it_is_beside_it_as_measured()
        => Assert.That(Tick(0, Slid(2.03)).ImplementPose, Is.EqualTo(Slid(2.03)));

    [Test]
    public void With_no_GPS_on_the_implement_there_is_none()
        => Assert.That(Tick(2.03, null).ImplementPose, Is.Null);
}
