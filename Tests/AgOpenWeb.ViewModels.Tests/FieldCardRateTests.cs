// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Coverage;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Section;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// The field data card's Rate and Trip area count only while sections are on: with the
/// sections off nothing is worked. An 8 m boom of 8 sections of 1 m (a tester's sprayer),
/// driven north at 8 km/h by the real <see cref="SectionControlService"/>, which paints the
/// real <see cref="CoverageMapService"/> (the Trip area is its <c>TotalWorkedAreaUser</c>).
/// The Rate is <see cref="AgOpenWeb.Services.Fields.FieldProgressService.WorkRateHaPerHour"/>, the real service's, a
/// sample a second: the ground worked over the last 30 s of work, so a jolt does not move it (25 Dec 2026).
/// Fork only: AgOpenGPS's rate (<c>CFieldData.WorkRateHectares</c>) is the whole implement.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class FieldCardRateTests
{
    private const int Sections = 8;
    private const double Kmh = 8;

    private ConfigurationStore _config = null!;
    private CoverageMapService _coverage = null!;
    private SectionControlService _sections = null!;
    private MainViewModel _vm = null!;
    private AgOpenWeb.Services.Fields.FieldProgressService _progress = null!;
    private double _northing;
    private int _tenths; // of a second driven or stood

    [SetUp]
    public void SetUp()
    {
        _config = new ConfigurationStore();
        ConfigurationStore.SetInstance(_config);
        _config.NumSections = Sections;
        for (int i = 0; i < Sections; i++) _config.Tool.SetSectionWidth(i, 100);
        _config.Tool.Offset = 0;
        _config.Tool.IsSectionsNotZones = true;
        _coverage = new CoverageMapService(_config);
        _coverage.SetFieldBounds(-200, 200, -200, 200);
        _sections = new SectionControlService(Substitute.For<IToolPositionService>(), _coverage, _config);
        var b = new MainViewModelBuilder { SectionControlService = _sections };
        b.CoverageMapService.ActualAreaCovered.Returns(_ => _coverage.ActualAreaCovered);
        b.CoverageMapService.TotalWorkedArea.Returns(_ => _coverage.TotalWorkedArea);
        _vm = b.Build();
        _progress = b.FieldProgress;
        _northing = 0;
        _tenths = 0;
        _progress.SampleJobPace(0);
    }

    [TearDown]
    public void TearDown() => ConfigurationStore.SetInstance(new ConfigurationStore());

    /// <summary>Drive north at <paramref name="kmh"/> (backwards below 0), a fix every 0.1 s and the service's sample
    /// every second, the speed read off by <paramref name="jolt"/> of itself on every other fix.</summary>
    private void Drive(double metres, double kmh = Kmh, double jolt = 0)
    {
        double step = kmh / 3.6 * 0.1;
        int steps = (int)System.Math.Round(metres / System.Math.Abs(step));
        for (int k = 0; k < steps; k++)
        {
            _northing += step;
            double speed = kmh / 3.6 * (1 + (_tenths / 10 % 2 == 0 ? jolt : -jolt));
            Tick(speed);
        }
    }

    private void Stand(int seconds)
    {
        for (int k = 0; k < seconds * 10; k++) Tick(0);
    }

    private void Tick(double speed)
    {
        _vm.State.Vehicle.Speed = speed;
        _sections.Update(new Vec3(0, _northing, 0), 0, 0, speed);
        if (++_tenths % 10 == 0) _progress.SampleJobPace(_tenths / 10);
    }

    [Test]
    public void SectionsOff_RateAndTripAreaStayAtZero()
    {
        _sections.SetAllSections(SectionButtonState.Off);

        Drive(40);

        Assert.Multiple(() =>
        {
            Assert.That(_progress.WorkRateHaPerHour, Is.Zero, "driving with every section off works nothing");
            Assert.That(_coverage.TotalWorkedAreaUser, Is.Zero, "the trip area counts only painted ground");
        });
    }

    [Test]
    public void HalfTheBoomOn_CountsHalf_AndOffAgainStopsCounting()
    {
        _sections.SetAllSections(SectionButtonState.Off);
        for (int i = 0; i < 4; i++) _sections.SetSectionState(i, SectionButtonState.On);

        Drive(40);
        double rateOn = _progress.WorkRateHaPerHour, tripOn = _coverage.TotalWorkedAreaUser;

        _sections.SetAllSections(SectionButtonState.Off);
        Drive(40);

        Assert.Multiple(() =>
        {
            Assert.That(rateOn, Is.EqualTo(4 * Kmh * 0.1).Within(0.03), "4 m on at 8 km/h: 3.2 ha/h, not the 8 m boom's 6.4");
            Assert.That(tripOn, Is.EqualTo(4 * 40).Within(4 * 40 * 0.05), "4 m over 40 m");
            Assert.That(_progress.WorkRateHaPerHour, Is.Zero, "all off again");
            Assert.That(_coverage.TotalWorkedAreaUser, Is.EqualTo(tripOn).Within(1e-9), "nothing more with the sections off");
        });
    }

    [Test]
    public void A_speed_that_jumps_with_every_jolt_leaves_the_rate_alone()
    {
        // The receiver's speed 15 % up one second and 15 % down the next, the ground worked the same.
        _sections.SetAllSections(SectionButtonState.On);
        Drive(80);

        double least = double.MaxValue, most = 0;
        for (int second = 0; second < 40; second++)
        {
            Drive(Kmh / 3.6, jolt: 0.15);
            least = System.Math.Min(least, _progress.WorkRateHaPerHour);
            most = System.Math.Max(most, _progress.WorkRateHaPerHour);
        }

        Assert.Multiple(() =>
        {
            Assert.That(least, Is.EqualTo(6.4).Within(0.07), "8 m at 8 km/h: 6.4 ha/h (the instant rate went from 5.4 to 7.4)");
            Assert.That(most, Is.EqualTo(6.4).Within(0.07));
        });
    }

    [Test]
    public void Standing_and_a_turn_with_the_sections_off_are_not_in_it()
    {
        _sections.SetAllSections(SectionButtonState.On);
        Drive(80);
        Stand(20);
        Assert.That(_progress.WorkRateHaPerHour, Is.Zero, "standing with the sections on");
        _sections.SetAllSections(SectionButtonState.Off);
        Drive(40); // the turn
        Assert.That(_progress.WorkRateHaPerHour, Is.Zero);

        _sections.SetAllSections(SectionButtonState.On);
        for (int second = 0; second < 40; second++)
        {
            Drive(Kmh / 3.6);
            // The first second or two of the pass, sections just on, take the rate of the pass before.
            Assert.That(_progress.WorkRateHaPerHour, Is.EqualTo(6.4).Within(0.07), $"second {second} of the next pass");
        }
    }

    [Test]
    public void Reversing_WithSectionsOnByHand_CountsTheGroundWorked()
    {
        _sections.SetAllSections(SectionButtonState.On);
        Drive(40, -Kmh);

        Assert.That(_progress.WorkRateHaPerHour, Is.EqualTo(Sections * Kmh * 0.1).Within(0.07));
    }

    [Test]
    public void ASectionLeftOnPastTheConfiguredCount_IsNotCounted()
    {
        _sections.SetAllSections(SectionButtonState.On);
        Drive(40);
        _config.NumSections = 2;
        _sections.SectionStates[5].IsOn = true; // as if the count was cut with it on
        Drive(40);

        Assert.That(_progress.WorkRateHaPerHour, Is.EqualTo(2 * Kmh * 0.1).Within(0.03),
            "the two configured sections only, and nothing of the eight worked with before");
    }

    [Test]
    public void The_applied_area_deleted_or_the_field_closed_starts_the_rate_again()
    {
        _progress.Open();
        _sections.SetAllSections(SectionButtonState.On);
        Drive(80);
        Assert.That(_progress.WorkRateHaPerHour, Is.EqualTo(6.4).Within(0.07));

        _progress.AppliedAreaDeleted();
        Assert.That(_progress.WorkRateHaPerHour, Is.Zero, "the applied area deleted");
        Drive(20, Kmh / 2);
        Assert.That(_progress.WorkRateHaPerHour, Is.EqualTo(3.2).Within(0.1), "only what was driven since");

        _progress.Close();
        Assert.That(_progress.WorkRateHaPerHour, Is.Zero, "the field closed");
    }

    [Test]
    public void The_Stats_pages_rate_writes_an_hour_as_h()
    {
        // The status bar's Stats page ("... Rate 6.4 ha/h"): the SI symbol for an hour, not "hr" (a tester, 12 Dec 2026).
        _vm.State.Vehicle.Speed = Kmh / 3.6;
        Assert.That(_vm.WorkRateDisplay, Does.EndWith(" ha/h"));
        _config.IsMetric = false;
        Assert.That(_vm.WorkRateDisplay, Does.EndWith(" ac/h"));
    }
}
