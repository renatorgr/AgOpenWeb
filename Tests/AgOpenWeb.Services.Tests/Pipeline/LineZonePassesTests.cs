// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Guidance;
using AgOpenWeb.Models.Pipeline;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services;
using AgOpenWeb.Services.AutoSteer;
using AgOpenWeb.Services.Coverage;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Pipeline;
using AgOpenWeb.Services.Section;
using AgOpenWeb.Services.Tool;
using AgOpenWeb.Services.Track;
using AgOpenWeb.Services.YouTurn;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// A line's zone in the GPS cycle (fork only; Fork Extras › A zone for each line): with AutoSteer off the pass shown is
/// one of the zone's (the nearest of them when the tractor is outside it), and the extra guidelines and the tram passes
/// highlighted are made only for the zone's passes. The pass AutoSteer steers on is never moved by it.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton.
public class LineZonePassesTests
{
    private GpsService _gpsService = null!;
    private GpsPipelineService _pipeline = null!;
    private List<GpsCycleResult> _results = null!;

    // The tractor's place east of the origin, in degrees of longitude per metre at 43.7128° N.
    private const double LonPerMetre = 1.0 / (111_320.0 * 0.72286);

    [SetUp]
    public void SetUp()
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        var config = ConfigurationStore.Instance;
        config.Vehicle.AntennaPivot = 0;
        config.Vehicle.AntennaOffset = 0;
        config.Vehicle.AntennaHeight = 0;
        config.Tool.Width = 3;
        config.NumSections = 1;
        config.Tool.SetSectionWidth(0, 300);
        config.Tool.Offset = 0;
        config.Tool.Overlap = 0;
        config.Tram.TramWidth = 6; // every other pass
        config.Tram.HighlightPasses = true;
        config.Display.ExtraGuidelines = true;
        config.Display.ExtraGuidelinesCount = 3;

        _gpsService = new GpsService();
        _gpsService.Start();

        var toolPosition = new ToolPositionService(config);
        var coverage = new CoverageMapService(config);
        var sectionControl = new SectionControlService(toolPosition, coverage, config);
        var autoSteer = new AutoSteerService(new TrackGuidanceService(),
            Substitute.For<IUdpCommunicationService>(), _gpsService, config);

        var headingFusion = Substitute.For<IGpsHeadingFusionService>();
        headingFusion.FuseHeading(Arg.Any<double>(), Arg.Any<double>(), Arg.Any<bool>(),
                Arg.Any<double>(), Arg.Any<double>(), Arg.Any<double>(), Arg.Any<bool>())
            .Returns(ci => ci.ArgAt<double>(0));

        _pipeline = new GpsPipelineService(
            _gpsService, toolPosition, new TrackGuidanceService(),
            sectionControl, coverage, autoSteer,
            new YouTurnGuidanceService(),
            new YouTurnStateMachine(
                new YouTurnCreationService(NullLogger<YouTurnCreationService>.Instance,
                    Substitute.For<AgOpenWeb.Services.Geometry.IPolygonOffsetService>(), config),
                new YouTurnPathingService(NullLogger<YouTurnPathingService>.Instance, config),
                NullLogger<YouTurnStateMachine>.Instance, config),
            Substitute.For<IAudioService>(),
            new PipelineIntents(),
            headingFusion,
            NullLogger<GpsPipelineService>.Instance,
            config,
            new PositionEstimator());

        _pipeline.SetLocalPlane(new LocalPlane(new Wgs84(43.7128, -74.006), new SharedFieldProperties()));
        _pipeline.SynchronousMode = true;
        _pipeline.Start();

        _results = new List<GpsCycleResult>();
        _pipeline.CycleCompleted += r => _results.Add(r);
    }

    [TearDown]
    public void TearDown()
    {
        _pipeline.Stop();
        _gpsService.Stop();
    }

    // The tractor east of the origin heading north, on pass `pass` of `track` (AutoSteer on) or wherever it is (off).
    private GuidanceSnapshot Cycle(Models.Track.Track track, int pass, bool engaged, double eastM)
    {
        _pipeline.SetActiveTrack(track, passNumber: pass, nudgeOffset: 0);
        _pipeline.SetAutoSteerEngaged(engaged);
        for (int i = 0; i < 3; i++)
            _gpsService.UpdateGpsData(new GpsData
            {
                CurrentPosition = new Position
                    { Latitude = 43.7128, Longitude = -74.006 + eastM * LonPerMetre, Heading = 0, Speed = 3 },
                FixQuality = 4,
                IsValid = true,
            });
        return _results[^1].Guidance!;
    }

    // An AB line north through the origin, with a zone of 1 pass of 3 m left and 3 right: passes -1 (1L) to 2 (3R).
    private static Models.Track.Track ZonedLine(bool zone = true) => new()
    {
        Name = "AB",
        Points = new List<Vec3> { new(0, -100, 0), new(0, 100, 0) },
        Type = Models.Track.TrackType.ABLine,
        Zone = zone ? new Models.Track.TrackZone(1, 3, 20, 3) : null,
    };

    // Where a pass of a 3 m implement is across the line: its middle (n + ½) × 3 m right of it.
    private static double Across(IReadOnlyList<Vec3> line) => Math.Round(line.Average(p => p.Easting), 2);

    // The pass shown is picked again only after a while, so each place is a test of its own.
    [TestCase(4.6, 4.5, TestName = "In the zone the pass shown is where the tractor is (2R)")]
    [TestCase(29, 7.5, TestName = "29 m right the pass shown is the zone's last (3R), not 10R")]
    [TestCase(-20, -1.5, TestName = "20 m left the pass shown is the zone's first (1L)")]
    public void With_AutoSteer_off_the_pass_shown_is_the_zone_s_nearest_to_the_tractor(double eastM, double shownAcross)
    {
        Assert.That(Across(Cycle(ZonedLine(), 0, engaged: false, eastM: eastM).DisplayTrack!.Points), Is.EqualTo(shownAcross));
    }

    [Test]
    [TestCase(false, TestName = "Without a zone the nearest pass anywhere is shown")]
    [TestCase(true, TestName = "With Fork Extras' line zones off the nearest pass anywhere is shown")]
    public void Without_a_zone_or_with_the_extra_off_the_nearest_pass_anywhere_is_shown(bool zoneButExtraOff)
    {
        if (zoneButExtraOff) ConfigurationStore.Instance.ForkExtras.Off |= ForkExtra.LineZones;
        Assert.That(Across(Cycle(ZonedLine(zone: zoneButExtraOff), 0, engaged: false, eastM: 29).DisplayTrack!.Points),
            Is.EqualTo(28.5), "10R, as official");
    }

    [Test]
    public void The_pass_AutoSteer_steers_on_is_never_moved_into_the_zone()
    {
        var g = Cycle(ZonedLine(), 9, engaged: true, eastM: 28.5); // 10R, outside the zone
        Assert.Multiple(() =>
        {
            Assert.That(g.HowManyPathsAway, Is.EqualTo(9));
            Assert.That(g.CrossTrackError, Is.EqualTo(0).Within(0.05), "steered on 10R, where it is");
        });
    }

    [Test]
    public void The_extra_guidelines_and_the_tram_passes_are_made_only_for_the_zone_s_passes()
    {
        var g = Cycle(ZonedLine(), 0, engaged: false, eastM: 1.6); // on 1R
        Assert.Multiple(() =>
        {
            Assert.That(g.GuideLines!.Select(Across).OrderBy(x => x), Is.EqualTo(new[] { -1.5, 4.5, 7.5 }),
                "1L, 2R and 3R; not 2L, 3L nor 4R");
            Assert.That(g.TramPasses!.Lines.Select(Across).OrderBy(x => x), Is.EqualTo(new[] { 7.5 }),
                "every other pass from 1R in the zone: 3R beside 1R, the pass shown");
        });
        var free = Cycle(ZonedLine(zone: false), 0, engaged: false, eastM: 1.6);
        Assert.That(free.GuideLines!.Count, Is.EqualTo(6), "without a zone 3 each side");
    }
}
