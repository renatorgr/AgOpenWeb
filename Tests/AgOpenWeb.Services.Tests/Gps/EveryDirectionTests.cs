// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.Gps;

namespace AgOpenWeb.Services.Tests.Gps;

/// <summary>
/// The heading and the RTK hold are the same whichever way the tractor drives. Every test of the two drove north, where
/// half of their sums are 0 (the mutation run of 1 January 2027: a sign changed in the other half was not noticed).
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore is a singleton
public class EveryDirectionTests
{
    private GpsHeadingFusionService _heading = null!;

    [SetUp]
    public void SetUp()
    {
        _heading = new GpsHeadingFusionService(ConfigurationStore.Instance);
        var c = ConfigurationStore.Instance.Connections;
        c.IsDualGps = c.AutoDualFix = false;
        c.DualHeadingOffset = 0;
        c.DualSwitchSpeed = 2.0;
        c.MinGpsStep = 0.05;
        c.FixToFixDistance = 0.5;
        c.HeadingFusionWeight = 0.3;
        c.ReverseDetection = true;
        c.DualReverseDistance = 0.25;
    }

    private static double Off(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 360));

    private static readonly double[] Ways = { 0, 37, 90, 145, 180, 233, 270, 322, 359.5 };

    /// <summary>The fix <paramref name="ahead"/> metres on and <paramref name="right"/> metres beside, driving at <paramref name="deg"/>.</summary>
    private static (double E, double N) At(double deg, double ahead, double right = 0)
    {
        double h = deg * Math.PI / 180;
        return (400 + ahead * Math.Sin(h) + right * Math.Cos(h), -250 + ahead * Math.Cos(h) - right * Math.Sin(h));
    }

    private double Fuse(double deg, double ahead, double right, double told, bool imu, bool dual, double speed = 3.0)
    {
        var (e, n) = At(deg, ahead, right);
        return _heading.FuseHeading(told, told, imu, speed, e, n, dual);
    }

    /// <summary>One antenna with an IMU, one without, and two antennas: forwards, then backing up.</summary>
    [TestCaseSource(nameof(Ways))]
    public void Forwards_and_backing_up_are_told_apart_whichever_way(double deg)
    {
        foreach (var (imu, dual) in new[] { (true, false), (false, false), (false, true) })
        {
            SetUp();
            ConfigurationStore.Instance.Connections.IsDualGps = dual;
            double h = 0;
            for (int i = 0; i < 8; i++) h = Fuse(deg, i * 0.3, 0, deg, imu, dual);
            string rig = $"{deg} deg, {(dual ? "two antennas" : imu ? "an IMU" : "one antenna alone")}";
            Assert.That(Off(h, deg), Is.LessThan(0.5), rig + ": forwards");
            Assert.That(_heading.IsReverse, Is.False, rig);

            for (int i = 1; i <= 25; i++) h = Fuse(deg, 2.1 - i * 0.3, 0, deg, imu, dual);
            Assert.That(_heading.IsReverse, Is.True, rig + ": backing up");
            Assert.That(Off(h, deg), Is.LessThan(0.5), rig + ": it still faces the same way");

            for (int i = 1; i <= 25; i++) h = Fuse(deg, -5.4 + i * 0.3, 0, deg, imu, dual);
            Assert.That(_heading.IsReverse, Is.False, rig + ": forwards again");
            Assert.That(Off(h, deg), Is.LessThan(0.5), rig);
        }
    }

    /// <summary>A jump of the position to the side is no turn, and one ahead is left alone.</summary>
    [TestCaseSource(nameof(Ways))]
    public void A_jump_to_the_side_keeps_the_heading_whichever_way(double deg)
    {
        double worst = 0, ahead = 0;
        for (int i = 0; i < 30; i++, ahead += 0.22) Fuse(deg, ahead, 0, 0, false, false, 2.2);
        for (int i = 0; i < 40; i++, ahead += 0.22) worst = Math.Max(worst, Off(Fuse(deg, ahead, 1.0, 0, false, false, 2.2), deg));
        Assert.That(worst, Is.LessThan(1.0));
        Assert.That(_heading.JumpCount, Is.EqualTo(1));
        Assert.That(_heading.LastJumpM, Is.EqualTo(1.02).Within(0.05));
        ahead += 1.0;
        for (int i = 0; i < 20; i++, ahead += 0.22) Fuse(deg, ahead, 1.0, 0, false, false, 2.2);
        Assert.That(_heading.JumpCount, Is.EqualTo(1), "straight ahead changes no direction");
    }

    /// <summary>The step of the receiver as RTK goes and as it is back is taken out, and the tractor's own travel never.</summary>
    [TestCaseSource(nameof(Ways))]
    public void The_step_when_RTK_goes_is_taken_out_whichever_way(double deg)
    {
        var hold = new RtkLossHold();
        int i = 0;
        // (ahead and beside the line, as AgOpenWeb puts the tractor)
        (double Ahead, double Right) Shown(double errAhead, double errRight)
        {
            double h = deg * Math.PI / 180;
            double a = hold.OffsetE * Math.Sin(h) + hold.OffsetN * Math.Cos(h), r = hold.OffsetE * Math.Cos(h) - hold.OffsetN * Math.Sin(h);
            return (errAhead + a, errRight + r);
        }
        RtkLossHold.Step Fix(int quality, double errAhead = 0, double errRight = 0)
        {
            var (e, n) = At(deg, i * 0.25 + errAhead, errRight);
            return hold.Update(quality, e, n, i++ * 0.1, true);
        }
        for (int k = 0; k < 30; k++) Fix(4);
        var step = Fix(1, 0.3, 0.9);
        Assert.Multiple(() =>
        {
            Assert.That(step.StepM, Is.EqualTo(Math.Sqrt(0.3 * 0.3 + 0.9 * 0.9)).Within(0.001));
            Assert.That(hold.OffsetM, Is.EqualTo(step.StepM).Within(0.001));
            Assert.That(Shown(0.3, 0.9).Ahead, Is.Zero.Within(0.001));
            Assert.That(Shown(0.3, 0.9).Right, Is.Zero.Within(0.001));
        });

        for (int k = 0; k < 50; k++) Fix(1, 0.3, 0.9);
        i++;                                     // one the receiver skipped, as its fix changes: two epochs of travel
        Fix(2, 0.1, 0.4);
        Assert.That(Shown(0.1, 0.4).Ahead, Is.Zero.Within(0.001));
        Assert.That(Shown(0.1, 0.4).Right, Is.Zero.Within(0.001));
        for (int k = 0; k < 20; k++) Fix(2, 0.1, 0.4);

        Assert.That(Fix(4).What, Is.EqualTo(RtkLossHold.Change.Back));
        Assert.That(Shown(0, 0).Right, Is.Zero.Within(0.001), "no jump as RTK is back");
        var left = Shown(0, 0);
        for (int k = 0; k < 20 && hold.OffsetM > 0; k++)
        {
            Fix(4);
            var now = Shown(0, 0);
            Assert.That(Math.Abs(now.Right), Is.LessThanOrEqualTo(Math.Abs(left.Right) + 1e-9), "let go, never further off");
            left = now;
        }
    }
}
