// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.GPS;

namespace AgOpenWeb.Models.Tests;

/// <summary>
/// Forwards or reverse at the start with one antenna (fork only): the three rules, each on its own. The heading kept
/// where the tractor was parked (<see cref="ParkedHeading"/>), the first bend (<see cref="BendDirection"/>) and travel
/// that can only be forwards (<see cref="ForwardTravel"/>).
/// </summary>
[TestFixture]
public class StartDirectionRulesTests
{
    // ── The heading kept where the tractor was parked ────────────────────────────────────────────────────────────

    private static ParkedHeading Parked(int fixQuality = 4, HeadingKnownBy by = HeadingKnownBy.Travel) =>
        new(38.5, -8.0, 90, by, fixQuality, new DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc));

    [Test]
    public void The_same_spot_is_one_metre_with_RTK_fixed_both_times_and_three_otherwise()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Parked(4).SameSpotWithinM(4), Is.EqualTo(1.0));
            Assert.That(Parked(4).SameSpotWithinM(5), Is.EqualTo(3.0), "RTK float just after the power-up has not settled");
            Assert.That(Parked(5).SameSpotWithinM(4), Is.EqualTo(3.0), "kept on RTK float");
            Assert.That(Parked(5).SameSpotWithinM(5), Is.EqualTo(3.0));
            Assert.That(Parked(4).SameSpotWithinM(1), Is.EqualTo(3.0), "no RTK now: a receiver on its own wanders");
            Assert.That(Parked(2).SameSpotWithinM(4), Is.EqualTo(3.0), "no RTK when it was kept");
            Assert.That(Parked(1).SameSpotWithinM(1), Is.EqualTo(3.0));
        });
    }

    [Test]
    public void The_distance_from_the_spot_is_in_metres_on_the_ground()
    {
        var parked = Parked();
        // A hundred-thousandth of a degree of latitude is 1.112 m everywhere; of longitude, that times cos(latitude).
        Assert.Multiple(() =>
        {
            Assert.That(parked.DistanceM(38.5, -8.0), Is.EqualTo(0).Within(1e-9));
            Assert.That(parked.DistanceM(38.50001, -8.0), Is.EqualTo(1.112).Within(0.001));
            Assert.That(parked.DistanceM(38.5, -8.00001), Is.EqualTo(1.112 * Math.Cos(38.5 * Math.PI / 180)).Within(0.001));
            Assert.That(parked.DistanceM(double.NaN, -8.0), Is.NaN, "a place that is none is at no distance");
        });
    }

    [Test]
    public void The_distance_is_taken_across_the_180th_meridian()
    {
        double metres = ParkedHeading.Metres(0, 179.99999, 0, -179.99999);
        Assert.That(metres, Is.EqualTo(2 * 1.112).Within(0.01), "2 hundred-thousandths of a degree, not the way round the earth");
    }

    [Test]
    public void Only_a_heading_something_confirmed_is_worth_keeping()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ParkedHeading.IsTrusted(HeadingKnownBy.None), Is.False);
            Assert.That(ParkedHeading.IsTrusted(HeadingKnownBy.FirstMove), Is.False,
                "the first metres only taken as forwards may have been a reverse out of the shed");
            Assert.That(ParkedHeading.IsTrusted(HeadingKnownBy.Parked), Is.True);
            Assert.That(ParkedHeading.IsTrusted(HeadingKnownBy.Travel), Is.True);
            Assert.That(ParkedHeading.IsTrusted(HeadingKnownBy.Operator), Is.True);
            Assert.That(ParkedHeading.IsTrusted(HeadingKnownBy.Bend), Is.True);
            Assert.That(ParkedHeading.IsTrusted(HeadingKnownBy.Dual), Is.True);
            Assert.That(Parked(by: HeadingKnownBy.FirstMove).Trusted, Is.False);
        });
    }

    [Test]
    public void A_place_or_a_heading_that_is_no_number_is_not_usable()
    {
        var good = Parked();
        Assert.Multiple(() =>
        {
            Assert.That(good.IsUsable, Is.True);
            Assert.That((good with { Latitude = double.NaN }).IsUsable, Is.False);
            Assert.That((good with { Latitude = 91 }).IsUsable, Is.False);
            Assert.That((good with { Longitude = double.PositiveInfinity }).IsUsable, Is.False);
            Assert.That((good with { Longitude = -181 }).IsUsable, Is.False);
            Assert.That((good with { HeadingDeg = double.NaN }).IsUsable, Is.False);
            Assert.That((good with { Latitude = 0, Longitude = 0 }).IsUsable, Is.False, "0, 0 is a receiver with no position");
        });
    }

    [TestCase(0, 0)]
    [TestCase(359.5, 359.5)]
    [TestCase(360, 0)]
    [TestCase(450, 90)]
    [TestCase(-90, 270)]
    [TestCase(-720, 0)]
    public void A_heading_is_brought_into_one_turn(double heading, double expected) =>
        Assert.That(ParkedHeading.Normalize(heading), Is.EqualTo(expected).Within(1e-9));

    // ── Travel that can only be forwards ─────────────────────────────────────────────────────────────────────────

    // Drive north at a speed, a fix every tenth of a second, until the count says; the metres driven by then.
    private static double DriveUntilSaid(ForwardTravel travel, double kmh, double startN = 0, double most = 400)
    {
        double step = kmh / 3.6 / 10;
        for (double n = startN; n - startN <= most; n += step)
            if (travel.Add(0, n, kmh, counts: true)) return n - startN;
        return double.NaN;
    }

    [Test]
    public void A_hundred_metres_at_over_7_kmh_say_it()
    {
        var travel = new ForwardTravel();
        double driven = DriveUntilSaid(travel, 8);
        Assert.That(driven, Is.EqualTo(100).Within(0.5));
    }

    [Test]
    public void Slower_than_7_kmh_never_says()
    {
        var travel = new ForwardTravel();
        Assert.That(DriveUntilSaid(travel, 6.9), Is.NaN, "a reverse at walking pace is not told from forwards by the distance");
    }

    [Test]
    public void Slowing_down_once_starts_the_count_again()
    {
        var travel = new ForwardTravel();
        double step = 8 / 3.6 / 10, n = 0;
        for (; n < 90; n += step) Assert.That(travel.Add(0, n, 8, true), Is.False);
        Assert.That(travel.Add(0, n, 3, true), Is.False, "a stop or a slow stretch: the way may have changed");
        double more = DriveUntilSaid(travel, 8, n);
        Assert.That(more, Is.EqualTo(100).Within(0.5), "a whole hundred metres again");
    }

    [Test]
    public void A_fix_read_the_other_way_starts_the_count_again()
    {
        var travel = new ForwardTravel();
        double step = 8 / 3.6 / 10, n = 0;
        for (; n < 90; n += step) Assert.That(travel.Add(0, n, 8, true), Is.False);
        Assert.That(travel.Add(0, n, 8, counts: false), Is.False);
        Assert.That(DriveUntilSaid(travel, 8, n), Is.EqualTo(100).Within(0.5));
    }

    [Test]
    public void A_jump_is_not_travel()
    {
        var travel = new ForwardTravel();
        double step = 8 / 3.6 / 10, n = 0;
        for (; n < 90; n += step) Assert.That(travel.Add(0, n, 8, true), Is.False);
        Assert.That(travel.Add(0, n + 50, 8, true), Is.False, "50 m in one fix is another plane or a receiver's jump");
        Assert.That(DriveUntilSaid(travel, 8, n + 50), Is.EqualTo(100).Within(0.5));
    }

    [Test]
    public void A_place_that_is_no_number_starts_the_count_again()
    {
        var travel = new ForwardTravel();
        double step = 8 / 3.6 / 10, n = 0;
        for (; n < 90; n += step) travel.Add(0, n, 8, true);
        Assert.That(travel.Add(double.NaN, n, 8, true), Is.False);
        Assert.That(DriveUntilSaid(travel, 8, n), Is.EqualTo(100).Within(0.5));
    }

    // ── The first bend ───────────────────────────────────────────────────────────────────────────────────────────

    private const double Wheelbase = 2.7;

    /// <summary>A tractor as a bicycle: its rear axle's place, the way it faces, driven a tenth of a second at a time.
    /// Speed under 0 is reverse. The heading the app shows may be the wrong way round (<see cref="ShownOffDeg"/>).</summary>
    private sealed class Tractor
    {
        public double E, N, HeadingRad;
        public double ShownOffDeg;
        public double ShownRad => HeadingRad + ShownOffDeg * Math.PI / 180;

        public void Step(double kmh, double wheelsDeg, double dt = 0.1)
        {
            double v = kmh / 3.6;
            HeadingRad += v * Math.Tan(wheelsDeg * Math.PI / 180) / Wheelbase * dt; // + right turns clockwise going forwards
            E += v * Math.Sin(HeadingRad) * dt;
            N += v * Math.Cos(HeadingRad) * dt;
        }
    }

    // Drive with the wheels held; what the bend says first, and how far the tractor had turned then (degrees).
    private static (BendDirection.Way Way, double TurnedDeg) Bend(double kmh, double wheelsDeg, double shownOffDeg = 0,
        double readWheelsDeg = double.NaN, int fixes = 400, BendDirection? bend = null)
    {
        bend ??= new BendDirection();
        var t = new Tractor { ShownOffDeg = shownOffDeg };
        double read = double.IsNaN(readWheelsDeg) ? wheelsDeg : readWheelsDeg;
        double start = t.HeadingRad;
        for (int i = 0; i < fixes; i++)
        {
            t.Step(kmh, wheelsDeg);
            var way = bend.Add(t.E, t.N, t.ShownRad, read, kmh, Wheelbase);
            if (way != BendDirection.Way.None) return (way, Math.Abs(t.HeadingRad - start) * 180 / Math.PI);
        }
        return (BendDirection.Way.None, Math.Abs(t.HeadingRad - start) * 180 / Math.PI);
    }

    [TestCase(15)]
    [TestCase(-15)]
    [TestCase(35)]
    [TestCase(-10)]
    public void Going_forwards_the_tractor_turns_to_the_side_its_wheels_are_turned_to(double wheels)
    {
        var (way, turned) = Bend(5, wheels);
        Assert.That(way, Is.EqualTo(BendDirection.Way.Forwards));
        // The first fix only gives the place to measure from, and at 35 degrees a fix turns 2 degrees.
        Assert.That(turned, Is.EqualTo(BendDirection.TurnToDecideDeg).Within(3), "said once it has turned 20 degrees");
    }

    [TestCase(15)]
    [TestCase(-15)]
    [TestCase(35)]
    public void In_reverse_it_turns_to_the_other_side(double wheels)
    {
        var (way, _) = Bend(-5, wheels);
        Assert.That(way, Is.EqualTo(BendDirection.Way.Reverse));
    }

    /// <summary>A heading goes from 359 to 0 degrees in the middle of a bend: the turn is the 1 degree, either way round
    /// (no test bent through north: the mutation run of 1 January 2027).</summary>
    [TestCase(5, 15, 350, BendDirection.Way.Forwards)]
    [TestCase(5, -15, 10, BendDirection.Way.Forwards)]
    [TestCase(-5, 15, 10, BendDirection.Way.Reverse)]
    [TestCase(-5, -15, 350, BendDirection.Way.Reverse)]
    public void A_bend_through_north_is_read_as_any_other(double kmh, double wheels, double startDeg, BendDirection.Way said)
    {
        var bend = new BendDirection();
        var t = new Tractor { HeadingRad = startDeg * Math.PI / 180 };
        double turned = 0;
        for (int i = 0; i < 400; i++)
        {
            double before = t.HeadingRad;
            t.Step(kmh, wheels);
            turned += Math.Abs(t.HeadingRad - before) * 180 / Math.PI;
            double shown = (t.HeadingRad % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI);    // as the fusion gives it, 0 to 360
            var way = bend.Add(t.E, t.N, shown, wheels, kmh, Wheelbase);
            if (way == BendDirection.Way.None) continue;
            Assert.That(way, Is.EqualTo(said));
            Assert.That(turned, Is.EqualTo(BendDirection.TurnToDecideDeg).Within(3));
            return;
        }
        Assert.Fail("nothing said");
    }

    [Test]
    public void A_heading_shown_the_wrong_way_round_turns_as_the_right_one_does()
    {
        // The first metres were a reverse taken as forwards: the heading shown is 180 degrees out. The body still turns
        // the way it turns, so the bend says what the tractor does, not what the heading says.
        Assert.Multiple(() =>
        {
            Assert.That(Bend(-5, 15, shownOffDeg: 180).Way, Is.EqualTo(BendDirection.Way.Reverse));
            Assert.That(Bend(5, 15, shownOffDeg: 180).Way, Is.EqualTo(BendDirection.Way.Forwards));
        });
    }

    [Test]
    public void Wheels_under_ten_degrees_say_nothing()
    {
        var (way, turned) = Bend(8, 9, fixes: 600);
        Assert.That(way, Is.EqualTo(BendDirection.Way.None), "a gentle bend of a line: a zero a few degrees out could change its side");
        Assert.That(turned, Is.GreaterThan(60), "though the tractor turned a long way");
    }

    [Test]
    public void No_wheel_angle_heard_says_nothing()
    {
        var bend = new BendDirection();
        var t = new Tractor();
        for (int i = 0; i < 300; i++)
        {
            t.Step(5, 20);
            Assert.That(bend.Add(t.E, t.N, t.HeadingRad, double.NaN, 5, Wheelbase), Is.EqualTo(BendDirection.Way.None));
        }
    }

    [TestCase(15, 20)]  // the sensor's zero 5 degrees out one way
    [TestCase(15, 10)]  // ... and the other
    [TestCase(-20, -12)]
    public void A_wheel_angle_a_few_degrees_out_changes_nothing(double wheels, double read)
    {
        Assert.Multiple(() =>
        {
            Assert.That(Bend(5, wheels, readWheelsDeg: read).Way, Is.EqualTo(BendDirection.Way.Forwards));
            Assert.That(Bend(-5, wheels, readWheelsDeg: read).Way, Is.EqualTo(BendDirection.Way.Reverse));
        });
    }

    [Test]
    public void A_sensor_that_reads_nothing_like_the_wheels_says_nothing()
    {
        // The wheels at 40 degrees read as 12: the tractor turns almost four times as much as 12 degrees would.
        Assert.That(Bend(5, 40, readWheelsDeg: 12).Way, Is.EqualTo(BendDirection.Way.None));
        // The wheels nearly straight read as 30: it hardly turns.
        Assert.That(Bend(5, 2, readWheelsDeg: 30, fixes: 3000).Way, Is.EqualTo(BendDirection.Way.None));
    }

    [Test]
    public void A_headings_noise_on_a_straight_says_nothing()
    {
        // Driving straight with a sensor stuck at 12 degrees and a heading that wanders half a degree each way.
        var bend = new BendDirection();
        var random = new Random(7);
        double n = 0;
        for (int i = 0; i < 5000; i++)
        {
            n += 5 / 3.6 / 10;
            double heading = (random.NextDouble() - 0.5) * Math.PI / 180;
            Assert.That(bend.Add(0, n, heading, 12, 5, Wheelbase), Is.EqualTo(BendDirection.Way.None), $"fix {i}");
        }
    }

    [Test]
    public void A_stop_starts_the_bend_again()
    {
        var bend = new BendDirection();
        var t = new Tractor();
        for (int i = 0; i < 400 && bend.TurnedDeg < 15; i++)
        {
            t.Step(5, 15);
            Assert.That(bend.Add(t.E, t.N, t.HeadingRad, 15, 5, Wheelbase), Is.EqualTo(BendDirection.Way.None));
        }
        Assert.That(bend.TurnedDeg, Is.GreaterThanOrEqualTo(15));
        // Standing: the way may change (forwards, a stop, then back), so what was measured is let go.
        bend.Add(t.E, t.N, t.HeadingRad, 15, 0.2, Wheelbase);
        Assert.That(bend.TurnedDeg, Is.EqualTo(0));
        // Backing up from there, the whole 20 degrees are of the reverse.
        BendDirection.Way said = BendDirection.Way.None;
        double start = t.HeadingRad;
        for (int i = 0; i < 400 && said == BendDirection.Way.None; i++)
        {
            t.Step(-5, 15);
            said = bend.Add(t.E, t.N, t.HeadingRad, 15, -5, Wheelbase);
        }
        Assert.That(said, Is.EqualTo(BendDirection.Way.Reverse));
        Assert.That(Math.Abs(t.HeadingRad - start) * 180 / Math.PI, Is.EqualTo(20).Within(2));
    }

    [Test]
    public void A_jump_or_a_heading_set_anew_starts_the_bend_again()
    {
        var bend = new BendDirection();
        var t = new Tractor();
        for (int i = 0; i < 400 && bend.TurnedDeg < 15; i++)
        {
            t.Step(5, 15);
            bend.Add(t.E, t.N, t.HeadingRad, 15, 5, Wheelbase);
        }
        Assert.That(bend.Add(t.E + 10, t.N, t.HeadingRad, 15, 5, Wheelbase), Is.EqualTo(BendDirection.Way.None));
        Assert.That(bend.TurnedDeg, Is.EqualTo(0), "a step of 10 m is no way driven");

        for (int i = 0; i < 400 && bend.TurnedDeg < 15; i++)
        {
            t.Step(5, 15);
            bend.Add(t.E + 10, t.N, t.HeadingRad, 15, 5, Wheelbase);
        }
        t.Step(5, 15);
        Assert.That(bend.Add(t.E + 10, t.N, t.HeadingRad + Math.PI, 15, 5, Wheelbase), Is.EqualTo(BendDirection.Way.None));
        Assert.That(bend.TurnedDeg, Is.EqualTo(0), "a heading turned round is no turn driven");
    }

    [Test]
    public void A_bend_one_way_and_then_the_other_says_nothing_until_one_agrees()
    {
        // Wheels right while the heading turns left for half the turn and right for the other half: no side wins.
        var bend = new BendDirection();
        double n = 0, heading = 0;
        var said = BendDirection.Way.None;
        for (int i = 0; i < 200 && said == BendDirection.Way.None; i++)
        {
            n += 5 / 3.6 / 10;
            heading += (i % 2 == 0 ? 1 : -1) * 0.012; // about what 15 degrees of wheel turns in a fix
            said = bend.Add(0, n, heading, 15, 5, Wheelbase);
        }
        Assert.That(said, Is.EqualTo(BendDirection.Way.None));
    }
}
