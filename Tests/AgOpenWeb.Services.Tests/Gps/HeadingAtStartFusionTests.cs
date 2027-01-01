// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.GPS;
using AgOpenWeb.Services.Gps;

namespace AgOpenWeb.Services.Tests.Gps;

/// <summary>
/// Forwards or reverse at the start with one antenna (fork only): what the heading fusion itself takes. With one antenna
/// the first metres driven are taken as forwards, so a tractor backed out of the shed is drawn the wrong way round; a
/// heading kept where it was parked is the first heading, and a heading found the wrong way round is turned round.
/// </summary>
[TestFixture]
public class HeadingAtStartFusionTests
{
    private ConfigurationStore _config = null!;
    private GpsHeadingFusionService _fusion = null!;
    private const double Walk = 0.8; // m/s = 2.9 km/h, above the 1.5 km/h start speed

    [SetUp]
    public void SetUp()
    {
        _config = new ConfigurationStore();
        var c = _config.Connections;
        c.IsDualGps = false;
        c.AutoDualFix = false;
        c.MinGpsStep = 0.05;
        c.FixToFixDistance = 0.5;
        c.HeadingFusionWeight = 0.3;
        c.ReverseDetection = true;
        _fusion = new GpsHeadingFusionService(_config);
    }

    private double _n; // the antenna's northing, m (it drives along the north axis)

    // The antenna moved this far north (south when under 0), a fix every 8 cm; the heading after the last fix.
    private double Move(double metres, double? imu = null, double speed = Walk)
    {
        double h = double.NaN;
        int fixes = (int)Math.Round(Math.Abs(metres) / 0.08);
        for (int i = 0; i < fixes; i++)
        {
            _n += Math.Sign(metres) * 0.08;
            h = _fusion.FuseHeading(0, imu ?? 0, imu.HasValue, speed, 0, _n, false);
        }
        return h;
    }

    private double Stand(double? imu = null) => _fusion.FuseHeading(0, imu ?? 0, imu.HasValue, 0, 0, _n, false);

    private static double Off(double a, double b)
    {
        double d = Math.Abs(a - b) % 360;
        return d > 180 ? 360 - d : d;
    }

    // The IMU heard only after the heading was there (its board starts later): its own zero was taken as the heading.
    [TestCase(true)]
    [TestCase(false)]
    public void An_IMU_heard_after_the_first_heading_starts_from_it(bool parked)
    {
        if (parked) _fusion.OfferParkedHeading(0);
        Stand();
        if (!parked) Move(3);
        double h = Stand(123);
        Assert.That(Off(h, 0), Is.LessThan(1));
        Assert.That(Off(Move(3, 123), 0), Is.LessThan(1));
    }

    // The simulator switched on after a receiver with no IMU: the heading it gives is its own.
    [Test]
    public void Another_position_sources_IMU_is_not_set_on_the_heading_before_it()
    {
        Stand();
        Move(3);
        _fusion.AnotherSource();
        Assert.That(Off(Stand(90), 90), Is.LessThan(1));
    }

    // A rounding left of north (a field's plane gives some) was 360, and the map's north 0.
    [Test]
    public void North_by_a_rounding_is_0_not_360()
    {
        Stand();
        double h = double.NaN;
        for (int i = 1; i < 40; i++) h = _fusion.FuseHeading(0, 0, false, Walk, -1e-12 * i, i * 0.08, false);
        Assert.That(h, Is.EqualTo(0).Within(1e-6));
    }

    // ── As without it: the first move is taken as forwards ───────────────────────────────────────────────────────

    [TestCase(true)]
    [TestCase(false)]
    public void Backed_out_first_with_nothing_kept_the_tractor_is_the_wrong_way_round(bool withImu)
    {
        // The tractor faces north (0 degrees) and backs out southwards. The IMU started from its own zero (123).
        double? imu = withImu ? 123 : null;
        Stand(imu);
        double h = Move(-3, imu);

        Assert.That(Off(h, 180), Is.LessThan(1), "the heading follows the travel: 180 degrees out");
        Assert.That(_fusion.IsReverse, Is.False, "and the reverse is read as forwards");
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.FirstMove));
    }

    // ── The heading kept where the tractor was parked ────────────────────────────────────────────────────────────

    [Test]
    public void A_heading_kept_is_the_first_heading_standing_still()
    {
        _fusion.OfferParkedHeading(37);
        double h = Stand(imu: 123);

        Assert.That(h, Is.EqualTo(37).Within(1e-6));
        Assert.That(_fusion.TookParkedHeading, Is.True);
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Parked));
        Assert.That(_fusion.IsReverse, Is.False);

        h = Stand(imu: 123);
        Assert.That(h, Is.EqualTo(37).Within(1e-6), "and it holds while the tractor stands");
        Assert.That(_fusion.TookParkedHeading, Is.False, "taken once");
    }

    [Test]
    public void Backing_out_from_a_heading_kept_reads_reverse_in_the_first_metre_with_an_IMU()
    {
        _fusion.OfferParkedHeading(0);
        Stand(imu: 123);

        double h = Move(-0.5, imu: 123);

        Assert.That(_fusion.IsReverse, Is.True, "0.5 m back: the travel is opposite the heading kept");
        Assert.That(Off(h, 0), Is.LessThan(1), "the tractor still faces north");
        h = Move(-3, imu: 123);
        Assert.That(_fusion.IsReverse, Is.True);
        Assert.That(Off(h, 0), Is.LessThan(1));
    }

    [Test]
    public void Backing_out_from_a_heading_kept_reads_reverse_without_an_IMU()
    {
        _fusion.OfferParkedHeading(0);
        Stand();

        // Without an IMU the fusion holds the heading while it can't yet tell a change of direction (as at any
        // change of direction), then reads the reverse: the tractor is never drawn the other way round.
        double worst = 0;
        for (int i = 0; i < 25; i++) worst = Math.Max(worst, Off(Move(-0.08), 0));

        Assert.That(worst, Is.LessThan(1), "the heading kept holds all the way");
        Assert.That(_fusion.IsReverse, Is.True, "2 m back");
        Assert.That(_fusion.IsChangingDirection, Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Driving_off_forwards_from_a_heading_kept_reads_forwards(bool withImu)
    {
        double? imu = withImu ? 123 : null;
        _fusion.OfferParkedHeading(0);
        Stand(imu);

        double h = Move(3, imu);

        Assert.That(_fusion.IsReverse, Is.False);
        Assert.That(_fusion.IsChangingDirection, Is.False);
        Assert.That(Off(h, 0), Is.LessThan(1));
    }

    [Test]
    public void A_heading_kept_is_not_taken_over_one_already_learned()
    {
        Move(3, imu: 10);                       // learned: north, by the first move
        _fusion.OfferParkedHeading(90);
        double h = Stand(imu: 10);

        Assert.That(_fusion.TookParkedHeading, Is.False);
        Assert.That(Off(h, 0), Is.LessThan(1));
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.FirstMove));
    }

    [Test]
    public void An_offer_is_for_one_fix_only()
    {
        Move(3, imu: 10);
        _fusion.OfferParkedHeading(90);         // not taken: a heading is known
        Stand(imu: 10);

        _fusion.ResetDirection();               // the operator starts the direction again
        double h = Stand(imu: 10);

        Assert.That(_fusion.TookParkedHeading, Is.False, "the offer of two fixes ago is gone");
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.None));
        Assert.That(Off(h, 0), Is.LessThan(1), "the heading on the screen holds until it is learned again");
    }

    [Test]
    public void After_the_fixes_stopped_the_heading_kept_is_taken_again_over_an_IMU_started_from_a_new_zero()
    {
        _fusion.OfferParkedHeading(0);
        Stand(imu: 123);
        Assert.That(Off(Stand(imu: 123), 0), Is.LessThan(1e-6));

        // The key was turned off and on with the tablet left on: the IMU reads from another zero (200), and the
        // heading on the screen, which follows the IMU, would be 77 degrees out.
        Assert.That(Off(Stand(imu: 200), 77), Is.LessThan(1e-6), "as without the offer");

        _fusion.OfferParkedHeading(0, again: true);
        double h = Stand(imu: 200);
        Assert.That(h, Is.EqualTo(0).Within(1e-6));
        Assert.That(_fusion.TookParkedHeading, Is.True);

        Move(-1, imu: 200);
        Assert.That(_fusion.IsReverse, Is.True, "and the first metre back reads reverse");
    }

    [Test]
    public void With_the_antennas_heading_a_heading_kept_is_never_taken()
    {
        _config.Connections.IsDualGps = true;
        _fusion.OfferParkedHeading(90);
        double h = _fusion.FuseHeading(12, 0, false, 0, 0, 0, hasDualHeading: true);

        Assert.That(h, Is.EqualTo(12).Within(1e-6), "the antennas' heading");
        Assert.That(_fusion.TookParkedHeading, Is.False);
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Dual));

        // The second antenna not heard at the next fix ($PANDA): the antennas' last heading goes on, not the offer.
        _fusion.OfferParkedHeading(90);
        h = _fusion.FuseHeading(0, 0, false, 0, 0, 0, hasDualHeading: false);
        Assert.That(_fusion.TookParkedHeading, Is.False);
        Assert.That(h, Is.EqualTo(12).Within(1e-6));
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Dual));
    }

    // ── A heading the wrong way round is turned round ────────────────────────────────────────────────────────────

    [TestCase(true)]
    [TestCase(false)]
    public void Turned_round_the_tractor_faces_the_right_way_and_reads_reverse_at_once(bool withImu)
    {
        double? imu = withImu ? 123 : null;
        Stand(imu);
        Move(-3, imu);                                   // backed out, taken as forwards
        Assume.That(_fusion.IsReverse, Is.False);

        Assert.That(_fusion.TurnRound(), Is.True);

        Assert.That(_fusion.IsReverse, Is.True, "at once, before the next fix");
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Bend));
        double h = Move(-0.08, imu);
        Assert.That(Off(h, 0), Is.LessThan(1), "the tractor faces north");
        Assert.That(_fusion.IsReverse, Is.True);
        Assert.That(_fusion.IsChangingDirection, Is.False, "no wait: nothing changed in the way it drives");
        h = Move(-3, imu);
        Assert.That(Off(h, 0), Is.LessThan(1));
        Assert.That(_fusion.IsReverse, Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void After_it_is_turned_round_going_forwards_reads_forwards(bool withImu)
    {
        double? imu = withImu ? 123 : null;
        Stand(imu);
        Move(-3, imu);
        _fusion.TurnRound();
        Move(-1, imu);

        // Stop, then drive off forwards (north). Without an IMU the fusion takes a few fixes to tell the change.
        Stand(imu);
        double h = Move(4, imu);

        Assert.That(_fusion.IsReverse, Is.False);
        Assert.That(_fusion.IsChangingDirection, Is.False);
        Assert.That(Off(h, 0), Is.LessThan(1));
    }

    [Test]
    public void Turned_round_by_the_travel_says_so()
    {
        Move(-3, imu: 5);
        Assert.That(_fusion.TurnRound(HeadingKnownBy.Travel), Is.True);
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Travel));
    }

    [Test]
    public void Nothing_is_turned_round_with_no_heading_with_the_antennas_heading_or_with_reverse_detection_off()
    {
        Assert.That(_fusion.TurnRound(), Is.False, "no heading yet");

        Move(3, imu: 5);
        _config.Connections.ReverseDetection = false;
        Assert.That(_fusion.TurnRound(), Is.False, "with no reverse to tell, the heading is the travel's");
        _config.Connections.ReverseDetection = true;

        _config.Connections.IsDualGps = true;
        double h = _fusion.FuseHeading(40, 0, false, Walk, 0, _n += 0.08, hasDualHeading: true);
        Assert.That(_fusion.TurnRound(), Is.False, "the antennas know the way");
        Assert.That(h, Is.EqualTo(40).Within(1e-6));
        Assert.That(_fusion.IsReverse, Is.False);
    }

    // ── How the heading was learned ──────────────────────────────────────────────────────────────────────────────

    [Test]
    public void How_the_heading_was_learned_is_told()
    {
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.None));
        Stand(imu: 5);
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.None), "standing says nothing");

        Move(3, imu: 5);
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.FirstMove));

        _fusion.ConfirmFirstMove();
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Travel), "100 m at speed said the first move was forwards");
        _fusion.BendAgreed();
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Bend));

        _fusion.ResetDirection();
        Stand(imu: 5);
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.None), "tapped: learned again");
        Move(3, imu: 5);
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Operator), "the operator said: forwards from here");
        _fusion.ConfirmFirstMove();
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Operator), "the operator's word is not a first move to confirm");
    }

    [Test]
    public void A_first_move_read_as_reverse_since_is_not_confirmed_as_forwards()
    {
        Move(3, imu: 5);
        Stand(imu: 5);
        Move(-2, imu: 5);
        Assume.That(_fusion.IsReverse, Is.True);

        _fusion.ConfirmFirstMove();
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.FirstMove));
    }

    [Test]
    public void Started_again_the_heading_is_learned_from_the_next_move()
    {
        Move(-3, imu: 5);                      // learned the wrong way round
        Assume.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.FirstMove));

        _fusion.StartAgain();                  // another position source
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.None));
        Assert.That(_fusion.IsReverse, Is.False);

        // The other source's position is 300 m to the side: no "position jumped sideways".
        int jumps = _fusion.JumpCount;
        _fusion.FuseHeading(0, 5, true, 0, 300, 0, false);
        Assert.That(_fusion.JumpCount, Is.EqualTo(jumps));

        double h = double.NaN;
        for (int i = 1; i <= 40; i++) h = _fusion.FuseHeading(0, 5, true, Walk, 300 + i * 0.08, 0, false);
        Assert.That(Off(h, 90), Is.LessThan(1), "eastwards from there");
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.FirstMove));
    }

    [Test]
    public void With_dual_GPS_on_nothing_is_started_again()
    {
        _config.Connections.IsDualGps = true;
        double h = _fusion.FuseHeading(40, 0, false, Walk, 0, 0, hasDualHeading: true);
        _fusion.StartAgain();
        h = _fusion.FuseHeading(40, 0, false, Walk, 0, 0.08, hasDualHeading: true);
        Assert.That(h, Is.EqualTo(40).Within(1e-6));
        Assert.That(_fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Dual));
    }
}
