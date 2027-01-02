// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Threading;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Calibration;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.GPS;
using AgOpenWeb.Models.State;   // GpsCycleResult
using AgOpenWeb.Models.Tool;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Implement;

/// <summary>What the implement's GPS says, for the screens (read off the host loop: one object, replaced whole).</summary>
/// <param name="Listening">UDP 9990 is open.</param>
/// <param name="Error">Why it is not, or why the file is not written.</param>
/// <param name="Heard">A fix came in the last 2 s.</param>
/// <param name="TimeDiffS">The implement's fix time less the tractor's; NaN when one of them carries no time (the simulator).</param>
/// <param name="Why">Why no implement is drawn, as a short name the page puts into words (<c>ImplementGpsLog.NoPoseName</c>,
/// or "nothing_yet", "silent", "wait_tractor"); null when one is.</param>
/// <param name="AntennaAcrossM">The antenna against the model's working centre, as <c>AcrossM</c>.</param>
/// <param name="SampleMs">When the last pose was made (<see cref="Environment.TickCount64"/>); 0 none.</param>
/// <param name="LogName">The day's file inside the data folder (not the tablet's whole path: every browser reads this).</param>
/// <param name="Lost">Fixes that reached the port and are not in the file: sent above 50 Hz, the app busy, the disk.</param>
/// <param name="Repeated">Fixes that came twice and were taken once.</param>
/// <param name="OtherSender">A second address sending positions while the first is heard; its fixes are not used.</param>
/// <param name="WorkInput">The board's WORK input as it last said it, with a position or without one; Unknown when the
/// board is not heard or its firmware does not send it.</param>
/// <param name="WorkUse">What that input does for the sections (<see cref="ImplementWorkSwitch"/>).</param>
/// <param name="SteerOn"><i>Move the line so the implement stays on it</i> is on (and Implement GPS).</param>
/// <param name="LineShiftM">How far the tractor's line is moved now, + right of the way driven
/// (<see cref="ImplementLineShift.ShiftM"/>).</param>
/// <param name="LineWouldM">How far it would be moved, with the option off too (<see cref="ImplementLineShift.WouldM"/>).</param>
/// <param name="LineMeasuring">The implement's slip is being measured on this pass (<see cref="ImplementLineShift.Measuring"/>).</param>
/// <param name="TurnStep">Where the roll zero by turning round is (<see cref="RollTurnZero"/>).</param>
/// <param name="TurnFirstDeg">Its first way's roll as sent, once measured; NaN before.</param>
/// <param name="TurnSecondsLeft">The seconds of the way being measured still to go; 0 with none.</param>
/// <param name="TurnChecks">The calibration card's live checks of the last fix (<see cref="RollTurnZero.Checks"/>).</param>
/// <param name="TurnOffRoundDeg">How far the implement's heading is now from the first way's turned round exactly (+ right);
/// NaN before the first way is measured.</param>
/// <param name="TurnApartAcrossM">Its centre line from the first way's now, across (+ right); NaN before.</param>
/// <param name="TurnApartAlongM">And along (+ ahead); NaN before.</param>
/// <param name="SectionsSet"><i>Sections and painting where it really is</i> is ticked, as saved, whether in use or not
/// (in use only with a trailed tool: <see cref="ImplementSectionsView.On"/>); the box shows this (Sourcery on fork #654:
/// it showed the option in use, so with a fixed tool a ticked option read unticked).</param>
public sealed record ImplementGpsView(
    bool Enabled, bool Listening, string? Error, string? Sender, string? Sentence, bool Heard, double RateHz,
    int FixQuality, int Satellites, double AgeS, bool Paired, double TimeDiffS, double ReceiverHeadingDeg,
    double RollRawDeg, double RollUsedDeg, bool HasPose, double AcrossM, double AlongM, double HeadingDiffDeg,
    double ReceiverHeadingDiffDeg, double AntennaAcrossM, double AntennaAlongM, string? Why, long SampleMs,
    long Refused, string? LogName, long LogRows, double AntennaHeight, double AntennaRight, bool RollInvert,
    double RollZero, double BehindPin, bool Trailed, long Lost = 0, long Repeated = 0, string? OtherSender = null,
    long FromOthers = 0, ImplementWorkInput WorkInput = ImplementWorkInput.Unknown,
    ImplementWorkUse WorkUse = ImplementWorkUse.Off, bool SteerOn = false, double LineShiftM = 0, double LineWouldM = 0,
    bool LineMeasuring = false, RollTurnStep TurnStep = RollTurnStep.Idle, double TurnFirstDeg = double.NaN,
    double TurnSecondsLeft = 0, RollTurnChecks TurnChecks = RollTurnChecks.None, double TurnOffRoundDeg = double.NaN,
    double TurnApartAcrossM = double.NaN, double TurnApartAlongM = double.NaN, bool SectionsSet = false)
{
    /// <summary>How sure the map is of the pose, as the Tick's <c>ImplementPose</c> says it: 0 with no pose (none heard,
    /// or with no RTK: <see cref="ImplementGpsNoPose.NotRtk"/>); 1 (drawn solid) from the tractor's fix of the same
    /// instant with the implement's receiver RTK fixed; 2 (drawn pale) from the nearest tractor fix, or on RTK float.</summary>
    public int PoseReady => !HasPose ? 0 : Paired && FixQuality == 4 ? 1 : 2;

    public static readonly ImplementGpsView Off = new(false, false, null, null, null, false, 0, 0, 0, double.NaN, false,
        0, double.NaN, double.NaN, double.NaN, false, 0, 0, 0, double.NaN, 0, 0, null, 0, 0, null, 0, 0, 0, false, 0, 0, false);
}

/// <summary>
/// A GPS on a trailed implement (fork only; Network IO › Implement GPS, off by default). An AiO board on the
/// implement, in its "Implement" role (renatorgr/Boards), sends its fixes to UDP 9990; each is put beside the
/// tractor's fix of the same instant (<see cref="ImplementGpsTracker"/>), solved for where the implement really is
/// (<see cref="ImplementGpsGeometry"/>: its heading from the antenna to the tractor's pin, the antenna's height through
/// the roll and its side offset taken out, the working centre the model's distance behind the pin), drawn beside the
/// model (the Tick's implement part) and written to a file of the day (<see cref="ImplementGpsLog"/>). It changes
/// nothing the model does: it shows how far the model's implement is from the real one (a trailed drill on a slope
/// slides downhill; the model follows the pin) and records it. When asked (off by default) it moves the line the
/// tractor steers on a pass by that slip, the other way, slowly and within limits (<see cref="ImplementLineShift"/>,
/// <see cref="LineShiftChanged"/>), so the implement works on the pass.
/// One thing it can do for the model's work, when asked (off by default): the board's WORK input, a sensor that says
/// the implement is in work or lifted, in the place of the tractor module's work switch
/// (<see cref="WorkSwitchHigh"/>, <see cref="ImplementWorkSwitch"/>).
/// It also measures the implement's roll zero with no level ground, standing one way and then turned round on the same
/// spot (<see cref="RollZeroTurn"/>, <see cref="RollTurnZero"/>): the zero kept in the setting, saved, told
/// (<see cref="Notice"/>) and kept in the calibration history. A board with one antenna and an IMU (<c>$PANDA</c>) can do
/// it too (21 Dec 2026): each way's heading is that of the last 3 m driven straight onto the spot, given to the rule from
/// every fix heard (<see cref="RollTurnZero.Track"/>), and the IMU's only shows the implement did not turn.
///
/// <para>A service of its own (it was a part of the view model until the rules of the MainViewModel refactor came to
/// the fork): registered in <c>BackendServices</c>, started and stopped by <c>WebBackend</c>. The view model keeps three
/// forwards, the field's plane when it changes (<see cref="SetLocalPlane"/>, pushed as the pipeline's is: a service
/// does not take the application's state), the tractor's fix of each GPS cycle (<see cref="OnCycle"/>) and the work
/// switch's level (<see cref="WorkSwitchHigh"/>), and shows what <see cref="FailureReported"/> says.</para>
///
/// <para><b>Thread.</b> The host loop owns all of its state: its 5 Hz timer fires there, the view model calls
/// <see cref="SetLocalPlane"/>, <see cref="OnCycle"/> and <see cref="WorkSwitchHigh"/> there, and debug and test builds fail a call from another
/// thread (<see cref="OwnerThread"/>); the web command of the roll zero by turning round (<see cref="RollZeroTurn"/>) is
/// posted there by the wiring. Three things cross to other threads. The port is read on
/// <see cref="ImplementGpsReceiver"/>'s own task, which only queues the fixes and keeps the WORK input in one atomic
/// value; the host loop takes them from there. The file is written on <see cref="ImplementGpsLog"/>'s worker, which
/// the host loop only hands rows to, never waiting for the disk. <see cref="View"/> is one object, replaced whole
/// (volatile), read by the web server's threads for the Status and Tick frames. <see cref="Stop"/> may come from any
/// thread: it sets a flag the host loop reads and closes the port and the file, and touches nothing else.
/// <see cref="EndRollZeroTurn"/> may too: it hands the end to the host loop and waits for it.</para>
/// </summary>
public sealed class ImplementGpsService : IDisposable
{
    private const long BindRetryMs = 5000;

    /// <summary>How far back a bug report's copy of the implement's rows reaches: as far as its GPS log.</summary>
    public static readonly TimeSpan RecentSpan = ImplementGpsRecentRows.Span;
    private static readonly TimeSpan StatusInterval = TimeSpan.FromMilliseconds(200);

    private readonly ConfigurationStore _configStore;
    private readonly IConfigurationService? _configService;   // saves the roll zero measured by turning round
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<ImplementGpsService> _logger;
    private readonly IUiTimer _statusTimer;
    private readonly ImplementGpsTracker _tracker = new();
    private readonly List<ImplementGpsSample> _samples = new();
    // the rows of the last RecentSpan, as written to the day's file, for a bug report (RecentCsv)
    private readonly ImplementGpsRecentRows _recent = new();

    // set by the host loop, read by Stop from any thread
    private volatile ImplementGpsReceiver? _receiver;
    private volatile ImplementGpsLog? _log;
    private volatile bool _stopping;
    // the backend's stop has ended the roll zero by turning round (EndRollZeroTurn, host loop): a start queued behind it
    // is refused, as nothing would end or record a run begun then (Sourcery on fork #651)
    private bool _turnClosed;
    private volatile ImplementGpsView _view = ImplementGpsView.Off;

    private LocalPlane? _plane;                 // the field's, as the view model last pushed it
    private ImplementGpsSample? _last;          // the sample shown: the newest by its receiver's time (ReceiverTimeOrder)
    private readonly ReceiverTimeOrder _shown = new();   // the receiver time of the fix shown, and when it was taken
    private long _lastFixMs, _lastPoseMs;
    private int _rateCount;
    private long _rateFromMs;
    private double _rateHz;
    private string? _why;
    private long _bindTriedMs;
    private string? _bindError;
    private bool _workWasInWork;                // the work switch was "in work" by it at the last look
    private readonly RollTurnZero _turnZero = new();   // the roll zero by turning round, fed every fix heard
    // the last fix heard and when (the calibration card's live checks: not the paired sample, which waits for the tractor)
    private ImplementGpsFix _liveFix;
    private long _liveFixMs;
    private readonly ReceiverTimeOrder _live = new();
    // What the roll zero by turning round is measured with, from its start: the board (the address followed when the
    // first way took its first fix), the vehicle and tool profiles in use (its calibration record goes to that vehicle),
    // the settings both ways are worked out with (Antenna right of centre, Invert roll) and the zero its end replaces:
    // any of them changed, the run stops. The antenna's height only goes into its record, as it was at the start
    // (Sourcery on fork #651).
    private string? _turnSender, _turnVehicle, _turnTool;
    private double _turnAntennaRight, _turnZeroBefore, _turnAntennaHeight = double.NaN;
    private bool _turnInvert;
    // the receiver's number of the last fix queued at the press of the way being measured: a fix after it is the way's
    private long _turnFromNumber;
    // the sections take no measure of a fix queued by this number or before (the receiver's): queued before another
    // implement came into use, it was the last one's (Sourcery on fork #654)
    private long _sectionsFromNumber;
    // Set once the backend's stop has ended the run, or gone on without it: the calibration history stops next, so a
    // record after it would go to a next backend or to no file, and a stop never keeps a zero. A tick queued behind a
    // host loop held up past the stop's wait (switched off then, the stop's Stop) tells nothing more (Sourcery on fork #651).
    private volatile bool _turnRecordsClosed;
    // held while the flag is set and while a record is checked and added: none is added once the stop closed them
    private readonly object _turnRecordGate = new();

    // The line moved for the implement's slip (ImplementLineShift): stepped once per tractor fix, from the slips the
    // fixes drained since the last step measured (their mean), over the distance the tractor drove. The slips summed
    // are all of one pass (_slipPass, the pass of the tractor fixes they were paired with): those of another are not
    // that pass's measure.
    private readonly ImplementLineShift _lineShift = new();
    // the option as the log last said it (NoteLineSteer); null before the first fixes written
    private bool? _lineSteerLogged;
    private double _slipSum;
    private int _slipCount;
    private object? _slipPass;
    private SlipMeasures? _slipMeasures;   // those the slip by roll was learned with (null: not looked at yet)
    private double _lastPivotE = double.NaN, _lastPivotN = double.NaN;
    private double _pushedShift;
    private LinePass? _pushedPass;               // the pass the shift pushed is for (null with no shift)
    private string? _shiftTool;                  // the tool profile the shift and its measures are of (null: not looked at yet)
    private bool _shiftToolTrailed = true;       // the tool was trailed at that look (ForgetShiftOfAnotherTool)

    // The sections and the painted area placed where the implement really is (ImplementSectionFollower, by the rule of
    // ImplementSectionPlacement): measured from every trusted fix drained, stepped once per tractor fix, handed to the
    // control tick (ImplementSectionHeading). With no holder given (a host that registers none: the control tick is
    // given none either) none of it is done, and Network IO never says they follow the implement's GPS: a holder of the
    // service's own was one the tick never read (Sourcery on fork #654).
    private readonly ImplementSectionFollower _sections = new();
    private readonly ImplementSectionHeading? _sectionHeading;
    private readonly ISectionControlService? _sectionControl;   // its work side's shift, for the place told (fork #654)
    private double _sectionsLastE = double.NaN, _sectionsLastN = double.NaN;
    private bool _sectionsFollowing;              // at the last step: for the log, which says each change
    // why the newest fix of the implement's looked at was not followed (None: taken), for Network IO and the log, and
    // that fix's receiver time (ms of the day; -1 none yet): an older one drained after it (a copy come late by a second
    // link) does not give its reason (Sourcery on fork #654)
    private ImplementSectionsWhy _sectionsWhy = ImplementSectionsWhy.None;
    private readonly ReceiverTimeOrder _sectionsWhyOrder = new();
    // a fix of the implement's looked at since the last step, the newest receiver time among them (ms of the day; -1
    // none) and whether one had no time at all; the newest time heard; and none for 2 s of the tractor receiver's time
    // (the reason "not heard", by the receivers' own time, as the rest of the rule is)
    private bool _sectionsSawFix;
    private long _sectionsSawMs = -1;
    private bool _sectionsSawUntimed;
    private long _sectionsSeenMs;
    private bool _sectionsSeen;
    private bool _sectionsNotHeard = true;
    private volatile ImplementSectionsView _sectionsView = ImplementSectionsView.Off;

    /// <summary>A trusted slip needs the implement nearly behind the model's (degrees off its heading): further, the
    /// rig is turning and the model's own lag in the turn is in the measure.</summary>
    public const double SlipMaxHeadingDiffDeg = 5.0;

    /// <summary>A trusted slip needs the tractor moving at least this fast (km/h).</summary>
    public const double SlipMinSpeedKmh = 2.0;

    public ImplementGpsService(
        ConfigurationStore configStore,
        IUiDispatcher uiDispatcher,
        IUiTimerFactory uiTimerFactory,
        ILogger<ImplementGpsService> logger,
        IConfigurationService? configService = null,
        ImplementSectionHeading? sectionHeading = null,
        ISectionControlService? sectionControl = null)
    {
        _configStore = configStore;
        _configService = configService;
        _sectionHeading = sectionHeading;
        _sectionControl = sectionControl;
        _dispatcher = uiDispatcher;
        _logger = logger;
        _statusTimer = uiTimerFactory.Create();
        _statusTimer.Interval = StatusInterval;
        _statusTimer.Tick += (_, _) => StatusTick();
        if (_configService != null) _configService.VehicleProfileRenamed += OnVehicleRenamed;
    }

    // The vehicle profile the roll zero by turning round was started with renamed before it ends: its record goes to the
    // history under the new name, which the history's own files were moved to (Sourcery on fork #651). On the host
    // loop, as the picker's commands are.
    private void OnVehicleRenamed(object? sender, VehicleProfileRename e)
    {
        if (_turnVehicle != null && string.Equals(_turnVehicle, e.OldName, StringComparison.OrdinalIgnoreCase))
            _turnVehicle = e.NewName;
    }

    /// <summary>The implement GPS as the screens show it.</summary>
    public ImplementGpsView View => _view;

    /// <summary>Where the sections and the painted area are placed, as the screens show it (<i>Sections and painting
    /// where it really is</i>): one object replaced whole by the host loop, read by the web server's threads. Read it
    /// through <see cref="SectionsViewAt"/>: with the host loop held up it is not set again, and a view more than
    /// <see cref="ImplementSectionHeading.StaleMs"/> old is told as the control tick places the sections then, easing them
    /// back to the model (Sourcery on fork #654).</summary>
    public ImplementSectionsView SectionsView => _sectionsView;

    /// <summary>The view as it is at <paramref name="nowMs"/>, for the screens (the web server's threads). Its turn and how
    /// far across that puts the working centre are always the control tick's (<see cref="ImplementSectionHeading.PlacedRad"/>),
    /// the place the sections are switched and the painted area drawn by, not the host loop's turn the tick eases towards
    /// at its 3 degrees a metre (Sourcery on fork #654: Network IO told the follower's turn while the tick lagged it). In
    /// use and published by the host loop in the last <see cref="ImplementSectionHeading.StaleMs"/>, it is the host loop's
    /// view at that place (<see cref="ImplementSectionsView.AtPlace"/>); otherwise not following
    /// (<see cref="ImplementSectionsView.AsPlaced"/>): the host loop held up (the last offset it published was shown while
    /// the tick moved the sections), or the option not in use, as the tick then eases back to the model by itself, with no
    /// tractor fix too (Sourcery on fork #654). Allocates only when what it says changes.</summary>
    /// <remarks>Whether the option is in use is read from the settings as they are then, as the host loop would publish
    /// it: the option or the tool's type changed and the host loop not yet looked, a view still fresh said On and
    /// following (Sourcery on fork #654). So is the tool profile in use: a view published for another one
    /// (<see cref="ImplementSectionsView.IsFor"/>; a profile loaded, renamed or saved under another name, the host loop
    /// not yet looked) is not following, as the tick puts the sections on the model's place for that profile's turn
    /// (Sourcery's next review).</remarks>
    public ImplementSectionsView SectionsViewAt(long nowMs)
    {
        var v = _sectionsView;
        if (_sectionHeading == null) return v;
        bool on = SectionsOn();
        double placedDeg = _sectionHeading.PlacedRad * 180.0 / Math.PI;
        double acrossM = SectionsAcrossM(_configStore.Tool, placedDeg, WorkSideShift);
        return on && v.On && !v.IsStaleAt(nowMs) && v.IsFor(_configStore.ActiveToolProfileName)
            ? v.AtPlace(placedDeg, acrossM) : v.AsPlaced(on, placedDeg, acrossM);
    }

    /// <summary>The turn the control tick gives the sections: the one registered in the container, the tick's too; null
    /// when the service was built without one, and then the sections are always placed by the model.</summary>
    public ImplementSectionHeading? SectionHeading => _sectionHeading;

    // The option is in use: it and Implement GPS on, a trailed tool, and a holder the control tick reads.
    private bool SectionsOn()
    {
        var c = _configStore.Connections;
        return _sectionHeading != null && c.ImplementGpsEnabled && c.ImplementGpsSections
            && RigGeometry.Mount(_configStore.Tool) == ToolMount.Trailing;
    }

    // The sections' shift to the side the implement works (a semi-mounted plough, the mower conditioner's swing:
    // ImplementWorkSide), which the section control adds to every section's place along the heading they are given.
    private double WorkSideShift => _sectionControl?.WorkSideShift ?? 0;

    /// <summary>The roll zero by turning round is under way (a way measured, or the implement being turned round), on
    /// the host loop: the wiring refuses the settings it goes by meanwhile (the zero, <i>Antenna right of centre</i>,
    /// <i>Invert roll</i>), as its end puts its own zero in.</summary>
    public bool RollZeroTurnUnderWay
    {
        get
        {
            OwnerThread.Assert(_dispatcher, "The implement GPS's roll zero");
            return _turnZero.Step != RollTurnStep.Idle;
        }
    }

    /// <summary>Something the operator must be told (a toast), on the host loop. The view model shows it.</summary>
    public event Action<string>? FailureReported;

    /// <summary>What the roll zero by turning round came to (a toast), on the host loop. The web wiring shows it.</summary>
    public event Action<string>? Notice;

    /// <summary>The line steered on one pass is to be moved this far right of the way driven (metres; 0 none), on the
    /// host loop, after a tractor fix, when it changed: the shift, then the pass it is for (the line, its pass, the way
    /// along it; no line with no shift). <c>WebBackend.WireCrossServices</c> gives it to the GPS cycle
    /// (<c>IGpsPipelineService.SetImplementLineShift</c>), which moves the line of that pass and of no other: it
    /// steers another pass before this service has heard of it.</summary>
    public event Action<double, Models.Track.Track?, int, bool>? LineShiftChanged;

    /// <summary>Starts the 5 Hz look at the setting and at what was heard. Called once, on the host loop, by the
    /// backend (<c>WebBackend.StartServices</c>); the port is only opened with the setting on.</summary>
    public void Start() => _statusTimer.Start();

    /// <summary>The backend going (Android and iOS outlive it): the port and the file closed, from any thread, and
    /// never opened again by this service. Called by <c>WebBackend.StopServices</c>; a second call does nothing more.</summary>
    public void Stop()
    {
        _stopping = true;
        _receiver?.Dispose();
        _log?.Dispose();
        if (_configService != null) _configService.VehicleProfileRenamed -= OnVehicleRenamed;
    }

    public void Dispose() => Stop();

    /// <summary>The backend going: a roll zero by turning round under way ends as stopped, with its record of what it
    /// measured (Renato's rule: a value thrown away is measured again), while the calibration history still follows the
    /// store; once the history has stopped, a record goes only to a next backend, and a desktop's exit has none (Sourcery on
    /// fork #651). Called by <c>WebBackend.StopServices</c> before it stops the history, from any thread: the end runs on
    /// the host loop, waited for up to <paramref name="wait"/>, and nothing is done once the loop is gone. An end the loop
    /// had not begun when the wait ran out never runs: it would come after the history stopped, its record in no file;
    /// one it had begun is waited for up to as long again, then the stop goes on (Sourcery on fork #651). True when there
    /// was nothing to end or it ended.</summary>
    public bool EndRollZeroTurn(TimeSpan wait)
    {
        int claim = 0;   // 1: the end runs, 2: the stop went on without it (whichever comes first)
        void End()
        {
            _turnClosed = true;   // whether this end runs or the stop went on without it: no run starts after it
            if (Interlocked.CompareExchange(ref claim, 1, 0) != 0) return;
            if (_turnZero.Cancel() is { } news) TellTurnZero(news, "AgOpenWeb closed");
            CloseTurnRecords();   // the history stops next
            Drain(flush: true);   // what was heard until now goes into the day's file, which closes next
        }
        if (_dispatcher.CheckAccess())
        {
            End();
            return true;
        }
        try
        {
            var end = _dispatcher.InvokeAsync(End);
            if (end.Wait(wait)) return true;
            if (Interlocked.CompareExchange(ref claim, 2, 0) == 0)
            {
                CloseTurnRecords();
                _logger.LogWarning("[ImplementGps] The host loop did not end the roll zero by turning round within {S} s of the stop: left as it was, with no record",
                    wait.TotalSeconds);
                return false;
            }
            // it began just as the wait ran out: waited for up to as long again, so its record is in before the history
            // stops; bounded, so the backend's stop goes on whatever holds it up (Sourcery on fork #651). An end at the
            // stop is never a zero kept: it saves nothing, it writes its record.
            if (end.Wait(wait)) return true;
            CloseTurnRecords();
            _logger.LogWarning("[ImplementGps] The end of the roll zero by turning round began at the stop and had not ended {S} s later: the stop goes on, its record may be in no file",
                wait.TotalSeconds);
            return false;
        }
        catch (AggregateException ex)
        {   // the loop gone (the end cancelled) or the end failed: the backend's stop goes on
            CloseTurnRecords();
            _logger.LogWarning(ex.InnerException, "[ImplementGps] The roll zero by turning round under way was not ended at the stop");
            return false;
        }
    }

    // Nothing more of the roll zero by turning round is recorded: the calibration history stops next. Taken under the
    // gate a record is added under, so a TellTurnZero held up past the stop's waits (a save, a toast) and going on
    // after it adds none (Sourcery on fork #651): the flag looked at on its entry only was set while it was held.
    private void CloseTurnRecords()
    {
        lock (_turnRecordGate) _turnRecordsClosed = true;
    }

    /// <summary>As <see cref="Stop"/>, waiting up to <paramref name="wait"/> for the day's file to be written and closed;
    /// true once it is. For tests that read the file next.</summary>
    public bool StopAndWaitForTheFile(TimeSpan wait)
    {
        _stopping = true;
        _receiver?.Dispose();
        return _log?.Close(wait) ?? true;
    }

    /// <summary>A datagram given to the listener as if it came in on its port at <paramref name="arrivedMs"/>, from
    /// <paramref name="from"/> (null: not looked at); nothing with the listener off. For tests.</summary>
    public void Hear(ReadOnlySpan<byte> datagram, long arrivedMs, System.Net.IPAddress? from = null)
        => _receiver?.Take(datagram, arrivedMs, from);

    /// <summary>Opens or closes UDP 9990 with the setting (looked at on a 5 Hz timer, so the setting's order of
    /// loading doesn't matter). A port that could not be opened (another program on it) is tried again every
    /// <see cref="BindRetryMs"/>, so it comes by itself once the port is free.</summary>
    private void SyncListener()
    {
        bool want = _configStore.Connections.ImplementGpsEnabled && !_stopping;
        long now = Environment.TickCount64;
        if (want && _receiver is { Error: not null } failed && now - _bindTriedMs >= BindRetryMs)
        {
            failed.Dispose();
            _receiver = null;
        }
        if (want && _receiver == null)
        {
            var r = new ImplementGpsReceiver();
            bool open = r.Start();
            _receiver = r;
            _bindTriedMs = now;
            _log ??= new ImplementGpsLog(AppDataRoot.Documents);
            // a new session: nothing of the last one is "heard" or drawn
            _tracker.Clear();
            _last = null;
            _why = null;
            _shown.Clear(); _live.Clear();
            _lastFixMs = 0; _lastPoseMs = 0; _liveFixMs = 0;
            _rateFromMs = now; _rateCount = 0; _rateHz = 0;
            _turnFromNumber = 0;   // its numbers start again from 1, every one heard after any press
            _sectionsFromNumber = 0;   // and after any change of implement
            // nor is a measure of the last session followed, however fresh its time (Sourcery on fork #654)
            ForgetSectionMeasures(now);
            if (open) _logger.LogInformation("[ImplementGps] Listening on UDP {Port}", ImplementGpsReceiver.Port);
            else if (r.Error != _bindError) _logger.LogWarning("[ImplementGps] {Error}", r.Error);   // once, not every 5 s
            _bindError = r.Error;
            if (_stopping) Stop();   // the backend went while the port was being opened: closed again
        }
        else if (!want && _receiver != null)
        {
            StopListening();
            _logger.LogInformation("[ImplementGps] Stopped");
        }
    }

    /// <summary>Switched off: the port closed, what was already heard written (each beside the nearest tractor fix,
    /// none waited for), the file closed without waiting for the disk.</summary>
    private void StopListening()
    {
        _receiver?.Dispose();          // no more datagrams; the queue is still there to empty
        // a roll zero by turning round under way stops first: switched off is a stop, and a stop never keeps a zero, so
        // the fixes still queued are written but never end it (Sourcery on fork #651)
        if (_turnZero.Cancel() is { } turnNews) TellTurnZero(turnNews, "Implement GPS switched off");
        Drain(flush: true);
        _receiver = null;
        _bindError = null;
        _log?.CloseFile();
        _tracker.Clear();
        _last = null;
        _why = null;
        _shown.Clear(); _live.Clear();
        _lastFixMs = 0; _lastPoseMs = 0; _liveFixMs = 0;
        // The line is not put back at once: with AutoSteer on that would move the line steered by up to 20 cm in one
        // fix. With nothing more measured and the option off it eases back to its pass at 2 cm a metre as the tractor
        // drives (OnCycle steps it on until it is there), as switching the option off does.
        _slipSum = 0; _slipCount = 0; _slipPass = null;
        // The sections likewise: what was measured is forgotten, and the heading they are given eases back to the model's
        // as the tractor drives (OnCycle steps it with the listener off). Kept, a measure still fresh by its receiver's
        // time was followed again when switched on within the second (Sourcery on fork #654).
        ForgetSectionMeasures(Environment.TickCount64);
        _view = ImplementGpsView.Off;
    }

    private void ForgetSectionMeasures(long now)
    {
        bool shown = _sections.Following || _sections.HasTaken || !double.IsNaN(_sections.MeasuredDeg);
        _sections.ForgetMeasures();
        ForgetSectionsWhy();
        if (shown) PublishSections(now);
    }

    /// <summary>The shift told to the GPS cycle, with the pass it is for (<see cref="ImplementLineShift.Pass"/>), when
    /// either changed. The cycle steers a new pass before this service gets that cycle's result and puts the shift
    /// to 0 for it; told with its pass, the last pass's shift (+ right of the way that pass was driven) moves no other
    /// pass's line meanwhile (Sourcery on fork #524).</summary>
    private void PushLineShift()
    {
        double shift = _lineShift.ShiftM;
        LinePass? pass = shift != 0 && _lineShift.Pass is LinePass on ? on : null;
        if (pass == null) shift = 0;   // a shift is some pass's
        if (shift == _pushedShift && Nullable.Equals(pass, _pushedPass)) return;
        _pushedShift = shift;
        _pushedPass = pass;
        LineShiftChanged?.Invoke(shift, pass?.Track, pass?.Pass ?? 0, pass?.SameWay ?? false);
    }

    /// <summary>The board's WORK input now: what its last sentence said, with a position or without one (a board whose
    /// receiver sees no satellites still says whether the implement is in work), and not known once nothing was heard
    /// from it for <see cref="ImplementWorkSwitch.SilentMs"/> (the board off, its cable out) or with the listener off.
    /// Read from the receiver as it is heard: the work switch does not wait for the tractor's fix.</summary>
    private ImplementWorkInput WorkInputNow(long now) =>
        _receiver?.WorkInputAt(now, ImplementWorkSwitch.SilentMs) ?? ImplementWorkInput.Unknown;

    /// <summary>The work switch comes from the implement's board, not the tractor's module: Implement GPS on and its
    /// <i>Its WORK input is the work switch</i> on.</summary>
    public bool OwnsWorkSwitch =>
        _configStore.Connections.ImplementGpsEnabled && _configStore.Connections.ImplementGpsWorkSwitch;

    /// <summary>The board's WORK input is heard now (a sentence in the last <see cref="ImplementWorkSwitch.SilentMs"/>
    /// that says it), for the steer angle in work (<c>SteerTrimService</c>, fork): one not heard is not in work, and
    /// Smart WAS takes no reading as lifted or in work then. Host loop, no side effect.</summary>
    public bool WorkInputHeard
    {
        get
        {
            OwnerThread.Assert(_dispatcher, "The implement GPS's work switch");
            return WorkInputNow(Environment.TickCount64) != ImplementWorkInput.Unknown;
        }
    }

    /// <summary>The work switch's level from the implement board's WORK input, for the view model's look at the
    /// module's switches (each tractor fix). An input that is not known reads as not in work; when that takes the
    /// implement out of work (the board went silent with the sections on by it) the operator is told once, since the
    /// sections go off and stay off until the board is heard in work again or they are turned on by hand.</summary>
    public bool WorkSwitchHigh(ToolConfig tool)
    {
        OwnerThread.Assert(_dispatcher, "The implement GPS's work switch");
        var input = WorkInputNow(Environment.TickCount64);
        bool high = ImplementWorkSwitch.High(input, tool.IsWorkSwitchActiveLow);
        bool inWork = ImplementWorkSwitch.InWork(input, tool.IsWorkSwitchActiveLow);
        if (_workWasInWork && !inWork && input == ImplementWorkInput.Unknown && tool.IsWorkSwitchEnabled)
        {
            _logger.LogWarning("[ImplementGps] WORK input lost while in work: read as not in work");
            FailureReported?.Invoke("Implement GPS: its WORK input is no longer heard and reads as not in work, so the sections are switched off. Turn them on by hand to go on.");
        }
        _workWasInWork = inWork;
        return high;
    }

    private ImplementGpsFitting FittingNow()
    {
        var c = _configStore.Connections;
        var tool = _configStore.Tool;
        return new ImplementGpsFitting(RigGeometry.ToolBehindPivot(tool), c.ImplementGpsAntennaHeight,
            c.ImplementGpsAntennaRight, c.ImplementGpsRollInvert, c.ImplementGpsRollZero,
            RigGeometry.Mount(tool) == ToolMount.Trailing);
    }

    /// <summary>The field's plane (null: none), pushed by the view model whenever it changes (a field opened or
    /// closed, the first fix making one), as the pipeline gets it. The tractor's fixes kept are in the old plane's
    /// metres, so another plane forgets them, and the sections go back to the model's place at once, every measure
    /// forgotten: they were made in the last field, the board's fixes heard before it too (Sourcery on fork #654).</summary>
    public void SetLocalPlane(LocalPlane? plane)
    {
        OwnerThread.Assert(_dispatcher, "The implement GPS's plane");
        if (ReferenceEquals(plane, _plane)) return;
        _plane = plane;
        _tracker.ClearTractor();
        // the board's fixes queued or waiting for their tractor fix then were heard in the last field: a drain pairs them
        // with the next tractor fixes, and the sections would follow them. They are still written; only the sections
        // leave them out, as for another implement (Sourcery on fork #654).
        _sectionsFromNumber = _receiver?.Queued ?? _sectionsFromNumber;
        // the next fix is in the new plane's metres: not a way driven from the last one
        _sectionsLastE = double.NaN; _sectionsLastN = double.NaN;
        ForgetSections();
    }

    // GPS cycles left out in a row for another plane than the field's (OnCycle), counted for the log
    private int _cyclesLeftOut;
    // Left out in a row for this many (5 s of fixes at 10 Hz), it is no field changing while a cycle ran: told as a fault
    public const int CyclesLeftOutWarnAt = 50;

    /// <summary>A GPS cycle of another plane than the field's left out, said in the log (Sourcery on fork #654: nothing
    /// said it, and a caller that gave no plane would have seen the implement's GPS stop without a word). The first of a
    /// run and its end are information (a field changed while a cycle ran: one or two cycles); a run of
    /// <see cref="CyclesLeftOutWarnAt"/> is a warning, as every cycle is then left out: the GPS cycle's result names the
    /// plane its metres are in (<see cref="GpsCycleResult.Plane"/>, set by the pipeline from the plane it ran in).</summary>
    private void LeaveCycleOut(GpsCycleResult result)
    {
        _cyclesLeftOut++;
        if (_cyclesLeftOut == 1)
            _logger.LogInformation("[ImplementGps] A GPS cycle of another plane than the field's left out ({Which})",
                result.Plane == null ? "it names none" : _plane == null ? "the implement GPS has none yet" : "another field's");
        else if (_cyclesLeftOut == CyclesLeftOutWarnAt)
            _logger.LogWarning("[ImplementGps] {Count} GPS cycles in a row left out: they name {Which} than the field's, and "
                + "nothing of the implement's GPS is paired, solved or followed until one names the field's",
                _cyclesLeftOut, result.Plane == null ? "no plane" : "another plane");
    }

    /// <summary>Each tractor fix: kept for the implement's fixes of the same instant, then those solved. Nothing with
    /// the listener off.</summary>
    /// <remarks>A fix the fix checks turn down is kept too, when it has a position: the checks turn a fix down when its
    /// corrections are older than Max differential age (5 s), and the app goes on steering by it with the line held.
    /// On a farm with poor mobile signal that is a minute at a time, every time the corrections stop; the file lost the
    /// tractor for all of it (a tester's field day, 3 Dec 2026: ten times in 34 minutes). Its fix quality goes into the
    /// file (<c>tractor_fix</c>), so a reader can leave such rows out.</remarks>
    public void OnCycle(GpsCycleResult result)
    {
        OwnerThread.Assert(_dispatcher, "The implement GPS's tractor fixes");
        // A cycle that started before another field's plane was pushed (SetLocalPlane) finishes in the last plane's
        // metres and reaches the host loop after the push: kept, it was paired with the implement's fix of its instant,
        // solved in the new plane, and the sections followed that pose (Sourcery on fork #654). Left out whole: the next
        // fix is the new plane's. A result that names no plane is in no plane's metres (a cycle with none yet), and is
        // left out too once the service has one, and taken only while neither has (Sourcery's next review).
        if (!ReferenceEquals(result.Plane, _plane))
        {
            LeaveCycleOut(result);
            return;
        }
        if (_cyclesLeftOut > 0)
        {
            _logger.LogInformation("[ImplementGps] {Count} GPS cycle(s) of another plane than the field's were left out",
                _cyclesLeftOut);
            _cyclesLeftOut = 0;
        }
        var pass = PassOf(result);
        // Another implement is seen before this fix is kept or anything is drained, as the 5 Hz look does: the tractor's
        // fixes kept for pairing are the last profile's model, and looked at after the drain, its implement fixes were
        // solved beside them first (Sourcery on fork #654).
        bool notStepped = ForgetShiftOfAnotherTool();
        // A fix the checks took, or one they turned down only for its corrections' age: the app steers by it, and left
        // out, the file lost the tractor for a minute at each NTRIP drop (#467). Not one turned down for its fix quality
        // or its HDOP (Sourcery on fork #467: any fix above quality 0 was taken, and paired into a pose).
        // 4 satellites or more, as a fix is valid by, and judged without a message (Sourcery on fork #660).
        bool oldCorrections = !result.GpsValid && Gps.GpsFixQualityValidator.TurnedDownOnlyForCorrectionsAge(
            result.FixQuality, result.SatelliteCount, result.Hdop, result.DifferentialAge, _configStore);
        bool taken = result.GpsValid || oldCorrections;
        if (_receiver == null)
        {
            // Switched off: nothing is heard or measured, and the shift is still stepped with every fix. A line moved
            // eases back to its pass as the tractor drives, the measures kept leave their window as they get 10 m
            // back, and the place the next step is measured from follows the tractor. Stepped only while the line was
            // moved, that place stayed where the listener stopped: switched on again within 5 m, the first fix was one
            // step of all the way driven meanwhile, with the old measures still in the window, and a slip heard with it
            // moved the line by up to 10 cm in that one fix (Sourcery on fork #524).
            StepLineShift(result, pass, notStepped);
            StepSections(result, taken);
            return;
        }
        if (taken && result.IsToolPositionReady)
        {
            var g = result.Guidance;
            // The pass only beside a distance to it: in a U-turn, on a way onto a line, on contour or a recorded route the
            // distance is to their own path; with AutoSteer off it is the light bar's, to the pass shown. The pass as
            // named, without the label's arrow for the way driven (Sourcery on fork #477).
            bool toPass = g is { XteToPass: true };
            _tracker.AddTractor(new TractorEpoch(
                result.FixTimeCentiseconds,
                result.HitchEasting, result.HitchNorthing,
                result.ToolEasting, result.ToolNorthing, result.ToolHeadingRadians,
                result.Easting, result.Northing, result.Heading * Math.PI / 180.0,
                result.Speed * 3.6, result.RollDegrees, g?.SteerAngle ?? double.NaN,
                // the cycle's guidance flag: the snapshot's IsGuidanceActive is never set by the cycle, so the
                // file's xte_cm and pass were empty all day (a tester's drill, 3 Dec 2026)
                g is { HasGuidance: true } || toPass ? g!.CrossTrackError : double.NaN,
                result.IsAutoSteerEngaged, toPass ? Pipeline.GuidanceStep.PassName(g!.HowManyPathsAway) : "",
                result.DriftEasting, result.DriftNorthing, result.FixQuality, result.RtkHoldM, pass, oldCorrections,
                result.WheelAngleDegrees),
                Environment.TickCount64);
        }
        Drain();
        StepLineShift(result, pass, notStepped);
        StepSections(result, taken);
    }

    /// <summary>What the tractor is on, for <see cref="ImplementLineShift.Step"/>: the same for the whole of one pass driven
    /// one way (the track, the pass, the way along it), null on none (a U-turn, a way onto the line, contour, no line,
    /// backing).</summary>
    internal static object? PassOf(GpsCycleResult result)
    {
        var g = result.Guidance;
        if (g is not { ActiveTrack: { } track, IsContourMode: false } || result.IsReverse) return null;
        if (result.YouTurn is { IsTriggered: true } or { IsExecuting: true }) return null;
        // a way being driven onto a line; one only offered (Ask, the dead end's way through the headland, from 80 m
        // before the end of the pass) leaves the tractor on its pass, and the end of the pass is where a slope's slip
        // matters as much as anywhere
        if (result.LineEntryPath != null && result.LineEntryOfferPass == null) return null;
        return new LinePass(track, g.HowManyPathsAway, g.IsHeadingSameWay);
    }

    private readonly record struct LinePass(Models.Track.Track Track, int Pass, bool SameWay);

    /// <summary>The tractor's position is its receiver's own: no more than this held or eased out (RtkLossHold), m.</summary>
    private const double RtkHoldNone = 0.005;

    /// <summary>A slip measured on this fix that can be trusted: both receivers RTK fixed, the same instant, the tractor's
    /// fix taken by the fix checks (not one kept for its corrections' age alone) and not held off its receiver (while the hold
    /// eases out after RTK is back, the pin is where the tractor is held and the implement where its receiver is: up to
    /// 40 cm of the hold read as slip, and the line was moved by it), the implement in work by its board's WORK
    /// input, the tractor moving and the implement nearly behind the model's.</summary>
    internal static bool SlipTrusted(in ImplementGpsSample s, bool workActiveLow) =>
        s.Pose is { } p && s.Paired && s.Fix.FixQuality == 4 && s.Tractor.FixQuality == 4 && !s.Tractor.OldCorrections
        && Math.Abs(s.Tractor.RtkHoldM) <= RtkHoldNone && s.Tractor.SpeedKmh >= SlipMinSpeedKmh && Math.Abs(p.HeadingDiffDeg) <= SlipMaxHeadingDiffDeg
        && ImplementWorkSwitch.InWork(s.Fix.WorkInput, workActiveLow);

    /// <param name="pass">What the tractor is on now (<see cref="PassOf"/>): the slips drained are taken only when
    /// they were measured on it. An implement fix waits up to <see cref="ImplementGpsTracker.HoldMs"/> for its own
    /// tractor fix, so one drained just after a U-turn or a lateral move can be the last pass's, and its slip is that
    /// pass's, on the other side once driven the other way.</param>
    /// <param name="notStepped">The tool is not a trailing one, or another implement than at the last look
    /// (<see cref="ForgetShiftOfAnotherTool"/>, asked first in <see cref="OnCycle"/>): nothing is stepped with this fix.</param>
    private void StepLineShift(GpsCycleResult result, object? pass, bool notStepped)
    {
        double step = 0;
        if (double.IsFinite(_lastPivotE) && double.IsFinite(result.Easting) && double.IsFinite(result.Northing))
            step = Math.Sqrt((result.Easting - _lastPivotE) * (result.Easting - _lastPivotE)
                + (result.Northing - _lastPivotN) * (result.Northing - _lastPivotN));
        // standing, the receiver's noise is no way driven (as the sections, StepSections): it eased the line across under a
        // tractor waiting on it. A jump is still one (ImplementLineShift starts again).
        if (step <= ImplementSectionPlacement.JumpM && !(Math.Abs(result.Speed) >= ImplementSectionPlacement.MovingMps)) step = 0;
        _lastPivotE = result.Easting; _lastPivotN = result.Northing;
        double slip = _slipCount > 0 && pass != null && Equals(_slipPass, pass) ? _slipSum / _slipCount : double.NaN;
        _slipSum = 0; _slipCount = 0; _slipPass = null;
        if (notStepped) return;
        ForgetSlipByRollOfOtherMeasures();
        var c = _configStore.Connections;
        bool enabled = c.ImplementGpsEnabled && c.ImplementGpsSteer;
        _lineShift.Step(step, pass, slip, result.RollRead ? result.RollDegrees : double.NaN, HitchDegOf(result), enabled);
        PushLineShift();
    }

    /// <summary>How far the model's implement is turned from the tractor's heading (degrees, 0 to 180); NaN when it is not
    /// placed.</summary>
    internal static double HitchDegOf(GpsCycleResult result)
    {
        if (!result.IsToolPositionReady) return double.NaN;
        double d = Math.Abs(result.ToolHeadingRadians * 180.0 / Math.PI - result.Heading) % 360.0;
        return d > 180.0 ? 360.0 - d : d;
    }

    // What the slip and the roll are measured with. One of these changed (the antenna's place, a roll zero, the drawbar),
    // the same ground reads another slip: what was learned of it by roll is of the old measures and would be told at the
    // start of every pass for kilometres. The window needs nothing: it holds the last 10 m only.
    private readonly record struct SlipMeasures(ImplementGpsFitting Fitting, double Hitch, double Trailing, double Offset,
        double TractorAntennaHeight, double TractorAntennaOffset, double TractorRollZero, bool TractorRollInvert);

    private void ForgetSlipByRollOfOtherMeasures()
    {
        var tool = _configStore.Tool;
        var v = _configStore.Vehicle;
        var ahrs = _configStore.Ahrs;
        var now = new SlipMeasures(FittingNow(), v.HitchLength + v.PivotAheadOfRearAxle, tool.TrailingHitchLength, tool.Offset,
            v.AntennaHeight, v.AntennaOffset, ahrs.RollZero, ahrs.IsRollInvert);
        if (_slipMeasures is { } last && last != now) _lineShift.ForgetLearned();
        _slipMeasures = now;
    }

    /// <summary>The shift and what it was measured from are one implement's. Not a trailing tool (the tool's type
    /// changed, or another tool profile): they were the trailed implement's, and are forgotten; the guidance moves no
    /// line for such a tool (GuidanceStep), so that changes nothing steered, and a trailing tool chosen again starts
    /// from 0, never from a shift kept while the tractor stood. Another tool profile in use
    /// (<see cref="ConfigurationStore.ActiveToolProfileName"/>: loaded, renamed or saved under another name, as each
    /// implement keeps its own headland), trailing too: forgotten as well, the line back on its pass at once. Two
    /// trailed implements slide differently, and the second one started from the first one's shift and from its slips
    /// in the window (Sourcery on fork #524). The tractor's fixes kept for pairing go with it: the model's implement
    /// in them is the last profile's. A measure of the profile in use changed in place is not another implement: the
    /// slips measured against the changed model take over in the window, and the line follows at its 2 cm a metre (the
    /// slip learned by roll is forgotten then: <see cref="ForgetSlipByRollOfOtherMeasures"/>).
    /// Looked at with each tractor fix and on the 5 Hz look too, so a change with no fixes coming (the receiver silent)
    /// is seen as well.</summary>
    /// <returns>Nothing is stepped with this fix: the tool is not a trailing one, or it is another implement than at
    /// the last look.</returns>
    private bool ForgetShiftOfAnotherTool()
    {
        string tool = _configStore.ActiveToolProfileName ?? "";
        bool another = _shiftTool != null && !string.Equals(tool, _shiftTool, StringComparison.Ordinal);
        _shiftTool = tool;
        bool trailed = RigGeometry.Mount(_configStore.Tool) == ToolMount.Trailing;
        bool trailedAgain = trailed && !_shiftToolTrailed;
        _shiftToolTrailed = trailed;
        // The implement's fixes queued while the tool was not trailed (or as it became trailed again, before this look)
        // are not the sections' measures: their tractor fixes are of the time it was not, and a fix waiting for its
        // tractor fix then was paired after the change and followed (Sourcery on fork #654). Still written.
        if (!trailed || trailedAgain) _sectionsFromNumber = _receiver?.Queued ?? _sectionsFromNumber;
        if (!another && trailed) return false;
        _lineShift.Reset();
        _slipSum = 0; _slipCount = 0; _slipPass = null;
        if (another)
        {
            _tracker.ClearTractor();
            // the implement's fixes queued or waiting for their tractor fix then are the last implement's: a drain pairs
            // them with the next tractor fixes, and the sections would follow them (Sourcery on fork #654). They are
            // still written; only the sections leave them out.
            _sectionsFromNumber = _receiver?.Queued ?? _sectionsFromNumber;
        }
        PushLineShift();
        ForgetSections();
        return true;
    }

    /// <summary>A fix the sections may be placed by (<i>Sections and painting where it really is</i>): a pose, the two
    /// fixes of the same instant, both receivers RTK fixed, the tractor's fix taken by the fix checks (not one kept for its
    /// corrections' age alone) and not held off its receiver (Hold the line when RTK is lost: the pin would be where the
    /// tractor is held, the implement's antenna where its receiver is). Moving or not, in work or not, in a turn or not:
    /// what is not a slope's slip is left out by <see cref="ImplementSectionPlacement.MaxDiffDeg"/>.</summary>
    internal static bool SectionsTrusted(in ImplementGpsSample s) => SectionsRefusal(s) == ImplementSectionsWhy.None;

    /// <summary>Why <see cref="SectionsTrusted"/> refuses a fix (<see cref="ImplementSectionsWhy.None"/>: it does not), the
    /// first of its tests that fails, for Network IO and the log (Sourcery on fork #654: one sentence was given for
    /// every cause).</summary>
    internal static ImplementSectionsWhy SectionsRefusal(in ImplementGpsSample s) =>
        // a fix with no RTK has no pose either: said as what it is
        s.Pose is null && s.NoPose != ImplementGpsNoPose.NotRtk ? ImplementSectionsWhy.NoPose
        : s.Pose is null || s.Fix.FixQuality != 4 || s.Tractor.FixQuality != 4 ? ImplementSectionsWhy.NotRtkFixed
        : s.Tractor.OldCorrections || Math.Abs(s.Tractor.RtkHoldM) > RtkHoldNone ? ImplementSectionsWhy.TractorFixNotUsed
        : !s.Paired ? ImplementSectionsWhy.NotRecent
        : ImplementSectionsWhy.None;

    // Every fix the last drain solved that can be trusted, its heading against the model's, for the next step: aged by
    // the tractor receiver's time of the fix it was paired with, as the next step is by its own fix's.
    // Nothing with a tool that is not trailed, whatever the drain solved: such a measure is no measure of the turn
    // about a pin, and taken, a profile made trailed again in place had it followed (Sourcery on fork #654; the drain
    // makes no pose for one, so this only states it here).
    private void TakeSectionHeadings(long now)
    {
        if (!SectionsOn()) return;
        foreach (var s in _samples)
        {
            if (s.Number <= _sectionsFromNumber) continue;
            _sectionsSawFix = true;
            // when it was heard: the implement's receiver's own time, else its tractor fix's (Sourcery on fork #654: the
            // step took the cycle's own time, so a fix drained long after it came, the host loop held up, read as heard
            // just now)
            int cs = s.Fix.TimeCentiseconds >= 0 ? s.Fix.TimeCentiseconds : s.Tractor.TimeCentiseconds;
            if (cs < 0) _sectionsSawUntimed = true;
            else if (_sectionsSawMs < 0 || ImplementSectionPlacement.DayClockSince(cs * 10L, _sectionsSawMs) > 0)
                _sectionsSawMs = cs * 10L;
            var why = SectionsRefusal(s);
            if (why == ImplementSectionsWhy.None)
            {
                double diff = s.Pose!.Value.HeadingDiffDeg;
                if (!_sections.Take(diff, s.Tractor.TimeCentiseconds * 10L))
                    why = Math.Abs(diff) > ImplementSectionPlacement.MaxDiffDeg ? ImplementSectionsWhy.PastLimit
                        : ImplementSectionsWhy.NotRecent;   // no receiver time, or a copy come too late
            }
            if (DecidesWhy(cs, now)) _sectionsWhy = why;   // the newest decides
        }
    }

    /// <summary>The fix of the implement's heard at <paramref name="cs"/> (its receiver's time, centiseconds of the day;
    /// below 0 none) gives the reason Network IO and the log say: by <see cref="ReceiverTimeOrder"/>, one that is not older
    /// than the fix that gave the last reason. Not an older one drained after it, in the same drain or a later one: a copy
    /// come late by a second link gave its reason for the newest position (Sourcery on fork #654).</summary>
    private bool DecidesWhy(int cs, long now) => _sectionsWhyOrder.Take(cs, now) != FixOrder.Older;

    /// <summary>Once per tractor fix (with the listener off too, so a turn eases back to the model's as the tractor
    /// drives): the heading the sections are given moves towards the one measured, or back to the model's, and is handed
    /// to the control tick (<see cref="ImplementSectionHeading"/>, set again with each fix: one not set for 2 s is not
    /// used).</summary>
    /// <remarks>The way driven is the tractor's between two fixes, as <see cref="ImplementSectionPlacement.Driven"/>
    /// counts it: nothing while it stands (the receivers' noise moved the fix, and the painted strip crept), and nothing
    /// for a jump (another field's plane, the fix moved by hand), which also starts the way afresh from the new place
    /// (Sourcery on fork #654). Only a fix the app takes (<paramref name="taken"/>) measures the way: one the fix checks
    /// turned down drives nothing and is not the place the next step is measured from, so a position the pipeline did not
    /// use never eases the sections (Sourcery on fork #654); the next fix taken measures the way from the last one.</remarks>
    private void StepSections(GpsCycleResult result, bool taken)
    {
        long now = Environment.TickCount64;
        double step = 0;
        if (taken)
        {
            if (double.IsFinite(_sectionsLastE) && double.IsFinite(result.Easting) && double.IsFinite(result.Northing))
                step = ImplementSectionPlacement.Driven(
                    Math.Sqrt((result.Easting - _sectionsLastE) * (result.Easting - _sectionsLastE)
                        + (result.Northing - _sectionsLastN) * (result.Northing - _sectionsLastN)),
                    result.Speed);
            _sectionsLastE = result.Easting; _sectionsLastN = result.Northing;
        }
        if (_sectionHeading == null) return;
        long timeMs = result.FixTimeCentiseconds * 10L;
        if (_sectionsSawFix && timeMs >= 0)
        {
            // the newest time heard: a fix with none is heard now; one older than the time kept (a copy come late) does
            // not take it back; a time kept ahead of the tractor's by more than the 2 s (a receiver's clock set back)
            // gives way to any
            long saw = _sectionsSawUntimed || _sectionsSawMs < 0 ? timeMs : _sectionsSawMs;
            if (!_sectionsSeen || ImplementSectionPlacement.DayClockSince(saw, _sectionsSeenMs) > 0
                || ImplementSectionPlacement.DayClockSince(timeMs, _sectionsSeenMs) < -NotHeardMs)
            {
                _sectionsSeenMs = saw;
                _sectionsSeen = true;
            }
        }
        _sectionsSawFix = false; _sectionsSawUntimed = false; _sectionsSawMs = -1;
        long sinceSeen = ImplementSectionPlacement.DayClockSince(timeMs, _sectionsSeenMs);
        // a fix of the implement a little ahead of the tractor's (its own fix drained before the tractor's of its time)
        // is heard as one just behind it
        _sectionsNotHeard = !_sectionsSeen || timeMs < 0 || Math.Abs(sinceSeen) > NotHeardMs;
        _sections.Step(step, SectionsOn(), timeMs);
        PublishSections(now);
    }

    /// <summary>Another implement, or one that is not trailed: the sections back to the model's at once, every measure
    /// forgotten (they were the other implement's; a tool that is not trailed is not turned about a pin).</summary>
    /// <remarks>Every time, the measures taken by this cycle's drain and not yet stepped too: they were solved beside
    /// the tractor's fixes kept before the change, the other implement's model in them; left there, the first step
    /// after the change made them the new implement's measure (Sourcery on fork #654). Later drains pair the waiting
    /// fixes only with the tractor's fixes after it (<c>ClearTractor</c>).</remarks>
    private void ForgetSections()
    {
        if (_sectionHeading == null) return;
        bool shown = _sections.DiffDeg != 0 || _sections.Following || !double.IsNaN(_sections.MeasuredDeg);
        _sections.Reset();
        ForgetSectionsWhy();
        _sectionHeading.Forget();
        if (shown) PublishSections(Environment.TickCount64);
    }

    /// <summary>The turn handed to the control tick and the view for Network IO. <i>On</i> only with the option and
    /// Implement GPS on and a trailing tool: with a tool that is not trailed the option is not in use, and Network IO
    /// said no fix of both receivers RTK fixed was found (Sourcery on fork #654; the card's pose line says why there is
    /// no pose).</summary>
    /// <remarks>Not in use (the option or Implement GPS off, a tool not trailed), the tick is handed the model's place, 0,
    /// and eases back to it itself by its 3 degrees a metre as the pin goes on, with a tractor fix coming or none
    /// (<see cref="RefreshSectionsView"/>): the last turn handed was kept until it went stale, 2 s, with the option off and
    /// no tractor fix to step the follower (Sourcery on fork #654). The follower's own turn still eases back fix by fix,
    /// for a switch back on: the tick eases from where it is to that, never a step.</remarks>
    private void PublishSections(long now)
    {
        _sectionHeading!.Set(SectionsOn() ? _sections.DiffDeg * Math.PI / 180.0 : 0, now);
        PublishSectionsView(now);
    }

    /// <summary>The view alone, as the settings are now: <i>Following</i> only while <i>On</i> (the option switched off,
    /// or the tool made not trailed, with no tractor fix to step the follower: Network IO still said On and following,
    /// Sourcery on fork #654). Also from the 5 Hz look (<see cref="RefreshSectionsView"/>), which sets no turn: a turn
    /// is set again only with a tractor fix, so one not set for 2 s still eases back on the tick.</summary>
    private void PublishSectionsView(long now)
    {
        double diffDeg = _sections.DiffDeg;
        var c = _configStore.Connections;
        bool option = c.ImplementGpsEnabled && c.ImplementGpsSections;
        bool on = SectionsOn();
        double across = SectionsAcrossM(_configStore.Tool, diffDeg, WorkSideShift);
        bool following = on && _sections.Following;
        var why = SectionsWhyNow(on, following);
        _sectionsView = new ImplementSectionsView(on, following, diffDeg, across, now, why,
            _configStore.ActiveToolProfileName ?? "");
        if (following == _sectionsFollowing) return;
        _sectionsFollowing = following;
        if (following)
            _logger.LogInformation("[ImplementGps] Sections and painting by the implement's GPS (measured {Diff:0.0} deg off the model)",
                _sections.MeasuredDeg);
        else
            _logger.LogInformation("[ImplementGps] Sections and painting back to the model ({Why})",
                on ? SectionsWhyText(why) : option ? "the tool is not a trailed one" : "the option is off");
    }

    /// <summary>Why the implement's GPS is not followed now, with the option <paramref name="on"/> and not
    /// <paramref name="following"/> (else none): the board not heard, else the newest fix's refusal, else no fix of both
    /// receivers at the same instant in the last second (Sourcery on fork #654: Network IO gave the RTK sentence for
    /// every cause).</summary>
    private ImplementSectionsWhy SectionsWhyNow(bool on, bool following) =>
        !on || following ? ImplementSectionsWhy.None
        : _sectionsNotHeard ? ImplementSectionsWhy.NotHeard
        : _sectionsWhy != ImplementSectionsWhy.None ? _sectionsWhy
        : ImplementSectionsWhy.NotRecent;

    // No fix of the implement's looked at for this long of the tractor receiver's time: "not heard", as the card's 2 s.
    private const long NotHeardMs = 2000;

    private void ForgetSectionsWhy()
    {
        _sectionsWhy = ImplementSectionsWhy.None;
        _sectionsWhyOrder.Clear();
        _sectionsSawFix = false;
        _sectionsSawMs = -1;
        _sectionsSawUntimed = false;
        _sectionsSeen = false;
        _sectionsNotHeard = true;
    }

    /// <summary>The log's words for a cause (the page has its own, translated, in <c>implGpsSectionsWhy</c>).</summary>
    internal static string SectionsWhyText(ImplementSectionsWhy why) => why switch
    {
        ImplementSectionsWhy.NotHeard => "no position from the implement's GPS for 2 s",
        ImplementSectionsWhy.NoPose => "no pose of the implement",
        ImplementSectionsWhy.NotRtkFixed => "a receiver is not RTK fixed",
        ImplementSectionsWhy.TractorFixNotUsed => "the tractor's fix is on old corrections or held since RTK was lost",
        ImplementSectionsWhy.PastLimit => "more than 15 deg off the model",
        _ => "no fix of both receivers at the same instant in the last second",
    };

    // The 5 Hz look: the view published again when what it says of the option is not so any more, with no tractor fix
    // coming to do it (the receiver silent, GPS lost): the option or Implement GPS switched off, the tool's type changed.
    // Not in use, the tick is handed the model's place at once (PublishSections), so it eases back from this look on.
    private void RefreshSectionsView(long now)
    {
        if (_sectionHeading == null) return;
        var v = _sectionsView;
        bool on = SectionsOn();
        if (!on && _sectionHeading.DiffRadAt(now) != 0) PublishSections(now);
        else if (v.On != on || v.Following && !on || v.Why != SectionsWhyNow(on, v.Following)) PublishSectionsView(now);
    }

    /// <summary>Where the sections' middle goes against the model's when turned about the pin by
    /// <paramref name="diffDeg"/> (+ clockwise), metres across the model's heading, + right: the working centre
    /// <see cref="RigGeometry.ToolBehindPivot"/> behind the pin and the sections laid <see cref="ToolConfig.Offset"/>
    /// to its right, the point the control tick turns (Sourcery on fork #654: the offset was left out), and
    /// <paramref name="workSideShift"/> more to the side the implement works (<see cref="ISectionControlService.WorkSideShift"/>,
    /// added by the section control along the heading the sections are given: Sourcery's next review).</summary>
    internal static double SectionsAcrossM(ToolConfig tool, double diffDeg, double workSideShift = 0)
    {
        double d = diffDeg * Math.PI / 180.0;
        double behind = RigGeometry.ToolBehindPivot(tool);
        // turned clockwise, a point behind the pin swings to the left and one beside it comes back a little
        return (tool.Offset + workSideShift) * (Math.Cos(d) - 1) - behind * Math.Sin(d);
    }

    /// <param name="flush">The listener is stopping: nothing waits for a tractor fix still to come.</param>
    private void Drain(bool flush = false)
    {
        var r = _receiver;
        if (r == null) return;
        long now = Environment.TickCount64;
        while (r.TryTake(out var fix, out long arrived, out string? from, out long number))
        {
            _tracker.AddImplement(fix, arrived, number);
            _lastFixMs = arrived;
            // (one that comes late, by a second link, is not where the implement is now: older, it said "standing" of one moving)
            if (_live.Take(fix.TimeCentiseconds, now) != FixOrder.Older) { _liveFix = fix; _liveFixMs = arrived; }
            _rateCount++;
            // the drive onto the spot a way with one antenna takes its heading from: every fix, measured or not
            _turnZero.Track(fix, arrived);
            if (_turnZero.Step == RollTurnStep.Idle) continue;
            // Another board followed since the first way (the first silent for 5 s, the receiver's rule): two boards'
            // mounting errors are not one zero (Sourcery on fork #651). Each fix by the board it came from: a queue taken
            // late may hold the last fixes of one board and the first of the next.
            if (_turnSender != null && from != null && from != _turnSender)
            {
                if (_turnZero.Cancel() is { } other)
                    TellTurnZero(other, $"another implement board is heard ({from})");
                continue;
            }
            // the settings both ways are worked out with, or the zero its end replaces, changed under it: stopped before
            // this fix is taken (and on the 5 Hz look with no fix coming, StatusTick)
            if (StopTurnIfItsSettingsChanged()) continue;
            // a fix queued before the way's press is not the way's, whatever time it carries, not even one heard in the
            // press's own millisecond (the queue's order, not the clock: Sourcery on fork #651)
            if (number <= _turnFromNumber) continue;
            // pinned by the first fix the first way takes: one queued before the press, from a board followed then, is
            // not the way's and pins nothing (Sourcery on fork #651)
            if (_turnZero.Step == RollTurnStep.FirstWay && _turnZero.Measures(arrived)) _turnSender ??= from;
            if (_turnZero.Add(fix, arrived, _turnAntennaRight, _turnInvert) is { } news)
                TellTurnZero(news);
        }
        _samples.Clear();
        var plane = _plane;
        var fitting = FittingNow();
        _tracker.Drain(flush ? now + ImplementGpsTracker.HoldMs + 1 : now, fitting, (lat, lon) =>
        {
            if (plane == null) return null;
            var g = plane.ConvertWgs84ToGeoCoord(new Wgs84(lat, lon));
            return (g.Easting, g.Northing);
        }, _samples);
        if (_samples.Count == 0) return;

        var utc = DateTime.UtcNow;
        var log = _log;
        bool activeLow = _configStore.Tool.IsWorkSwitchActiveLow;
        bool lineSteer = NoteLineSteer();
        foreach (var s in _samples)
        {
            // every fix is written; the newest is shown, with its reason when it has no pose, and measures the slip
            var order = _shown.Take(s.Fix.TimeCentiseconds, now);
            bool newest = order != FixOrder.Older;
            // only a new instant is a slip measure: an older one drained after it, or a second of the same instant (a copy
            // by a second link, a receiver that writes its time to the whole second), was counted again in the step's
            // mean (Sourcery on fork #655)
            if (order == FixOrder.Newer && s.Tractor.LineKey is { } on && SlipTrusted(s, activeLow))
            {
                // the slips of one pass only, the newest pass's (the fixes come in the order they were made)
                if (!Equals(on, _slipPass)) { _slipSum = 0; _slipCount = 0; _slipPass = on; }
                _slipSum += s.Pose!.Value.AcrossM;
                _slipCount++;
            }
            string row = ImplementGpsLog.Row(utc, s, fitting, _lineShift.WouldM, _lineShift.ShiftM, lineSteer, _lineShift.ByRollM);
            log?.Add(utc, row);
            _recent.Add(now, row);
            if (newest)
            {
                _last = s;
                _why = s.Pose != null ? null : ImplementGpsLog.NoPoseName(s.NoPose);
                if (s.Pose != null) _lastPoseMs = now;
            }
        }
        TakeSectionHeadings(now);
        if (!flush) PublishView(now);
    }

    /// <summary>The option that moves the line (<c>Connections.ImplementGpsSteer</c>) as set now, for the day's file; the
    /// log says it at the first fixes written and each time it is switched after (a tester's day with it on and off on
    /// a slope, 22 Dec 2026: which passes had it on is read from the file and the log, not from notes). Host loop.</summary>
    private bool NoteLineSteer()
    {
        bool on = _configStore.Connections.ImplementGpsSteer;
        if (_lineSteerLogged != on)
        {
            _logger.LogInformation(_lineSteerLogged == null
                ? "[ImplementGps] Move the line so the implement stays on it: {State}"
                : "[ImplementGps] Move the line so the implement stays on it: switched {State}", on ? "on" : "off");
            _lineSteerLogged = on;
        }
        return on;
    }

    /// <summary>Where a fix of the implement's stands among those drained before it, by its receiver's time.</summary>
    private enum FixOrder
    {
        /// <summary>Older than the newest taken: a fix that came late. Written, never shown.</summary>
        Older,
        /// <summary>Of the newest taken's instant: shown, but no new measure (a copy by a second link, a receiver that
        /// writes its time to the whole second).</summary>
        SameInstant,
        /// <summary>Newer, the first, or the first since nothing newer was taken for <see cref="NotHeardMs"/>.</summary>
        Newer,
        /// <summary>With no receiver time: shown as heard now; nothing is measured from it (it pairs with no tractor
        /// fix of its instant), and it moves no order.</summary>
        Untimed,
    }

    /// <summary>The newest receiver time taken among the implement's fixes as they are drained (host loop), and when it
    /// was taken (the monotonic clock). The fix shown on the map and in Network IO, its reason and the slip are the newest
    /// one's. Not an older one drained after it: a fix that comes late (a copy by a second link, up to 1.7 s late, is not
    /// the same fix again unless it is the last one heard) drew the implement where it was a moment ago, and one with no
    /// RTK hid the newer pose. An older one is older however far back it is while the newest was taken within the last
    /// <see cref="NotHeardMs"/>: taken as the receiver's clock set back when 2 s older, a copy come later than that drew
    /// the implement where it was and was measured as a slip (Sourcery on fork #655). Once nothing newer has been taken
    /// for that long (the receiver's clock set back, another board followed after the first went silent 5 s, the host
    /// loop held up), the next one is taken whatever its time. The day's end is taken across. A fix with no time leaves
    /// the order as it is, so a copy that comes late after it is still older. The sections have their own rule
    /// (<see cref="ImplementSectionFollower"/>: each instant taken once, none more than a second older than the newest
    /// measure).</summary>
    private sealed class ReceiverTimeOrder
    {
        private long _ms = -1, _takenMs;

        public void Clear() => _ms = -1;

        /// <param name="cs">The fix's receiver time, centiseconds of the day; below 0 none.</param>
        /// <param name="now">The monotonic clock (<see cref="Environment.TickCount64"/>).</param>
        public FixOrder Take(int cs, long now)
        {
            if (cs < 0) return FixOrder.Untimed;
            long ms = cs * 10L;
            if (_ms >= 0 && now - _takenMs <= NotHeardMs)
            {
                long since = ImplementSectionPlacement.DayClockSince(ms, _ms);
                if (since < 0) return FixOrder.Older;
                if (since == 0) return FixOrder.SameInstant;
            }
            _ms = ms;
            _takenMs = now;
            return FixOrder.Newer;
        }
    }

    /// <summary>Network IO › Implement GPS › <i>Zero by turning round</i> (<c>implGps.rollZeroTurn|start</c>,
    /// <c>|second</c>, <c>|cancel</c>), on the host loop: the first way measured from now, the second way once the
    /// implement is turned round on the same spot, or stopped. What it comes to is told by <see cref="Notice"/> as the
    /// fixes come in (<see cref="RollTurnZero"/>).</summary>
    public void RollZeroTurn(string what)
    {
        OwnerThread.Assert(_dispatcher, "The implement GPS's roll zero");
        long now = Environment.TickCount64;
        switch (what)
        {
            case "start":
                if (_turnClosed || _stopping) { Notice?.Invoke("AgOpenWeb is closing: the roll zero by turning round is not started"); return; }
                if (_receiver == null) { Notice?.Invoke("Implement GPS is off: nothing to measure the roll with"); return; }
                if (_receiver.Error is { } error) { Notice?.Invoke($"Implement GPS: {error}. Nothing to measure the roll with."); return; }
                // a second press, or another screen's, while it is under way: what is measured is kept (Sourcery on fork #651)
                if (_turnZero.Step != RollTurnStep.Idle) { Notice?.Invoke("Roll zero by turning round is under way: Cancel it to start again."); return; }
                // the press marks the receiver's queue: a fix queued before it is not the way's, whatever its time
                // (Drain; Sourcery on fork #651)
                _turnFromNumber = _receiver.Queued;
                _turnZero.Begin(now);
                _turnSender = null;
                _turnVehicle = _configStore.ActiveVehicleProfileName;
                _turnTool = _configStore.ActiveToolProfileName;
                _turnAntennaRight = _configStore.Connections.ImplementGpsAntennaRight;
                _turnInvert = _configStore.Connections.ImplementGpsRollInvert;
                _turnZeroBefore = _configStore.Connections.ImplementGpsRollZero;
                _turnAntennaHeight = _configStore.Connections.ImplementGpsAntennaHeight;
                _logger.LogInformation("[ImplementGps] Roll zero by turning round: measuring the first way ({S} s)",
                    RollTurnZero.MeasureMs / 1000);
                break;
            case "second":
                // the 30 minutes over before the 5 Hz look saw it: started again, not measured from an old first way
                if (_turnZero.Look(now) is { } expired) { TellTurnZero(expired); return; }
                long mark = _receiver?.Queued ?? _turnFromNumber;
                if (!_turnZero.Second(now)) return;
                _turnFromNumber = mark;   // as the first way's press
                _logger.LogInformation("[ImplementGps] Roll zero by turning round: measuring the second way ({S} s)",
                    RollTurnZero.MeasureMs / 1000);
                break;
            case "cancel":
                if (_turnZero.Cancel() is { } news) TellTurnZero(news);
                break;
            default:
                return;
        }
        PublishView(now);
    }

    /// <summary>Network IO › Implement GPS › <i>Zero roll (on level ground)</i>: the roll it reads now taken as level, only
    /// with the implement standing still, saved, told, logged and in the calibration history (fork only). A tester's zero
    /// went from -0.06° to the -3.9° of that moment in a U-turn of a slope test, with nothing said or logged: the implement
    /// was placed 14 cm off and the line moved by as much (26 Dec 2026). What the operator is told when it is refused, or
    /// null. The host loop.</summary>
    public string? LevelRollZero(double zeroDeg)
    {
        OwnerThread.Assert(_dispatcher, "The implement GPS's roll zero");
        var c = _configStore.Connections;
        double before = c.ImplementGpsRollZero;
        if (_liveFixMs == 0 || Environment.TickCount64 - _liveFixMs >= 2000)
            return "The implement's GPS is not heard: its roll zero is not changed.";
        if (!RollTurnZero.IsStill(_liveFix))
            return "Stop the tractor first: the implement's roll zero is only set standing still on level ground. It is not changed.";
        if (_liveFix.HasDualHeading && !RollTurnZero.IsRtkFixed(_liveFix))
            return "Wait for RTK fixed: without it a receiver with two antennas says the implement is level whatever it is. Its roll zero is not changed.";
        // more than the setting takes (20° either way) is refused by its rule and the zero stays: not told as kept, nor
        // recorded (Sourcery on fork #784)
        using (var sent = SettingSource.Command(_configStore, "Zero roll (on level ground)"))
        {
            c.ImplementGpsRollZero = zeroDeg;
            if (sent.Refused.Count > 0)
                return string.Join(". ", sent.Refused.Select(r => r.Reason)) + ". The implement's roll zero is not changed.";
        }
        string F(double v) => v.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        string say = $"Implement roll zero {F(zeroDeg)}° kept (was {F(before)}°).";
        if (_configService?.TrySaveAppSettings() != true)
            say += " It could not be saved: it is lost when AgOpenWeb closes.";
        _logger.LogInformation("[ImplementGps] Zero roll (on level ground): {Say}", say);
        Notice?.Invoke(say);
        _configStore.Calibrations.Add(new CalibrationRecord(CalibrationKinds.ImplementRollZeroLevel, CalibrationOutcomes.Set, say)
        {
            Vehicle = _configStore.ActiveVehicleProfileName ?? "",
        }
            .Value("zeroDeg", zeroDeg).Value("zeroBeforeDeg", before).Value("rollInvert", c.ImplementGpsRollInvert)
            .Note("Zero roll (on level ground)")
            .Note("Tool profile: " + (_configStore.ActiveToolProfileName ?? "")));
        return null;
    }

    /// <summary>The settings both ways of the roll zero by turning round are worked out with, or the zero its end replaces,
    /// changed under it (the wiring refuses the screens' change; a settings reset does not ask): the two ways would be
    /// put right with different measures, or the zero set meanwhile lost, so it stops (Sourcery on fork #651). Another
    /// tool profile in use (<see cref="ConfigurationStore.ActiveToolProfileName"/>: loaded, renamed or saved under another
    /// name, as the line shift takes it, <see cref="ForgetShiftOfAnotherTool"/>) stops it too: the two ways may be two
    /// implements, and its record names the one it started with. Looked at before each fix it takes and on the 5 Hz
    /// look, so the settings are not held locked by a run waiting with no fix coming. True when it stopped.</summary>
    private bool StopTurnIfItsSettingsChanged()
    {
        if (_turnZero.Step == RollTurnStep.Idle) return false;
        var conn = _configStore.Connections;
        string tool = _configStore.ActiveToolProfileName ?? "";
        string? why = !string.Equals(tool, _turnTool ?? "", StringComparison.Ordinal)
                ? $"another tool profile is in use ({(tool.Length > 0 ? tool : "none")}, not {(_turnTool is { Length: > 0 } t ? t : "none")})"
            : conn.ImplementGpsAntennaRight != _turnAntennaRight || conn.ImplementGpsRollInvert != _turnInvert
                || conn.ImplementGpsRollZero != _turnZeroBefore ? "Antenna right of centre, Invert roll or the roll zero was changed"
            : null;
        if (why == null) return false;
        if (_turnZero.Cancel() is { } changed) TellTurnZero(changed, why);
        return true;
    }

    /// <summary>What the roll zero by turning round came to: the zero kept and saved, the operator told, the log and
    /// the calibration history given every value measured (Renato's rule: a value thrown away is measured again).</summary>
    /// <param name="stoppedBy">Why it was stopped, for a <see cref="RollTurnEnd.Cancelled"/> not asked for on a screen.</param>
    private void TellTurnZero(RollTurnNews n, string? stoppedBy = null)
    {
        if (_turnRecordsClosed)
        {
            _logger.LogWarning("[ImplementGps] Roll zero by turning round: {End} after AgOpenWeb's stop, not kept, told or recorded", n.End);
            return;
        }
        var c = _configStore.Connections;
        double before = _turnZeroBefore;   // the zero in force when it started (changed since, it stops: Drain)
        string F(double v, int d) => double.IsFinite(v) ? v.ToString("F" + d, System.Globalization.CultureInfo.InvariantCulture) : "-";
        string say, outcome;
        switch (n.End)
        {
            case RollTurnEnd.FirstWayDone:
                say = $"Roll zero by turning round: first way {F(n.First!.Value.RollDeg, 2)}° as sent. " + (n.First.Value.ByDrive
                    ? $"Turn the implement round and drive the last {F(RollTurnZero.ApproachM, 0)} m straight forwards onto the same spot (the card shows the turn and the spot), stand still and press again."
                    : "Turn the implement round on the same spot (the card shows the turn and the spot), stand still and press again.");
                _logger.LogInformation("[ImplementGps] {Say} ({N} fixes, sd {Sd}°, heading {H}°)", say, n.First.Value.Count,
                    F(n.First.Value.SdDeg, 3), F(n.First.Value.HeadingDeg, 1));
                Notice?.Invoke(say);
                return;   // the record is made when it ends, with this way in it
            case RollTurnEnd.Kept:
                c.ImplementGpsRollZero = n.ZeroDeg;
                say = $"Roll zero {F(c.ImplementGpsRollZero, 2)}° kept (was {F(before, 2)}°). The ground there tilts {F(n.GroundDeg, 1)}°.";
                bool saved = false;
                try
                {
                    if (_configService == null)
                        _logger.LogWarning("[ImplementGps] The roll zero kept was not saved: no settings service");
                    // the file not taken is told by the save's answer, not by a throw (Sourcery on fork #651)
                    else if (!(saved = _configService.TrySaveAppSettings()))
                        _logger.LogWarning("[ImplementGps] The roll zero kept was not saved: the settings file did not take it");
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "[ImplementGps] The roll zero kept was not saved");
                }
                // told and recorded all the same, the zero in force until AgOpenWeb closes (Sourcery on fork #651)
                if (!saved) say += " It could not be saved (the log says why): it is lost when AgOpenWeb closes.";
                outcome = CalibrationOutcomes.Set;
                break;
            case RollTurnEnd.Refused:
                bool secondKept = _turnZero.Step == RollTurnStep.TurnRound;
                say = "Roll zero by turning round: " + TurnWhy(n, F) + (n.Why == RollTurnZero.ZeroTooBig ? "."
                    : secondKept ? ". The first way is kept: measure the second way again."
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
        _logger.LogInformation("[ImplementGps] {Say} First way {R1}° (sd {S1}, {N1} fixes, heading {H1}°), second way {R2}° (sd {S2}, {N2} fixes, heading {H2}°), turned {T}°, {A} m across, {L} m along",
            say, F(n.First?.RollDeg ?? double.NaN, 2), F(n.First?.SdDeg ?? double.NaN, 3), n.First?.Count ?? 0, F(n.First?.HeadingDeg ?? double.NaN, 1),
            F(n.Second?.RollDeg ?? double.NaN, 2), F(n.Second?.SdDeg ?? double.NaN, 3), n.Second?.Count ?? 0, F(n.Second?.HeadingDeg ?? double.NaN, 1),
            F(n.TurnDeg, 1), F(n.ApartAcrossM, 2), F(n.ApartAlongM, 2));
        Notice?.Invoke(say);
        // nothing measured and nothing refused (a Cancel at once): nothing to keep; a refusal is kept with what it
        // refused, its first fix too (not RTK fixed, the board silent: Sourcery on fork #651)
        if (n.First == null && n.Partial is not { Count: > 0 } && n.End != RollTurnEnd.Refused) return;
        // filed under the vehicle in use when it started, as the other calibration runs are (CalibrationLog.Add); the zero
        // itself is the app's (AppSettings, Connections), not a vehicle profile's
        var rec = new CalibrationRecord(CalibrationKinds.ImplementRollZero, outcome, say)
        {
            Vehicle = _turnVehicle ?? _configStore.ActiveVehicleProfileName ?? "",
        };
        void Way(string name, RollTurnWay? w)
        {
            if (w is not { } v) return;
            rec.Value(name + "RollDeg", v.RollDeg).Value(name + "SdDeg", v.SdDeg).Value(name + "Count", v.Count)
                .Value(name + "HeadingDeg", v.HeadingDeg);
            // one antenna: the IMU's own heading, and the drive the way's heading was taken from
            if (double.IsFinite(v.ImuHeadingDeg)) rec.Value(name + "ImuHeadingDeg", v.ImuHeadingDeg);
            if (v.ByDrive) rec.Value(name + "DriveM", v.ApproachM).Value(name + "DriveImuStrayDeg", v.ApproachTurnDeg);
        }
        Way("firstWay", n.First);
        Way("secondWay", n.Second);
        Way("partial", n.Partial);   // a way refused or stopped: what it had taken by then
        rec.Value("zeroDeg", n.ZeroDeg).Value("groundRollDeg", n.GroundDeg).Value("turnDeg", n.TurnDeg)
            .Value("apartAcrossM", n.ApartAcrossM).Value("apartAlongM", n.ApartAlongM)
            .Value("zeroBeforeDeg", before).Value("rollInvert", _turnInvert)
            .Value("antennaRightM", _turnAntennaRight).Value("antennaHeightM", _turnAntennaHeight)
            .Note(n.Why is { } why ? "Refused: " + why : "")
            .Note("Tool profile: " + (_turnTool ?? _configStore.ActiveToolProfileName ?? ""));
        lock (_turnRecordGate)
        {
            if (_turnRecordsClosed)
            {
                _logger.LogWarning("[ImplementGps] Roll zero by turning round: {End} not recorded, AgOpenWeb's stop closed the history while it was told", n.End);
                return;
            }
            _configStore.Calibrations.Add(rec);
        }
    }

    // a refusal in words (host text, English: Docs/TRANSLATIONS.md)
    private static string TurnWhy(RollTurnNews n, Func<double, int, string> f) => n.Why switch
    {
        RollTurnZero.NotRtk => "the implement's GPS is not RTK fixed",
        RollTurnZero.NoRoll => "the implement's GPS sends no roll",
        RollTurnZero.NoHeading => "the implement's GPS sends neither the antennas' heading ($PAOGI) nor an IMU heading ($PANDA): one of them checks the turn round",
        RollTurnZero.NoApproach => $"with one antenna, the last {f(RollTurnZero.ApproachM, 0)} m must be driven forwards onto the spot just before (RTK fixed, with the IMU's heading, within {RollTurnZero.ApproachMaxAgeMs / 60_000} minutes of the press)",
        RollTurnZero.NotStraight => $"with one antenna, the last {f(RollTurnZero.ApproachM, 0)} m onto the spot were not straight, or the implement turned after them (the IMU turned more than {f(RollTurnZero.MaxApproachTurnDeg, 0)}°)",
        RollTurnZero.Moved => "the implement moved",
        RollTurnZero.Silent => "the implement's GPS went silent",
        RollTurnZero.TooFew => $"too few positions (fewer than {RollTurnZero.MinFixes} in {RollTurnZero.MeasureMs / 1000} s)",
        RollTurnZero.Unsteady => $"the roll wandered too much (sd {f(n.Partial?.SdDeg ?? double.NaN, 2)}°, over {f(RollTurnZero.MaxSdDeg, 1)}°)",
        RollTurnZero.NotTurned => $"not turned round ({f(n.TurnDeg, 0)}° between the two ways, not 180 ± {f(RollTurnZero.TurnToleranceDeg, 0)})",
        RollTurnZero.NotSamePlace => $"not on the same spot ({f(n.ApartAcrossM, 2)} m across, {f(n.ApartAlongM, 2)} m along)",
        RollTurnZero.ZeroTooBig => $"the zero would be {f(n.ZeroDeg, 1)}°, over {f(RollTurnZero.MaxZeroDeg, 0)}°: check how the board is mounted",
        _ => n.Why ?? "",
    };

    /// <summary>The rows of the last <see cref="RecentSpan"/> as the day's file has them, under its header line, for a
    /// bug report (<c>implement_gps_log.csv</c>); null when none were made then (the setting off, nothing heard). A
    /// report carried the tractor's GPS log and not the implement's, so the drill's real place, its angle to the
    /// tractor and its WORK input had to be asked for as a file of their own (a tester's field day, 3 Dec 2026).
    /// On the host loop, where the bug report reads the app's state.</summary>
    /// <remarks>The rows this run of the app made, every one heard, a row the file did not take too (the disk full, the
    /// day's 512 MB reached): a report is about what the app saw. Not read from the file: the host loop never waits for
    /// the disk, and after a restart the day's file still has the rows before it (Sourcery on fork #476). Their age is
    /// by the monotonic clock (<see cref="ImplementGpsRecentRows"/>). The fixes heard since the last look are taken
    /// first, as a look takes them, so the report ends with the newest (Sourcery on fork #521); a fix heard in the last
    /// half second that still waits for its tractor fix (<see cref="ImplementGpsTracker.HoldMs"/>) has no row yet and
    /// is not in it.</remarks>
    public string? RecentCsv()
    {
        OwnerThread.Assert(_dispatcher, "The implement GPS's recent rows");
        Drain();
        return _recent.Csv(ImplementGpsLog.Header, Environment.TickCount64);
    }

    /// <summary>5 Hz, on the host loop: the listener opened or closed with the setting, fixes waited out, the rate,
    /// the view (also with the tractor's GPS silent). The timer's tick; public for tests.</summary>
    public void StatusTick()
    {
        OwnerThread.Assert(_dispatcher, "The implement GPS");
        SyncListener();
        if (_stopping) _statusTimer.Stop();   // the backend went: what was heard is written, nothing more to look at
        // the input not looked at as the work switch (the option or the listener off, Tool › Switches › Work switch off):
        // when it is again, it starts afresh, and a board not heard yet then is not told as one lost in work
        if (!OwnsWorkSwitch || !_configStore.Tool.IsWorkSwitchEnabled) _workWasInWork = false;
        ForgetShiftOfAnotherTool();
        RefreshSectionsView(Environment.TickCount64);
        var r = _receiver;
        if (r == null) return;
        Drain();
        long now = Environment.TickCount64;
        StopTurnIfItsSettingsChanged();   // with no fix coming (the board silent between the ways), the look sees it
        if (_turnZero.Look(now) is { } turnNews) TellTurnZero(turnNews);
        if (now - _rateFromMs >= 1000)
        {
            _rateHz = _rateCount * 1000.0 / (now - _rateFromMs);
            _rateCount = 0;
            _rateFromMs = now;
        }
        PublishView(now);
    }

    private void PublishView(long now)
    {
        var r = _receiver;
        if (r == null) { _view = ImplementGpsView.Off; return; }
        var c = _configStore.Connections;
        var fitting = FittingNow();
        bool heard = _lastFixMs != 0 && now - _lastFixMs < 2000;
        var s = _last;
        var fix = s?.Fix ?? default;
        var pose = s?.Pose;
        bool fresh = pose != null && now - _lastPoseMs < 2000;
        double antAcross = 0, antAlong = 0;
        if (s is { } sv && pose != null)
        {
            double de = sv.AntennaE - sv.Tractor.ModelWorkE, dn = sv.AntennaN - sv.Tractor.ModelWorkN, h = sv.Tractor.ModelHeadingRad;
            antAcross = de * Math.Cos(h) - dn * Math.Sin(h);
            antAlong = de * Math.Sin(h) + dn * Math.Cos(h);
        }
        string? why = !heard ? (_lastFixMs == 0 ? "nothing_yet" : "silent")
            : s == null ? "wait_tractor" : _why;
        var log = _log;
        string? error = r.Error ?? log?.Error;
        var tool = _configStore.Tool;
        var workInput = WorkInputNow(now);
        // the card's live checks: by the settings the run started with while it is under way, else those in force
        double turnRight = _turnZero.Step == RollTurnStep.Idle ? c.ImplementGpsAntennaRight : _turnAntennaRight;
        var checks = _turnZero.Checks(_liveFix, _liveFixMs != 0 && now - _liveFixMs < 2000, turnRight, out var live);
        _view = new ImplementGpsView(
            true, r.Error == null, error, r.Sender, r.LastType, heard, heard ? _rateHz : 0,
            fix.FixQuality, fix.Satellites, fix.Age, s?.Paired ?? false,
            s is { } t && t.Fix.TimeCentiseconds >= 0 && t.Tractor.TimeCentiseconds >= 0 ? t.TimeDiffCentiseconds / 100.0 : double.NaN,
            fix.Heading, fix.Roll, s?.RollUsed ?? double.NaN,
            fresh, pose?.AcrossM ?? 0, pose?.AlongM ?? 0, pose?.HeadingDiffDeg ?? 0, pose?.ReceiverHeadingDiffDeg ?? double.NaN,
            antAcross, antAlong, why, fresh ? _lastPoseMs : 0,
            r.Refused, log?.CurrentName, log?.Written ?? 0,
            c.ImplementGpsAntennaHeight, c.ImplementGpsAntennaRight, c.ImplementGpsRollInvert, c.ImplementGpsRollZero,
            fitting.BehindPin, fitting.Trailed,
            r.Lost + _tracker.Lost + (log?.Dropped ?? 0), r.Repeated, r.OtherSenderAt(now), r.FromOthers,
            workInput, ImplementWorkSwitch.Use(c.ImplementGpsWorkSwitch, tool.IsWorkSwitchEnabled, workInput, tool.IsWorkSwitchActiveLow),
            c.ImplementGpsSteer, _lineShift.ShiftM, _lineShift.WouldM, _lineShift.Measuring,
            _turnZero.Step, _turnZero.First?.RollDeg ?? double.NaN, _turnZero.SecondsLeft,
            checks, live?.OffRoundDeg ?? double.NaN, live?.AcrossM ?? double.NaN, live?.AlongM ?? double.NaN,
            c.ImplementGpsSections);
    }
}
