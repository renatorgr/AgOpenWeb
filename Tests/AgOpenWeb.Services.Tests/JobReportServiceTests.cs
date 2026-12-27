// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Job;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services.Fields;
using AgOpenWeb.Services.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The job's report (fork only; <see cref="JobReportService"/>): what is counted while a job is open, ten times a
/// second, and kept in the job; why AutoSteer went off; the report's text; job.json keeping it.
/// </summary>
[TestFixture, NonParallelizable]
public class JobReportServiceTests
{
    private ConfigurationStore _store = null!;
    private IJobService _jobs = null!;
    private ICoverageMapService _coverage = null!;
    private VehicleState _vehicle = null!;
    private OperationState _operation = null!;
    private YouTurnState _youTurn = null!;
    private IModuleCommunicationService _modules = null!;
    private INtripClientService _ntrip = null!;
    private ISprayerService _sprayer = null!;
    private JobReportService _svc = null!;
    private Job _job = null!;
    private long _now;
    private double _motion; // the motion clock, ms
    private double _scale; // 1, or 10 in the simulator's time-lapse
    private NtripState _ntripState = NtripState.Streaming;

    [SetUp]
    public void SetUp()
    {
        _scale = 1;
        _store = new ConfigurationStore();
        ConfigurationStore.SetInstance(_store);
        _jobs = Substitute.For<IJobService>();
        _job = new Job { FieldName = "Couto", TaskName = "2026-12-25_Sow" };
        _jobs.ActiveJob.Returns(_ => _job);
        _coverage = Substitute.For<ICoverageMapService>();
        _vehicle = new VehicleState();
        _operation = new OperationState();
        _youTurn = new YouTurnState();
        _modules = Substitute.For<IModuleCommunicationService>();
        _ntrip = Substitute.For<INtripClientService>();
        _ntrip.IsActive.Returns(true);
        _ntrip.Status.Returns(_ => new NtripSessionStatus(_ntripState, "", null, "", 0, 0, NtripVersion.V2));
        _sprayer = Substitute.For<ISprayerService>();
        var host = Substitute.For<IUiDispatcher>();
        host.CheckAccess().Returns(true);
        _svc = new JobReportService(_jobs, _coverage, _vehicle, _operation, _youTurn, _store, _modules, host,
            Substitute.For<IUiTimerFactory>(), NullLogger<JobReportService>.Instance, _ntrip, _sprayer)
        {
            NowMs = () => _now,
            MotionNowMs = () => _motion,
            Now = () => new DateTime(2026, 12, 25, 9, 0, 0).AddMilliseconds(_now),
        };
        _svc.Tick(); // the job's first look
    }

    // The real clock on by ms, and the motion clock with it.
    private void Pass(long ms)
    {
        _now += ms;
        _motion += ms * _scale;
    }

    // Ticks for ms (real), 100 ms apart, the tractor driving north at speed (m/s) by the motion clock.
    private void Drive(double ms, double speed)
    {
        _vehicle.Speed = speed;
        for (double t = 0; t < ms; t += JobReportService.TickMs)
        {
            Pass(JobReportService.TickMs);
            _vehicle.Northing += speed * _scale * JobReportService.TickMs / 1000.0;
            _svc.Tick();
        }
    }

    [Test]
    public void The_time_moving_the_RTK_time_the_way_and_AutoSteer_are_counted()
    {
        _vehicle.FixQuality = 4;
        _operation.IsAutoSteerEngaged = true;
        Drive(10_000, 2);
        _vehicle.FixQuality = 5;
        _operation.IsAutoSteerEngaged = false;
        Drive(5_000, 2);
        Drive(5_000, 0); // standing: no time moving, no way
        var r = _job.Report!;
        Assert.Multiple(() =>
        {
            Assert.That(r.MovingSeconds, Is.EqualTo(15).Within(0.2));
            Assert.That(r.RtkFixedSeconds, Is.EqualTo(10).Within(0.2));
            Assert.That(r.RtkFloatSeconds, Is.EqualTo(5).Within(0.2));
            Assert.That(r.AutoSteerSeconds, Is.EqualTo(10).Within(0.2));
            Assert.That(r.DistanceM, Is.EqualTo(30).Within(0.5));
            Assert.That(_job.DistanceTraveledMeters, Is.Zero, "the job's own number is the job service's to count (#1195)");
            Assert.That(r.FirstMovingAt, Is.Not.Null);
            Assert.That(r.LastMovingAt, Is.GreaterThan(r.FirstMovingAt));
        });
    }

    [Test]
    public void A_jump_and_a_held_up_host_count_no_way_nor_time()
    {
        Drive(1_000, 2);
        double way = _job.Report?.DistanceM ?? 0;
        _vehicle.Northing += 50; // a jump
        Pass(5_000);             // and the host loop held up
        _svc.Tick();
        Drive(1_000, 2);
        Assert.That(_job.Report!.DistanceM, Is.EqualTo(way + 2).Within(0.3));
        Assert.That(_job.Report.MovingSeconds, Is.EqualTo(2).Within(0.2));
    }

    [Test]
    public void In_the_simulators_time_lapse_the_time_moving_is_the_driving_time_as_the_work_time_is()
    {
        _scale = 10;
        _vehicle.FixQuality = 4;
        Drive(6_000, 6); // a minute of driving at 21.6 km/h: 6 m a look, more than a jump at 1x
        Assert.Multiple(() =>
        {
            Assert.That(_job.Report!.MovingSeconds, Is.EqualTo(60).Within(1.5));
            Assert.That(_job.Report.RtkFixedSeconds, Is.EqualTo(_job.Report.MovingSeconds));
            Assert.That(_job.Report.DistanceM, Is.EqualTo(360).Within(10));
        });

        double moving = _job.Report!.MovingSeconds, way = _job.Report.DistanceM;
        _vehicle.Northing += 50; // a jump, and a gap by the real clock
        Pass(5_000);
        _svc.Tick();
        Drive(1_000, 6);
        Assert.That(_job.Report.MovingSeconds, Is.EqualTo(moving + 10).Within(1.5), "a gap is still no time");
        Assert.That(_job.Report.DistanceM, Is.EqualTo(way + 60).Within(10), "and a jump no way");
    }

    [Test]
    public void The_text_says_1_time_and_1_change()
    {
        var one = JobReport.None.WithOff("AutoSteer off: GPS data lost") with { NtripDrops = 1, WorkChanges = 1 };
        var two = one.WithOff("AutoSteer off: GPS data lost") with { NtripDrops = 0, WorkChanges = 2 };
        string Text(JobReport r)
        {
            _jobs.GetJob("Couto", "Old").Returns(new Job { FieldName = "Couto", TaskName = "Old", Report = r });
            return JobReportService.TextOf(_svc.ReportOf("Couto", "Old")!, true, DateTime.Now);
        }
        Assert.Multiple(() =>
        {
            Assert.That(Text(one), Does.Contain("AutoSteer off: 1 time" + Environment.NewLine));
            Assert.That(Text(one), Does.Contain("NTRIP lost: 1 time" + Environment.NewLine));
            Assert.That(Text(one), Does.Contain("Work switch: 1 change, 0 lifted"));
            Assert.That(Text(two), Does.Contain("AutoSteer off: 2 times"));
            Assert.That(Text(two), Does.Contain("NTRIP lost: 0 times"));
            Assert.That(Text(two), Does.Contain("Work switch: 2 changes, 0 lifted"));
        });
    }

    [Test]
    public void Why_AutoSteer_went_off_is_what_the_operator_was_told_just_before_else_the_operator()
    {
        _operation.IsAutoSteerEngaged = true;
        Drive(500, 2);
        _svc.Told("AutoSteer off: end of the pass and no U-turn here. Turn by hand.");
        _operation.IsAutoSteerEngaged = false;
        Drive(500, 2);
        _operation.IsAutoSteerEngaged = true;
        Drive(500, 2);
        _svc.Told("AutoSteer off: end of the pass and no U-turn here. Turn by hand.");
        _operation.IsAutoSteerEngaged = false;
        Drive(500, 2);
        _operation.IsAutoSteerEngaged = true;
        Drive(500, 2);
        _svc.Told("Marked as painted: 30 m²");
        Drive(3_000, 2); // said long before
        _operation.IsAutoSteerEngaged = false;
        Drive(1_100, 2);
        var r = _job.Report!;
        Assert.Multiple(() =>
        {
            Assert.That(r.AutoSteerOffs, Is.EqualTo(3));
            Assert.That(r.OffReasons[0], Is.EqualTo(new JobReportReason("AutoSteer off: end of the pass and no U-turn here. Turn by hand.", 2)));
            Assert.That(r.OffReasons[1], Is.EqualTo(new JobReportReason(JobReportService.ByOperator, 1)));
        });
    }

    [Test]
    public void Another_job_starts_from_what_it_kept_and_what_is_on_then_is_no_change()
    {
        _operation.IsAutoSteerEngaged = true;
        Drive(500, 2);
        var other = new Job { FieldName = "Tapada", TaskName = "Spray", Report = JobReport.None with { UTurns = 7 } };
        _job = other;
        _operation.IsAutoSteerEngaged = false; // goes off as the job changes: the first look of the other job
        _svc.Tick();
        Drive(1_500, 2);
        Assert.Multiple(() =>
        {
            Assert.That(other.Report!.UTurns, Is.EqualTo(7), "what it kept");
            Assert.That(other.Report.AutoSteerOffs, Is.Zero, "no off counted for the change of job");
        });
    }

    [Test]
    public void U_turns_NTRIP_drops_and_the_sprayers_litres_are_counted()
    {
        _sprayer.Status.Returns(new SprayerStatus(3, 40, 100, true, 1, 8, SprayerAlarms.None));
        _svc.Tick();
        _youTurn.IsExecuting = true;
        Drive(500, 2);
        _youTurn.IsExecuting = false;
        Drive(500, 2);
        _ntripState = NtripState.Waiting;
        Drive(500, 2);
        _ntripState = NtripState.Streaming;
        Drive(500, 2);
        _sprayer.Status.Returns(new SprayerStatus(3, 40, 112.5, true, 1, 8, SprayerAlarms.None));
        Drive(500, 2);
        _sprayer.Status.Returns(new SprayerStatus(3, 40, 2, true, 1, 8, SprayerAlarms.None)); // the module started again
        Drive(500, 2);
        _sprayer.Status.Returns(new SprayerStatus(3, 40, 5, true, 1, 8, SprayerAlarms.None));
        Drive(1_100, 2);
        var r = _job.Report!;
        Assert.Multiple(() =>
        {
            Assert.That(r.UTurns, Is.EqualTo(1));
            Assert.That(_job.UTurnCount, Is.Zero, "the job service's to count");
            Assert.That(r.NtripDrops, Is.EqualTo(1));
            Assert.That(r.Litres, Is.EqualTo(12.5 + 3).Within(1e-9), "a step down is the module started again");
        });
    }

    [Test]
    public void The_work_switch_changes_and_its_short_drops_moving()
    {
        _store.Tool.IsWorkSwitchEnabled = true;
        _store.Tool.IsWorkSwitchActiveLow = true;
        _modules.WorkSwitchHigh.Returns(false); // closed: in work
        _svc.Tick();
        Drive(500, 2);
        _modules.WorkSwitchHigh.Returns(true);  // lifted for 0.5 s
        Drive(500, 2);
        _modules.WorkSwitchHigh.Returns(false);
        Drive(500, 2);
        _modules.WorkSwitchHigh.Returns(true);  // lifted for 5 s: at the end of the pass
        Drive(5_000, 2);
        _modules.WorkSwitchHigh.Returns(false);
        Drive(500, 0);
        _modules.WorkSwitchHigh.Returns(true);  // lifted standing
        Drive(500, 0);
        _modules.WorkSwitchHigh.Returns(false);
        Drive(1_100, 0);
        var r = _job.Report!;
        Assert.That(r.WorkChanges, Is.EqualTo(6));
        Assert.That(r.WorkShortDrops, Is.EqualTo(1), "only the half second moving");
    }

    [Test]
    public void The_report_has_the_jobs_own_numbers_and_says_so_as_text()
    {
        _job.Work = new JobWorkTotals(3600, 20_000, 3000);
        _coverage.TotalWorkedArea.Returns(21_000);
        _coverage.ActualAreaCovered.Returns(20_000);
        _vehicle.FixQuality = 4;
        Drive(1_100, 2);
        var view = _svc.ReportOf("Couto", "2026-12-25_Sow")!;
        Assert.Multiple(() =>
        {
            Assert.That(view.Live, Is.True);
            Assert.That(view.Counted, Is.True);
            Assert.That(view.WorkSeconds, Is.EqualTo(3600));
            Assert.That(view.CoveredSqM, Is.EqualTo(20_000));
            Assert.That(view.Report.WorkedSqM, Is.EqualTo(21_000));
            Assert.That(_job.AreaWorkedHectares, Is.Zero, "the job service's to write");
        });
        var text = JobReportService.TextOf(view, metric: true, new DateTime(2026, 12, 25, 18, 0, 0));
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("Field: Couto"));
            Assert.That(text, Does.Contain("Ground worked: 2.10 ha"));
            Assert.That(text, Does.Contain("Work time: 1:00"));
            Assert.That(text, Does.Contain("Pace: 2.0 ha/h"));
            Assert.That(text, Does.Contain("RTK fixed: 100 % of the time moving"));
        });

        _jobs.GetJob("Couto", "Old").Returns(new Job { FieldName = "Couto", TaskName = "Old" });
        var old = _svc.ReportOf("Couto", "Old")!;
        Assert.That(old.Live || old.Counted, Is.False, "a job saved before the report: nothing counted");
        Assert.That(JobReportService.TextOf(old, true, DateTime.Now), Does.Contain("saved before the report was kept"));
        Assert.That(_svc.ReportOf("Couto", "Gone"), Is.Null);
    }

    [Test]
    public void A_job_keeps_its_report_in_job_json_and_one_that_does_not_read_is_none()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"agopenweb_jobreport_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var job = new Job { FieldName = "Couto", TaskName = "Sow", UTurnCount = 11, DistanceTraveledMeters = 1230,
                Report = JobReport.None.WithOff("AutoSteer off: GPS data lost") with { DistanceM = 1234.5, UTurns = 12, Litres = 80 } };
            JobJsonService.Save(job, dir);
            var back = JobJsonService.Load(dir, "Sow")!;
            Assert.Multiple(() =>
            {
                Assert.That(back.Report!.DistanceM, Is.EqualTo(1234.5));
                Assert.That(back.Report.OffReasons, Is.EqualTo(job.Report.OffReasons));
                Assert.That(back.Report.UTurns, Is.EqualTo(12));
                Assert.That(back.UTurnCount, Is.EqualTo(11), "the job's own number, not the report's");
                Assert.That(back.DistanceTraveledMeters, Is.EqualTo(1230));
            });

            var path = JobJsonService.JobFilePath(dir, "Sow");
            File.WriteAllText(path, File.ReadAllText(path).Replace("\"uTurns\": 12", "\"uTurns\": \"many\""));
            var broken = JobJsonService.Load(dir, "Sow");
            Assert.That(broken, Is.Not.Null, "the job is still listed");
            Assert.That(broken!.Report, Is.Null);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Test]
    public void The_reasons_are_kept_in_twenty_rows_the_last_Other()
    {
        var r = JobReport.None;
        for (int i = 0; i < 25; i++) r = r.WithOff("Reason " + i);
        r = r.WithOff("Reason 3");
        Assert.Multiple(() =>
        {
            Assert.That(r.AutoSteerOffs, Is.EqualTo(26));
            Assert.That(r.OffReasons, Has.Count.EqualTo(JobReport.MaxReasons));
            Assert.That(r.OffReasons[0], Is.EqualTo(new JobReportReason(JobReport.OtherReason, 6)), "the six past nineteen");
            Assert.That(r.OffReasons[1], Is.EqualTo(new JobReportReason("Reason 3", 2)));
        });
    }

    [Test]
    public void A_jobs_folder_is_given_only_for_a_job_that_is_there_with_names_of_one_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"agopenweb_jobfolder_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "Couto"));
        try
        {
            var jobs = new JobService(() => root);
            JobJsonService.Save(new Job { FieldName = "Couto", TaskName = "Sow" }, Path.Combine(root, "Couto"));
            Assert.Multiple(() =>
            {
                Assert.That(jobs.JobFolder("Couto", "Sow"), Is.EqualTo(JobJsonService.JobDirectory(Path.Combine(root, "Couto"), "Sow")));
                Assert.That(jobs.JobFolder("Couto", "Spray"), Is.Null, "no such job");
                Assert.That(jobs.JobFolder("..", "Sow"), Is.Null);
                Assert.That(jobs.JobFolder("Couto", "../../x"), Is.Null);
                Assert.That(jobs.JobFolder("Couto/..", "Sow"), Is.Null);
            });
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
