// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Pipeline;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services.Implement;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Pipeline;
using AgOpenWeb.Services.Tool;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// With <i>Sections and painting where it really is</i> on, the map draws a trailed implement where the control tick
/// places its sections (<see cref="RenderPose"/> reads <see cref="ImplementSectionHeading.PlacedRad"/>). Drawn at the
/// model's place, a tester's drill sliding down his slope painted up to 10 cm beside its own picture and its section
/// bar (27 Dec 2026).
/// </summary>
[TestFixture]
public class ImplementDrawnWhereItWorksTests
{
    private readonly ConfigurationStore _config = new();
    private readonly ApplicationState _state = new();
    private readonly IPositionEstimator _estimator = Substitute.For<IPositionEstimator>();
    private readonly ISectionControlService _sections = Substitute.For<ISectionControlService>();
    private readonly IUiTimer _timer = Substitute.For<IUiTimer>();
    private ToolPositionService _tool = null!;
    private Vec3 _painted;
    private double _paintedHeading;

    [SetUp]
    public void SetUp()
    {
        _tool = new ToolPositionService(_config);
        _config.Vehicle.HitchLength = 1.7;
        _config.Tool.TrailingHitchLength = 4.15;
        _config.Tool.TrailingToolToPivotLength = -1.6;
        _sections.When(s => s.Update(Arg.Any<Vec3>(), Arg.Any<double>(), Arg.Any<double>(), Arg.Any<double>()))
            .Do(c => (_painted, _paintedHeading) = (c.ArgAt<Vec3>(0), c.ArgAt<double>(1)));
    }

    // Drives 10 m north-east with the implement's GPS measuring it 2 degrees clockwise of the model, then one pull.
    private void Drive(ImplementSectionHeading? drawn, ImplementSectionHeading placed)
    {
        var timers = Substitute.For<IUiTimerFactory>();
        timers.Create().Returns(_timer);
        var dispatcher = Substitute.For<IUiDispatcher>();
        dispatcher.CheckAccess().Returns(true);
        _ = new RenderPose(_tool, Substitute.For<IMapService>(), _state, _config, dispatcher, timers, _estimator, drawn);
        var tick = new ControlTick(_tool, _sections, Substitute.For<IAutoSteerService>(), _estimator, placed);
        double h = 0.8;
        for (int i = 0; i <= 100; i++)
        {
            var at = new Vec2(50 + 0.1 * i * Math.Sin(h), 80 + 0.1 * i * Math.Cos(h));
            _estimator.GetLatestSnapshot().Returns(new PoseSnapshot(at, h, 2, 0, 0, 0));
            _estimator.GetPose(Arg.Any<long>()).Returns(new InterpolatedPose(at, h, 2, 0));
            placed.Set(2 * Math.PI / 180, Environment.TickCount64);
            tick.Run(i);
        }
        _timer.Tick += Raise.Event();
    }

    [Test]
    public void It_is_drawn_where_its_sections_are_placed()
    {
        _config.Tool.SetToolType("trailing");
        var heading = new ImplementSectionHeading();

        Drive(heading, heading);

        var v = _state.Vehicle;
        Assert.Multiple(() =>
        {
            Assert.That(v.RenderToolTurnRad, Is.EqualTo(2 * Math.PI / 180).Within(1e-9), "the turn is in");
            Assert.That(v.RenderToolEasting, Is.EqualTo(_painted.Easting).Within(1e-6));
            Assert.That(v.RenderToolNorthing, Is.EqualTo(_painted.Northing).Within(1e-6));
            Assert.That(v.RenderToolHeading, Is.EqualTo(_paintedHeading).Within(1e-9));
            Assert.That(_tool.ToolPosition.Easting - _painted.Easting, Is.GreaterThan(0.05), "and that is not the model's place");
        });
    }

    [TestCase("trailing", false, TestName = "With_no_turn_given_it_is_drawn_by_the_model")]
    [TestCase("rear", true, TestName = "A_tool_fixed_to_the_tractor_is_never_turned")]
    [TestCase("tbt", true, TestName = "Nor_one_behind_a_tank")]
    public void Otherwise_it_is_the_models(string type, bool given)
    {
        _config.Tool.SetToolType(type);
        var heading = new ImplementSectionHeading();

        Drive(given ? heading : null, heading);

        var v = _state.Vehicle;
        Assert.Multiple(() =>
        {
            Assert.That(v.RenderToolTurnRad, Is.Zero);
            Assert.That(v.RenderToolEasting, Is.EqualTo(_tool.ToolPosition.Easting).Within(1e-6));
            Assert.That(v.RenderToolNorthing, Is.EqualTo(_tool.ToolPosition.Northing).Within(1e-6));
            Assert.That(v.RenderToolHeading, Is.EqualTo(_tool.ToolHeading).Within(1e-9));
        });
    }
}
