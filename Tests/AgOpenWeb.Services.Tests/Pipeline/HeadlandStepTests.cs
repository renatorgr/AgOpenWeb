// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Pipeline;
using NSubstitute;

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// The tool in the headland (the hydraulic lift and the tram lights) and the distance to the headland line
/// (CodeRabbit on fork #914). Fork first.
/// </summary>
[TestFixture]
public class HeadlandStepTests
{
    private const double Width = 12;
    private HeadlandStep _step = null!;
    private ConfigurationStore _config = null!;

    [SetUp]
    public void SetUp()
    {
        _config = new ConfigurationStore();
        _config.Machine.LookAhead = 2;
        var sections = Substitute.For<ISectionControlService>();
        sections.NumSections.Returns(1);
        sections.GetSectionWorldPosition(Arg.Any<int>(), Arg.Any<Vec3>(), Arg.Any<double>()).Returns(c =>
        {
            var at = c.ArgAt<Vec3>(1);
            double h = c.ArgAt<double>(2), he = Math.Cos(h) * Width / 2, hn = -Math.Sin(h) * Width / 2;
            return (new Vec2(at.Easting - he, at.Northing - hn), new Vec2(at.Easting + he, at.Northing + hn));
        });
        _step = new HeadlandStep(_config, sections);
    }

    private static List<Vec3> Ring(params (double E, double N)[] points)
    {
        var ring = new List<Vec3>();
        foreach (var (e, n) in points) ring.Add(new Vec3(e, n, 0));
        return ring;
    }

    [Test]
    public void A_strip_of_crop_under_the_tool_between_its_middle_and_an_end_is_not_the_headland()
    {
        // A 12 m tool looked at in three columns, 6 m apart: the lift was told to raise over the 2 m of crop.
        var strip = Ring((1, -100), (3, -100), (3, 100), (1, 100));

        Assert.That(_step.IsToolInHeadland(new Vec3(0, 0, 0), 0, 2, strip, headlandOn: true), Is.False);
        Assert.That(_step.IsToolInHeadland(new Vec3(-10, 0, 0), 0, 2, strip, headlandOn: true), Is.True, "beside it");
    }

    [Test]
    public void Crop_behind_the_tool_or_past_the_look_ahead_is_not_in_the_band()
    {
        var ahead = Ring((-50, 3), (50, 3), (50, 3.4), (-50, 3.4)); // 0.4 m of crop, 3 m ahead of the tool at N 0

        Assert.Multiple(() =>
        {
            Assert.That(_step.IsToolInHeadland(new Vec3(0, 0, 0), 0, 2, ahead, true), Is.False, "3 m ahead, 4 m looked at");
            Assert.That(_step.IsToolInHeadland(new Vec3(0, 0, 0), 0, 1, ahead, true), Is.True, "slower: 2 m looked at");
            Assert.That(_step.IsToolInHeadland(new Vec3(0, 4, 0), 0, 2, ahead, true), Is.True, "behind the tool");
            Assert.That(_step.IsToolInHeadland(new Vec3(0, 0, 0), 0, 0, ahead, true), Is.True, "standing");
        });
    }

    [Test]
    public void The_answer_is_that_of_every_place_in_the_band()
    {
        // As AgOpenGPS looks at it, pixel by pixel: a place every 0.1 m of the band, on crops of any shape.
        var random = new Random(914);
        int inHeadland = 0, close = 0;
        for (int i = 0; i < 300; i++)
        {
            var crop = new List<Vec3>();
            int corners = random.Next(3, 9);
            for (int k = 0; k < corners; k++)
            {
                double a = 2 * Math.PI * k / corners, r = 4 + random.NextDouble() * 20;
                crop.Add(new Vec3(r * Math.Sin(a), r * Math.Cos(a), 0));
            }
            var at = new Vec3(random.NextDouble() * 50 - 25, random.NextDouble() * 50 - 25, 0);
            double h = random.NextDouble() * 2 * Math.PI, speed = random.NextDouble() * 5, ahead = speed * 2;
            double depth = 0; // how much of the crop is in the band, by the places in it
            for (double x = -Width / 2; x <= Width / 2; x += 0.1)
                for (double y = 0; y <= ahead; y += 0.1)
                    if (GeometryMath.IsPointInPolygon(crop, new Vec3(at.Easting + x * Math.Cos(h) + y * Math.Sin(h),
                            at.Northing - x * Math.Sin(h) + y * Math.Cos(h), 0))) depth++;

            bool answer = _step.IsToolInHeadland(at, h, speed, crop, headlandOn: true);
            if (answer) inHeadland++;
            if (depth > 0) Assert.That(answer, Is.False, $"case {i}: {depth} places of the band are in the crop");
            else if (!answer) close++; // less than a place of it: the crop's corner between two places
        }
        Assert.That(inHeadland, Is.InRange(50, 250), "both answers are looked at");
        Assert.That(close, Is.LessThan(6));
    }

    [Test]
    public void Another_headland_line_does_not_keep_the_distance_to_the_one_before()
    {
        var at = new Vec3(50, 99, 0);
        _step.Proximity(Ring((0, 0), (100, 0), (100, 100), (0, 100)), at, true, out var near, out _);
        Assert.That(near, Is.EqualTo(1).Within(0.05));

        _step.Proximity(Ring((60, 0), (160, 0), (160, 100), (60, 100)), at, true, out var other, out bool warning);

        Assert.That(other, Is.Null, "the new line is not ahead of the tractor");
        Assert.That(warning, Is.False);
    }
}
