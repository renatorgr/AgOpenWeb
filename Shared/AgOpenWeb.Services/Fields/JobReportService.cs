// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Job;
using AgOpenWeb.Models.State;
using AgOpenWeb.Models.Timing;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Fields;

/// <summary>
/// The job's report (fork only): what a day's work was, in the app. A tester wrote his day reports by hand from the
/// logs and the files (Dec 2026); Renato chose the report from the list of 25 Dec 2026. While a job is open this
/// service counts, ten times a second, what the job keeps no count of: the way driven, the U-turns, the time moving and
/// how much of it RTK fixed or float and with AutoSteer on, AutoSteer going off and why, the NTRIP stream lost, the
/// work switch's changes and its short drops (a sensor that lets go: on a slope a tester's drill sensor did, 11 and 16
/// Dec), and the litres the sprayer's module counts. It keeps them in the job (<see cref="Job.Report"/>, one object
/// replaced whole every second, written to job.json by the coverage autosave, so a job opened again goes on counting),
/// and builds the report the page shows for any job (<see cref="ReportOf"/>) with the job's own work time, time with a
/// section on and ground painted.
/// <list type="bullet">
/// <item>Why AutoSteer went off is what the operator was told just before (<see cref="Told"/>, every message the view
/// model reports, within <see cref="ReasonWindowMs"/>): the app's own stops say why. With nothing said it was the
/// operator's (the screen's button, the steer switch), <see cref="ByOperator"/>.</item>
/// <item>Moving is over 1 km/h (<see cref="MovingMps"/>); a step over <see cref="JumpM"/> between two looks is a jump,
/// not driven; a gap over <see cref="MaxStepMs"/> between two looks (the host loop held up) counts no time. The time is
/// the motion clock's (<see cref="MotionClock"/>), as the job's work time: ten seconds for each real one in the simulator's
/// time-lapse, and the way a look may take grows with it; the gap is judged on the real clock.</item>
/// <item>A short drop is the work switch lifted for under <see cref="ShortDropMs"/> with the tractor moving, back in
/// work after it; only with Tool › Switches › Work switch on.</item>
/// <item>Litres are the module's own count's steps (<see cref="ISprayerService.Status"/>): a step down is the module
/// started again and counts nothing.</item>
/// </list>
/// <para>Registered in <c>BackendServices</c>, given the parts of the application's state it reads (the vehicle, the
/// operation's buttons, the U-turn), not the whole; started and stopped by <c>WebBackend</c>.</para>
/// <para><b>Thread.</b> The host loop owns its state: its timer (<see cref="Tick"/>), <see cref="Told"/> (the view
/// model's message, posted there when it comes from another thread) and <see cref="ReportOf"/> (the page's command) run
/// there, and debug and test builds
/// fail a call from another thread (<see cref="OwnerThread"/>). What it writes into the job is one object put in place
/// whole, read by the coverage autosave's worker.</para>
/// </summary>
public sealed class JobReportService
{
    /// <summary>How often it looks, ms.</summary>
    public const int TickMs = 100;

    /// <summary>Over this the tractor is moving, m/s (1 km/h).</summary>
    public const double MovingMps = 1 / 3.6;

    /// <summary>A step longer than this between two looks is a jump, not driven, m.</summary>
    public const double JumpM = 5;

    /// <summary>A gap longer than this between two looks counts no time, ms.</summary>
    public const long MaxStepMs = 1000;

    /// <summary>The work switch lifted for less than this, moving, is a short drop, ms.</summary>
    public const long ShortDropMs = 2000;

    /// <summary>What the operator was told this long before AutoSteer went off is why, ms.</summary>
    public const long ReasonWindowMs = 1500;

    /// <summary>A step of the module's litres larger than this in one look is not counted (a module's count read
    /// wrong).</summary>
    public const double MaxLitresStep = 100;

    /// <summary>Why, when nothing was said: the operator's own stop.</summary>
    public const string ByOperator = "By the operator (screen button or steer switch)";

    private readonly IJobService _jobs;
    private readonly ICoverageMapService _coverage;
    private readonly VehicleState _vehicle;
    private readonly OperationState _operation;
    private readonly YouTurnState _youTurn;
    private readonly ConfigurationStore _config;
    private readonly IModuleCommunicationService _modules;
    private readonly IUiDispatcher _dispatcher;
    private readonly IUiTimerFactory _timers;
    private readonly ILogger<JobReportService> _logger;
    private readonly INtripClientService? _ntrip;
    private readonly ISprayerService? _sprayer;

    private IUiTimer? _timer;
    private bool _stopped;
    private Job? _job;
    private JobReport _report = JobReport.None;
    private long _lastMs = -1;
    private double _lastMotionMs;
    private double _lastE = double.NaN, _lastN = double.NaN;
    private bool _wasEngaged, _wasExecuting, _wasStreaming;
    private bool? _wasInWork;
    private long _liftedAtMs = -1;
    private double _lastLitres = double.NaN;
    private string? _lastMessage;
    private long _lastMessageMs = long.MinValue;
    private long _lastSavedMs = long.MinValue;

    public JobReportService(IJobService jobs, ICoverageMapService coverage, VehicleState vehicle, OperationState operation,
        YouTurnState youTurn, ConfigurationStore config, IModuleCommunicationService modules, IUiDispatcher dispatcher,
        IUiTimerFactory timers, ILogger<JobReportService> logger, INtripClientService? ntrip = null,
        ISprayerService? sprayer = null)
    {
        _jobs = jobs;
        _coverage = coverage;
        _vehicle = vehicle;
        _operation = operation;
        _youTurn = youTurn;
        _config = config;
        _modules = modules;
        _dispatcher = dispatcher;
        _timers = timers;
        _logger = logger;
        _ntrip = ntrip;
        _sprayer = sprayer;
    }

    /// <summary>The clock it counts by, ms (monotonic); tests set it.</summary>
    internal Func<long> NowMs { get; set; } = () => Environment.TickCount64;

    /// <summary>The clock the driving is timed on, ms: the motion clock, which the simulator's time-lapse runs ten times
    /// faster; tests set it.</summary>
    internal Func<double> MotionNowMs { get; set; } = () => MotionClock.GetTimestamp() * 1000.0 / Clock.Current.Frequency;

    /// <summary>The time of day it notes, local; tests set it.</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>Starts its timer. Host loop.</summary>
    public void Start()
    {
        OwnerThread.Assert(_dispatcher, "The job's report");
        if (_stopped || _timer != null) return;
        _timer = _timers.Create();
        _timer.Interval = TimeSpan.FromMilliseconds(TickMs);
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    /// <summary>Stops counting: the job keeps what was counted. Any thread.</summary>
    public void Stop()
    {
        _stopped = true;
        _timer?.Stop();
    }

    /// <summary>What the operator was just told (the view model's message). Any thread: from another it is posted to
    /// the host loop.</summary>
    public void Told(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        if (!_dispatcher.CheckAccess()) { _dispatcher.Post(() => Told(message)); return; }
        _lastMessage = AgOpenWeb.Models.OperatorText.English(message).Replace('\n', ' ').Replace('\r', ' ').Trim();
        _lastMessageMs = NowMs();
    }

    /// <summary>One look: what has changed since the last, counted for the job in use. Public so tests can drive it
    /// without the timer. Host loop.</summary>
    public void Tick()
    {
        OwnerThread.Assert(_dispatcher, "The job's report");
        if (_stopped) return;
        long now = NowMs();
        var job = _jobs.ActiveJob;
        if (!ReferenceEquals(job, _job))
        {
            // Another job (or none): it goes on from what it kept, and this look is its first.
            _job = job;
            _report = job?.Report ?? JobReport.None;
            Begin(now);
            return;
        }
        if (job == null) return;

        long stepMs = now - _lastMs;
        _lastMs = now;
        double motion = MotionNowMs();
        double motionStepMs = motion - _lastMotionMs;
        _lastMotionMs = motion;
        double dt = stepMs > 0 && stepMs <= MaxStepMs && motionStepMs > 0 ? motionStepMs / 1000.0 : 0;
        var r = _report;

        // The way driven, and the time moving.
        bool moving = _vehicle.Speed > MovingMps;
        double e = _vehicle.Easting, n = _vehicle.Northing;
        if (double.IsFinite(e) && double.IsFinite(n))
        {
            if (moving && double.IsFinite(_lastE))
            {
                double step = Math.Sqrt((e - _lastE) * (e - _lastE) + (n - _lastN) * (n - _lastN));
                // In the time-lapse a look is a second of driving, more than JumpM at 20 km/h.
                if (step <= Math.Max(JumpM, 2 * _vehicle.Speed * dt)) r = r with { DistanceM = r.DistanceM + step };
            }
            _lastE = e; _lastN = n;
        }
        if (moving && dt > 0)
        {
            int q = _vehicle.FixQuality;
            var at = Now();
            r = r with
            {
                MovingSeconds = r.MovingSeconds + dt,
                RtkFixedSeconds = r.RtkFixedSeconds + (q == 4 ? dt : 0),
                RtkFloatSeconds = r.RtkFloatSeconds + (q == 5 ? dt : 0),
                AutoSteerSeconds = r.AutoSteerSeconds + (_operation.IsAutoSteerEngaged ? dt : 0),
                FirstMovingAt = r.FirstMovingAt ?? at,
                LastMovingAt = at,
            };
        }

        // AutoSteer going off, and why.
        bool engaged = _operation.IsAutoSteerEngaged;
        if (_wasEngaged && !engaged)
        {
            string why = _lastMessage != null && now - _lastMessageMs <= ReasonWindowMs ? _lastMessage : ByOperator;
            r = r.WithOff(why);
        }
        _wasEngaged = engaged;

        // U-turns driven.
        bool executing = _youTurn.IsExecuting;
        if (_wasExecuting && !executing) r = r with { UTurns = r.UTurns + 1 };
        _wasExecuting = executing;

        // The NTRIP stream lost while it is on.
        bool streaming = _ntrip is { IsActive: true } && _ntrip.Status.State == NtripState.Streaming;
        if (_wasStreaming && !streaming && _ntrip is { IsActive: true }) r = r with { NtripDrops = r.NtripDrops + 1 };
        _wasStreaming = streaming;

        // The work switch.
        var tool = _config.Tool;
        if (tool.IsWorkSwitchEnabled)
        {
            bool inWork = _modules.WorkSwitchHigh != tool.IsWorkSwitchActiveLow;
            if (_wasInWork is { } was && was != inWork)
            {
                r = r with { WorkChanges = r.WorkChanges + 1 };
                if (!inWork) _liftedAtMs = moving ? now : -1;
                else if (_liftedAtMs >= 0 && moving && now - _liftedAtMs < ShortDropMs)
                    r = r with { WorkShortDrops = r.WorkShortDrops + 1 };
            }
            _wasInWork = inWork;
        }
        else _wasInWork = null;

        // The sprayer module's litres.
        if (_sprayer?.Status is { } sp && double.IsFinite(sp.TotalLitres))
        {
            double step = sp.TotalLitres - _lastLitres;
            if (step > 0 && step <= MaxLitresStep) r = r with { Litres = r.Litres + step };
            _lastLitres = sp.TotalLitres;
        }

        double worked = _coverage.TotalWorkedArea;
        if (double.IsFinite(worked) && worked >= 0) r = r with { WorkedSqM = worked };
        double covered = _coverage.ActualAreaCovered;
        if (double.IsFinite(covered) && covered >= 0) r = r with { CoveredSqM = covered };

        _report = r;
        if (now - _lastSavedMs >= 1000) Keep(now);
    }

    /// <summary>The report of a job, the one in use with what is counted now: null when there is no such job. Host loop.</summary>
    public JobReportView? ReportOf(string fieldName, string taskName)
    {
        OwnerThread.Assert(_dispatcher, "The job's report");
        bool live = _job != null && _job.FieldName == fieldName && _job.TaskName == taskName;
        var job = live ? _job : _jobs.GetJob(fieldName, taskName);
        if (job == null) return null;
        var r = live ? _report : job.Report ?? JobReport.None;
        var work = job.Work;
        return new JobReportView(job.FieldName, job.TaskName, job.WorkType, job.Notes, job.StartedAt, job.LastOpenedAt,
            job.Status.ToString(), live, work.WorkSeconds, work.SectionsOnSeconds, work.WorkPaintedSqM,
            live ? _coverage.ActualAreaCovered : r.CoveredSqM > 0 ? r.CoveredSqM : double.NaN, job.Report != null || live, r);
    }

    /// <summary>Saves a job's report as text beside its job.json (<see cref="ReportFileName"/>), for the records and to send
    /// on. Returns what to tell the operator. Host loop.</summary>
    public string SaveText(string fieldName, string taskName)
    {
        OwnerThread.Assert(_dispatcher, "The job's report");
        var view = ReportOf(fieldName, taskName);
        var folder = _jobs.JobFolder(fieldName, taskName);
        if (view == null || folder == null) return "That job is not there any more";
        Keep(NowMs());
        try
        {
            string path = System.IO.Path.Combine(folder, ReportFileName);
            System.IO.File.WriteAllText(path, TextOf(view, _config.IsMetric, Now()));
            _logger.LogInformation("[Job report] Saved {Field} / {Job} to {File}", fieldName, taskName, ReportFileName);
            return $"Job report saved: jobs/{taskName}/{ReportFileName} in the field's folder";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "[Job report] Not saved");
            return "The job report could not be saved: " + (ex is UnauthorizedAccessException ? "no permission" : "the disk refused it");
        }
    }

    /// <summary>The file a job's report is saved to, in its folder.</summary>
    public const string ReportFileName = "report.txt";

    /// <summary>A job's report as text, a line a value (English, as the log; numbers with a point).</summary>
    public static string TextOf(JobReportView v, bool metric, DateTime made)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var r = v.Report;
        string Area(double sqM) => !double.IsFinite(sqM) ? "-"
            : metric ? (sqM / 10_000).ToString("0.00", c) + " ha" : (sqM / 4046.86).ToString("0.00", c) + " ac";
        string Hm(double s) => !double.IsFinite(s) || s < 0 ? "-" : FormattableString.Invariant($"{(int)(s / 3600)}:{(int)(s % 3600 / 60):00}");
        string Pct(double part, double whole) => whole > 0 ? (part * 100 / whole).ToString("0", c) + " %" : "-";
        string Times(int n) => n == 1 ? "1 time" : FormattableString.Invariant($"{n} times");
        string Time(DateTime? t) => t is { } x ? x.ToString("yyyy-MM-dd HH:mm", c) : "-";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Job report");
        sb.AppendLine(c, $"Field: {v.Field}");
        sb.AppendLine(c, $"Job: {v.Job}");
        if (!string.IsNullOrWhiteSpace(v.WorkType)) sb.AppendLine(c, $"Work type: {v.WorkType}");
        sb.AppendLine(c, $"Started: {Time(v.StartedAt)}");
        sb.AppendLine(c, $"Made: {Time(made)}");
        if (!string.IsNullOrWhiteSpace(v.Notes)) sb.AppendLine(c, $"Notes: {v.Notes.Replace('\n', ' ').Replace('\r', ' ')}");
        sb.AppendLine();
        sb.AppendLine(c, $"Ground worked: {(r.WorkedSqM > 0 ? Area(r.WorkedSqM) : "-")}");
        if (v.Live || double.IsFinite(v.CoveredSqM)) sb.AppendLine(c, $"Ground covered{(v.Live ? " now" : "")}: {Area(v.CoveredSqM)}");
        sb.AppendLine(c, $"Work time: {Hm(v.WorkSeconds)}");
        sb.AppendLine(c, $"With a section on: {Hm(v.SectionsOnSeconds)}");
        double pace = v.WorkSeconds >= 120 && v.WorkPaintedSqM > 0 ? v.WorkPaintedSqM / 10_000 / (v.WorkSeconds / 3600) : double.NaN;
        sb.AppendLine(c, $"Pace: {(double.IsFinite(pace) ? (metric ? pace.ToString("0.0", c) + " ha/h" : (pace * 2.47105).ToString("0.0", c) + " ac/h") : "-")}");
        if (v.Counted)
        {
            sb.AppendLine(c, $"Driven: {(metric ? (r.DistanceM / 1000).ToString("0.00", c) + " km" : (r.DistanceM / 1609.344).ToString("0.00", c) + " mi")}");
            sb.AppendLine(c, $"U-turns: {r.UTurns}");
            sb.AppendLine(c, $"Moving: {Hm(r.MovingSeconds)}");
            sb.AppendLine(c, $"RTK fixed: {Pct(r.RtkFixedSeconds, r.MovingSeconds)} of the time moving");
            sb.AppendLine(c, $"RTK float: {Pct(r.RtkFloatSeconds, r.MovingSeconds)}");
            sb.AppendLine(c, $"AutoSteer on: {Pct(r.AutoSteerSeconds, r.MovingSeconds)}");
            sb.AppendLine(c, $"AutoSteer off: {Times(r.AutoSteerOffs)}");
            foreach (var why in r.OffReasons) sb.AppendLine(c, $"  {why.Count} x {why.Reason}");
            sb.AppendLine(c, $"NTRIP lost: {Times(r.NtripDrops)}");
            sb.AppendLine(c, $"Work switch: {r.WorkChanges} {(r.WorkChanges == 1 ? "change" : "changes")}, {r.WorkShortDrops} lifted under 2 s while moving");
            if (r.Litres > 0) sb.AppendLine(c, $"Sprayer litres: {r.Litres.ToString("0", c)} L");
            sb.AppendLine(c, $"First and last move: {Time(r.FirstMovingAt)} - {Time(r.LastMovingAt)}");
        }
        else sb.AppendLine("This job was saved before the report was kept: only its work time, its time with a section on and its ground are known.");
        return sb.ToString();
    }

    /// <summary>Puts the counts in the job, whole. Host loop.</summary>
    private void Keep(long now)
    {
        _lastSavedMs = now;
        var job = _job;
        if (job == null || ReferenceEquals(job.Report, _report)) return;
        job.Report = _report;
        job.DistanceTraveledMeters = _report.DistanceM;
        job.UTurnCount = _report.UTurns;
        job.AreaWorkedHectares = _report.WorkedSqM / 10_000;
    }

    /// <summary>A job's first look: what is on now is not a change.</summary>
    private void Begin(long now)
    {
        _lastMs = now;
        _lastMotionMs = MotionNowMs();
        _lastSavedMs = now;
        _lastE = _vehicle.Easting; _lastN = _vehicle.Northing;
        _wasEngaged = _operation.IsAutoSteerEngaged;
        _wasExecuting = _youTurn.IsExecuting;
        _wasStreaming = _ntrip is { IsActive: true } && _ntrip.Status.State == NtripState.Streaming;
        _wasInWork = _config.Tool.IsWorkSwitchEnabled ? _modules.WorkSwitchHigh != _config.Tool.IsWorkSwitchActiveLow : null;
        _liftedAtMs = -1;
        _lastLitres = _sprayer?.Status?.TotalLitres ?? double.NaN;
        if (_job != null) _logger.LogInformation("[Job report] Counting for {Field} / {Job}", _job.FieldName, _job.TaskName);
    }
}

/// <summary>A job's report as the page shows it (fork only; <see cref="JobReportService.ReportOf"/>): the job, its own
/// work time, time with a section on and ground painted working, the ground covered (now, for the job in use; NaN when a
/// job kept none), whether anything was counted for it (a job saved before the report has nothing), and the counts.</summary>
public sealed record JobReportView(
    string Field,
    string Job,
    string WorkType,
    string Notes,
    DateTime StartedAt,
    DateTime LastOpenedAt,
    string Status,
    bool Live,
    double WorkSeconds,
    double SectionsOnSeconds,
    double WorkPaintedSqM,
    double CoveredSqM,
    bool Counted,
    JobReport Report);
