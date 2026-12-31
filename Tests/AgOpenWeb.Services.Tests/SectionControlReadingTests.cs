// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Coverage;
using SectionFieldContext = AgOpenWeb.Models.Sections.SectionFieldContext;
using AgOpenWeb.Services.Coverage;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Section;
using AgOpenWeb.Services.Tool;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>What a reading of the section code found (31 Dec 2026): the look-ahead in a bend, the strips on the map, a section
/// switched off while the tick works it out.</summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class SectionControlReadingTests
{
    private ConfigurationStore _config = null!;

    [SetUp]
    public void SetUp()
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        _config = ConfigurationStore.Instance;
        _config.NumSections = 1;
        _config.Tool.SetSectionWidth(0, 300);
        _config.Tool.LookAheadOnSetting = 0;
        _config.Tool.LookAheadOffSetting = 0;
    }

    [TearDown]
    public void TearDown() => ConfigurationStore.SetInstance(new ConfigurationStore());

    // The section driven round a circle of 10 m at 3 m/s with a headland line ahead, the off request 2 s before it: the valve
    // takes that long to shut. The rate of the loop must not change where it looks.
    [Test]
    public void In_a_bend_the_valve_is_told_the_look_ahead_time_before_the_headland([Values(10.0, 100.0)] double hz, [Values(-1, 1)] int side)
    {
        const double R = 10, Speed = 3, Look = 2;
        _config.Tool.IsHeadlandSectionControl = true;
        _config.Tool.LookAheadOffSetting = Look;
        var coverage = new CoverageMapService(_config);
        coverage.SetFieldBounds(-60, 60, -60, 60);
        var sections = new SectionControlService(Substitute.For<IToolPositionService>(), coverage, _config) { TickHz = hz };
        var fence = new BoundaryPolygon { Points = [new(-60, -60, 0), new(60, -60, 0), new(60, 60, 0), new(-60, 60, 0)] };
        fence.UpdateBounds();
        // The crop: all to the near side of a line across the circle, 6 m to the side the tractor turns to.
        List<Vec3> crop = side > 0 ? [new(-50, -50, 0), new(6, -50, 0), new(6, 50, 0), new(-50, 50, 0)]
            : [new(-6, -50, 0), new(50, -50, 0), new(50, 50, 0), new(-6, 50, 0)];
        sections.SetFieldContext(new SectionFieldContext(new Boundary { OuterBoundary = fence }, crop, true, true));
        sections.SetAllAuto();
        sections.MasterState = SectionMasterState.Auto;

        double told = double.NaN, wholeIn = double.NaN;
        for (double t = 0; t < 12 && double.IsNaN(wholeIn); t += 1 / hz)
        {
            double h = Speed * t / R * side; // from the south point of the circle... heading north, turning to the side
            double e = side * R * (1 - Math.Cos(Speed * t / R)), n = R * Math.Sin(Speed * t / R);
            sections.Update(new Vec3(e, n, h), h, h, Speed);
            var s = sections.SectionStates[0];
            if (double.IsNaN(told) && s.SectionOffRequest) told = t;
            double near = e - side * 1.5 * Math.Abs(Math.Cos(h)); // its last end over the line
            if (near * side > 6) wholeIn = t;
        }

        Assert.That(wholeIn, Is.Not.NaN);
        Assert.That(wholeIn - told, Is.EqualTo(Look).Within(0.25), "seconds before its last end crosses the line");
    }

    [Test]
    public void Ground_nearly_all_worked_never_puts_a_section_on_and_off_again()
    {
        // 99.5 % of its width worked, the least coverage at its default of 100 %: on asked (not all of it), then off (all but).
        var coverage = Substitute.For<ICoverageMapService>();
        var nearly = new CoverageResult { CoveragePercent = 0.995 };
        coverage.GetSegmentCoverageMulti(default, default, default, default, default).ReturnsForAnyArgs((nearly, nearly, nearly));
        var sections = new SectionControlService(Substitute.For<IToolPositionService>(), coverage, _config) { TickHz = 100 };
        sections.SetFieldContext(new SectionFieldContext(null, null, true, false));
        sections.SetAllAuto();
        sections.MasterState = SectionMasterState.Auto;
        int changes = 0;
        ushort was = 0;
        for (int i = 0; i < 100; i++)
        {
            sections.Update(new Vec3(0, i * 0.03, 0), 0, 0, 3);
            if (sections.GetSectionBits() != was) changes++;
            was = sections.GetSectionBits();
        }
        Assert.That(changes, Is.Zero, "times the valve was told on or off");
    }

    [Test]
    public void A_section_switched_off_while_the_tick_worked_it_out_is_not_told_on()
    {
        var sections = new SectionControlService(Substitute.For<IToolPositionService>(), Substitute.For<ICoverageMapService>(), _config);
        sections.SetAllSections(SectionButtonState.Off);
        sections.SectionStates[0].SectionOnRequest = true; // the tick's, that read Auto just before
        Assert.That(sections.GetSectionBits(), Is.Zero);
        Assert.That(sections.GetSectionBits64(), Is.Zero);
        sections.SectionStates[0].IsOn = true;
        Assert.That(sections.GetSectionBits(), Is.Zero);
    }

    // The ground driven while the implement had the section off, or the module was silent, for less than the 0.2 s the strip
    // was kept for: joined to where it was left, it was painted.
    [Test]
    public void Ground_driven_in_a_short_hold_is_not_painted()
    {
        var coverage = new CoverageMapService(_config);
        coverage.SetFieldBounds(-20, 20, -20, 60);
        var sections = new SectionControlService(Substitute.For<IToolPositionService>(), coverage, _config) { TickHz = 100 };
        sections.SetAllSections(SectionButtonState.On);
        int tick = 0;
        void Drive(int ticks) { for (int i = 0; i < ticks; i++) sections.Update(new Vec3(0, tick++ * 0.1, 0), 0, 0, 10); }

        Drive(100);                 // to 10 m
        sections.HoldPainting = true;
        Drive(15);                  // to 11.5 m, 0.15 s
        sections.HoldPainting = false;
        Drive(100);

        Assert.That(coverage.IsPointCovered(0, 9), Is.True);
        Assert.That(coverage.IsPointCovered(0, 10.8), Is.False, "driven in the hold");
        Assert.That(coverage.IsPointCovered(0, 13), Is.True);
    }

    [Test]
    public void A_section_taken_away_and_given_back_paints_from_where_it_is_then()
    {
        _config.NumSections = 2;
        _config.Tool.SetSectionWidth(1, 300);
        var coverage = new CoverageMapService(_config);
        coverage.SetFieldBounds(-20, 20, -20, 60);
        var sections = new SectionControlService(Substitute.For<IToolPositionService>(), coverage, _config) { TickHz = 100 };
        sections.SetAllSections(SectionButtonState.On);
        int tick = 0;
        void Drive(int ticks) { for (int i = 0; i < ticks; i++) sections.Update(new Vec3(0, tick++ * 0.1, 0), 0, 0, 10); }

        Drive(100);
        _config.NumSections = 1;
        sections.RecalculateSectionPositions();
        Assert.That(sections.SectionStates[1].IsMappingOn, Is.False);
        Drive(30);                  // 3 m with one section, 3 m wide in the middle
        _config.NumSections = 2;
        _config.Tool.SetSectionWidth(1, 300);
        sections.RecalculateSectionPositions();
        sections.SetAllSections(SectionButtonState.On);
        Drive(50);

        Assert.That(coverage.IsPointCovered(2.5, 9), Is.True, "with two");
        Assert.That(coverage.IsPointCovered(2.5, 11.5), Is.False, "beside the one");
        Assert.That(coverage.IsPointCovered(2.5, 15), Is.True, "with two again");
    }

    [Test]
    public void The_heading_reset_leaves_a_fixed_tool_where_it_is()
    {
        _config.Tool.IsToolRearFixed = true;
        _config.Tool.IsToolFrontFixed = _config.Tool.IsToolTrailing = _config.Tool.IsToolTBT = false;
        _config.Tool.TrailingHitchLength = 2.5;
        var tool = new ToolPositionService(_config);
        tool.Update(new Vec3(10, 20, 0), 0);
        var at = tool.ToolPosition;
        tool.ResetTrailingState(new Vec3(10, 20, 0), 0);
        Assert.That(tool.ToolPosition.Northing, Is.EqualTo(at.Northing).Within(1e-6));
    }
}
