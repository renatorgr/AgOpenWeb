// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Tool;
using AgOpenWeb.Services.Pipeline;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// The guards of a hard fence and a hard obstacle judge where the implement WILL be: they drive the rig on along the
/// curve it steers (<see cref="HardFenceGuard"/>). That place is held here against a rig driven a centimetre at a time by
/// this test itself, for an implement that turns with the tractor, one pulled behind it and one behind a tank, either way
/// and from any heading. Most of that arithmetic could be changed with no test failing (the mutation
/// run of 1 Jan 2027).
/// </summary>
[TestFixture]
public class LookAheadPlaceTests
{
    private const double Ahead = 7.0, Radius = 9.0, Wheelbase = 2.7;
    private static double Rad(double deg) => deg * Math.PI / 180;

    private static IEnumerable<TestCaseData> Rigs()
    {
        foreach (var mount in new[] { ToolMount.FrontFixed, ToolMount.Trailing, ToolMount.TBT })
            foreach (int side in new[] { 1, -1 })
                foreach (double heading in new[] { 0.0, 130, 250 })
                    foreach (string wheels in new[] { "straight", "held", "turning" })
                        foreach (double reach in new[] { 0.0, 3 })
                            yield return new TestCaseData(mount, side, heading, wheels, reach);
    }

    /// <summary>The rig at the start: the tractor at a place of its own, what it pulls already at an angle to it, and the
    /// implement's centre beside and behind the model's (an offset, a centre behind its wheels).</summary>
    private sealed class Rig
    {
        public readonly ToolGeometry G;
        public double E = 31, N = -17, H, TankH, ToolH, TankE, TankN, WheelE, WheelN;
        private readonly double _aheadOf, _right, _turned;

        public Rig(ToolMount mount, double headingDeg, int side, double turnedDeg)
        {
            G = new ToolGeometry(mount, Width: 6, Offset: 0, AttachX: mount == ToolMount.FrontFixed ? 4.5 : -1.7,
                TrailingHitchLength: 4.2, TrailingToolToPivotLength: 1.1, TankTrailingHitchLength: 3.1);
            H = Rad(headingDeg);
            TankH = H - Rad(6) * side;
            ToolH = mount == ToolMount.FrontFixed ? H + Rad(turnedDeg) : TankH - Rad(5) * side;
            (_aheadOf, _right, _turned) = (mount == ToolMount.FrontFixed ? 4.5 : 0.4, 0.9, Rad(turnedDeg));
            var (hE, hN) = Hitch;
            TankE = hE - Math.Sin(TankH) * G.TankTrailingHitchLength; TankN = hN - Math.Cos(TankH) * G.TankTrailingHitchLength;
            var (pE, pN) = Pin;
            WheelE = pE - Math.Sin(ToolH) * G.TrailingHitchLength; WheelN = pN - Math.Cos(ToolH) * G.TrailingHitchLength;
        }

        private (double, double) Hitch => (E + Math.Sin(H) * G.AttachX, N + Math.Cos(H) * G.AttachX);
        private (double, double) Pin => G.Mount == ToolMount.TBT ? (TankE, TankN) : Hitch;

        public Vec3 Centre
        {
            get
            {
                // Turned with the tractor: from the rear axle, in the tractor's own frame; pulled: behind its wheels, in its own.
                double h = G.Mount == ToolMount.FrontFixed ? H : ToolH, e = G.Mount == ToolMount.FrontFixed ? E : WheelE, n = G.Mount == ToolMount.FrontFixed ? N : WheelN;
                double along = G.Mount == ToolMount.FrontFixed ? _aheadOf : _aheadOf - G.TrailingToolToPivotLength;
                return new Vec3(e + along * Math.Sin(h) + _right * Math.Cos(h), n + along * Math.Cos(h) - _right * Math.Sin(h), 0);
            }
        }

        public void Drive(double ds, double curvature)
        {
            E += Math.Sin(H + curvature * ds / 2) * ds; N += Math.Cos(H + curvature * ds / 2) * ds; H += curvature * ds;
            if (G.Mount == ToolMount.FrontFixed) { ToolH = H + _turned; return; }
            var (hE, hN) = Hitch;
            TankH = Math.Atan2(hE - TankE, hN - TankN);
            TankE = hE - Math.Sin(TankH) * G.TankTrailingHitchLength; TankN = hN - Math.Cos(TankH) * G.TankTrailingHitchLength;
            var (pE, pN) = Pin;
            ToolH = Math.Atan2(pE - WheelE, pN - WheelN);
            WheelE = pE - Math.Sin(ToolH) * G.TrailingHitchLength; WheelN = pN - Math.Cos(ToolH) * G.TrailingHitchLength;
        }
    }

    [TestCaseSource(nameof(Rigs))]
    public void The_guards_look_where_the_implement_will_be(ToolMount mount, int side, double headingDeg, string wheels, double reach)
    {
        // (mounted a little turned, but straight on, where the guards go along the implement's own heading)
        var rig = new Rig(mount, headingDeg, side, wheels == "straight" ? 0 : 2);
        Vec3 from = rig.Centre, pivot = new(rig.E, rig.N, rig.H);
        double heading = rig.ToolH, tank = rig.TankH;
        // The wheels straight, held, or turning from 8° the other way to 22° this way by 6° a metre (there after 5 m), then held.
        double held = wheels == "straight" ? 0 : side / Radius;
        var steering = wheels == "turning"
            ? HardFenceGuard.Steering.Towards(-8 * side, 22 * side, 6, Wheelbase, 35)
            : HardFenceGuard.Steering.Constant(held);
        HardFenceGuard.Trail? trail = mount == ToolMount.FrontFixed ? null : new HardFenceGuard.Trail(rig.G, tank);

        const double ds = 0.01;
        for (int i = 0; i < Ahead / ds; i++)
        {
            double at = (i + 0.5) * ds;
            rig.Drive(ds, wheels == "turning" ? Math.Tan(Rad(side * Math.Min(-8 + 6 * at, 22))) / Wheelbase : held);
        }
        var to = rig.Centre;

        // How far in a big square with an edge across its way, looked at square to the edge: two ways give the place, and the
        // implement's two ends (reach either side) its heading.
        Assert.Multiple(() =>
        {
            foreach (double way in new[] { heading + Rad(5) * side, heading + Rad(50) * side })
            {
                double u = Math.Sin(way), v = Math.Cos(way), gap = reach + 0.5;
                var square = Square(from.Easting + u * gap, from.Northing + v * gap, way);
                double goes = (to.Easting - from.Easting) * u + (to.Northing - from.Northing) * v - gap
                              + reach * Math.Abs(Math.Cos(rig.ToolH) * u - Math.Sin(rig.ToolH) * v);
                Assert.That(HardFenceGuard.HeadingIn(square, from, heading, reach, Ahead, pivot, steering, trail),
                    Is.EqualTo(goes).Within(0.05), $"looking {way * 180 / Math.PI:F0}°");
                Assert.That(goes, Is.GreaterThan(0.5));
            }
        });
    }

    /// <summary>A hard square of 400 m, the middle of its near edge at a place, going on the way given.</summary>
    private static BoundaryPolygon Square(double e, double n, double way)
    {
        double u = Math.Sin(way), v = Math.Cos(way);
        return new BoundaryPolygon
        {
            Points = new[] { (-200.0, 0.0), (200, 0), (200, 400), (-200, 400) }
                .Select(p => new BoundaryPoint(e + p.Item1 * v + p.Item2 * u, n - p.Item1 * u + p.Item2 * v, 0)).ToList(),
            IsHard = true,
        };
    }
}
