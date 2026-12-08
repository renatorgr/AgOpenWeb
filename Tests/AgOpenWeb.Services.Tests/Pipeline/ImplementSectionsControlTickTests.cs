// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Pipeline;
using AgOpenWeb.Models.Timing;
using AgOpenWeb.Services.Coverage;
using AgOpenWeb.Services.Implement;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Pipeline;
using AgOpenWeb.Services.Section;
using AgOpenWeb.Services.Tool;
using NSubstitute;

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// The control tick switches a trailed implement's sections and paints its coverage where its own GPS puts it (fork
/// only; Network IO › Implement GPS › <i>Sections and painting where it really is</i>): the model's working centre and
/// heading turned about the pin by the turn <see cref="ImplementSectionHeading"/> holds. The tool's position itself
/// stays the model's. How the turn is measured: <c>ImplementGpsSectionsTests</c> (ViewModels).
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore singleton.
public class ImplementSectionsControlTickTests
{
    [SetUp]
    public void SetUp() => ConfigurationStore.SetInstance(new ConfigurationStore());

    [TearDown]
    public void TearDown() => ConfigurationStore.SetInstance(new ConfigurationStore());

    [Test]
    public void The_sections_are_given_the_models_place_turned_about_the_pin()
    {
        var tool = Substitute.For<IToolPositionService>();
        var sections = Substitute.For<ISectionControlService>();
        var estimator = Substitute.For<IPositionEstimator>();
        estimator.GetLatestSnapshot().Returns(new PoseSnapshot(new Vec2(0, 5), 0, 3, 0, 0, 0));
        estimator.GetPose(1).Returns(new InterpolatedPose(new Vec2(0, 5), 0, 3, 0));
        tool.HitchPosition.Returns(new Vec3(0, 3, 0));
        tool.ToolPosition.Returns(new Vec3(0, 0, 0));
        tool.ToolHeading.Returns(0.0);
        var heading = new ImplementSectionHeading();
        double d = 2.0 * Math.PI / 180;
        heading.Set(d, Environment.TickCount64);

        new ControlTick(tool, sections, Substitute.For<IAutoSteerService>(), estimator, heading).Run(1);

        sections.Received(1).Update(
            Arg.Is<Vec3>(p => Math.Abs(p.Easting + 3 * Math.Sin(d)) < 1e-9 && Math.Abs(p.Northing - (3 - 3 * Math.Cos(d))) < 1e-9),
            Arg.Is<double>(h => Math.Abs(h - d) < 1e-12), Arg.Is(0.0), Arg.Is(3.0));
    }

    [Test]
    public void A_turn_two_seconds_old_or_none_leaves_the_sections_on_the_model()
    {
        var tool = Substitute.For<IToolPositionService>();
        var sections = Substitute.For<ISectionControlService>();
        var estimator = Substitute.For<IPositionEstimator>();
        estimator.GetLatestSnapshot().Returns(new PoseSnapshot(new Vec2(0, 5), 0, 3, 0, 0, 0));
        estimator.GetPose(Arg.Any<long>()).Returns(new InterpolatedPose(new Vec2(0, 5), 0, 3, 0));
        tool.HitchPosition.Returns(new Vec3(0, 3, 0));
        tool.ToolPosition.Returns(new Vec3(0, 0, 0));
        tool.ToolHeading.Returns(0.0);
        var heading = new ImplementSectionHeading();
        var tick = new ControlTick(tool, sections, Substitute.For<IAutoSteerService>(), estimator, heading);

        tick.Run(1);   // none set
        heading.Set(0.03, Environment.TickCount64 - ImplementSectionHeading.StaleMs - 100);   // the host loop held up
        tick.Run(2);

        sections.Received(2).Update(new Vec3(0, 0, 0), 0.0, 0, 3);
    }

    // A 6 m trailed implement driven 60 m north, painting with every section on: turned 5 degrees clockwise about the
    // pin, 3 m ahead of its working centre, its strip lies 26 cm left of the model's.
    [TestCase(true)]
    [TestCase(false)]
    public void The_painted_strip_is_where_the_implement_works(bool turned)
    {
        var config = ConfigurationStore.Instance;
        config.Tool.IsToolTrailing = true;
        config.Tool.IsToolTBT = false;
        config.Tool.IsToolRearFixed = false;
        config.Tool.IsToolFrontFixed = false;
        config.Tool.TrailingHitchLength = 3;
        config.Tool.TrailingToolToPivotLength = 0;
        config.Tool.Offset = 0;
        config.Tool.Overlap = 0;
        config.NumSections = 4;
        for (int i = 0; i < 4; i++) config.Tool.SetSectionWidth(i, 150);
        var tool = new ToolPositionService(config);
        var coverage = new CoverageMapService(config);
        coverage.SetFieldBounds(-100, 100, -100, 200);
        var sections = new SectionControlService(tool, coverage, config) { TickHz = 100 };
        sections.MasterState = SectionMasterState.Auto;
        sections.SetAllSections(SectionButtonState.On);
        var estimator = new PositionEstimator();
        var heading = new ImplementSectionHeading();
        var tick = new ControlTick(tool, sections, Substitute.For<IAutoSteerService>(), estimator, turned ? heading : null);
        double d = 5.0 * Math.PI / 180;

        long perTick = Clock.Current.Frequency / 100;
        const double speed = 3.0;
        for (int i = 0; i < 2200; i++)
        {
            long ts = i * perTick;
            if (i % 10 == 0)
            {
                estimator.UpdateFromGps(new PoseSnapshot(new Vec2(0, speed * i / 100.0), 0, speed, 0, 0, ts));
                heading.Set(d, Environment.TickCount64);   // the host loop, once per tractor fix
            }
            tick.Run(ts);
        }

        Assume.That(tool.ToolPosition.Easting, Is.EqualTo(0).Within(1e-6), "the model trails straight behind");
        Assume.That(coverage.IsPointCovered(0, 30), Is.True, "painted");
        // the model's strip is -3 to +3 m; turned, it is -3.25 to +2.73 m
        Assert.Multiple(() =>
        {
            Assert.That(coverage.IsPointCovered(2.88, 30), Is.EqualTo(!turned), "inside the model's right edge only");
            Assert.That(coverage.IsPointCovered(-3.13, 30), Is.EqualTo(turned), "outside the model's left edge, under the implement");
        });
    }
}
