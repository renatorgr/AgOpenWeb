// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Timing;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Pipeline;
using NSubstitute;

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// Every contour strip painted reaches the field's file (CodeRabbit on fork #914): the one painted up to a stop, the one
/// still painted as the field closes, and the ones the disk refused. Fork first.
/// </summary>
[TestFixture]
[NonParallelizable] // Clock.Current
public class ContourStepTests
{
    private TestClock _clock = null!;
    private ContourStep _step = null!;
    private SectionControlState _section = null!;

    [SetUp]
    public void SetUp()
    {
        Clock.Set(_clock = new TestClock());
        var config = new ConfigurationStore();
        config.NumSections = 1;
        config.Tool.SetSectionWidth(0, 600);
        _section = new SectionControlState();
        var sections = Substitute.For<ISectionControlService>();
        sections.SectionStates.Returns(new List<SectionControlState> { _section });
        _step = new ContourStep(config, sections, (_, _) => false, Substitute.For<IAudioService>());
    }

    [TearDown]
    public void TearDown() => Clock.Reset();

    private void Cycle(double north) =>
        _step.ProcessContour(contourOn: false, hasActiveField: true, 0, north, 0, 0, north, 8, false, false, 0, out _);

    /// <summary>Painted from N 0 to N 30, and standing there.</summary>
    private void PaintAndStop()
    {
        _section.IsMappingOn = true;
        for (double n = 0; n <= 30; n += 1.5) Cycle(n);
    }

    [Test]
    public void A_strip_painted_up_to_a_stop_is_there_to_save_while_the_tractor_stands()
    {
        PaintAndStop();
        _section.IsMappingOn = false;
        Cycle(30);
        _clock.Advance(TimeSpan.FromSeconds(1.1));
        Cycle(30);

        Assert.That(_step.HasPending, Is.True);
        Assert.That(_step.TakeContoursToSave(), Has.Count.EqualTo(1));
        Assert.That(_step.TakeContoursToSave(), Is.Empty, "given once");
    }

    [Test]
    public void A_work_switch_that_drops_for_a_tenth_of_a_second_does_not_cut_the_strip()
    {
        PaintAndStop();
        for (double n = 30.2; n <= 45; n += 0.2) // 7 km/h at 10 Hz, a strip's point every metre
        {
            _section.IsMappingOn = (int)(n * 5) % 10 != 3; // off for one fix in two metres, between two points
            _clock.Advance(TimeSpan.FromSeconds(0.1));
            Cycle(n);
        }

        var strips = _step.TakeContoursToSave(closing: true);
        Assert.That(strips, Has.Count.EqualTo(1));
        Assert.That(strips[0], Has.Count.GreaterThan(30), "from N 0 to N 45 in one");
    }

    [Test]
    public void The_field_closing_ends_the_strip_still_painted()
    {
        PaintAndStop();

        Assert.That(_step.TakeContoursToSave(), Is.Empty, "a save on the way leaves it going");
        var closing = _step.TakeContoursToSave(closing: true);
        Assert.That(closing.Single(), Has.Count.GreaterThan(5));
        Assert.That(_step.TakeContoursToSave(closing: true), Is.Empty, "ended once");
    }

    [Test]
    public void Strips_the_disk_refused_go_with_the_next_save_and_not_into_another_field()
    {
        PaintAndStop();
        var refused = _step.TakeContoursToSave(closing: true);
        _step.GiveBackContours(refused);
        _section.IsMappingOn = false;
        Cycle(30);
        _clock.Advance(TimeSpan.FromSeconds(2));
        Cycle(30);
        Assert.That(_step.HasPending, Is.False, "not tried again on every fix");

        var again = _step.TakeContoursToSave();
        Assert.That(again.Single(), Is.SameAs(refused[0]));

        _step.LoadContours(new List<List<Vec3>>()); // closed, another field opened
        _step.GiveBackContours(again);
        Assert.That(_step.TakeContoursToSave(closing: true), Is.Empty);
    }
}
