// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.GPS;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Storage;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Gps;

/// <summary>
/// Forwards or reverse at the start with one antenna (fork only; Fork Extras › <i>Forwards or reverse known at the
/// start</i>). With one antenna the heading comes from the way the antenna moves, so the first metres after a start
/// are taken as forwards (<see cref="GpsHeadingFusionService"/>, as AgOpenGPS): backed out of the shed first, the
/// tractor is drawn the wrong way round until the operator taps it. An IMU's heading can't be kept across a power-off
/// (a BNO085 and a TM171 start from a new zero). Three things put it right, none of them in the firmware:
/// <list type="bullet">
/// <item><b>The heading kept where the tractor was parked</b> (<see cref="ParkedHeading"/>, <c>ParkedHeading.json</c>
/// in the data folder): written once the tractor has stood for <see cref="StandMs"/> with a heading that is trusted,
/// deleted as soon as it leaves the spot, so a heading is never kept for another place. At a start (and after the
/// fixes stopped for <see cref="GapMs"/>: the key off with the tablet on) on that spot, it is the first heading.</item>
/// <item><b>The first bend</b> (<see cref="BendDirection"/>): the side the wheels are turned to and the way the tractor
/// turns agree going forwards and disagree in reverse. It checks only a heading not yet confirmed: one taken as
/// forwards at the first move or kept from a start before (and any heading again after the fixes stopped), never one
/// the operator set with Reset Direction, and never once 100 m at speed have said forwards.</item>
/// <item><b>Travel</b> (<see cref="ForwardTravel"/>): nobody backs up 100 m at over 7 km/h. Read as going forwards all
/// that way, a first move is trusted (and may be kept when the tractor is parked); read as reversing all that way, the
/// heading is turned round, however it was known.</item>
/// </list>
/// A heading is turned round only while AutoSteer is off: found with it on, it waits until it goes off.
/// Never while the antennas' heading is the heading (Dual GPS on and the receiver giving it: the antennas know), nor
/// with reverse detection off (there is no reverse to tell); with the simulator as the position source nothing is
/// kept or read (the file is the real tractor's), and the simulator switched on or off starts the heading again.
///
/// <para><b>With Dual GPS on</b> the heading is kept where the tractor is parked too (the antennas' own), and while
/// the receiver gives no antennas' heading (it finds its position before its heading at a start; the second
/// antenna's cable; trees) the tractor is a one-antenna one: standing where it was parked the heading kept is the
/// first heading, and a first move taken as forwards is checked by the first bend and by travel. With the antennas'
/// heading coming, nothing here acts: no offer is taken, nothing is checked and nothing is turned round.</para>
///
/// <para><b>Thread.</b> Its state belongs to the thread that runs the GPS cycle (the pipeline's worker, or the host
/// loop in the simulator's time-lapse: one cycle at a time): <see cref="Before"/> and <see cref="After"/> are called
/// by the cycle's pose step round the heading fusion and allocate nothing but on the rare fix that keeps, forgets or
/// tells something. <see cref="Start"/> reads the file on the thread that starts the backend and hands it over in one
/// reference; <see cref="Stop"/> may come from any thread. The file is written and deleted off the cycle's thread, one
/// change at a time and the last one asked winning (<see cref="Want"/>); <see cref="Notice"/> is raised on the host
/// loop.</para>
/// </summary>
public sealed class StartDirectionService
{
    /// <summary>The file in the data folder.</summary>
    public const string FileName = "ParkedHeading.json";
    /// <summary>The file's <c>format</c>.</summary>
    public const string Format = "agopenweb-parked-heading";
    /// <summary>The file's <c>version</c>; a later one is not read by this build.</summary>
    public const int Version = 1;

    /// <summary>Slower than this the tractor stands, km/h.</summary>
    public const double StandKmh = 0.5;
    /// <summary>Standing this long, the heading is kept, ms: well before a key is turned off.</summary>
    public const int StandMs = 2000;
    /// <summary>While it stands to be kept, the antenna stays within this of where it stopped, metres.</summary>
    public const double StandStillM = 0.10;
    /// <summary>No fix for this long is a receiver, a module or a tractor switched off and on, ms: standing on the
    /// spot kept, the heading is taken from there again (an IMU started again reads from a new zero).</summary>
    public const int GapMs = 2000;
    /// <summary>A wheel angle from the steer module older than this is none, ms.</summary>
    public const int WheelFreshMs = 1000;
    /// <summary>A file the disk refused to write or delete is tried again after this, ms.</summary>
    public const int RetryMs = 2000;

    private readonly ConfigurationStore _configStore;
    private readonly IGpsHeadingFusionService _fusion;
    private readonly IAutoSteerService? _autoSteer;
    private readonly IGpsSimulationService? _simulatorService;
    private readonly IUiDispatcher? _host;
    private readonly ILogger? _log;
    private readonly Func<long> _clockMs;
    private readonly Action<Action> _runIo;
    private readonly Action _applyWanted;

    /// <summary>The data folder the file is kept in.</summary>
    public string Folder { get; }
    private string FilePath => Path.Combine(Folder, FileName);

    /// <summary>What the operator is told (a toast), raised on the host loop.</summary>
    public event Action<string>? Notice;

    public StartDirectionService(ConfigurationStore configStore, IGpsHeadingFusionService fusion,
        IAutoSteerService? autoSteer = null, IGpsSimulationService? simulator = null, IUiDispatcher? host = null,
        ILoggerFactory? logs = null, string? folder = null, Func<long>? clockMs = null, Action<Action>? runIo = null)
    {
        _configStore = configStore;
        _fusion = fusion;
        _autoSteer = autoSteer;
        _simulatorService = simulator;
        _host = host;
        _log = logs?.CreateLogger("StartDirection");
        Folder = folder ?? AppDataRoot.Documents;
        _clockMs = clockMs ?? (static () => Environment.TickCount64);
        _runIo = runIo ?? (static work => Task.Run(work));
        _applyWanted = ApplyWanted;
    }

    // ── Start and stop (any thread) ─────────────────────────────────────────────────────────────────────────────
    private volatile bool _started;
    private volatile Loaded? _loaded; // what Start read, until the cycle takes it

    private sealed record Loaded(ParkedHeading? Parked);

    /// <summary>Read what was kept and start working. Before the GPS cycle starts, so its first fix finds it.</summary>
    public void Start()
    {
        if (_started) return;
        ParkedHeading? parked = null;
        try { parked = Read(FilePath, _log); }
        catch (Exception ex) { _log?.LogWarning(ex, "[Heading] The heading kept where the tractor was parked could not be read"); }
        if (parked is not null)
            _log?.LogInformation("[Heading] Kept from the last stop: {Heading:F1} deg at {Lat:F7}, {Lon:F7} (known by {By}, fix {Fix}, {When:u})",
                parked.HeadingDeg, parked.Latitude, parked.Longitude, parked.KnownBy, parked.FixQuality, parked.SavedUtc);
        lock (_wantLock) _stopped = false;
        _loaded = new Loaded(parked);
        _started = true;
    }

    /// <summary>Stop working; a change of the file still asked for is made before this returns.</summary>
    public void Stop()
    {
        _started = false;
        lock (_wantLock) _stopped = true;
        ApplyWanted();
    }

    // ── The GPS cycle's thread ──────────────────────────────────────────────────────────────────────────────────
    private readonly BendDirection _bend = new();
    private readonly ForwardTravel _readForwards = new(); // 100 m at speed read as going forwards
    private readonly ForwardTravel _readReverse = new();  // 100 m at speed read as reversing
    private ParkedHeading? _onFile;   // what the file holds, or will once the change asked for is made
    private bool _offerPending;       // the heading kept has yet to be offered at this start
    private bool _offerAgain;         // ... over a heading already learned (after a gap in the fixes)
    private bool _offered;            // offered to this fix
    private bool _keptToTell;         // the heading kept was taken: told as the tractor moves off
    private bool _off;                // switched off, and what that clears is cleared
    private bool _use;                // this fix is worked with
    private bool _sourceKnown, _simulator;
    private bool _hasRealFix;
    private long _lastRealMs, _nowMs;
    private double _latitude, _longitude, _speedKmh;
    private int _fixQuality;
    private bool _standing, _standSaved;
    private double _standLat, _standLon;
    private long _standMs;
    private bool _bendReverse;        // the reverse state the bend's count was made in
    private bool _bendOff;            // the wheel angle's sign is not believed any more this run
    private bool _bendAgain;          // the fixes stopped for a while: the next bend checks the heading, however known
    private bool _bendDoubted;        // Invert WAS changed since a bend said the way: not kept until it is shown again
    private bool _travelForwards;     // 100 m at speed read as forwards: no bend turns this heading round
    private bool _turnWaiting;        // the heading is the wrong way round, AutoSteer on: turned round when it goes off
    private HeadingKnownBy _turnWaitingBy;
    private long _steerTicks = long.MinValue, _steerSeenMs;
    private bool _invertWas, _invertWasSeen;

    /// <summary>Whether it works: the Fork Extra on and reverse detection on. With Dual GPS on too: what it does
    /// then is held to the fixes with no antennas' heading by the fusion (an offer is not taken at a fix that has it,
    /// nothing is turned round) and by <see cref="After"/> (a heading known by the antennas is not checked).</summary>
    private bool On => _configStore.ForkExtras.IsOn(ForkExtra.StartDirection) && _configStore.Connections.ReverseDetection;

    /// <summary>
    /// A fix, before the heading fusion looks at it: the receiver's own place (degrees), the speed (km/h, any sign),
    /// its fix quality and whether the simulator is the position source. Offers the heading kept where the tractor
    /// stands, if it stands there.
    /// </summary>
    public void Before(double latitude, double longitude, double speedKmh, int fixQuality, bool simulator)
    {
        _use = _offered = false;
        if (!_started) return;
        if (_loaded is { } loaded)
        {
            _loaded = null;
            _onFile = loaded.Parked;
            _offerPending = loaded.Parked is not null;
            _offerAgain = false;
        }
        if (!On)
        {
            if (!_off)
            {
                _off = true;
                ClearMotion();
                ClearStand();
                _offerPending = _keptToTell = false;
                Forget("switched off or reverse detection off");
            }
            return;
        }
        _off = false;
        if (fixQuality <= 0 || !double.IsFinite(latitude) || !double.IsFinite(longitude)) return;

        _use = true;
        _latitude = latitude; _longitude = longitude;
        _speedKmh = Math.Abs(speedKmh);
        _fixQuality = fixQuality;
        _nowMs = _clockMs();
        if (_refused && _nowMs - _triedMs >= RetryMs) QueueIo();

        // Another position source: what was learned was the other one's.
        if (_sourceKnown && simulator != _simulator)
        {
            _fusion.StartAgain();
            ClearMotion();
            ClearStand();
            _hasRealFix = _keptToTell = false;
            if (!simulator) { _offerPending = _onFile is not null; _offerAgain = false; }
        }
        _sourceKnown = true;
        _simulator = simulator;
        if (simulator) return; // the file is the real tractor's

        if (_hasRealFix && _nowMs - _lastRealMs > GapMs)
        {
            bool doubted = _bendDoubted;
            ClearMotion();
            ClearStand();
            _bendDoubted = doubted;
            _bendAgain = true; // an IMU started again meanwhile reads from a new zero
            _offerPending = _onFile is not null;
            _offerAgain = true;
        }
        _hasRealFix = true;
        _lastRealMs = _nowMs;

        if (_offerPending && _onFile is { } parked)
        {
            // Already moving: the first move decides, as without this. Standing elsewhere: it waits (a receiver just
            // switched on can be metres out for a while).
            if (_speedKmh >= GpsHeadingFusionService.StartSpeedKmh) _offerPending = false;
            else if (parked.IsOf(_configStore.ActiveVehicleProfileName)
                && parked.DistanceM(latitude, longitude) <= parked.SameSpotWithinM(fixQuality))
            {
                _fusion.OfferParkedHeading(parked.HeadingDeg, _offerAgain);
                _offered = true;
            }
        }
    }

    /// <summary>
    /// The same fix, after the heading fusion: the fused heading (degrees), the antenna's place in the local plane
    /// (metres) and whether AutoSteer is on. Gives the heading back, turned round when this fix showed it was the
    /// wrong way round (the fusion's reverse state is turned with it).
    /// </summary>
    public double After(double headingDeg, double easting, double northing, bool autoSteerEngaged)
    {
        if (!_use) return headingDeg;
        var by = _fusion.KnownBy;

        if (!_simulator)
        {
            if (_offered && _fusion.TookParkedHeading)
            {
                _offerPending = false;
                _log?.LogInformation("[Heading] Standing where the tractor was parked: heading {Heading:F1} deg taken from there{Again}",
                    headingDeg, _offerAgain ? " again, after the fixes stopped" : "");
                if (!_offerAgain) _keptToTell = true;
            }
            else if (_offerPending && by != HeadingKnownBy.None && (!_offerAgain || by == HeadingKnownBy.Dual))
                _offerPending = false; // a heading was learned another way first, or the antennas say it now

            // Told as the tractor moves off, not when the heading is taken: at the start of the app that is the first
            // fix, before any screen is connected, and a toast sent to no screen is lost. Not told once the heading is
            // known another way (Reset Direction tapped while it stood).
            if (_keptToTell && by != HeadingKnownBy.Parked) _keptToTell = false;
            if (_keptToTell && _speedKmh >= StandKmh)
            {
                _keptToTell = false;
                Tell("Heading kept from where the tractor was parked. Turned round since? Tap the tractor on the map (Reset Direction).");
            }

            if (_onFile is { } kept && !_offerPending)
            {
                if (by == HeadingKnownBy.None) Forget("the direction is being learned again");
                else if (!(kept.DistanceM(_latitude, _longitude) <= kept.SameSpotWithinM(_fixQuality))) Forget("the tractor left the spot");
            }
            Stand(by, headingDeg);
        }

        // Invert WAS changed: a bend read with the other sign said the opposite.
        bool invertWas = _configStore.AutoSteer.InvertWas;
        if (_invertWasSeen && invertWas != _invertWas)
        {
            _bend.Clear();
            _bendOff = false;
            if (_turnWaitingBy == HeadingKnownBy.Bend) _turnWaiting = false;
            if (by == HeadingKnownBy.Bend) _bendAgain = _bendDoubted = true; // what a bend said is checked by the next one
            if (_onFile is { KnownBy: HeadingKnownBy.Bend }) Forget("Invert WAS changed, and a bend had said the way");
        }
        _invertWas = invertWas; _invertWasSeen = true;

        if (by is HeadingKnownBy.None or HeadingKnownBy.Dual)
        {
            ClearMotion();
            return headingDeg;
        }
        bool reverse = _fusion.IsReverse;

        // Travel: 100 m at over 7 km/h is forwards.
        bool wrongWay = false;
        var wrongBy = HeadingKnownBy.Travel;
        if (_readForwards.Add(easting, northing, _speedKmh, !reverse))
        {
            _travelForwards = true;
            _bendAgain = _bendDoubted = false;
            if (by == HeadingKnownBy.FirstMove)
            {
                _fusion.ConfirmFirstMove();
                _log?.LogInformation("[Heading] The first move was forwards: {Distance:F0} m driven at over {Speed:F0} km/h",
                    ForwardTravel.DistanceM, ForwardTravel.MinSpeedKmh);
            }
            if (_turnWaiting && _turnWaitingBy != HeadingKnownBy.Bend)
            {
                // Read as reversing that far before, and as forwards since: the tractor did back up.
                _turnWaiting = false;
                _log?.LogWarning("[Heading] Read as reversing for {Distance:F0} m at speed before, and as forwards since: heading left as it is", ForwardTravel.DistanceM);
                Tell("Heading left as it is: the last 100 m driven at over 7 km/h say it is right.");
            }
            else if (_turnWaiting)
            {
                // A bend said the heading was the wrong way round, and the travel since says it is right.
                _turnWaiting = false;
                _bendOff = true;
                _log?.LogWarning("[Heading] A bend read the heading as the wrong way round, and {Distance:F0} m at speed say it is right: heading left as it is. Check Invert WAS",
                    ForwardTravel.DistanceM);
                Tell("Heading left as it is: 100 m driven at over 7 km/h say it is right. Check Invert WAS.");
            }
        }
        if (_readReverse.Add(easting, northing, _speedKmh, reverse))
        {
            wrongWay = true;
            if (by == HeadingKnownBy.Bend) _bendOff = true; // the bend said this way: its wheel angle is not believed
        }

        // The first bend: only a heading not yet confirmed.
        if (reverse != _bendReverse || _fusion.IsChangingDirection)
        {
            _bend.Clear();
            _bendReverse = reverse;
        }
        if (!wrongWay && !_bendOff && !_travelForwards && !_turnWaiting
            && (_bendAgain || by is HeadingKnownBy.FirstMove or HeadingKnownBy.Parked))
        {
            var way = _bend.Add(easting, northing, headingDeg * Math.PI / 180.0, WheelsDeg(), _speedKmh,
                _configStore.Vehicle.TurningWheelbase);
            if (way != BendDirection.Way.None)
            {
                if ((way == BendDirection.Way.Reverse) == reverse)
                {
                    _fusion.BendAgreed();
                    _bendAgain = _bendDoubted = false;
                    _log?.LogInformation("[Heading] The first bend agrees: the tractor is {Way}", reverse ? "reversing" : "going forwards");
                }
                else
                {
                    wrongWay = true;
                    wrongBy = HeadingKnownBy.Bend;
                }
            }
        }

        if (wrongWay && !_turnWaiting)
        {
            _turnWaiting = true;
            _turnWaitingBy = wrongBy;
            if (autoSteerEngaged)
            {
                _log?.LogWarning("[Heading] The heading is the wrong way round ({By}): it is turned round when AutoSteer goes off", wrongBy);
                Tell("The heading looks the wrong way round (forwards and reverse swapped). It is turned round when AutoSteer goes off.");
            }
        }
        if (_turnWaiting && !autoSteerEngaged)
        {
            _turnWaiting = false;
            if (_fusion.TurnRound(_turnWaitingBy))
            {
                ClearMotion();
                ClearStand(); // one kept while the turn round waited for AutoSteer was the wrong way: kept anew from here
                if (!_simulator) Forget("the heading was turned round"); // (the file is the real tractor's)
                _bendReverse = _fusion.IsReverse;
                headingDeg = ParkedHeading.Normalize(headingDeg + 180);
                bool nowReverse = _fusion.IsReverse;
                if (_turnWaitingBy == HeadingKnownBy.Bend)
                {
                    _log?.LogInformation("[Heading] Turned round by the first bend (the wheels and the turn say the tractor is {Way}): now {Heading:F1} deg",
                        nowReverse ? "reversing" : "going forwards", headingDeg);
                    Tell(nowReverse
                        ? "Heading turned round: the first bend showed the tractor is reversing."
                        : "Heading turned round: the first bend showed the tractor is going forwards.");
                }
                else
                {
                    _log?.LogInformation("[Heading] Turned round: {Distance:F0} m driven at over {Speed:F0} km/h read as reversing{Bend}: now {Heading:F1} deg",
                        ForwardTravel.DistanceM, ForwardTravel.MinSpeedKmh,
                        _bendOff ? " (a bend had said so: check Invert WAS)" : "", headingDeg);
                    Tell(_bendOff
                        ? "Heading turned round: 100 m driven at over 7 km/h read as reversing. A bend had said so: check Invert WAS."
                        : "Heading turned round: 100 m driven at over 7 km/h read as reversing.");
                }
            }
        }
        return headingDeg;
    }

    // Standing: the heading is kept once the tractor has stood still for a while with a heading that is trusted, once
    // a stand; a tractor that creeps on, or a receiver that wanders, further than the same spot keeps it anew.
    private void Stand(HeadingKnownBy by, double headingDeg)
    {
        if (!(_speedKmh < StandKmh))
        {
            _standing = false;
            return;
        }
        if (!_standing || (_standSaved && _onFile is null))
        {
            _standing = true;
            _standSaved = false;
            StandFromHere();
            return;
        }
        if (_standSaved) return;
        if (!(ParkedHeading.Metres(_standLat, _standLon, _latitude, _longitude) <= StandStillM))
        {
            StandFromHere();
            return;
        }
        if (_nowMs - _standMs < StandMs || !ParkedHeading.IsTrusted(by) || !double.IsFinite(headingDeg)) return;
        if (by == HeadingKnownBy.Bend && _bendDoubted) return;
        var parked = new ParkedHeading(_latitude, _longitude, ParkedHeading.Normalize(headingDeg), by, _fixQuality, DateTime.UtcNow)
            { Vehicle = _configStore.ActiveVehicleProfileName ?? "" };
        _onFile = parked;
        _standSaved = true;
        _offerPending = false;
        Want(parked);
        _log?.LogDebug("[Heading] Kept for the next start: {Heading:F1} deg at {Lat:F7}, {Lon:F7} (known by {By}, fix {Fix})",
            parked.HeadingDeg, parked.Latitude, parked.Longitude, by, _fixQuality);
    }

    private void StandFromHere()
    {
        _standLat = _latitude; _standLon = _longitude;
        _standMs = _nowMs;
    }

    // What was counted of the way the tractor moves, and a turn round still waiting for AutoSteer to go off.
    private void ClearMotion()
    {
        _bend.Clear();
        _readForwards.Clear();
        _readReverse.Clear();
        _turnWaiting = false;
        _travelForwards = false;
        _bendAgain = _bendDoubted = false;
    }

    private void ClearStand() => _standing = _standSaved = false;

    private void Forget(string why)
    {
        if (_onFile is null) return;
        _onFile = null;
        Want(null);
        _log?.LogDebug("[Heading] The heading kept where the tractor was parked is forgotten: {Why}", why);
    }

    // The wheels' angle now, degrees (+ right); no number when none is heard. With the simulator as the source it is
    // the simulator's: the steer module on the network then reads a parked tractor's.
    private double WheelsDeg()
    {
        if (_simulator) return _simulatorService?.WheelsDeg ?? double.NaN;
        if (_autoSteer is null) return double.NaN;
        var reading = _autoSteer.LastSteerReading;
        if (reading.ReceivedTicks == long.MinValue) return double.NaN;
        if (reading.ReceivedTicks != _steerTicks)
        {
            _steerTicks = reading.ReceivedTicks;
            _steerSeenMs = _nowMs;
        }
        return _nowMs - _steerSeenMs <= WheelFreshMs ? reading.Data.ActualSteerAngle : double.NaN;
    }

    private void Tell(string text)
    {
        if (Notice is null) return;
        if (_host is null) Raise(text);
        else _host.Post(() => Raise(text));
    }

    private void Raise(string text)
    {
        try { Notice?.Invoke(text); }
        catch (Exception ex) { _log?.LogWarning(ex, "[Heading] A listener of the notice failed"); }
    }

    // ── The file (off the cycle's thread) ───────────────────────────────────────────────────────────────────────
    private readonly object _wantLock = new();
    private readonly object _ioGate = new();
    private ParkedHeading? _wanted;
    private bool _hasWanted, _ioQueued, _stopped;
    private volatile bool _refused; // the disk refused the last try: tried again as the fixes come
    private long _triedMs;

    /// <summary>The file as it should be from now on (null: none), made so off this thread; the last one asked wins.</summary>
    private void Want(ParkedHeading? parked)
    {
        lock (_wantLock)
        {
            if (_stopped) return;
            _wanted = parked;
            _hasWanted = true;
        }
        QueueIo();
    }

    private void QueueIo()
    {
        _triedMs = _nowMs;
        lock (_wantLock)
        {
            if (!_hasWanted || _ioQueued || _stopped) return;
            _ioQueued = true;
        }
        try { _runIo(_applyWanted); }
        catch (Exception ex)
        {
            lock (_wantLock) _ioQueued = false;
            _log?.LogWarning(ex, "[Heading] The heading's file could not be queued for writing");
        }
    }

    private void ApplyWanted()
    {
        lock (_ioGate)
        {
            while (true)
            {
                ParkedHeading? parked;
                lock (_wantLock)
                {
                    if (!_hasWanted) { _ioQueued = false; return; }
                    parked = _wanted;
                    _wanted = null;
                    _hasWanted = false;
                }
                try
                {
                    if (parked is null) Delete(FilePath);
                    else Write(FilePath, parked);
                    _refused = false;
                }
                catch (Exception ex)
                {
                    if (!_refused) _log?.LogWarning(ex, "[Heading] The heading kept where the tractor is parked could not be {What} yet",
                        parked is null ? "deleted" : "written");
                    _refused = true;
                    // Tried again as the fixes come, and as the backend stops: left at that, the old one was offered at the next start
                    lock (_wantLock)
                    {
                        if (_hasWanted) continue; // a newer one
                        _wanted = parked;
                        _hasWanted = true;
                        _ioQueued = false;
                        return;
                    }
                }
            }
        }
    }

    private static void Delete(string path)
    {
        File.Delete(path);
        File.Delete(path + ".new");
    }

    /// <summary>Write the file whole or not at all: aside, flushed to the disk, then put in its place (a power cut
    /// leaves the file before or the new one, never half of one).</summary>
    internal static void Write(string path, ParkedHeading parked)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string aside = path + ".new";
        using (var stream = new FileStream(aside, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                json.WriteStartObject();
                json.WriteString("format", Format);
                json.WriteNumber("version", Version);
                json.WriteNumber("latitude", parked.Latitude);
                json.WriteNumber("longitude", parked.Longitude);
                json.WriteNumber("headingDeg", parked.HeadingDeg);
                json.WriteString("knownBy", parked.KnownBy.ToString());
                json.WriteNumber("fixQuality", parked.FixQuality);
                json.WriteString("vehicle", parked.Vehicle);
                json.WriteString("savedUtc", parked.SavedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
                json.WriteEndObject();
            }
            stream.Flush(true);
        }
        AtomicJsonFile.MoveIntoPlace(aside, path);
    }

    /// <summary>What the file holds, or null: no file, one that does not read (cut short, damaged, of a later
    /// version) or one whose heading is not worth using. Never throws for what the file holds.</summary>
    internal static ParkedHeading? Read(string path, ILogger? log = null)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String
                || format.GetString() != Format)
                return NotRead(log, "it is not a parked heading file");
            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out int v) || v != Version)
                return NotRead(log, "it is of another version than this build reads");
            if (!Number(root, "latitude", out double latitude) || !Number(root, "longitude", out double longitude)
                || !Number(root, "headingDeg", out double heading))
                return NotRead(log, "a number is missing");
            if (!root.TryGetProperty("knownBy", out var knownBy) || knownBy.ValueKind != JsonValueKind.String
                || !Enum.TryParse(knownBy.GetString(), out HeadingKnownBy by) || !Enum.IsDefined(by))
                return NotRead(log, "how the heading was known is missing");
            int fixQuality = root.TryGetProperty("fixQuality", out var fix) && fix.ValueKind == JsonValueKind.Number
                && fix.TryGetInt32(out int q) ? q : 0;
            DateTime saved = root.TryGetProperty("savedUtc", out var when) && when.ValueKind == JsonValueKind.String
                && DateTime.TryParse(when.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t)
                ? t : DateTime.MinValue;
            var parked = new ParkedHeading(latitude, longitude, ParkedHeading.Normalize(heading), by, fixQuality, saved)
            {
                Vehicle = root.TryGetProperty("vehicle", out var vehicle) && vehicle.ValueKind == JsonValueKind.String ? vehicle.GetString() ?? "" : "",
            };
            if (!parked.IsUsable) return NotRead(log, "its place or heading is none");
            if (!parked.Trusted) return NotRead(log, "its heading was only a first move taken as forwards");
            return parked;
        }
        catch (JsonException) { return NotRead(log, "it is cut short or damaged"); }
        catch (InvalidOperationException) { return NotRead(log, "a value in it is of another kind than expected"); }
        catch (FormatException) { return NotRead(log, "a value in it does not read"); }
        catch (IOException ex) { return NotRead(log, "the disk refused it (" + ex.GetType().Name + ")"); }
        catch (UnauthorizedAccessException) { return NotRead(log, "no permission to read it"); }
    }

    private static bool Number(JsonElement root, string name, out double value)
    {
        value = double.NaN;
        return root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out value)
            && double.IsFinite(value);
    }

    private static ParkedHeading? NotRead(ILogger? log, string why)
    {
        log?.LogWarning("[Heading] {File} is not used: {Why}", FileName, why);
        return null;
    }
}
