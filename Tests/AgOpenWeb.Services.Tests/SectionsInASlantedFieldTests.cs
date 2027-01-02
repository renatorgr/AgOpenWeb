// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Section;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The sections go by where they are, whichever way the field lies. The part of a section inside the fence was worked out
/// on its mirror image (right only heading north or south): driving at the end of a field that lies at 45° a 6 m section
/// went off 3 m before the fence, and along an edge heading east the part inside read as the part outside.
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class SectionsInASlantedFieldTests
{
    private SectionControlService _service = null!;
    private double _h;

    // along: metres ahead on the heading, across: metres to the right of it
    private Vec2 At(double along, double across) => new(Math.Sin(_h) * along + Math.Cos(_h) * across, Math.Cos(_h) * along - Math.Sin(_h) * across);

    // A field 200 m long and wide round (0, 0), lying along the heading, and one section 6 m wide.
    private void Field(double headingDeg, bool offWhenOut)
    {
        _h = headingDeg * Math.PI / 180;
        ConfigurationStore.SetInstance(new ConfigurationStore());
        var config = ConfigurationStore.Instance;
        config.NumSections = 1;
        config.Tool.SetSectionWidth(0, 600);
        config.Tool.Offset = 0;
        config.Tool.IsSectionOffWhenOut = offWhenOut;
        var fence = new BoundaryPolygon();
        foreach (var (a, c) in new[] { (-100, -100), (100, -100), (100, 100), (-100, 100) })
        {
            var p = At(a, c);
            fence.Points.Add(new BoundaryPoint(p.Easting, p.Northing, 0));
        }
        fence.UpdateBounds();
        _service = new SectionControlService(Substitute.For<IToolPositionService>(), Substitute.For<ICoverageMapService>(), config);
        _service.SetFieldContext(new AgOpenWeb.Models.Sections.SectionFieldContext(new Boundary { OuterBoundary = fence }, null, true, false));
        _service.SetAllAuto();
        _service.MasterState = SectionMasterState.Auto;
    }

    private bool OnAt(double along, double across)
    {
        for (int i = 0; i < 300; i++)
        {
            var p = At(along, across);
            _service.Update(new Vec3(p.Easting, p.Northing, _h), _h, _h, 2.0);
        }
        return _service.SectionStates[0].IsOn;
    }

    [Test]
    public void The_section_works_up_to_the_fence_ahead([Values(0, 20, 45, 70, 90, 135, 200, 315)] int headingDeg, [Values(true, false)] bool offWhenOut)
    {
        Field(headingDeg, offWhenOut);
        Assert.Multiple(() =>
        {
            Assert.That(OnAt(0, 0), Is.True, "in the middle of the field");
            Assert.That(OnAt(97.5, 0), Is.True, "2.5 m before the fence, half a second from it and more");
            Assert.That(OnAt(101, 0), Is.False, "past the fence");
        });
    }

    [Test]
    public void Along_an_edge_a_section_mostly_in_works_and_one_mostly_out_does_not([Values(0, 20, 45, 70, 90, 135, 200, 270, 315)] int headingDeg, [Values(1, -1)] int side)
    {
        Field(headingDeg, offWhenOut: false);   // half in is in
        Assert.Multiple(() =>
        {
            Assert.That(OnAt(0, 98.5 * side), Is.True, "three quarters in");
            Assert.That(OnAt(0, 0), Is.True);
            Assert.That(OnAt(0, 101.5 * side), Is.False, "a quarter in");
        });
    }
}
