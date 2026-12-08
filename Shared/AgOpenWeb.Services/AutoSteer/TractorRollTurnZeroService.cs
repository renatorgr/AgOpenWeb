// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Calibration;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.GPS;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.AutoSteer;

/// <summary>What the steer wizard's Roll step shows of the tractor's roll zero by turning round
/// (<see cref="TractorRollTurnZeroService.View"/>, one object replaced whole).</summary>
/// <param name="Step">Where it is.</param>
/// <param name="FirstDeg">The first way's roll as sent (no invert, no zero); NaN before it is measured.</param>
/// <param name="SecondsLeft">The seconds of the way being measured still to go (0 when none is).</param>
/// <param name="Checks">The checks every fix of a way must pass, on the tractor's last fix, and the turn and the spot.</param>
/// <param name="OffRoundDeg">How far the tractor's heading is from the first way's turned round (+ right); NaN before the
/// first way is measured.</param>
/// <param name="AcrossM">Its rear axle's middle from the first way's, across the first way (+ right); NaN before.</param>
/// <param name="AlongM">The same, along the first way (+ ahead); NaN before.</param>
public sealed record TractorRollTurnView(RollTurnStep Step, double FirstDeg, double SecondsLeft, RollTurnChecks Checks,
    double OffRoundDeg, double AcrossM, double AlongM)
{
    /// <summary>Nothing started and nothing looked at (the Roll step not shown).</summary>
    public static readonly TractorRollTurnView None = new(RollTurnStep.Idle, double.NaN, 0, RollTurnChecks.None,
        double.NaN, double.NaN, double.NaN);
}

/// <summary>What a run came to (<see cref="TractorRollTurnZeroService.Ended"/>): the rule's news and its words for the
/// operator.</summary>
public sealed record TractorRollTurnEnded(RollTurnNews News, string Say);

/// <summary>
/// The tractor's roll zero with no level ground, in the steer wizard's Roll step (fork only). The step's <i>Zero Roll</i>
/// takes the roll read where the tractor stands as level, so a yard that looks level and is not puts its own tilt in the
/// zero: a tester's Maxxum, 8 Dec 2026, after the seed drill's zero by turning round (<c>ImplementGpsService</c>). The
/// same rule (<see cref="RollTurnZero"/>) measures the roll as the receiver sends it for 10 s standing still one way,
/// then again turned round: the receiver's or the IMU's mounting error reads the same both ways and the ground's roll
/// with one sign each way, so the zero is the mean of the two and half their difference is the ground's roll. A tractor's
/// front axle swings on its pin, so it is the rear wheels that go on the same marks, swapped: the spot compared is the
/// rear axle's middle, the antenna less <i>Antenna pivot distance</i> ahead of it and <i>Antenna offset</i> right of the
/// centre, within 0.5 m across and <see cref="RollTurnZero.TractorMaxApartAlongM"/> along. Every fix must be RTK fixed,
/// carry a roll (the sentence's own or a fresh one of the steer module's IMU, <see cref="GpsData.RollRead"/>) and the
/// antennas' heading (a dual receiver: without it the turn and the spot can't be checked), and stand still.
/// <para>The roll a fix carries is calibrated by the parser (<c>if Invert roll, -r; then - Roll zero</c>); it is taken
/// back to the roll as sent with the settings the run started with, and the heading is the receiver's with the dual
/// heading offset added, as the heading fusion adds it standing still. Those settings, the antenna's place and the vehicle
/// profile in use are kept at the start: changed under a run (the step's <i>Invert roll</i> or <i>Zero Roll</i>, a profile
/// loaded), it stops. A zero kept goes into <c>Ahrs.RollZero</c>, the live setting the step's own zero writes, and is
/// saved with the vehicle profile when the wizard ends, as the step's is; every end with something measured is a
/// calibration record (<see cref="CalibrationKinds.RollZeroTurned"/>: both ways, the zero before and after, the ground's
/// roll, the turn and the spot, never the place). The step shows the checks, the turn and the spot as the drill's card
/// does (<see cref="View"/>).</para>
/// <para><b>Thread.</b> The host loop runs the commands (<see cref="Watch"/>, <see cref="Begin"/>, <see cref="Second"/>,
/// <see cref="Cancel"/>), its 5 Hz look and the telling (<see cref="Ended"/> is raised there, a zero kept is written
/// there, the record added there), each checked with <see cref="OwnerThread"/>. The tractor's fixes come on the thread
/// that receives the GPS (<see cref="IGpsService.GpsDataUpdated"/>): while the Roll step is shown each is given to the
/// rule there, so no fix of a way is missed. The rule, the last fix, the run's settings and the news waiting to be told
/// are under one lock (<c>_gate</c>); news found on the receive thread waits there and is told on the host loop (one post
/// at a time), and every command tells what waits first, so a zero kept is never lost behind a Cancel. <see cref="View"/>
/// is one object replaced whole by the host loop, read by the web server's threads. <see cref="Stop"/> may be called
/// from any thread: it ends a run on the host loop and waits for it.</para>
/// </summary>
public sealed class TractorRollTurnZeroService
{
    /// <summary>How often the host loop looks: a GPS gone silent, the second way not measured in time, the settings
    /// changed, and the view.</summary>
    public static readonly TimeSpan LookInterval = TimeSpan.FromMilliseconds(200);
    /// <summary>The last fix is heard while it is newer than this (ms): the card's first check.</summary>
    public const long HeardMs = 2_000;

    private const double MpsToKmh = 3.6;

    private readonly IGpsService _gps;
    private readonly ConfigurationStore _store;
    private readonly IUiDispatcher _host;
    private readonly IUiTimer _timer;
    private readonly ILogger<TractorRollTurnZeroService> _logger;

    private readonly object _gate = new();   // what follows, to the view
    private readonly RollTurnZero _rule = new(RollTurnZero.TractorMaxApartAlongM);
    private readonly Queue<(RollTurnNews News, Run Run, string? StoppedBy)> _news = new();
    private RollTurnFix _live;                // the tractor's last fix, for the card
    private long _liveMs;
    private bool _hasLive;
    private Run? _run;                        // the settings the run started with; null while none is under way
    private bool _closed;                     // AgOpenWeb's stop has ended it: nothing more is told or recorded
    private volatile bool _watching;          // the Roll step is shown: the fixes are looked at
    private int _tellPosted;                  // 1 while a post to tell what waits has not run
    private bool _started;
    private TractorRollTurnView _view = TractorRollTurnView.None;

    // The settings a run takes each fix back to the roll as sent with, and puts on both ways: changed under it, it stops.
    // The antenna's height is kept for the record only.
    private sealed record Run(double ZeroBefore, bool Invert, double AheadM, double RightM, double DualOffsetDeg,
        string Vehicle, double HeightM);

    public TractorRollTurnZeroService(IGpsService gps, ConfigurationStore store, IUiDispatcher host,
        IUiTimerFactory timers, ILogger<TractorRollTurnZeroService> logger)
    {
        _gps = gps;
        _store = store;
        _host = host;
        _logger = logger;
        _timer = timers.Create();
        _timer.Interval = LookInterval;
        _timer.Tick += (_, _) => Look();
    }

    /// <summary>The monotonic clock (ms) the fixes' arrival and the waits are measured on; the tests set it.</summary>
    internal Func<long> NowMs { get; set; } = () => Environment.TickCount64;

    /// <summary>What a run came to, or the first way measured (host loop): the step shows the words, and takes a zero kept
    /// into its own setting.</summary>
    public event Action<TractorRollTurnEnded>? Ended;

    /// <summary>What the Roll step shows (any thread).</summary>
    public TractorRollTurnView View => Volatile.Read(ref _view);

    /// <summary>A run is under way, or what it came to waits to be told (any thread): the step's <i>Zero Roll</i> waits.
    /// A run's last fix ends it on the receive thread and its zero is told on the host loop after; until then it is
    /// under way, or a Zero Roll pressed between the two was put over by the zero told (Sourcery on fork #656).</summary>
    public bool UnderWay
    {
        get { lock (_gate) return _rule.Step != RollTurnStep.Idle || _news.Count > 0; }
    }

    /// <summary>Tells what waits now (host loop), as every command does first: the step's <i>Zero Roll</i> calls it before
    /// it looks at <see cref="UnderWay"/>. True when something was told.</summary>
    public bool Deliver()
    {
        OwnerThread.Assert(_host, "The tractor's roll zero by turning round");
        bool told = TellWaiting();
        if (told) PublishView(NowMs());
        return told;
    }

    /// <summary>Follows the tractor's GPS and starts the 5 Hz look (<c>WebBackend.StartServices</c>).</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        _gps.GpsDataUpdated += OnGpsData;
        _timer.Start();
    }

    /// <summary>The backend going (<c>WebBackend.StopServices</c>, before the calibration history stops, from any thread):
    /// a run under way ends as stopped with its record, on the host loop, waited for up to <paramref name="wait"/>; after
    /// that nothing more is told or recorded, so no record comes after the history stopped (it would go to a next backend,
    /// and a desktop's exit has none). An end the host loop had not begun when the wait ran out never runs; one it had
    /// begun is waited for up to as long again, so its record goes in before the history stops (Sourcery on fork #656, as
    /// the implement's, <c>ImplementGpsService.EndRollZeroTurn</c>). A run left so keeps the zero as it was; what it had
    /// measured is in the log.</summary>
    public void Stop(TimeSpan wait)
    {
        if (!_started) return;
        _started = false;
        _gps.GpsDataUpdated -= OnGpsData;
        int claim = 0;   // 1: the end runs, 2: the stop went on without it (whichever comes first)
        void End()
        {
            if (Interlocked.CompareExchange(ref claim, 1, 0) != 0 || Closed) return;
            CancelRun("AgOpenWeb closed");
            _watching = false;
            _timer.Stop();
            Close();
        }
        if (_host.CheckAccess()) { End(); return; }
        try
        {
            var end = _host.InvokeAsync(End);
            if (end.Wait(wait)) return;
            if (Interlocked.CompareExchange(ref claim, 2, 0) == 0)
            {
                CloseLeft($"was not ended within {wait.TotalSeconds:F0} s of the stop: left with no record");
                return;
            }
            // it began just as the wait ran out: waited for up to as long again; bounded, so the backend's stop goes on
            if (end.Wait(wait)) return;
            CloseLeft($"began to end at the stop and had not ended {wait.TotalSeconds:F0} s later: its record may be in no file");
        }
        catch (AggregateException ex)
        {   // the host loop gone: the backend's stop goes on
            _logger.LogWarning(ex.InnerException, "[Steer wizard] The roll zero by turning round was not ended at the stop");
            CloseLeft("was not ended at the stop");
        }
    }

    // The stop going on without the end (any thread): nothing more is told or recorded, and what was measured goes to the
    // log (Renato's rule: a value thrown away is measured again).
    private void CloseLeft(string what)
    {
        RollTurnWay? first;
        RollTurnStep step;
        lock (_gate)
        {
            _closed = true;
            first = _rule.First;
            step = _rule.Step;
        }
        _logger.LogWarning("[Steer wizard] The roll zero by turning round {What} ({Step}; first way {R}° as sent, sd {Sd}°, {N} fixes, heading {H}°)",
            what, step, F(first?.RollDeg ?? double.NaN, 2), F(first?.SdDeg ?? double.NaN, 3), first?.Count ?? 0,
            F(first?.HeadingDeg ?? double.NaN, 1));
    }

    private bool Closed
    {
        get { lock (_gate) return _closed; }
    }

    private void Close()
    {
        lock (_gate) _closed = true;
    }

    /// <summary>The Roll step shown (true) or left (false), on the host loop: the fixes are looked at only while it is
    /// shown, and leaving it stops a run (what was found before is told first).</summary>
    public void Watch(bool on)
    {
        OwnerThread.Assert(_host, "The tractor's roll zero by turning round");
        if (!on) CancelRun("the Roll step was left");
        lock (_gate) _hasLive = false;
        _watching = on && !Closed;
        PublishView(NowMs());
    }

    /// <summary>The first way measured from now (the step's <i>Zero by turning round</i>), on the host loop: what to tell
    /// the operator. A run under way is not started again.</summary>
    public string Begin()
    {
        OwnerThread.Assert(_host, "The tractor's roll zero by turning round");
        TellWaiting();
        long now = NowMs();
        Run run;
        lock (_gate)
        {
            if (_closed) return "AgOpenWeb is closing: the roll zero by turning round is not started.";
            if (!_watching) return "Open the Roll step to zero by turning round.";
            if (_rule.Step != RollTurnStep.Idle) return "Zero by turning round is under way: Cancel it to start again.";
            _run = run = Current();
            _rule.Begin(now);
        }
        _logger.LogInformation("[Steer wizard] Roll zero by turning round: measuring the first way ({S} s; roll zero {Z}°, invert {I}, antenna {A} m ahead, {R} m right)",
            RollTurnZero.MeasureMs / 1000, F(run.ZeroBefore, 2), run.Invert, F(run.AheadM, 2), F(run.RightM, 2));
        PublishView(now);
        return $"Measuring the first way ({RollTurnZero.MeasureMs / 1000} s): keep still.";
    }

    /// <summary>The second way measured from now (the tractor turned round with its rear wheels on the same marks), on
    /// the host loop: what to tell the operator, or null when nothing is to be said (not waiting for the second way, or
    /// the wait over: <see cref="Ended"/> says so).</summary>
    public string? Second()
    {
        OwnerThread.Assert(_host, "The tractor's roll zero by turning round");
        TellWaiting();
        long now = NowMs();
        bool started;
        lock (_gate)
        {
            // the 30 minutes over before the look saw it: started again, not measured from an old first way
            if (_run is { } run && _rule.Look(now) is { } looked)
            {
                _news.Enqueue((looked, run, null));
                if (_rule.Step == RollTurnStep.Idle) _run = null;
            }
            started = _rule.Second(now);
        }
        TellWaiting();
        if (!started) return null;
        _logger.LogInformation("[Steer wizard] Roll zero by turning round: measuring the second way ({S} s)",
            RollTurnZero.MeasureMs / 1000);
        PublishView(now);
        return $"Measuring the second way ({RollTurnZero.MeasureMs / 1000} s): keep still.";
    }

    /// <summary>Stops a run (the step's Cancel), on the host loop; told by <see cref="Ended"/>.</summary>
    public void Cancel()
    {
        OwnerThread.Assert(_host, "The tractor's roll zero by turning round");
        CancelRun(null);
    }

    private void CancelRun(string? why)
    {
        TellWaiting();   // a zero found before the stop is kept, not lost behind it
        lock (_gate)
        {
            if (_run is { } run && _rule.Cancel() is { } news) _news.Enqueue((news, run, why));
            _run = null;
        }
        TellWaiting();
        PublishView(NowMs());
    }

    private void OnGpsData(object? sender, GpsData data)
    {
        if (_watching) OnFix(data, NowMs());
    }

    /// <summary>A fix of the tractor's GPS heard at <paramref name="nowMs"/>, on the thread that receives it (the tests
    /// call it): given to the rule while the Roll step is shown, and kept for the card.</summary>
    internal void OnFix(GpsData data, long nowMs)
    {
        if (!_watching) return;
        bool news;
        lock (_gate)
        {
            if (_closed) return;
            news = StopIfSettingsChanged();
            var run = _run ?? Current();   // none under way: the settings in use, for the card
            _live = FixOf(data, run);
            _liveMs = nowMs;
            _hasLive = true;
            if (_run != null && _rule.Add(_live, nowMs, run.RightM, run.Invert, run.AheadM) is { } found)
            {
                _news.Enqueue((found, run, null));
                if (_rule.Step == RollTurnStep.Idle) _run = null;
                news = true;
            }
        }
        if (news) PostTell();
    }

    // The 5 Hz look, on the host loop: the settings changed, a GPS gone silent while a way is measured, the second way
    // not measured in time; then the view.
    private void Look()
    {
        if (!_watching) return;
        long now = NowMs();
        lock (_gate)
        {
            if (_closed) return;
            StopIfSettingsChanged();
            if (_run is { } run && _rule.Look(now) is { } news)
            {
                _news.Enqueue((news, run, null));
                if (_rule.Step == RollTurnStep.Idle) _run = null;
            }
        }
        TellWaiting();
        PublishView(now);
    }

    // The settings the run takes its fixes back with, or the profile it measures, changed under it: it stops. Under the
    // lock; true when it stopped.
    private bool StopIfSettingsChanged()
    {
        if (_run is not { } run) return false;
        if (Changed(run, Current()) is not { } why) return false;
        if (_rule.Cancel() is { } news) _news.Enqueue((news, run, why));
        _run = null;
        return true;
    }

    // What changed from the run's settings to the ones in use, in words; null when nothing did.
    private static string? Changed(Run run, Run now) =>
        !string.Equals(now.Vehicle, run.Vehicle, StringComparison.Ordinal)
            ? $"another vehicle profile is in use ({(now.Vehicle.Length > 0 ? now.Vehicle : "none")})"
        : now.ZeroBefore != run.ZeroBefore || now.Invert != run.Invert ? "Invert roll or the roll zero was changed"
        : now.AheadM != run.AheadM || now.RightM != run.RightM || now.DualOffsetDeg != run.DualOffsetDeg
            ? "the antenna's place or the dual heading offset was changed"
        : null;

    private Run Current()
    {
        var v = _store.Vehicle;
        return new Run(_store.Ahrs.RollZero, _store.Ahrs.IsRollInvert, v.AntennaPivot, v.AntennaOffset,
            _store.Connections.DualHeadingOffset, _store.ActiveVehicleProfileName ?? "", v.AntennaHeight);
    }

    // The rule's fix from the tractor's: its heading the receiver's with the dual heading offset added (none without the
    // antennas' heading), its roll taken back to as sent with the run's settings (none when not read).
    private static RollTurnFix FixOf(GpsData d, Run run)
    {
        var p = d.CurrentPosition;
        double heading = d.HasDualHeading ? Normalize(p.Heading + run.DualOffsetDeg) : double.NaN;
        double calibrated = d.ImuRoll + run.ZeroBefore;   // the parser's: (invert ? -sent : sent) - zero
        double roll = d.RollRead && double.IsFinite(d.ImuRoll) ? (run.Invert ? -calibrated : calibrated) : double.NaN;
        return new RollTurnFix(p.Latitude, p.Longitude, d.FixQuality, p.Speed * MpsToKmh, heading, d.HasDualHeading, roll);
    }

    private void PostTell()
    {
        if (Interlocked.Exchange(ref _tellPosted, 1) != 0) return;
        _host.Post(() =>
        {
            Volatile.Write(ref _tellPosted, 0);
            TellWaiting();
            PublishView(NowMs());
        });
    }

    // What waits, told in the order it was found (host loop); true when something was.
    private bool TellWaiting()
    {
        OwnerThread.Assert(_host, "The tractor's roll zero by turning round");
        bool told = false;
        while (true)
        {
            (RollTurnNews News, Run Run, string? StoppedBy) item;
            lock (_gate)
            {
                if (_closed || !_news.TryDequeue(out item)) return told;
            }
            Tell(item.News, item.Run, item.StoppedBy);
            told = true;
        }
    }

    private static string F(double v, int d) =>
        double.IsFinite(v) ? v.ToString("F" + d, CultureInfo.InvariantCulture) : "-";

    // What the run came to: a zero kept written to the live setting, the operator told, the log and the calibration
    // history given every value measured (Renato's rule: a value thrown away is measured again). Host loop.
    private void Tell(RollTurnNews n, Run run, string? stoppedBy)
    {
        // A zero found by a run's last fix is told here after: a profile loaded, Invert roll or the zero changed between
        // the two, it was worked out with settings no longer in use, and is not kept (Sourcery on fork #656).
        if (n.End == RollTurnEnd.Kept && Changed(run, Current()) is { } changed)
        {
            n = n with { End = RollTurnEnd.Cancelled };
            stoppedBy = changed;
        }
        string say, outcome;
        switch (n.End)
        {
            case RollTurnEnd.FirstWayDone:
                say = $"First way: the roll reads {F(n.First!.Value.RollDeg, 2)}° as sent. Turn round and put the rear wheels on the marks, swapped (each wheel on the other's mark), stand still until the turn and the spot are green, and press Measure the second way.";
                _logger.LogInformation("[Steer wizard] Roll zero by turning round: first way {R}° as sent ({N} fixes, sd {Sd}°, heading {H}°)",
                    F(n.First.Value.RollDeg, 2), n.First.Value.Count, F(n.First.Value.SdDeg, 3), F(n.First.Value.HeadingDeg, 1));
                Ended?.Invoke(new TractorRollTurnEnded(n, say));
                return;   // the record is made when it ends, with this way in it
            case RollTurnEnd.Kept:
                say = $"Roll zero {F(n.ZeroDeg, 2)}° kept (was {F(run.ZeroBefore, 2)}°). The ground there tilts {F(n.GroundDeg, 1)}°. It is saved when the wizard ends.";
                outcome = CalibrationOutcomes.Set;
                break;
            case RollTurnEnd.Refused:
                // a first way refused starts again from the start; a second way, or the turn or the spot, keeps the first
                bool firstKept = n.First != null && n.Why != RollTurnZero.ZeroTooBig;
                say = "Roll zero by turning round: " + Why(n) + (n.Why == RollTurnZero.ZeroTooBig ? "."
                    : firstKept ? ". The first way is kept: put the tractor right and measure the second way again."
                    : ". Press Zero by turning round again.");
                outcome = CalibrationOutcomes.NotSet;
                break;
            case RollTurnEnd.Expired:
                say = "Roll zero by turning round: the second way was not measured within 30 minutes. Start again.";
                outcome = CalibrationOutcomes.Stopped;
                break;
            default:
                say = "Roll zero by turning round stopped" + (stoppedBy != null ? ": " + stoppedBy : "") + ". The zero is as it was.";
                outcome = CalibrationOutcomes.Stopped;
                break;
        }
        // nothing measured and nothing refused (a Cancel at once): nothing to record; a refusal is kept with what it
        // refused, its first fix too
        var rec = n.First != null || n.Partial is { Count: > 0 } || n.End == RollTurnEnd.Refused
            ? RecordOf(n, run, outcome, say) : null;
        lock (_gate)
        {   // the stop closes the history after this: a zero kept goes in with its record, or neither does (Sourcery on
            // fork #656: the zero was written before the record was looked at, and kept with none)
            if (_closed) return;
            if (n.End == RollTurnEnd.Kept) _store.Ahrs.RollZero = n.ZeroDeg;
            if (rec != null) _store.Calibrations.Add(rec);
        }
        _logger.LogInformation("[Steer wizard] {Say} First way {R1}° (sd {S1}, {N1} fixes, heading {H1}°), second way {R2}° (sd {S2}, {N2} fixes, heading {H2}°), turned {T}°, {A} m across, {L} m along",
            say, F(n.First?.RollDeg ?? double.NaN, 2), F(n.First?.SdDeg ?? double.NaN, 3), n.First?.Count ?? 0, F(n.First?.HeadingDeg ?? double.NaN, 1),
            F(n.Second?.RollDeg ?? double.NaN, 2), F(n.Second?.SdDeg ?? double.NaN, 3), n.Second?.Count ?? 0, F(n.Second?.HeadingDeg ?? double.NaN, 1),
            F(n.TurnDeg, 1), F(n.ApartAcrossM, 2), F(n.ApartAlongM, 2));
        Ended?.Invoke(new TractorRollTurnEnded(n, say));
    }

    private static CalibrationRecord RecordOf(RollTurnNews n, Run run, string outcome, string say)
    {
        // filed under the vehicle profile it started on (a run stops when another is loaded)
        var rec = new CalibrationRecord(CalibrationKinds.RollZeroTurned, outcome, say) { Vehicle = run.Vehicle };
        void Way(string name, RollTurnWay? w)
        {
            if (w is not { } v) return;
            rec.Value(name + "RollDeg", v.RollDeg).Value(name + "SdDeg", v.SdDeg).Value(name + "Count", v.Count)
                .Value(name + "HeadingDeg", v.HeadingDeg);
        }
        Way("firstWay", n.First);
        Way("secondWay", n.Second);
        Way("partial", n.Partial);   // a way refused or stopped: what it had taken by then
        rec.Value("zeroDeg", n.ZeroDeg).Value("groundRollDeg", n.GroundDeg).Value("turnDeg", n.TurnDeg)
            .Value("apartAcrossM", n.ApartAcrossM).Value("apartAlongM", n.ApartAlongM)
            .Value("zeroBeforeDeg", run.ZeroBefore).Value("rollInvert", run.Invert)
            .Value("antennaAheadM", run.AheadM).Value("antennaRightM", run.RightM).Value("antennaHeightM", run.HeightM)
            .Value("dualHeadingOffsetDeg", run.DualOffsetDeg)
            .Note(n.Why is { } why ? "Refused: " + why : "");
        return rec;
    }

    // a refusal in words (host text, English: Docs/TRANSLATIONS.md)
    private static string Why(RollTurnNews n) => n.Why switch
    {
        RollTurnZero.NotRtk => "the tractor's GPS is not RTK fixed",
        RollTurnZero.NoRoll => "the tractor's GPS sends no roll, and no IMU roll is heard",
        RollTurnZero.NoHeading => "the tractor's GPS sends no dual heading (the antennas' heading checks the turn round)",
        RollTurnZero.Moved => "the tractor moved",
        RollTurnZero.Silent => "the tractor's GPS went silent",
        RollTurnZero.TooFew => $"too few positions (fewer than {RollTurnZero.MinFixes} in {RollTurnZero.MeasureMs / 1000} s)",
        RollTurnZero.Unsteady => $"the roll wandered too much (sd {F(n.Partial?.SdDeg ?? double.NaN, 2)}°, over {F(RollTurnZero.MaxSdDeg, 1)}°)",
        RollTurnZero.NotTurned => $"not turned round ({F(n.TurnDeg, 0)}° between the two ways, not 180 ± {F(RollTurnZero.TurnToleranceDeg, 0)})",
        RollTurnZero.NotSamePlace => $"the rear wheels are not on the same marks ({F(n.ApartAcrossM, 2)} m across, {F(n.ApartAlongM, 2)} m along)",
        RollTurnZero.ZeroTooBig => $"the zero would be {F(n.ZeroDeg, 1)}°, over {F(RollTurnZero.MaxZeroDeg, 0)}°: check how the receiver or the IMU is mounted",
        _ => n.Why ?? "",
    };

    // The view (host loop): the step, the first way, the seconds to go, and the checks, turn and spot on the last fix,
    // with the run's settings while it is under way.
    private void PublishView(long now)
    {
        TractorRollTurnView view;
        lock (_gate)
        {
            if (!_watching || _closed) view = TractorRollTurnView.None;
            else
            {
                var run = _run ?? Current();
                var checks = _rule.Checks(_live, _hasLive && now - _liveMs < HeardMs, run.RightM, out var live, run.AheadM);
                view = new TractorRollTurnView(_rule.Step, _rule.First?.RollDeg ?? double.NaN, _rule.SecondsLeft, checks,
                    live?.OffRoundDeg ?? double.NaN, live?.AcrossM ?? double.NaN, live?.AlongM ?? double.NaN);
            }
        }
        Volatile.Write(ref _view, view);
    }

    private static double Normalize(double deg) => ((deg % 360) + 360) % 360;
}
