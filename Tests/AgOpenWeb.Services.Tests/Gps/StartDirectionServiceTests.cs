// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.GPS;
using AgOpenWeb.Models.Timing;
using AgOpenWeb.Services.Gps;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;

namespace AgOpenWeb.Services.Tests.Gps;

/// <summary>
/// Forwards or reverse at the start with one antenna (fork only): <see cref="StartDirectionService"/> round the real
/// heading fusion, fed the fixes of a tractor driven on a bicycle model (2.7 m wheelbase, the antenna over the rear
/// axle, 10 Hz), as the GPS cycle's pose step feeds them: before the fusion, the fusion, after it.
/// </summary>
[TestFixture]
public class StartDirectionServiceTests
{
    private Rig _rig = null!;

    [SetUp]
    public void SetUp() => _rig = new Rig();

    [TearDown]
    public void TearDown() => _rig.Dispose();

    // ── The heading kept where the tractor is parked ─────────────────────────────────────────────────────────────

    [Test]
    public void Standing_two_seconds_with_a_trusted_heading_keeps_it_in_the_data_folder()
    {
        _rig.Stand(1);
        _rig.Drive(150, kmh: 8);                 // 100 m at over 7 km/h: the first move was forwards
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Travel));

        _rig.Stand(1.5);
        Assert.That(File.Exists(_rig.FilePath), Is.False, "not yet: it has stood 1.5 s");
        _rig.Stand(1);

        var kept = StartDirectionService.Read(_rig.FilePath);
        Assert.That(kept, Is.Not.Null);
        Assert.That(Rig.Off(kept!.HeadingDeg, 0), Is.LessThan(1));
        Assert.That(kept.KnownBy, Is.EqualTo(HeadingKnownBy.Travel));
        Assert.That(kept.FixQuality, Is.EqualTo(4));
        Assert.That(kept.DistanceM(_rig.Latitude, _rig.Longitude), Is.LessThan(0.01));
        Assert.That(File.Exists(_rig.FilePath + ".new"), Is.False, "written aside, then put in its place");
        Assert.That(_rig.Told, Is.Empty);
    }

    [Test]
    public void A_first_move_only_taken_as_forwards_is_not_kept()
    {
        _rig.Stand(1);
        _rig.Drive(5);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.FirstMove));
        _rig.Stand(4);
        Assert.That(File.Exists(_rig.FilePath), Is.False);
    }

    [Test]
    public void A_tractor_that_creeps_while_it_stops_is_kept_where_it_comes_to_rest()
    {
        _rig.Drive(150, kmh: 8);
        // Under 0.5 km/h for 3 s, but still moving 1.2 cm a fix: 36 cm in all.
        for (int i = 0; i < 30; i++) { _rig.N += 0.012; _rig.Fix(0.4); }
        Assert.That(File.Exists(_rig.FilePath), Is.False, "never 2 s within 10 cm");
        _rig.Stand(2.2);
        var kept = StartDirectionService.Read(_rig.FilePath);
        Assert.That(kept!.DistanceM(_rig.Latitude, _rig.Longitude), Is.LessThan(0.01));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Started_on_the_spot_the_tractor_backs_out_reading_reverse_from_the_first_metres(bool withImu)
    {
        _rig.HasImu = withImu;
        _rig.Park();
        _rig.StopApp();

        _rig.StartApp(imuZero: 211);             // the IMU starts from another zero
        _rig.Stand(1);
        Assert.That(Rig.Off(_rig.Shown, 0), Is.LessThan(1), "the heading kept, standing still");
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Parked));
        Assert.That(_rig.Told, Is.Empty, "not told yet: at the start of the app no screen is connected at the first fix");

        double worst = 0;
        _rig.Drive(withImu ? -1 : -2.5, kmh: 2, each: () => worst = Math.Max(worst, Rig.Off(_rig.Shown, 0)));

        Assert.That(_rig.Fusion.IsReverse, Is.True);
        Assert.That(worst, Is.LessThan(2), "and it was never drawn the other way round");
        Assert.That(_rig.Told, Has.Count.EqualTo(1), "told once, as the tractor moved off");
        Assert.That(_rig.Told[0], Does.StartWith("Heading kept from where the tractor was parked."));
    }

    [Test]
    public void The_kept_heading_is_not_told_when_the_operator_reset_the_direction_before_moving_off()
    {
        _rig.Park();
        _rig.StopApp();
        _rig.StartApp(imuZero: 211);
        _rig.Stand(1);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Parked));

        _rig.Fusion.ResetDirection();   // the tractor tapped on the map while it stands
        _rig.Stand(0.5);
        _rig.Drive(3, kmh: 4);

        Assert.That(_rig.Told.Where(t => t.StartsWith("Heading kept", StringComparison.Ordinal)), Is.Empty);
    }

    [Test]
    public void Switched_off_the_same_start_is_as_before_the_wrong_way_round()
    {
        _rig.Park();
        _rig.StopApp();
        _rig.Config.ForkExtras.Off = ForkExtra.StartDirection;

        _rig.StartApp(imuZero: 211);
        _rig.Stand(1);
        _rig.Drive(-3, kmh: 2);

        Assert.That(Rig.Off(_rig.Shown, 180), Is.LessThan(2), "the reverse is taken as forwards");
        Assert.That(_rig.Fusion.IsReverse, Is.False);
        Assert.That(_rig.Told, Is.Empty);
        Assert.That(File.Exists(_rig.FilePath), Is.False, "and nothing is kept of a spot the app no longer watches");
    }

    [Test]
    public void The_heading_kept_is_deleted_as_soon_as_the_tractor_leaves_the_spot()
    {
        _rig.Park();
        Assert.That(File.Exists(_rig.FilePath), Is.True);
        _rig.Drive(0.8);
        Assert.That(File.Exists(_rig.FilePath), Is.True, "0.8 m: the same spot");
        _rig.Drive(0.5);
        Assert.That(File.Exists(_rig.FilePath), Is.False);
    }

    [Test]
    public void Without_RTK_the_same_spot_is_three_metres()
    {
        _rig.FixQuality = 1;
        _rig.Park();
        _rig.StopApp();

        _rig.E += 2.5;                           // the receiver's place this morning
        _rig.StartApp(imuZero: 40);
        _rig.Stand(1);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Parked));

        _rig.StopApp();
        _rig.E += 4;
        _rig.StartApp(imuZero: 80);
        _rig.Stand(1);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.None), "6.5 m away is another spot");
    }

    // Found by the Vehicle & Tool harness's start S16: float counted as RTK, so the spot was 1 m and the heading kept
    // was let go at the first move.
    [Test]
    public void Started_on_RTK_float_the_same_spot_is_three_metres()
    {
        _rig.Park();                             // RTK fixed
        _rig.StopApp();

        _rig.FixQuality = 5;                     // just after the power-up: float, not settled yet
        _rig.E += 2;
        _rig.StartApp(imuZero: 40);
        _rig.Stand(1);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Parked));
    }

    [Test]
    public void Moved_with_the_app_off_the_heading_kept_is_not_used_and_goes_at_the_first_move()
    {
        _rig.Park();
        _rig.StopApp();

        _rig.N += 6;                             // towed 6 m on and turned round
        _rig.Heading = 180;
        _rig.StartApp(imuZero: 211);
        _rig.Stand(1);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.None));
        Assert.That(_rig.Told, Is.Empty);
        Assert.That(File.Exists(_rig.FilePath), Is.True, "standing: a receiver just switched on may be metres out");

        _rig.Drive(3);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.FirstMove), "as without it");
        Assert.That(File.Exists(_rig.FilePath), Is.False);
    }

    [Test]
    public void Started_while_already_moving_the_heading_kept_is_not_used()
    {
        _rig.Park();
        _rig.StopApp();
        _rig.StartApp(imuZero: 211);

        _rig.Drive(-3, kmh: 5);                  // the first fix already at 5 km/h

        Assert.That(_rig.Told, Is.Empty);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.FirstMove));
        Assert.That(File.Exists(_rig.FilePath), Is.False);
    }

    [Test]
    public void After_the_fixes_stopped_the_heading_kept_is_taken_again_with_nothing_said()
    {
        _rig.Park();
        _rig.Told.Clear();

        // The key off and on with the tablet left on: no fix for 20 s, and the IMU reads from another zero.
        _rig.Gap(20);
        _rig.ImuZero = 300;
        _rig.Stand(0.5);

        Assert.That(Rig.Off(_rig.Shown, 0), Is.LessThan(1), "not 177 degrees out, as the IMU alone would give");
        Assert.That(_rig.Told, Is.Empty);
        _rig.Drive(-1, kmh: 2);
        Assert.That(_rig.Fusion.IsReverse, Is.True);
        Assert.That(Rig.Off(_rig.Shown, 0), Is.LessThan(2));
    }

    [Test]
    public void The_spot_is_kept_again_at_each_start_so_a_third_start_still_knows()
    {
        _rig.Park();
        _rig.StopApp();
        _rig.StartApp(imuZero: 50);
        _rig.Stand(3);
        _rig.StopApp();

        _rig.StartApp(imuZero: 99);
        _rig.Stand(1);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Parked));
        Assert.That(Rig.Off(_rig.Shown, 0), Is.LessThan(1));
    }

    // ── The first bend ───────────────────────────────────────────────────────────────────────────────────────────

    [TestCase(true)]
    [TestCase(false)]
    public void Backed_out_first_with_nothing_kept_the_first_bend_turns_the_heading_round(bool withImu)
    {
        _rig.HasImu = withImu;
        _rig.Stand(1);
        _rig.Drive(-1.5);                        // taken as forwards
        Assert.That(_rig.Fusion.IsReverse, Is.False);
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.GreaterThan(170));

        _rig.Drive(-6, wheels: 20);              // backing round to the right

        Assert.That(_rig.Fusion.IsReverse, Is.True);
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.LessThan(withImu ? 3 : 12));
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Bend));
        Assert.That(_rig.Told, Is.EqualTo(new[] { "Heading turned round: the first bend showed the tractor is reversing." }));
    }

    [Test]
    public void With_AutoSteer_on_the_heading_is_turned_round_only_when_it_goes_off()
    {
        _rig.Stand(1);
        _rig.Drive(-1.5);
        _rig.AutoSteerOn = true;
        _rig.Drive(-6, wheels: 20);

        Assert.That(_rig.Fusion.IsReverse, Is.False, "nothing changes under AutoSteer");
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.GreaterThan(170));
        Assert.That(_rig.Told, Is.EqualTo(new[]
            { "The heading looks the wrong way round (forwards and reverse swapped). It is turned round when AutoSteer goes off." }));

        _rig.AutoSteerOn = false;
        _rig.Drive(-0.1);

        Assert.That(_rig.Fusion.IsReverse, Is.True);
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.LessThan(3));
        Assert.That(_rig.Told, Has.Count.EqualTo(2));
        Assert.That(_rig.Told[1], Is.EqualTo("Heading turned round: the first bend showed the tractor is reversing."));
    }

    // Turned round with the app off on the spot it was parked on: the heading kept is the wrong way, the bend says so with
    // AutoSteer on, and the tractor stops before it is turned round. The heading kept at that stop was the wrong one.
    [Test]
    public void A_heading_kept_while_the_turn_round_waited_is_not_left_for_the_next_start()
    {
        _rig.Park();
        _rig.StopApp();
        _rig.Heading = 180;
        _rig.StartApp(imuZero: 50);
        _rig.Stand(1);
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.GreaterThan(170));
        _rig.AutoSteerOn = true;
        _rig.Drive(8, wheels: 20);
        _rig.Stand(3);
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.GreaterThan(170), "it waits for AutoSteer to go off");

        _rig.AutoSteerOn = false;
        _rig.Stand(0.2);
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.LessThan(3));
        Assert.That(File.Exists(_rig.FilePath), Is.False, "the wrong one is gone at once");
        _rig.Stand(3);
        Assert.That(Rig.Off(StartDirectionService.Read(_rig.FilePath)!.HeadingDeg, _rig.Heading), Is.LessThan(3));
    }

    [Test]
    public void A_heading_the_disk_refused_is_written_as_the_app_closes()
    {
        Directory.CreateDirectory(_rig.FilePath + ".new"); // the file is written aside there
        _rig.Park();
        Assert.That(File.Exists(_rig.FilePath), Is.False);
        Directory.Delete(_rig.FilePath + ".new");
        _rig.StopApp();
        Assert.That(StartDirectionService.Read(_rig.FilePath), Is.Not.Null);
    }

    // Left at the next stop or a clean close, the key turned off on that spot again offered the heading of the time before.
    [Test]
    public void A_heading_the_disk_would_not_delete_is_deleted_as_the_tractor_drives_on()
    {
        _rig.Park();
        byte[] kept = File.ReadAllBytes(_rig.FilePath);
        File.Delete(_rig.FilePath);
        Directory.CreateDirectory(_rig.FilePath); // a folder is not deleted as a file: another program holds it
        _rig.Drive(3);
        Directory.Delete(_rig.FilePath);
        File.WriteAllBytes(_rig.FilePath, kept);

        _rig.Drive(6);
        Assert.That(File.Exists(_rig.FilePath), Is.False);
    }

    [Test]
    public void A_first_bend_that_agrees_makes_the_first_move_trusted_and_kept_at_the_next_stop()
    {
        _rig.Stand(1);
        _rig.Drive(1.5);
        _rig.Drive(8, wheels: -20);

        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Bend));
        Assert.That(_rig.Fusion.IsReverse, Is.False);
        Assert.That(_rig.Told, Is.Empty);

        _rig.Stand(3);
        var kept = StartDirectionService.Read(_rig.FilePath);
        Assert.That(kept!.KnownBy, Is.EqualTo(HeadingKnownBy.Bend));
        Assert.That(Rig.Off(kept.HeadingDeg, _rig.Heading), Is.LessThan(3));
    }

    [Test]
    public void A_heading_kept_from_a_tractor_parked_back_the_other_way_round_is_put_right_by_the_first_bend()
    {
        _rig.Park();
        _rig.StopApp();
        _rig.Heading = 180;                      // driven away with the app off, parked back on the spot facing south
        _rig.StartApp(imuZero: 77);
        _rig.Stand(1);
        Assert.That(Rig.Off(_rig.Shown, 0), Is.LessThan(1), "the heading kept: wrong");
        _rig.Told.Clear();

        _rig.Drive(1.5);
        _rig.Drive(8, wheels: 20);

        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.LessThan(3));
        Assert.That(_rig.Fusion.IsReverse, Is.False);
        Assert.That(_rig.Told, Is.EqualTo(new[]
        {
            "Heading kept from where the tractor was parked. Turned round since? Tap the tractor on the map (Reset Direction).",
            "Heading turned round: the first bend showed the tractor is going forwards.",
        }), "told it was kept as it moved off, then that the bend turned it round");
    }

    [Test]
    public void After_Reset_Direction_no_bend_turns_the_heading_round()
    {
        _rig.Stand(1);
        _rig.Drive(3);
        _rig.Fusion.ResetDirection();            // the operator: forwards is the way I go next
        _rig.Stand(0.5);
        _rig.Drive(-1.5);
        _rig.Drive(-8, wheels: 20);              // (he tapped it backing up: his word stands until 100 m at speed say otherwise)

        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Operator));
        Assert.That(_rig.Fusion.IsReverse, Is.False);
        Assert.That(_rig.Told, Is.Empty);
    }

    [Test]
    public void A_wheel_angle_no_longer_heard_says_nothing()
    {
        _rig.Stand(1);
        _rig.Drive(-1.5);
        _rig.ModuleSilent = true;                // the steer module's last reading stays what it was
        _rig.Drive(-8, wheels: 20);

        Assert.That(_rig.Fusion.IsReverse, Is.False);
        Assert.That(_rig.Told, Is.Empty);
    }

    [Test]
    public void With_no_steer_module_nothing_is_said_by_a_bend()
    {
        _rig.WheelSensor = false;
        _rig.Stand(1);
        _rig.Drive(-10, wheels: 20);
        Assert.That(_rig.Fusion.IsReverse, Is.False);
        Assert.That(_rig.Told, Is.Empty);
    }

    // ── Travel: nobody backs up 100 m at over 7 km/h ─────────────────────────────────────────────────────────────

    [TestCase(true)]
    [TestCase(false)]
    public void A_hundred_metres_at_speed_read_as_reversing_turn_the_heading_round(bool withImu)
    {
        _rig.HasImu = withImu;
        _rig.WheelSensor = false;                // no bend to help
        _rig.Stand(1);
        _rig.Drive(-3);                          // backed out: taken as forwards
        _rig.Stand(1);

        _rig.Drive(95, kmh: 8);                  // off down the track, forwards: read as reversing
        Assert.That(_rig.Fusion.IsReverse, Is.True);
        Assert.That(_rig.Told, Is.Empty);
        _rig.Drive(12, kmh: 8);

        Assert.That(_rig.Fusion.IsReverse, Is.False);
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.LessThan(3));
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Travel));
        Assert.That(_rig.Told, Is.EqualTo(new[] { "Heading turned round: 100 m driven at over 7 km/h read as reversing." }));
    }

    [Test]
    public void Slower_than_seven_kilometres_an_hour_the_travel_says_nothing()
    {
        _rig.WheelSensor = false;
        _rig.Stand(1);
        _rig.Drive(-3);
        _rig.Stand(1);
        _rig.Drive(300, kmh: 6.5);
        Assert.That(_rig.Fusion.IsReverse, Is.True, "as before: until Reset Direction");
        Assert.That(_rig.Told, Is.Empty);
    }

    [Test]
    public void With_Invert_WAS_set_wrong_a_bend_that_turned_the_heading_round_is_undone_by_the_travel_and_not_believed_again()
    {
        _rig.WheelSign = -1;                     // the sensor reads left for right
        _rig.Stand(1);
        _rig.Drive(1.5);
        _rig.Drive(8, wheels: 20);               // forwards, and the bend says "reversing"
        Assert.That(_rig.Fusion.IsReverse, Is.True, "turned round wrongly");
        Assert.That(_rig.Told, Has.Count.EqualTo(1));

        _rig.Drive(110, kmh: 8);

        Assert.That(_rig.Fusion.IsReverse, Is.False);
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.LessThan(3));
        Assert.That(_rig.Told, Has.Count.EqualTo(2));
        Assert.That(_rig.Told[1], Is.EqualTo(
            "Heading turned round: 100 m driven at over 7 km/h read as reversing. A bend had said so: check Invert WAS."));

        _rig.Drive(20, wheels: 20);
        _rig.Drive(20, wheels: -20);
        Assert.That(_rig.Fusion.IsReverse, Is.False, "no bend turns it again");
        Assert.That(_rig.Told, Has.Count.EqualTo(2));
    }

    [Test]
    public void A_bend_that_waited_for_AutoSteer_is_dropped_when_the_travel_says_the_heading_is_right()
    {
        _rig.WheelSign = -1;
        _rig.Stand(1);
        _rig.Drive(1.5);
        _rig.AutoSteerOn = true;
        _rig.Drive(8, wheels: 20);
        Assert.That(_rig.Told, Has.Count.EqualTo(1), "waiting for AutoSteer to go off");

        _rig.Drive(110, kmh: 8);
        Assert.That(_rig.Told, Has.Count.EqualTo(2));
        Assert.That(_rig.Told[1], Is.EqualTo("Heading left as it is: 100 m driven at over 7 km/h say it is right. Check Invert WAS."));

        _rig.AutoSteerOn = false;
        _rig.Drive(5);
        Assert.That(_rig.Fusion.IsReverse, Is.False);
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.LessThan(3));
        Assert.That(_rig.Told, Has.Count.EqualTo(2));
    }

    [Test]
    public void A_hundred_metres_backed_with_AutoSteer_on_are_dropped_when_the_next_hundred_go_forwards()
    {
        _rig.Stand(1);
        _rig.Drive(150, kmh: 8);
        _rig.AutoSteerOn = true;
        _rig.Drive(-110, kmh: 8);
        Assert.That(_rig.Told.Single(), Does.Contain("turned round when AutoSteer goes off"));
        _rig.Drive(110, kmh: 8);
        Assert.That(_rig.Told.Last(), Does.StartWith("Heading left as it is"));

        _rig.AutoSteerOn = false;
        _rig.Drive(5, kmh: 8);
        Assert.That(Rig.Off(_rig.Shown, 0), Is.LessThan(2), "not turned round");
        Assert.That(_rig.Fusion.IsReverse, Is.False);
    }

    [Test]
    public void Another_vehicle_on_the_same_spot_does_not_get_the_heading_kept()
    {
        // One tablet, two tractors: the first one driven away without it, the second parked there the other way round.
        _rig.Config.ActiveVehicleProfileName = "Maxxum";
        _rig.Park();
        _rig.StopApp();
        Assert.That(StartDirectionService.Read(_rig.FilePath)!.Vehicle, Is.EqualTo("Maxxum"));

        _rig.Config.ActiveVehicleProfileName = "Puma";
        _rig.StartApp(imuZero: 211);
        _rig.Stand(1);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.None));

        _rig.Config.ActiveVehicleProfileName = "MAXXUM"; // the right profile chosen while it stands, renamed by letter case since
        _rig.Stand(1);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Parked));
    }

    [Test]
    public void Once_the_travel_said_forwards_no_bend_turns_the_heading_round()
    {
        _rig.Stand(1);
        _rig.Drive(120, kmh: 8);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Travel));

        _rig.WheelSign = -1;                     // whatever the wheel angle sensor says from here
        _rig.Drive(30, wheels: 20);

        Assert.That(_rig.Fusion.IsReverse, Is.False);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Travel));
        Assert.That(_rig.Told, Is.Empty);
    }

    [Test]
    public void Invert_WAS_changed_forgets_a_heading_kept_on_a_bends_word_until_it_is_shown_again()
    {
        _rig.Stand(1);
        _rig.Drive(1.5);
        _rig.Drive(8, wheels: 20);
        _rig.Stand(3);
        Assert.That(StartDirectionService.Read(_rig.FilePath)!.KnownBy, Is.EqualTo(HeadingKnownBy.Bend));

        _rig.Config.AutoSteer.InvertWas = !_rig.Config.AutoSteer.InvertWas;
        _rig.Stand(4);
        Assert.That(File.Exists(_rig.FilePath), Is.False, "the bend was read with the other sign");

        _rig.Drive(8, wheels: 20);               // the next bend, with the sign as it now is, agrees
        _rig.Stand(3);
        Assert.That(File.Exists(_rig.FilePath), Is.True);
    }

    // ── Where it does not work ───────────────────────────────────────────────────────────────────────────────────

    [Test]
    public void Dual_GPS_switched_on_with_no_antennas_heading_the_way_is_learned_again_and_what_was_kept_is_forgotten()
    {
        // The app starts the heading again when Dual GPS goes on and the receiver gives no antennas' heading (as the
        // official app): a heading being learned again is not one to keep.
        _rig.Park();
        _rig.Config.Connections.IsDualGps = true;
        _rig.Stand(3);
        Assert.That(File.Exists(_rig.FilePath), Is.False);
        Assert.That(_rig.Told, Is.Empty);
    }

    // ── Two antennas (Dual GPS on) ───────────────────────────────────────────────────────────────────────────────

    [Test]
    public void With_two_antennas_the_heading_is_kept_where_the_tractor_parks_and_nothing_is_checked()
    {
        _rig.Config.Connections.IsDualGps = true;
        _rig.DualHeading = true;
        _rig.WheelSign = -1;                     // a wheel angle sensor the wrong way round: no bend is read
        _rig.Stand(0.5);
        double worst = 0;
        void Look() => worst = Math.Max(worst, Rig.Off(_rig.Shown, _rig.Heading));
        _rig.Drive(-3, each: Look);
        _rig.Drive(12, wheels: 20, each: Look);
        _rig.Drive(-150, kmh: 8, each: Look);    // nor is 100 m at speed backwards "forwards": the antennas know
        _rig.Stand(3);

        Assert.That(worst, Is.LessThan(0.01), "the antennas' heading, fix for fix");
        Assert.That(_rig.Told, Is.Empty);
        var kept = StartDirectionService.Read(_rig.FilePath);
        Assert.That(kept, Is.Not.Null, "kept for a start before the antennas' heading comes");
        Assert.That(kept!.KnownBy, Is.EqualTo(HeadingKnownBy.Dual));
        Assert.That(Rig.Off(kept.HeadingDeg, _rig.Heading), Is.LessThan(0.01));
    }

    [Test]
    public void With_two_antennas_a_start_before_the_antennas_heading_comes_takes_the_heading_kept()
    {
        _rig.Config.Connections.IsDualGps = true;
        _rig.DualHeading = true;
        _rig.Stand(0.5);
        _rig.Drive(10);
        _rig.Stand(3);                           // parked: the antennas' heading is kept
        _rig.StopApp();

        // The key on again: the receiver finds its position before its heading, and the tractor backs out.
        _rig.StartApp(imuZero: 300);
        _rig.DualHeading = false;
        _rig.Stand(1);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Parked));
        double worst = 0;
        _rig.Drive(-3, each: () => worst = Math.Max(worst, Rig.Off(_rig.Shown, _rig.Heading)));

        Assert.That(worst, Is.LessThan(1), "never drawn the wrong way round");
        Assert.That(_rig.Fusion.IsReverse, Is.True);
        Assert.That(_rig.Told, Has.Count.EqualTo(1));
        Assert.That(_rig.Told[0], Does.StartWith("Heading kept from where the tractor was parked."));

        // The antennas' heading comes: it is the heading from that fix on.
        _rig.DualHeading = true;
        _rig.Drive(-0.5);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Dual));
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.LessThan(0.01));
        Assert.That(_rig.Fusion.IsReverse, Is.True);
        Assert.That(_rig.Told, Has.Count.EqualTo(1));
    }

    [Test]
    public void With_two_antennas_the_key_off_and_on_with_the_app_left_open_takes_the_heading_kept_again()
    {
        var clock = new TestClock(new DateTime(2026, 12, 23, 8, 0, 0, DateTimeKind.Utc));
        Clock.Set(clock);
        try
        {
            _rig.Config.Connections.IsDualGps = true;
            _rig.DualHeading = true;
            _rig.Stand(0.5);
            _rig.Drive(10);
            _rig.Stand(3);

            // A minute with no fix; then the receiver's position without its heading, the IMU from a new zero.
            _rig.Gap(60);
            clock.Advance(TimeSpan.FromSeconds(60));
            _rig.DualHeading = false;
            _rig.ImuZero = 300;
            _rig.Stand(1);
            Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Parked));
            double worst = 0;
            _rig.Drive(-3, each: () => worst = Math.Max(worst, Rig.Off(_rig.Shown, _rig.Heading)));

            Assert.That(worst, Is.LessThan(1));
            Assert.That(_rig.Fusion.IsReverse, Is.True);
        }
        finally { Clock.Reset(); }
    }

    [Test]
    public void With_two_antennas_the_heading_lost_while_backing_goes_on_from_the_antennas_last_one()
    {
        _rig.Config.Connections.IsDualGps = true;
        _rig.DualHeading = true;
        _rig.Stand(0.5);
        _rig.Drive(5);
        _rig.Drive(-2);
        _rig.DualHeading = false;                // trees, the second antenna's cable
        double worst = 0;
        bool forwards = false;
        _rig.Drive(-5, each: () =>
        {
            worst = Math.Max(worst, Rig.Off(_rig.Shown, _rig.Heading));
            forwards |= !_rig.Fusion.IsReverse;
        });

        Assert.That(worst, Is.LessThan(1));
        Assert.That(forwards, Is.False, "it backs all the way");
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Dual), "still what the antennas said");
        Assert.That(_rig.Told, Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void With_Dual_GPS_on_and_never_an_antennas_heading_the_first_bend_turns_a_wrong_start_round(bool withImu)
    {
        // The second antenna unplugged with Dual GPS left on in the app: a one-antenna tractor.
        _rig.Config.Connections.IsDualGps = true;
        _rig.HasImu = withImu;
        _rig.Stand(1);
        _rig.Drive(-1.5);                        // backed out first: taken as forwards
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.GreaterThan(170));

        _rig.Drive(-6, wheels: 20);

        Assert.That(_rig.Fusion.IsReverse, Is.True);
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.LessThan(withImu ? 3 : 12));
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Bend));
        Assert.That(_rig.Told, Is.EqualTo(new[] { "Heading turned round: the first bend showed the tractor is reversing." }));
    }

    [Test]
    public void With_reverse_detection_off_nothing_is_kept_and_what_was_kept_is_forgotten()
    {
        _rig.Park();
        _rig.Config.Connections.ReverseDetection = false;
        _rig.Stand(3);
        Assert.That(File.Exists(_rig.FilePath), Is.False);
    }

    [Test]
    public void A_fix_with_no_position_is_left_alone()
    {
        _rig.Park();
        _rig.FixQuality = 0;
        _rig.N += 50;                            // nonsense while the receiver has no fix
        _rig.Stand(1);
        Assert.That(File.Exists(_rig.FilePath), Is.True);
    }

    [Test]
    public void On_the_simulator_nothing_is_kept()
    {
        _rig.Simulator = true;
        _rig.Stand(1);
        _rig.Drive(150, kmh: 8);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Travel));
        _rig.Stand(4);
        Assert.That(File.Exists(_rig.FilePath), Is.False);
    }

    [Test]
    public void The_simulator_switched_off_starts_the_heading_again_and_the_real_tractors_spot_still_knows()
    {
        _rig.Park();
        _rig.Told.Clear();

        // The simulator drives somewhere else, the real tractor standing where it was parked.
        double e = _rig.E, n = _rig.N, heading = _rig.Heading;
        _rig.Simulator = true;
        _rig.E += 500;
        _rig.Heading = 90;
        _rig.Drive(30);
        Assert.That(File.Exists(_rig.FilePath), Is.True, "the file is the real tractor's");

        _rig.Simulator = false;
        (_rig.E, _rig.N, _rig.Heading) = (e, n, heading);
        _rig.Stand(0.5);

        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Parked), "not the simulator's east");
        Assert.That(Rig.Off(_rig.Shown, 0), Is.LessThan(1));
        Assert.That(_rig.Told, Is.Empty, "told as the tractor moves off");

        _rig.Drive(2);
        Assert.That(_rig.Told, Has.Count.EqualTo(1));
        Assert.That(_rig.Told[0], Does.StartWith("Heading kept from where the tractor was parked."));
    }

    [Test]
    public void The_simulator_backing_out_is_turned_round_by_its_own_wheels()
    {
        var simulator = Substitute.For<IGpsSimulationService>();
        simulator.WheelsDeg.Returns(_ => _rig.Wheels);
        _rig.WheelSensor = false;                // the steer module on the network reads a parked tractor
        _rig.StopApp();
        _rig.StartApp(simulator: simulator);
        _rig.Simulator = true;

        _rig.Stand(1);
        _rig.Drive(-1.5);
        _rig.Drive(-6, wheels: 20);

        Assert.That(_rig.Fusion.IsReverse, Is.True);
        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.LessThan(3));
    }

    [Test]
    public void The_simulator_turned_round_leaves_the_heading_kept_of_the_real_tractor()
    {
        _rig.Park();
        Assert.That(File.Exists(_rig.FilePath));
        var simulator = Substitute.For<IGpsSimulationService>();
        simulator.WheelsDeg.Returns(_ => _rig.Wheels);
        _rig.StopApp();
        _rig.StartApp(simulator: simulator);
        _rig.Stand(1);

        _rig.Simulator = true;
        _rig.Stand(1);
        _rig.Drive(-1.5);
        _rig.Drive(-6, wheels: 20);

        Assert.That(Rig.Off(_rig.Shown, _rig.Heading), Is.LessThan(3), "the simulated tractor was turned round");
        Assert.That(File.Exists(_rig.FilePath));
    }

    // ── The file ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Test]
    public void What_is_written_reads_back_the_same()
    {
        var parked = new ParkedHeading(38.5712345, -7.9087654, 271.25, HeadingKnownBy.Operator, 5,
            new DateTime(2026, 12, 22, 23, 5, 7, DateTimeKind.Utc));
        StartDirectionService.Write(_rig.FilePath, parked);
        StartDirectionService.Write(_rig.FilePath, parked with { HeadingDeg = 12.5 });   // over the one before

        Assert.That(StartDirectionService.Read(_rig.FilePath), Is.EqualTo(parked with { HeadingDeg = 12.5 }));
        Assert.That(Directory.GetFiles(_rig.Folder), Has.Length.EqualTo(1));
        string text = File.ReadAllText(_rig.FilePath);
        Assert.That(text, Does.Contain("\"format\": \"agopenweb-parked-heading\""));
        Assert.That(text, Does.Contain("\"version\": 1"));
        Assert.That(text, Does.Contain("12.5"), "a point, whatever the computer's language");
    }

    [Test]
    public void Written_in_a_language_with_a_decimal_comma_it_still_reads()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("pt-PT");
            var parked = new ParkedHeading(38.5712345, -7.9087654, 271.25, HeadingKnownBy.Travel, 4,
                new DateTime(2026, 12, 22, 23, 5, 7, DateTimeKind.Utc));
            StartDirectionService.Write(_rig.FilePath, parked);
            Assert.That(StartDirectionService.Read(_rig.FilePath), Is.EqualTo(parked));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    private const string Good = """
        { "format": "agopenweb-parked-heading", "version": 1, "latitude": 38.57, "longitude": -7.9,
          "headingDeg": 90, "knownBy": "Travel", "fixQuality": 4, "savedUtc": "2026-12-22T23:05:07Z" }
        """;

    [Test]
    public void A_whole_file_reads() => Assert.That(ReadText(Good), Is.Not.Null);

    [TestCase("", TestName = "An_empty_file_is_not_used")]
    [TestCase("{ \"format\": \"agopenweb-parked-heading\", \"version\": 1, \"latitude\": 38.57, \"longi", TestName = "A_file_cut_short_by_a_power_cut_is_not_used")]
    [TestCase("\0\0\0\0\0\0\0\0\0\0\0\0", TestName = "A_file_of_zeros_is_not_used")]
    [TestCase("[1, 2, 3]", TestName = "A_file_that_is_no_object_is_not_used")]
    [TestCase("\"agopenweb-parked-heading\"", TestName = "A_file_that_is_one_string_is_not_used")]
    public void A_damaged_file_is_not_used(string text) => Assert.That(ReadText(text), Is.Null);

    [TestCase("\"agopenweb-parked-heading\"", "\"something-else\"", TestName = "Another_format_is_not_used")]
    [TestCase("\"version\": 1", "\"version\": 2", TestName = "A_later_version_is_not_used")]
    [TestCase("\"version\": 1", "\"version\": \"1\"", TestName = "A_version_that_is_no_number_is_not_used")]
    [TestCase("\"latitude\": 38.57", "\"latitude\": \"38.57\"", TestName = "A_latitude_that_is_no_number_is_not_used")]
    [TestCase("\"latitude\": 38.57", "\"latitude\": 138.57", TestName = "A_latitude_off_the_earth_is_not_used")]
    [TestCase("\"latitude\": 38.57, \"longitude\": -7.9", "\"latitude\": 0, \"longitude\": 0", TestName = "A_place_at_zero_zero_is_not_used")]
    [TestCase("\"longitude\": -7.9,", "", TestName = "A_file_with_no_longitude_is_not_used")]
    [TestCase("\"headingDeg\": 90", "\"headingDeg\": 1e999", TestName = "A_heading_that_is_no_finite_number_is_not_used")]
    [TestCase("\"knownBy\": \"Travel\"", "\"knownBy\": \"FirstMove\"", TestName = "A_first_move_only_taken_as_forwards_is_not_used")]
    [TestCase("\"knownBy\": \"Travel\"", "\"knownBy\": \"None\"", TestName = "A_heading_known_by_nothing_is_not_used")]
    [TestCase("\"knownBy\": \"Travel\"", "\"knownBy\": \"42\"", TestName = "A_way_of_knowing_this_build_does_not_have_is_not_used")]
    [TestCase("\"knownBy\": \"Travel\"", "\"knownBy\": 2", TestName = "A_way_of_knowing_that_is_no_text_is_not_used")]
    [TestCase("\"version\": 1", "\"version\": 1.5", TestName = "A_version_that_is_no_whole_number_is_not_used")]
    public void A_file_changed_is_not_used(string from, string to)
    {
        Assume.That(Good, Does.Contain(from));
        Assert.That(ReadText(Good.Replace(from, to)), Is.Null);
    }

    [TestCase("\"fixQuality\": 4", "\"fixQuality\": \"4\"")]
    [TestCase("\"fixQuality\": 4", "\"fixQuality\": 4.5")]
    [TestCase("\"fixQuality\": 4,", "")]
    [TestCase("\"savedUtc\": \"2026-12-22T23:05:07Z\"", "\"savedUtc\": \"yesterday\"")]
    [TestCase("\"savedUtc\": \"2026-12-22T23:05:07Z\"", "\"savedUtc\": 7")]
    public void A_fix_quality_or_a_time_that_does_not_read_leaves_the_heading_usable_as_one_kept_without_RTK(string from, string to)
    {
        Assume.That(Good, Does.Contain(from));
        var read = ReadText(Good.Replace(from, to));
        Assert.That(read, Is.Not.Null);
        Assert.That(read!.HeadingDeg, Is.EqualTo(90));
        if (from.Contains("fixQuality")) Assert.That(read.SameSpotWithinM(4), Is.EqualTo(ParkedHeading.SameSpotM));
    }

    [Test]
    public void A_heading_outside_one_turn_is_brought_into_it()
        => Assert.That(ReadText(Good.Replace("\"headingDeg\": 90", "\"headingDeg\": -90"))!.HeadingDeg, Is.EqualTo(270));

    [Test]
    public void A_damaged_file_does_not_stop_the_start_and_is_replaced_at_the_next_stop()
    {
        _rig.StopApp();
        Directory.CreateDirectory(_rig.Folder);
        File.WriteAllText(_rig.FilePath, "{ \"format\": \"agopenweb-parked-heading\", \"ver");
        Assert.DoesNotThrow(() => _rig.StartApp());

        _rig.Stand(1);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.None));
        _rig.Park();
        Assert.That(StartDirectionService.Read(_rig.FilePath), Is.Not.Null);
    }

    [Test]
    public void A_write_cut_by_a_power_cut_leaves_the_file_before_it()
    {
        _rig.Park();
        _rig.StopApp();
        File.WriteAllText(_rig.FilePath + ".new", "{ \"format\": \"agopenweb-parked-hea");   // the write that never ended

        _rig.StartApp(imuZero: 5);
        _rig.Stand(1);
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Parked));

        _rig.Drive(3);
        Assert.That(Directory.Exists(_rig.Folder) ? Directory.GetFiles(_rig.Folder) : Array.Empty<string>(), Is.Empty,
            "leaving the spot takes the half-written one too");
    }

    [Test]
    public void The_file_is_written_off_the_cycles_thread_and_a_stop_still_writes_it()
    {
        _rig.DeferIo = true;
        _rig.Park();
        Assert.That(File.Exists(_rig.FilePath), Is.False, "asked for, not yet made");
        Assert.That(_rig.Io, Has.Count.EqualTo(1), "one piece of work queued, however many changes");

        _rig.StopApp();
        Assert.That(File.Exists(_rig.FilePath), Is.True);

        _rig.Io[0]();                            // the queued work, run late: nothing left to do
        Assert.That(File.Exists(_rig.FilePath), Is.True);
    }

    [Test]
    public void Of_two_changes_asked_for_before_the_disk_is_reached_the_last_one_wins()
    {
        _rig.DeferIo = true;
        _rig.Park();                             // write it
        _rig.Drive(3);                           // delete it
        Assert.That(_rig.Io, Has.Count.EqualTo(1));
        _rig.Io[0]();
        Assert.That(File.Exists(_rig.FilePath), Is.False);

        _rig.Io.Clear();
        _rig.Drive(120, kmh: 8);
        _rig.Stand(3);                           // write it
        Assert.That(_rig.Io, Has.Count.EqualTo(1));
        _rig.Io[0]();
        Assert.That(File.Exists(_rig.FilePath), Is.True);
    }

    [Test]
    public void A_data_folder_that_cannot_be_written_never_stops_the_cycle()
    {
        _rig.StopApp();
        // A file where the folder should be: every write fails.
        string blocked = Path.Combine(Path.GetTempPath(), "aow-parked-blocked-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocked, "x");
        try
        {
            _rig.StartApp(folder: Path.Combine(blocked, "inside"));
            Assert.DoesNotThrow(() => _rig.Park());
            Assert.DoesNotThrow(() => _rig.Drive(3));
            Assert.DoesNotThrow(() => _rig.StopApp());
        }
        finally { File.Delete(blocked); }
    }

    [Test]
    public void Before_it_is_started_and_after_it_is_stopped_it_does_nothing()
    {
        _rig.Park();
        _rig.StopApp();
        File.Delete(_rig.FilePath);

        _rig.Stand(3);                           // the cycle's last fixes after the stop
        Assert.That(File.Exists(_rig.FilePath), Is.False);
        _rig.Drive(-5, wheels: 20);
        Assert.That(_rig.Told, Is.Empty);
    }

    [Test]
    public void A_listener_of_the_notice_that_throws_does_not_reach_the_cycle()
    {
        _rig.Park();
        _rig.StopApp();
        _rig.StartApp(imuZero: 9);
        _rig.Service.Notice += _ => throw new InvalidOperationException("a screen");
        Assert.DoesNotThrow(() => { _rig.Stand(1); _rig.Drive(2); }); // told as it moves off
        Assert.That(_rig.Told, Has.Count.EqualTo(1), "the notice was raised");
        Assert.That(_rig.Fusion.KnownBy, Is.EqualTo(HeadingKnownBy.Parked));
    }

    [Test]
    public void The_notice_is_raised_on_the_host_loop()
    {
        var host = Substitute.For<IUiDispatcher>();
        var posted = new List<Action>();
        host.When(h => h.Post(Arg.Any<Action>())).Do(call => posted.Add(call.Arg<Action>()));
        _rig.Park();
        _rig.StopApp();
        _rig.StartApp(imuZero: 9, host: host);

        _rig.Stand(1);
        Assert.That(posted, Is.Empty, "nothing is told while it stands");
        _rig.Drive(1);
        Assert.That(_rig.Told, Is.Empty, "not on the cycle's thread");
        Assert.That(posted, Has.Count.EqualTo(1));
        posted[0]();
        Assert.That(_rig.Told, Has.Count.EqualTo(1));
    }

    private ParkedHeading? ReadText(string text)
    {
        Directory.CreateDirectory(_rig.Folder);
        File.WriteAllText(_rig.FilePath, text);
        ParkedHeading? read = null;
        Assert.DoesNotThrow(() => read = StartDirectionService.Read(_rig.FilePath));
        return read;
    }

    /// <summary>A tractor, its receiver, IMU and steer module, and the app round them.</summary>
    private sealed class Rig : IDisposable
    {
        private const double Lat0 = 38.57, Lon0 = -7.91, Wheelbase = 2.7;
        private static readonly double MetresPerDegree = 6_371_008.8 * Math.PI / 180.0;

        public readonly ConfigurationStore Config = new();
        public readonly IAutoSteerService AutoSteer = Substitute.For<IAutoSteerService>();
        public readonly List<string> Told = new();
        public readonly List<Action> Io = new();
        public string Folder = Path.Combine(Path.GetTempPath(), "aow-parked-" + Guid.NewGuid().ToString("N"));
        public bool DeferIo;
        public GpsHeadingFusionService Fusion = null!;
        public StartDirectionService Service = null!;

        // The tractor: the antenna's place (m), the way its nose points (degrees), what its sensors say.
        public double E, N, Heading;
        public double ImuZero = 123;
        public bool HasImu = true;
        public bool DualHeading;          // the receiver gives the antennas' heading (a $PAOGI with its heading)
        public int FixQuality = 4;
        public bool AutoSteerOn, Simulator;
        public bool WheelSensor = true, ModuleSilent;
        public double WheelSign = 1;
        public double Wheels;
        public double Shown = double.NaN;
        private long _nowMs = 5_000_000, _steerTicks = 100;
        private readonly string _firstFolder;

        public string FilePath => Path.Combine(Folder, StartDirectionService.FileName);
        public double Latitude => Lat0 + N / MetresPerDegree;
        public double Longitude => Lon0 + E / (MetresPerDegree * Math.Cos(Lat0 * Math.PI / 180.0));

        public Rig()
        {
            _firstFolder = Folder;
            var c = Config.Connections;
            c.IsDualGps = false;
            c.AutoDualFix = false;
            c.MinGpsStep = 0.05;
            c.FixToFixDistance = 0.5;
            c.HeadingFusionWeight = 0.3;
            c.ReverseDetection = true;
            Config.Vehicle.Wheelbase = Wheelbase;
            AutoSteer.LastSteerReading.Returns(_ => Reading());
            StartApp();
        }

        private (SteerModuleData Data, DateTime Utc, long ReceivedTicks) Reading() => WheelSensor
            ? (new SteerModuleData(Wheels * WheelSign, 0, 0, false, false, false, false, 0), DateTime.UtcNow, _steerTicks)
            : (default, default, long.MinValue);

        /// <summary>The app started: a new fusion and a new service on the same data folder.</summary>
        public void StartApp(double? imuZero = null, IGpsSimulationService? simulator = null, IUiDispatcher? host = null,
            string? folder = null)
        {
            if (imuZero is { } zero) ImuZero = zero;
            if (folder is not null) Folder = folder;
            _nowMs += 60_000;
            Fusion = new GpsHeadingFusionService(Config);
            Service = new StartDirectionService(Config, Fusion, AutoSteer, simulator, host, null, Folder, () => _nowMs,
                work => { if (DeferIo) Io.Add(work); else work(); });
            Service.Notice += Told.Add;
            Service.Start();
        }

        public void StopApp() => Service.Stop();

        /// <summary>One fix, as the GPS cycle's pose step runs it; the speed as a receiver sends it (no sign).</summary>
        public double Fix(double speedKmh)
        {
            _nowMs += 100;
            if (WheelSensor && !ModuleSilent) _steerTicks++;
            Service.Before(Latitude, Longitude, speedKmh, FixQuality, Simulator);
            double fused = DualHeading
                ? Fusion.FuseHeading(Norm(Heading), 0, false, speedKmh / 3.6, E, N, true)
                : Fusion.FuseHeading(0, Norm(Heading + ImuZero), HasImu, speedKmh / 3.6, E, N, false);
            return Shown = Service.After(fused, E, N, AutoSteerOn);
        }

        public void Stand(double seconds)
        {
            for (int i = 0; i < (int)Math.Round(seconds * 10); i++) Fix(0);
        }

        /// <summary>Drive that far (back when under 0) at that speed with the wheels held at that angle (+ right).</summary>
        public void Drive(double metres, double kmh = 3, double wheels = 0, Action? each = null)
        {
            Wheels = wheels;
            double step = kmh / 3.6 * 0.1 * Math.Sign(metres);
            int fixes = (int)Math.Ceiling(Math.Abs(metres / step) - 1e-9);
            for (int i = 0; i < fixes; i++)
            {
                double rad = Heading * Math.PI / 180.0;
                E += step * Math.Sin(rad);
                N += step * Math.Cos(rad);
                Heading = Norm(Heading + step / Wheelbase * Math.Tan(wheels * Math.PI / 180.0) * 180.0 / Math.PI);
                Fix(kmh);
                each?.Invoke();
            }
            Wheels = 0;
        }

        /// <summary>Drive far enough for the heading to be trusted, then stand until it is kept.</summary>
        public void Park()
        {
            Stand(0.5);
            Drive(150, kmh: 8);
            Stand(3);
        }

        /// <summary>No fix for that long.</summary>
        public void Gap(double seconds) => _nowMs += (long)(seconds * 1000);

        public static double Norm(double deg) => ((deg % 360) + 360) % 360;

        public static double Off(double a, double b)
        {
            double d = Math.Abs(a - b) % 360;
            return d > 180 ? 360 - d : d;
        }

        public void Dispose()
        {
            try { Service.Stop(); } catch { /* a test's own blocked folder */ }
            foreach (string folder in new[] { _firstFolder, Folder })
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
