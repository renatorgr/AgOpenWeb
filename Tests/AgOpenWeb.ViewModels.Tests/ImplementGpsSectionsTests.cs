// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.GPS;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Implement;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// A trailed implement's sections and painted area placed where its own GPS puts it (fork only; Network IO › Implement
/// GPS › <i>Sections and painting where it really is</i>): the heading <see cref="ImplementGpsService"/> hands the control
/// tick (<see cref="ImplementSectionHeading"/>), from the fixes it trusts, eased as the tractor drives. Where the control
/// tick puts the sections with it: <c>ImplementSectionsControlTickTests</c> (Services); the rule itself:
/// <c>ImplementSectionPlacementTests</c> (Models).
/// </summary>
[TestFixture, NonParallelizable] // UDP 9990, the data folder
public class ImplementGpsSectionsTests
{
    private ConfigurationStore _config = null!;
    private ImplementGpsService _service = null!;
    private string _dataRoot = null!;
    private string? _dataRootBefore;
    private LocalPlane _plane = null!;
    private readonly long _arrivedBase = Environment.TickCount64 - 10_000_000;

    // the model's working centre 3 m behind the pin: a drill sliding 8 cm left is turned 1.53 degrees clockwise
    private const double Behind = 3.0;
    private static readonly double LeftEightCmDeg = Math.Atan2(0.08, Behind) * 180 / Math.PI;

    [SetUp]
    public void SetUp()
    {
        _dataRootBefore = Environment.GetEnvironmentVariable(AppDataRoot.EnvVar);
        _dataRoot = Path.Combine(Path.GetTempPath(), "aow-implsect-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataRoot);
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, _dataRoot);
        _config = new ConfigurationStore();
        _service = new ImplementGpsService(_config, new InlineUiDispatcher(),
            new RecordingTimerFactory(new List<ManualUiTimer>()), NullLogger<ImplementGpsService>.Instance);
        _config.Tool.IsToolTrailing = true;
        _config.Tool.IsToolTBT = false;
        _config.Tool.IsToolRearFixed = false;
        _config.Tool.IsToolFrontFixed = false;
        _config.Tool.TrailingHitchLength = Behind;
        _config.Tool.TrailingToolToPivotLength = 0;
        _config.Connections.ImplementGpsAntennaHeight = 0;   // no roll term: the antenna is where the implement works
        _config.Connections.ImplementGpsSections = true;
        _config.Connections.ImplementGpsEnabled = true;
        _service.StatusTick();
        Assert.That(_service.View.Listening, Is.True, _service.View.Error);
        _plane = new LocalPlane(new Wgs84(39.0 + 7.2345678 / 60, -(8.0 + 51.6789012 / 60)), new SharedFieldProperties());
        _service.SetLocalPlane(_plane);
    }

    [TearDown]
    public void TearDown()
    {
        _service.Dispose();
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, _dataRootBefore);
        try { Directory.Delete(_dataRoot, true); } catch (IOException) { }
    }

    private double TurnDeg => _service.SectionHeading.DiffRadAt(Environment.TickCount64) * 180 / Math.PI;

    // One tenth of a second at 7.2 km/h north on x = 0: the tractor's fix, then the board's of the same instant with
    // its antenna on the implement's working centre, slipM right of the model's (NaN: not heard), and both drained.
    // Standing, the receivers' noise moves the fix noiseM one way and the other, and the speed read is 0.03 m/s.
    private void Drive(int tenths, double slipM, int boardQuality = 4, int tractorQuality = 4, bool moving = true,
        double noiseM = 0)
    {
        double n = moving ? tenths * 0.2 : tenths % 2 == 0 ? noiseM : -noiseM;   // the pivot
        TractorFix(tenths, n, moving ? 2 : 0.03, tractorQuality);
        if (!double.IsNaN(slipM)) HearTheBoard(tenths, n - 2 - Behind, slipM, boardQuality);
        _service.StatusTick();
    }

    // valid false: a fix the fix checks turned down (not for its corrections' age); plane: the plane the cycle's metres
    // are in (null: not named)
    private void TractorFix(int tenths, double north, double speed, int quality = 4, bool valid = true,
        LocalPlane? plane = null) =>
        _service.OnCycle(new GpsCycleResult
        {
            GpsValid = valid, Plane = plane, IsToolPositionReady = true,
            FixTimeCentiseconds = (10 * 3600 + 15 * 60) * 100 + tenths * 10,
            Easting = 0, Northing = north, Heading = 0, Speed = speed, FixQuality = quality,
            HitchEasting = 0, HitchNorthing = north - 2, ToolEasting = 0, ToolNorthing = north - 2 - Behind,
            ToolHeadingRadians = 0,
        });

    private void HearTheBoard(int tenths, double north, double east, int quality, long? arrivedMs = null)
    {
        var at = _plane.ConvertGeoCoordToWgs84(new GeoCoord(north, east));
        double secs = 15 * 60 + tenths / 10.0;
        int min = (int)(secs / 60);
        double sec = secs - min * 60, lat = at.Latitude, lon = -at.Longitude;
        string body = string.Create(CultureInfo.InvariantCulture,
            $"PAOGI,10{min:00}{sec:00.00},{(int)lat:00}{(lat - (int)lat) * 60:00.0000000},N,{(int)lon:000}{(lon - (int)lon) * 60:00.0000000},W,{quality},30,0.5,85.1,0.8,7.2,0.0,0.0,0.0,0,W1");
        byte sum = 0;
        foreach (char ch in body) sum ^= (byte)ch;
        _service.Hear(Encoding.ASCII.GetBytes("$" + body + "*" + sum.ToString("X2", CultureInfo.InvariantCulture) + "\r\n"),
            arrivedMs ?? _arrivedBase + tenths * 100L);
    }

    [Test]
    public void A_drill_sliding_left_has_its_sections_turned_to_where_it_works_as_the_tractor_drives()
    {
        Drive(0, slipM: -0.08);
        Drive(1, slipM: -0.08);
        Assert.That(TurnDeg, Is.GreaterThan(0).And.LessThanOrEqualTo(ImplementSectionPlacement.RateDegPerM * 0.2 + 1e-9),
            "eased in: no step in the painted area");

        for (int t = 2; t < 50; t++) Drive(t, slipM: -0.08);   // 10 m

        var v = _service.SectionsView;
        Assert.Multiple(() =>
        {
            Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg).Within(0.01), "turned clockwise about the pin");
            Assert.That(v.On, Is.True);
            Assert.That(v.Following, Is.True);
            Assert.That(v.DiffDeg, Is.EqualTo(LeftEightCmDeg).Within(0.01));
            Assert.That(v.AcrossM, Is.EqualTo(-0.08).Within(0.001), "8 cm left of the model, as its GPS says");
        });
    }

    [Test]
    public void With_the_option_off_the_sections_stay_the_models()
    {
        _config.Connections.ImplementGpsSections = false;
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);
        Assert.Multiple(() =>
        {
            Assert.That(TurnDeg, Is.EqualTo(0));
            Assert.That(_service.SectionsView.On, Is.False);
            Assert.That(_service.SectionsView.Following, Is.False);
            Assert.That(_service.View.HasPose, Is.True, "the implement is still heard and drawn");
        });
    }

    [TestCase(5, 4, TestName = "The_implements_receiver_not_RTK_fixed_gives_the_sections_back_to_the_model")]
    [TestCase(4, 5, TestName = "The_tractors_receiver_not_RTK_fixed_gives_the_sections_back_to_the_model")]
    public void A_receiver_not_RTK_fixed_gives_the_sections_back_to_the_model(int boardQuality, int tractorQuality)
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);
        Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg).Within(0.01));

        // a second with no fix trusted: still followed, then eased back as the tractor drives (no jump)
        for (int t = 50; t < 59; t++) Drive(t, slipM: -0.08, boardQuality, tractorQuality);
        Assert.That(_service.SectionsView.Following, Is.True, "0.9 s");
        for (int t = 59; t < 62; t++) Drive(t, slipM: -0.08, boardQuality, tractorQuality);
        Assert.That(_service.SectionsView.Following, Is.False, "1.1 s with nothing trusted");
        Assert.That(TurnDeg, Is.GreaterThan(0), "eased back, not dropped");
        for (int t = 62; t < 70; t++) Drive(t, slipM: -0.08, boardQuality, tractorQuality);
        Assert.That(TurnDeg, Is.EqualTo(0), "back on the model");
    }

    [Test]
    public void An_implement_not_heard_gives_the_sections_back_to_the_model()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);
        for (int t = 50; t < 70; t++) Drive(t, slipM: double.NaN);
        Assert.Multiple(() =>
        {
            Assert.That(_service.SectionsView.Following, Is.False);
            Assert.That(TurnDeg, Is.EqualTo(0));
        });
    }

    [Test]
    public void A_measure_past_fifteen_degrees_is_not_a_slope_and_the_model_is_used()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -1.0);   // 18 degrees off the model
        Assert.Multiple(() =>
        {
            Assert.That(_service.View.HasPose, Is.True);
            Assert.That(_service.SectionsView.Following, Is.False);
            Assert.That(TurnDeg, Is.EqualTo(0));
        });
    }

    [Test]
    public void Standing_still_the_sections_do_not_move()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08, moving: false);
        Assert.Multiple(() =>
        {
            Assert.That(_service.SectionsView.Following, Is.True, "measured");
            Assert.That(TurnDeg, Is.EqualTo(0), "but not moved: the tractor stands");
        });
    }

    // Sourcery on fork #654: the way between two fixes was counted standing too, and the noise moved the sections.
    [Test]
    public void Standing_still_the_receivers_noise_does_not_move_the_sections()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08, moving: false, noiseM: 0.02);
        Assert.Multiple(() =>
        {
            Assert.That(_service.SectionsView.Following, Is.True, "measured");
            Assert.That(TurnDeg, Is.EqualTo(0), "4 cm from one fix to the next, 50 times: not a way driven");
        });
    }

    // Sourcery on fork #654: the fix moved by hand, or fixes lost, counted as a metre driven.
    [Test]
    public void A_jump_of_the_fix_is_no_way_driven()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);
        Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg).Within(0.01));
        _config.Connections.ImplementGpsSections = false;   // eases back to the model as the tractor drives

        TractorFix(50, 109.8, 2);   // 100 m on in a tenth of a second
        Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg).Within(0.01), "a jump");
        TractorFix(51, 110.0, 2);
        Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg - ImplementSectionPlacement.RateDegPerM * 0.2).Within(0.01),
            "then 20 cm driven");
    }

    // Sourcery on fork #654: another field kept the last field's measure, fresh for up to a second, and its turn: made
    // against the last field's north, it was handed to the control tick in the new one.
    [Test]
    public void Another_field_puts_the_sections_on_the_model_at_once_with_every_measure_forgotten()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);
        Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg).Within(0.01));

        _service.SetLocalPlane(new LocalPlane(new Wgs84(39.2, -8.9), new SharedFieldProperties()));
        Assert.Multiple(() =>
        {
            Assert.That(TurnDeg, Is.EqualTo(0), "at once");
            Assert.That(_service.SectionsView.Following, Is.False);
        });
        TractorFix(50, 106.8, 2);
        TractorFix(51, 107.0, 2);
        Assert.Multiple(() =>
        {
            Assert.That(TurnDeg, Is.EqualTo(0), "nothing measured in this field yet");
            Assert.That(_service.SectionsView.Following, Is.False);
        });
    }

    // Sourcery on fork #654: a GPS cycle that started before another field's plane was pushed finishes in the last
    // plane's metres and reaches the service after the push; kept, it was paired with the board's fix of its instant,
    // solved in the new plane, and the sections followed that pose.
    [Test]
    public void A_tractor_fix_of_the_last_fields_plane_is_left_out()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);
        var last = _plane;
        _plane = new LocalPlane(new Wgs84(39.2, -8.9), new SharedFieldProperties());
        _service.SetLocalPlane(_plane);

        HearTheBoard(50, 10 - 2 - Behind, -0.08, 4);
        TractorFix(50, 10, 2, plane: last);   // finished in the last field's plane, after the push
        _service.StatusTick();
        Assert.Multiple(() =>
        {
            Assert.That(_service.View.HasPose, Is.False, "not paired with a tractor fix in the last field's metres");
            Assert.That(_service.SectionsView.Following, Is.False);
        });

        HearTheBoard(51, 10.2 - 2 - Behind, -0.08, 4);
        TractorFix(51, 10.2, 2, plane: _plane);   // the plane in use
        _service.StatusTick();
        Assert.That(_service.View.HasPose, Is.True, "a fix of the plane in use is taken");
    }

    // Sourcery on fork #654: a fix the fix checks turned down still measured the way driven, and eased the sections.
    [Test]
    public void A_fix_the_checks_turn_down_drives_nothing()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);   // the last fix at 9.8 m
        _config.Connections.ImplementGpsSections = false;   // eases back to the model as the tractor drives
        double before = TurnDeg;
        Assert.That(before, Is.EqualTo(LeftEightCmDeg).Within(0.01));

        TractorFix(50, 10.0, 2, valid: false);
        Assert.That(TurnDeg, Is.EqualTo(before).Within(1e-9), "not a way driven");
        TractorFix(51, 10.2, 2);
        Assert.That(TurnDeg, Is.EqualTo(before - ImplementSectionPlacement.RateDegPerM * 0.4).Within(1e-9),
            "the way from the last fix taken");
    }

    // Sourcery on fork #654: switched off and on again within the second, a measure of the last session was still fresh
    // by its receiver's time and was followed again before a fix of this one.
    [Test]
    public void Switched_off_and_on_again_the_last_sessions_measure_is_not_followed()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);
        Assert.That(_service.SectionsView.Following, Is.True);

        _config.Connections.ImplementGpsEnabled = false;
        _service.StatusTick();
        Assert.That(_service.SectionsView.Following, Is.False, "switched off");
        _config.Connections.ImplementGpsEnabled = true;
        _service.StatusTick();
        Assert.That(_service.View.Listening, Is.True, _service.View.Error);

        TractorFix(50, 10.0, 2);   // a tenth of a second after the last measure, and no fix of the board yet
        Assert.Multiple(() =>
        {
            Assert.That(_service.SectionsView.Following, Is.False, "nothing measured in this session yet");
            Assert.That(TurnDeg, Is.LessThan(LeftEightCmDeg), "easing back to the model, not followed again");
        });
    }

    // Sourcery on fork #654: the measures a cycle's drain took beside the tractor fixes kept before another tool profile
    // came into use, not yet stepped, were left there when nothing had been measured before, and became the new
    // implement's at the next step.
    [Test]
    public void A_measure_taken_as_another_implement_comes_into_use_is_not_its_measure()
    {
        HearTheBoard(0, -2 - Behind, -0.08, 4);   // the board's fix first, its tractor fix still to come
        _config.ActiveToolProfileName = "Another drill";
        TractorFix(0, 0, 2);   // paired and taken in this cycle's drain, then the change is seen
        _service.StatusTick();
        Assert.That(_service.View.HasPose, Is.True, "the board's fix was paired");
        TractorFix(1, 0.2, 2);
        Assert.That(_service.SectionsView.Following, Is.False, "nothing measured on the implement now in use");
    }

    // Sourcery on fork #654: a fix of the board queued before another implement came into use, still waiting for its
    // tractor fix when the change was seen, was paired with the next one and followed by the new implement's sections.
    [Test]
    public void A_board_fix_queued_before_another_implement_is_written_and_not_followed()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);
        Assert.That(_service.SectionsView.Following, Is.True);

        HearTheBoard(50, 10 - 2 - Behind, -0.08, 4, Environment.TickCount64);   // heard now: it waits for its tractor fix
        _config.ActiveToolProfileName = "Another drill";
        _service.StatusTick();   // the change seen; the board's fix waits for its tractor fix
        Assert.That(TurnDeg, Is.EqualTo(0));
        TractorFix(50, 10, 2);   // paired now
        Assert.That(_service.View.HasPose, Is.True, "solved and written as any");
        TractorFix(51, 10.2, 2);
        Assert.That(_service.SectionsView.Following, Is.False, "the last implement's fix is not this one's measure");

        for (int t = 52; t < 102; t++) Drive(t, slipM: -0.08);   // heard after the change: the new implement's own
        Assert.Multiple(() =>
        {
            Assert.That(_service.SectionsView.Following, Is.True);
            Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg).Within(0.01));
        });
    }

    // Sourcery on fork #654: the line in Network IO left the tool's offset out.
    [Test]
    public void Where_the_sections_go_is_told_with_the_tools_offset()
    {
        _config.Tool.Offset = 1.0;   // the sections laid 1 m right of the working centre
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);
        var v = _service.SectionsView;
        double d = v.DiffDeg * Math.PI / 180;
        Assert.That(v.Following, Is.True);
        Assert.That(v.AcrossM, Is.EqualTo(1.0 * (Math.Cos(d) - 1) - Behind * Math.Sin(d)).Within(1e-9));
    }

    [Test]
    public void Switched_off_while_followed_the_sections_ease_back_as_the_tractor_drives()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);
        Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg).Within(0.01));

        _config.Connections.ImplementGpsSections = false;
        _service.StatusTick();
        Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg).Within(0.01), "not moved by switching off");
        Drive(50, slipM: -0.08);
        Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg - ImplementSectionPlacement.RateDegPerM * 0.2).Within(0.01));
        for (int t = 51; t < 60; t++) Drive(t, slipM: -0.08);
        Assert.That(TurnDeg, Is.EqualTo(0));

        // the implement's GPS switched off altogether: the listener stops, a turn still eases back with the tractor's fixes
        _config.Connections.ImplementGpsSections = true;
        for (int t = 60; t < 110; t++) Drive(t, slipM: -0.08);
        Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg).Within(0.01));
        _config.Connections.ImplementGpsEnabled = false;
        _service.StatusTick();
        Assert.That(_service.View.Listening, Is.False);
        for (int t = 110; t < 120; t++) Drive(t, slipM: double.NaN);
        Assert.That(TurnDeg, Is.EqualTo(0));
    }

    [Test]
    public void A_tool_that_is_not_trailed_or_another_implement_is_the_model_at_once()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);
        Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg).Within(0.01));

        _config.Tool.IsToolTrailing = false;
        _config.Tool.IsToolRearFixed = true;
        _service.StatusTick();
        Assert.Multiple(() =>
        {
            Assert.That(TurnDeg, Is.EqualTo(0), "a fixed tool is not turned about a pin");
            Assert.That(_service.SectionsView.Following, Is.False);
            // Sourcery on fork #654: Network IO said the option was on and looking for fixes RTK fixed
            Assert.That(_service.SectionsView.On, Is.False, "the option is not in use with a tool that is not trailed");
        });

        _config.Tool.IsToolRearFixed = false;
        _config.Tool.IsToolTrailing = true;
        for (int t = 50; t < 100; t++) Drive(t, slipM: -0.08);
        Assert.That(TurnDeg, Is.EqualTo(LeftEightCmDeg).Within(0.01));

        _config.ActiveToolProfileName = "Another drill";
        _service.StatusTick();
        Assert.That(TurnDeg, Is.EqualTo(0), "another implement does not take this one's measures");
    }

    [Test]
    public void A_turn_not_set_again_for_two_seconds_is_not_used()
    {
        for (int t = 0; t < 50; t++) Drive(t, slipM: -0.08);
        long now = Environment.TickCount64;
        Assert.That(_service.SectionHeading.DiffRadAt(now), Is.Not.EqualTo(0));
        Assert.That(_service.SectionHeading.DiffRadAt(now + ImplementSectionHeading.StaleMs + 50), Is.EqualTo(0),
            "the host loop held up, the tractor's GPS silent: the control tick goes back to the model");
    }
}
