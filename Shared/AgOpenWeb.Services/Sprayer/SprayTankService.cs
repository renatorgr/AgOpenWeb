// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Sprayer;
using AgOpenWeb.Models.State;
using AgOpenWeb.Models.Timing;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Storage;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Sprayer;

/// <summary>
/// The sprayer's tank (fork only): what is left in it, how much ground that sprays, and where spraying stopped before a
/// refill. The operator gives the tank's size once (saved with the tool profile, <see cref="ToolConfig.TankLitres"/>; 0
/// follows none) and says each time it is filled (<see cref="Fill"/>: full, or the litres in it). From there it goes down
/// by what the sprayer's module counts (<see cref="SprayerStatus.TotalLitres"/>), or, where nothing is counted, by the
/// ground the sections on cover times the L/ha planned (<see cref="SprayTankState.Step"/>, told as an estimate). The
/// operator is told once a tank when it won't do the next pass, when it won't do this one (both by what the last whole
/// pass took), when little is left and when it is empty by the count. Filled again, the last place sprayed is kept as a
/// mark until it is sprayed on from there (within <see cref="ResumedWithinM"/>).
///
/// <para>Each tool profile has its own tank (<c>SprayTank.json</c> in the data folder, by the profile's name), so the
/// drill's day between two sprayings changes nothing. A telling only: the sections and the module are not touched.</para>
///
/// <para>Thread: the host loop owns the state: <see cref="Tick"/> on its own timer and the commands, checked with
/// <see cref="OwnerThread"/>. <see cref="Snapshot"/> (one object replaced whole, volatile) is what the web server's
/// threads read; the file is written by one task after another, never on the host loop.</para>
/// </summary>
public sealed class SprayTankService
{
    /// <summary>The time between two looks, ms.</summary>
    public const int TickMs = 250;

    /// <summary>The file the tanks are kept in, in the data folder.</summary>
    public const string FileName = "SprayTank.json";

    /// <summary>The file's format.</summary>
    public const string Format = "agopenweb-spray-tank";

    /// <summary>Spraying is taken up again where it stopped when a section is on within this of the mark, m.</summary>
    public const double ResumedWithinM = 5;

    /// <summary>Little left: this share of the tank.</summary>
    public const double LowShare = 0.10;

    /// <summary>A flow under this share of the usual one is no spraying (the tank ran dry): the place is not kept.</summary>
    public const double DryShare = 0.25;

    private const double MovingMps = 0.3;      // standing with a section on sprays no ground
    private const double MaxGapSeconds = 5;    // the host held up, a tablet asleep: no ground for it
    private const long SaveEveryMs = 10_000;

    private readonly ISprayerService _sprayer;
    private readonly ISectionControlService _sections;
    private readonly IToolPositionService _tool;
    private readonly ConfigurationStore _config;
    private readonly IConfigurationService _configService;
    private readonly FieldState _field;
    private readonly VehicleState _vehicle;
    private readonly GuidanceState _guidance;
    private readonly IUiDispatcher _dispatcher;
    private readonly IUiTimerFactory _timers;
    private readonly ILogger<SprayTankService> _logger;
    private readonly string _path;

    private readonly Dictionary<string, SprayTankState> _tanks = new(StringComparer.Ordinal);
    private IUiTimer? _timer;
    private bool _stopped;
    private long _lastMotion, _lastReal;
    private bool _looked;
    private bool _dirty;
    private long _savedAt = long.MinValue;
    private Task _writing = Task.CompletedTask;
    private double _usualFlow = double.NaN;    // L/min with a section open, averaged

    // The passes of the tank in use: what the last whole one took, and what was told of this tank.
    private string? _passTool;
    private (string? Track, int Pass, bool SameWay) _pass;
    private bool _passWhole;                   // the pass under way was begun with this tank and this track
    private double _usedAtPass, _lastPassL = double.NaN;
    private bool _toldNext, _toldThis, _toldLow, _toldEmpty;

    private volatile SprayTankSnapshot _snapshot = new(0, "{}");

    public SprayTankService(ISprayerService sprayer, ISectionControlService sections, IToolPositionService tool,
        ConfigurationStore config, IConfigurationService configService, FieldState field, VehicleState vehicle,
        GuidanceState guidance, IUiDispatcher dispatcher, IUiTimerFactory timers, ILogger<SprayTankService> logger,
        string? dataFolder = null)
    {
        _sprayer = sprayer;
        _sections = sections;
        _tool = tool;
        _config = config;
        _configService = configService;
        _field = field;
        _vehicle = vehicle;
        _guidance = guidance;
        _dispatcher = dispatcher;
        _timers = timers;
        _logger = logger;
        _path = Path.Combine(dataFolder ?? AppDataRoot.Documents, FileName);
    }

    /// <summary>The operator is told something of the tank, once.</summary>
    public event Action<string>? Notice;

    /// <summary>The tank as the page shows it: its JSON and a number that changes with it.</summary>
    public SprayTankSnapshot Snapshot => _snapshot;

    /// <summary>The time now, ms (a test moves it on).</summary>
    internal Func<long> NowMs { get; set; } = () => Environment.TickCount64;

    /// <summary>The motion clock's now, ms: ten seconds a second in the simulator's time-lapse.</summary>
    internal Func<long> MotionMs { get; set; } = () => (long)(MotionClock.GetTimestamp() * 1000.0 / Clock.Current.Frequency);

    /// <summary>The state of the tool profile in use's tank; null when it was never filled.</summary>
    internal SprayTankState? State => _tanks.GetValueOrDefault(Tool);

    private string Tool => _config.ActiveToolProfileName ?? "";

    /// <summary>Reads the tanks kept and starts looking.</summary>
    public void Start()
    {
        OwnerThread.Assert(_dispatcher, "The sprayer's tank");
        if (_timer != null || _stopped) return;
        Load();
        _timer = _timers.Create();
        _timer.Interval = TimeSpan.FromMilliseconds(TickMs);
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Publish();
    }

    /// <summary>Stops looking; the tanks are on the disk when it returns (2 s at most).</summary>
    public void Stop()
    {
        _stopped = true;
        _timer?.Stop();
        if (_dirty) Save();
        try { _writing.Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { } // said by the write itself
    }

    /// <summary>The tank filled: to its size, or to the litres given (what is in it now, typed). Returns what to tell the
    /// operator.</summary>
    public string Fill(double? litres)
    {
        OwnerThread.Assert(_dispatcher, "The sprayer's tank");
        double size = _config.Tool.TankLitres;
        if (!(size > 0)) return "Give the tank's size first";
        double to = litres ?? size;
        if (!double.IsFinite(to) || to < 0 || to > size)
            return FormattableString.Invariant($"The tank holds {size:0} L: give a number from 0 to {size:0}");
        var before = State;
        var status = _sprayer.Status;
        var tank = SprayTankState.Filled(before, to, Heard(status) ? status!.Value.TotalLitres : null, DateTime.Now);
        _tanks[Tool] = tank;
        ForgetPasses();
        _logger.LogInformation("[Tank] {Tool}: {To:F0} L in the tank now (before: {Used:F0} L used, {Measured:F0} L counted by the module)",
            Tool, to, before?.UsedL ?? 0, before?.MeasuredL ?? 0);
        Save();
        Publish();
        return FormattableString.Invariant($"Tank: {to:0} L now");
    }

    /// <summary>The tank's size, the litres the pump can't reach and the L/ha planned, saved with the tool profile. Returns
    /// what to tell the operator.</summary>
    public string Setup(double size, double unusable, double plannedLha)
    {
        OwnerThread.Assert(_dispatcher, "The sprayer's tank");
        if (!Within(size, SprayTankState.MaxTankL) || !Within(plannedLha, SprayTankState.MaxRateLha) || !Within(unusable, SprayTankState.MaxTankL))
            return "The tank's settings were not changed: a number is out of range";
        if (size > 0 && unusable >= size) return "The litres the pump can't reach must be less than the tank's size";
        _config.Tool.TankLitres = size;
        _config.Tool.TankUnusableLitres = unusable;
        _config.Tool.TankPlannedLha = plannedLha;
        Publish();
        try
        {
            _configService.SaveProfiles(_config.ActiveVehicleProfileName, _config.ActiveToolProfileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "[Tank] The tool profile was not saved");
            return "The tank's settings are in use but the tool profile could not be saved";
        }
        return size > 0 ? FormattableString.Invariant($"Tank of {size:0} L saved with {Tool}") : "No tank followed with " + Tool;
    }

    private static bool Within(double v, double max) => double.IsFinite(v) && v >= 0 && v <= max;

    /// <summary>The mark where spraying stopped taken off the map.</summary>
    public void ForgetStopped()
    {
        OwnerThread.Assert(_dispatcher, "The sprayer's tank");
        if (State is not { Stopped: not null } tank) return;
        _tanks[Tool] = tank with { Stopped = null };
        _dirty = true;
        Publish();
    }

    /// <summary>One look: what went out since the last, and what the operator is told of it.</summary>
    public void Tick()
    {
        OwnerThread.Assert(_dispatcher, "The sprayer's tank");
        if (_stopped) return;
        long motion = MotionMs(), real = NowMs();
        double dt = _looked && (real - _lastReal) / 1000.0 <= MaxGapSeconds ? Math.Max(0, (motion - _lastMotion) / 1000.0) : 0;
        _lastMotion = motion; _lastReal = real; _looked = true;

        if (_config.Tool.TankLitres > 0 && State is { } tank)
        {
            var status = _sprayer.Status;
            bool heard = Heard(status);
            double speed = Math.Abs(_vehicle.Speed), width = WidthOn();
            bool spraying = width > 0 && speed >= MovingMps && double.IsFinite(speed);
            var next = tank.Step(heard ? status!.Value.TotalLitres : null, spraying ? width * speed * dt : 0, PlannedLha(status, heard));
            if (spraying && !Dry(next, status, heard)) next = Sprayed(next);
            if (next != tank)
            {
                _tanks[Tool] = next;
                _dirty = true;
                Passes(next);
                Tell(next, status, heard);
            }
        }
        if (_dirty && real - _savedAt >= SaveEveryMs) Save();
        Publish();
    }

    private static bool Heard(SprayerStatus? s) => s is { } x && (x.Alarms & SprayerAlarms.NoData) == 0;

    private static double TargetOf(SprayerStatus? s, bool heard) => heard ? s!.Value.TargetLha : double.NaN;

    // The rate the ground is counted at when the module counts nothing: the one planned, else the module's target.
    private double PlannedLha(SprayerStatus? s, bool heard) =>
        _config.Tool.TankPlannedLha > 0 ? _config.Tool.TankPlannedLha : TargetOf(s, heard);

    // The width of the sections on, m: what the coverage map paints.
    private double WidthOn()
    {
        var states = _sections.SectionStates;
        int n = Math.Min(_sections.NumSections, states?.Count ?? 0);
        double width = 0;
        for (int i = 0; i < n; i++)
            if (states![i].IsOn) width += Math.Max(0, states[i].Width);
        return width;
    }

    // Sections on with hardly any flow, on a module that counts it: the tank ran dry some way back.
    private bool Dry(SprayTankState t, SprayerStatus? s, bool heard)
    {
        if (!t.Metered || !heard) return false;
        double flow = s!.Value.FlowLpm;
        if (double.IsFinite(_usualFlow) && flow < _usualFlow * DryShare) return true;
        if (flow > 0) _usualFlow = double.IsFinite(_usualFlow) ? _usualFlow + 0.02 * (flow - _usualFlow) : flow;
        return !(flow > 0);
    }

    // The place sprayed now, the last one of the tank so far; near the mark of the last stop, the work goes on from there.
    private SprayTankState Sprayed(SprayTankState t)
    {
        var pose = _tool.Pose;
        if (_field.ActiveField?.Name is not { Length: > 0 } field || !pose.HasPosition) return t;
        var here = new SprayTankMark(field, pose.Position.Easting, pose.Position.Northing);
        bool resumed = t.Stopped is { } m && m.Field == field
            && Math.Pow(m.Easting - here.Easting, 2) + Math.Pow(m.Northing - here.Northing, 2) <= ResumedWithinM * ResumedWithinM;
        return t with { LastSprayed = here, Stopped = resumed ? null : t.Stopped };
    }

    private void ForgetPasses()
    {
        _passTool = null;
        _lastPassL = double.NaN;
        _toldNext = _toldThis = _toldLow = _toldEmpty = false;
        _usualFlow = double.NaN;
    }

    // What the last whole pass took: from the change onto it to the change off it.
    private void Passes(SprayTankState t)
    {
        var pass = (_guidance.ActiveTrack?.Name, _guidance.HowManyPathsAway, _guidance.IsHeadingSameWay);
        if (_passTool != Tool)
        {
            _passTool = Tool;
            _pass = pass;
            _passWhole = false;
            _usedAtPass = t.UsedL;
            return;
        }
        if (pass == _pass) return;
        bool sameTrack = pass.Name == _pass.Track && pass.Name != null;
        double took = t.UsedL - _usedAtPass;
        // A pass with nothing sprayed (driven over, the arrows pressed) says nothing of the next one.
        if (sameTrack && _passWhole && took >= 1) _lastPassL = took;
        _passWhole = sameTrack;
        _pass = pass;
        _usedAtPass = t.UsedL;
        if (!double.IsFinite(_lastPassL)) return;
        double left = t.LeftL(_config.Tool.TankUnusableLitres);
        if (left <= 0) return;
        if (left < _lastPassL && !_toldThis)
        {
            _toldThis = _toldNext = _toldLow = true;
            Say(FormattableString.Invariant($"Tank: about {left:0} L left and the last pass took {_lastPassL:0} L: it runs out on this pass"));
        }
        else if (left < 2 * _lastPassL && !_toldNext)
        {
            _toldNext = _toldLow = true;
            Say(FormattableString.Invariant($"Tank: enough for this pass, not for the next one (about {left:0} L left, the last pass took {_lastPassL:0} L)"));
        }
    }

    private void Tell(SprayTankState t, SprayerStatus? status, bool heard)
    {
        double left = t.LeftL(_config.Tool.TankUnusableLitres);
        if (left <= 0)
        {
            if (_toldEmpty) return;
            _toldEmpty = _toldLow = _toldThis = _toldNext = true;
            Say("Tank: empty by the count");
            return;
        }
        if (_toldLow || t.UsedL <= 0 || left > _config.Tool.TankLitres * LowShare) return;
        _toldLow = true;
        double rate = t.RateLha(TargetOf(status, heard), _config.Tool.TankPlannedLha);
        Say(double.IsFinite(rate) && rate > 0
            ? FormattableString.Invariant($"Tank: about {left:0} L left, {left / rate:0.0} ha")
            : FormattableString.Invariant($"Tank: about {left:0} L left"));
    }

    private void Say(string text)
    {
        _logger.LogInformation("[Tank] {Text}", text);
        Notice?.Invoke(text);
    }

    // The page's view: made again only when a number it shows changes.
    private void Publish()
    {
        var tool = _config.Tool;
        var t = tool.TankLitres > 0 ? State : null;
        var status = _sprayer.Status;
        bool heard = Heard(status);
        double left = t?.LeftL(tool.TankUnusableLitres) ?? double.NaN;
        double rate = t?.RateLha(TargetOf(status, heard), PlannedLha(status, heard)) ?? double.NaN;
        string? field = _field.ActiveField?.Name;
        var mark = t?.Stopped is { } m && m.Field == field ? m : null;
        double? N(double v, int d) => double.IsFinite(v) ? Math.Round(v, d) : null;
        string json = JsonSerializer.Serialize(new
        {
            tool = Tool,
            sizeL = tool.TankLitres,
            unusableL = tool.TankUnusableLitres,
            plannedLha = tool.TankPlannedLha,
            filled = t != null,
            startL = N(t?.StartL ?? double.NaN, 0),
            leftL = N(left, 0),
            leftHa = N(rate > 0 ? left / rate : double.NaN, 2),
            rateLha = N(rate, 0),
            // How it is counted: by the module, by the ground, or not at all (nothing planned, no module).
            by = t == null ? "" : t.Metered && heard ? "module" : PlannedLha(status, heard) > 0 ? "ground" : "none",
            stopped = mark != null ? new[] { Math.Round(mark.Easting, 2), Math.Round(mark.Northing, 2) } : null,
        });
        if (json != _snapshot.Json) _snapshot = new SprayTankSnapshot(_snapshot.Version + 1, json);
    }

    private static readonly JsonSerializerOptions FileJson = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private sealed record TankFile(string Format, int Version, Dictionary<string, SprayTankState> Tanks);

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var file = JsonSerializer.Deserialize<TankFile>(File.ReadAllText(_path), FileJson);
            if (file is not { Format: Format, Version: 1, Tanks: not null })
            {
                _logger.LogWarning("[Tank] {File} is not one this version reads: the tanks start empty", FileName);
                return;
            }
            foreach (var (tool, t) in file.Tanks.Where(x => x.Value != null && Good(x.Value))) _tanks[tool] = t;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            _logger.LogWarning(ex, "[Tank] {File} not read: the tanks start empty", FileName);
        }
    }

    // A file edited by hand can hold anything.
    private static bool Good(SprayTankState t) =>
        Within(t.StartL, SprayTankState.MaxTankL) && new[] { t.MeasuredL, t.EstimatedL, t.PendingL, t.SprayedSqM, t.ModuleTotalL ?? 0 }
            .All(v => double.IsFinite(v) && v >= 0);

    private void Save()
    {
        _dirty = false;
        _savedAt = NowMs();
        string text = JsonSerializer.Serialize(new TankFile(Format, 1, new Dictionary<string, SprayTankState>(_tanks)), FileJson);
        _writing = _writing.ContinueWith(_ =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                string aside = _path + ".new";
                File.WriteAllText(aside, text);
                AtomicJsonFile.MoveIntoPlace(aside, _path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "[Tank] {File} not written", FileName);
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }
}

/// <summary>The tank as the page shows it (<see cref="SprayTankService.Snapshot"/>): JSON, and a number that changes with it.</summary>
public sealed record SprayTankSnapshot(long Version, string Json);
