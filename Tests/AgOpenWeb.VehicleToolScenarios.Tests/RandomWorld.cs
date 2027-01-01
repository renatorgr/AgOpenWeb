// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using AgOpenWeb.Models;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace AgOpenWeb.VehicleToolScenarios.Tests;

/// <summary>Numbers drawn from a seed: the same on every .NET version and computer, so a round can be played again.</summary>
internal sealed class SeededDraw
{
    private ulong _s;
    public SeededDraw(ulong seed) => _s = seed;

    private ulong NextRaw()                         // splitmix64
    {
        _s += 0x9E3779B97F4A7C15UL;
        ulong z = _s;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>A whole number from <paramref name="from"/> to <paramref name="to"/>, both included.</summary>
    public int Int(int from, int to) => from + (int)(NextRaw() % (ulong)(to - from + 1));
    public double Real(double from, double to) => from + (to - from) * (NextRaw() % 100001) / 100000.0;
    public bool Coin() => Int(0, 1) == 1;
    public T Of<T>(params T[] items) => items[Int(0, items.Length - 1)];
}

/// <summary>
/// The whole app with a tractor behind it, in real time at 10 Hz: the receiver's sentences, a steer module that answers
/// PGN 254 with PGN 253 and turns the wheels only while it is asked to (as the AiO board: 2.5 s without a packet and it lets
/// go), the driver who steers back to the line while nothing else does. What fails is a flag here; what must always hold is
/// looked at every tick (<see cref="Check"/>).
/// </summary>
internal sealed class RandomWorld : IAsyncDisposable
{
    public const int TickMs = 100;
    private const double ModuleWatchdogS = 2.5;
    private static readonly (double Lat, double Lon) Origin = (41.5012, -5.4987);   // made-up place

    public VehicleToolRig Rig { get; private set; } = null!;
    public TruthMachine Truth { get; }
    public LocalPlane Plane { get; private set; } = null!;
    public string DataRoot { get; private set; }
    public double TargetE;                          // where the implement's middle belongs on the pass

    // what fails, counted: a failure that comes twice lasts until the last one ends
    public int ReceiverSilent, NoSatellites, ModuleSilent, MachineSilent, HandOnWheel, FixesHeld, RtkLost;
    public int Isobus;                              // an ISOBUS implement's task controller is on the network
    public bool? IsobusSays;                        // what it reports: every section open or closed; null: what it was told
    public double JumpE;                            // the receiver's position is this far off
    public int FixQuality = 4;
    public double HandDeg;
    public bool? SteerSwitch;                       // the steer switch on the module, put on or off (null: none there)

    // what the operator last did
    public double PressedAt = -100;                 // the AutoSteer button, or anything that may engage it
    public double OffAskedAt = -100;                // what may take AutoSteer off without a word: pressed off, a field closed
    public double SectionsByHandAt = -100;          // a section opened (or closed) by hand
    public double ControlGoneAt = double.NaN;       // the screen in control is gone since then
    public double RestartedAt = double.NaN;
    public bool FieldOpen = true;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    public double Now => _clock.Elapsed.TotalSeconds;
    private long _tick;
    private readonly Queue<string> _held = new();

    public readonly List<string> Said = new();      // what the operator was told, with its time
    public readonly Dictionary<string, string> Broken = new();      // the rule and where it first broke
    public readonly List<string> Trace = new();

    private double _lastValidFix, _last254At = -100, _machineAt, _isobusAt, _isobusWas = -100, _paintedThen = double.NaN;
    private int _count254;
    private bool _wasOn;
    private bool? _switchHeard;
    private double _wentOffAt = double.NaN;
    private double _steerBlindSince = double.NaN, _sectionsBlindSince = double.NaN, _sectionsNoOneSince = double.NaN, _closedSince = double.NaN;

    public RandomWorld(string dataRoot, TruthMachine truth) { DataRoot = dataRoot; Truth = truth; }

    public async Task StartAsync(IEnumerable<string> settings)
    {
        Rig = await VehicleToolRig.StartAsync(DataRoot);
        for (int i = 0; i < 20; i++)
        {
            Rig.SendSentence(VehicleToolRig.Sentence(Truth.Sys.Dual, Truth.Sys.HasImu, Origin.Lat + i * 1e-6, Origin.Lon, 0, 0, 3.6));
            await Task.Delay(20);
        }
        await Rig.SendAsync("field.new", "Random");
        if (!await Rig.WaitUntilAsync(() => Rig.Vm.IsFieldOpen && !Rig.State.UI.IsBusy)) throw new InvalidOperationException("the field did not open");
        Plane = await Rig.ReadAsync(() => Rig.State.Field.LocalPlane) ?? throw new InvalidOperationException("no plane");
        foreach (var kv in settings) await Rig.SendAsync("config.set", kv);
        await Rig.SendAsync("profile.save");
        await LineAsync(0);
        await LineAsync(60);
        await Rig.SendAsync("track.activate", "0");
        await Rig.SendAsync("field.startJob", "Random\tSpraying\tRandom job\tSpraying Random");
        TargetE = Truth.T.Width / 2;                // the first pass right of the line, its edge on it
        Truth.Place(TargetE - Truth.T.Offset, -90, 0);
        Rig.TakeEvents();
    }

    /// <summary>A command as a browser sends it, nothing waited for: the next one may come while the app is still at work.</summary>
    public void Command(string cmd, string arg = "")
    {
        if (cmd is "section.manual" or "section.toggle" or "section.toggleZone") SectionsByHandAt = Now;
        try { Rig.Server.CommandHandler!(cmd, arg); }
        catch (Exception ex) { Break("exception", F($"{Now:0.0} s: {cmd}|{arg}: {ex}")); }
    }

    private async Task LineAsync(double e)
    {
        var a = Wgs(e, -100);
        var b = Wgs(e, 400);
        await Rig.SendAsync("track.latLonAB", F($"{a.Latitude:F9},{a.Longitude:F9},{b.Latitude:F9},{b.Longitude:F9}"));
    }

    public Wgs84 Wgs(double e, double n) => Plane.ConvertGeoCoordToWgs84(new GeoCoord(n, e));
    public static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
    public bool AutoSteerOn => Rig.Vm.IsAutoSteerEngaged;
    public string Last = "";                        // the last thing pressed (any-button rounds)
    public void Break(string rule, string where) { if (!Broken.ContainsKey(rule)) Broken[rule] = Last.Length > 0 ? where + "  (" + Last + ")" : where; }

    public async Task RunAsync(double seconds)
    {
        for (double until = Now + seconds; Now < until;) await TickAsync();
    }

    public async Task TickAsync()
    {
        _tick++;
        double wait = _tick * TickMs / 1000.0 - Now;
        if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait));
        else if (wait < -1) _tick = (long)(Now * 1000 / TickMs);        // (a command that took its time: no fixes made up for it)

        // the steer module
        int n = Rig.Pgns.Count(254);
        if (n != _count254) { _count254 = n; _last254At = Now; }
        var p = Rig.Pgns.Last(254);
        bool asked = p is { Length: >= 10 } && (p[7] & 1) != 0 && Now - _last254At < ModuleWatchdogS;
        double angle = p is { Length: >= 10 } ? (short)(p[8] | p[9] << 8) * 0.01 : 0;
        bool steers = asked && ModuleSilent == 0 && HandOnWheel == 0;
        Truth.Advance(TickMs / 1000.0, steers ? angle : HandOnWheel > 0 ? HandDeg : ByHand());

        // the receiver
        string? sentence = null;
        if (ReceiverSilent == 0)
        {
            var (ae, an) = Truth.Antenna;
            var w = Wgs(ae + JumpE, an);
            double roll = Truth.RollDeg, heading = Truth.Heading * 180 / Math.PI;
            sentence = VehicleToolRig.Sentence(Truth.Sys.Dual, Truth.Sys.HasImu, w.Latitude, w.Longitude, heading, roll, Truth.SpeedKmh, FixQuality);
            if (NoSatellites > 0) sentence = NoPosition(sentence);
            if (FixesHeld > 0) { _held.Enqueue(sentence); sentence = null; }
        }
        while (FixesHeld == 0 && _held.TryDequeue(out var late)) Send(late);
        if (sentence != null) Send(sentence);

        if (ModuleSilent == 0)
        {
            // (moved while nobody heard the module: the app sees it now)
            if (SteerSwitch != _switchHeard) PressedAt = OffAskedAt = Now;
            _switchHeard = SteerSwitch;
            FromModule(Pgn253(Truth.Steer, SteerSwitch == false ? (byte)2 : (byte)0));
        }
        if (MachineSilent == 0) { _machineAt = Now; if (_tick % 2 == 0) FromModule(Pgn(0x7B, 237, 0, 0, 0, 0, 0, 0, 0, 0)); }
        if (Isobus > 0) FromModule(TaskController());
        await Check(p, asked);
    }

    /// <summary>PGN 240 as AOG-TaskController sends it, 10 Hz: its section control on, its implement's sections, each open or not.</summary>
    private byte[] TaskController()
    {
        int n = Math.Clamp(Rig.Store.NumSections, 1, 16);
        var told = Rig.Pgns.Last(229);
        int states = IsobusSays is bool all ? all ? 0xFFFF : 0 : told is { Length: >= 8 } ? told[5] | told[6] << 8 : 0;
        states &= (1 << n) - 1;
        return n > 8 ? Pgn(0x80, 240, 1, (byte)n, (byte)states, (byte)(states >> 8)) : Pgn(0x80, 240, 1, (byte)n, (byte)states);
    }

    /// <summary>A datagram of a module, as it sends it: to port 9999, and nobody waits for it.</summary>
    public void FromModule(byte[] datagram) => _udp.Send(datagram, datagram.Length, _port);
    private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    private static readonly IPEndPoint _port = new(IPAddress.Loopback, UdpCommunicationService.ModulePort);

    private void Send(string sentence)
    {
        Rig.SendSentence(sentence);
        if (!sentence.Contains(",,,,", StringComparison.Ordinal)) _lastValidFix = Now;
    }

    /// <summary>The sentence of a receiver that sees no satellites: quality 0, latitude and longitude empty.</summary>
    private static string NoPosition(string sentence)
    {
        var f = sentence[1..sentence.IndexOf('*')].Split(',');
        f[2] = f[3] = f[4] = f[5] = "";
        f[6] = "0";
        string body = string.Join(",", f);
        byte cs = 0;
        foreach (char c in body) cs ^= (byte)c;
        return "$" + body + "*" + cs.ToString("X2", CultureInfo.InvariantCulture) + "\r\n";
    }

    private static byte[] Pgn253(double wheelDeg, byte switches)
    {
        short a = (short)Math.Round(wheelDeg * 100);
        return Pgn(0x7E, 253, (byte)(a & 0xFF), (byte)((a >> 8) & 0xFF), 0x0F, 0x27, 0xB8, 0x22, switches, 0);
    }

    private static byte[] Pgn(byte from, byte pgn, params byte[] data)
    {
        var m = new byte[data.Length + 6];
        m[0] = 0x80; m[1] = 0x81; m[2] = from; m[3] = pgn; m[4] = (byte)data.Length;
        data.CopyTo(m, 5);
        int sum = 0;
        for (int i = 2; i < m.Length - 1; i++) sum += m[i];
        m[^1] = (byte)sum;
        return m;
    }

    /// <summary>The driver, back to the pass and along it.</summary>
    private double ByHand()
    {
        double off = Truth.E + Truth.T.Offset - TargetE, h = Math.IEEERemainder(Truth.Heading, 2 * Math.PI) * 180 / Math.PI;
        return Math.Clamp(-off * 6 - h * 1.2, -25, 25);
    }

    // ------------------------------------------------------------------ what must always hold

    /// <summary>What the app told and what went wrong in it since the last look.</summary>
    private void Note()
    {
        foreach (var e in Rig.TakeEvents())
        {
            if (e.Kind == RigEventKind.Failure) Said.Add(F($"{Now:0.0} s {e.Text}"));
            // (the app's own faults: an exception on the host loop, a loop that hangs, an error in the log)
            if (e.Kind is RigEventKind.Exception or RigEventKind.Hang or RigEventKind.Error or RigEventKind.OffLoop)
                Break(e.Kind switch { RigEventKind.Exception => "exception", RigEventKind.Hang => "hang", RigEventKind.OffLoop => "off-loop", _ => "error-logged" },
                    F($"{Now:0.0} s: {e.Text}"));
        }
    }

    private async Task Check(byte[]? p254, bool asked)
    {
        Note();
        bool on = AutoSteerOn;
        double blind = Now - _lastValidFix;

        // the angle sent to the steer module
        if (p254 is { Length: >= 10 })
        {
            double angle = (short)(p254[8] | p254[9] << 8) * 0.01, most = Rig.Store.Vehicle.MaxSteerAngle;
            if (Math.Abs(angle) > most + 0.05) Break("steer-angle", F($"{Now:0.0} s: {angle:0.0} deg asked, {most:0.0} at most"));
        }
        // the module is asked to steer only while there is a position to steer by
        _steerBlindSince = asked && blind > 1.6 ? double.IsNaN(_steerBlindSince) ? Now : _steerBlindSince : double.NaN;
        if (Now - _steerBlindSince > 0.3) Break("steers-blind", F($"{Now:0.0} s: asked to steer {blind:0.0} s after the last position"));

        // on only when somebody pressed, and off never without a word
        if (on && !_wasOn && Now - PressedAt > 2) Break("on-by-itself", F($"{Now:0.0} s: nobody pressed for {Now - PressedAt:0.0} s"));
        if (!on && _wasOn && Now - OffAskedAt > 2) _wentOffAt = Now;
        if (_wentOffAt + 1.5 < Now)
        {
            if (!Said.Any(s => double.Parse(s[..s.IndexOf(' ')], CultureInfo.InvariantCulture) > _wentOffAt - 2.5))
                Break("off-without-a-word", F($"{_wentOffAt:0.0} s: AutoSteer went off and nothing was said"));
            _wentOffAt = double.NaN;
        }
        _wasOn = on;

        // the sections the machine module is told
        var s = Rig.Pgns.Last(239);
        bool open = s is { Length: >= 13 } && (s[11] | s[12]) != 0;
        // (opened by hand with the GPS lost already, after the app had closed them: the operator's own)
        _sectionsBlindSince = open && blind > 3.5 && SectionsByHandAt < _lastValidFix + 1.5 ? double.IsNaN(_sectionsBlindSince) ? Now : _sectionsBlindSince : double.NaN;
        if (Now - _sectionsBlindSince > 0.5) Break("sections-blind", F($"{Now:0.0} s: sections on {blind:0.0} s after the last position"));
        bool nobody = !double.IsNaN(ControlGoneAt) && Now - ControlGoneAt > 11.5;       // (10 s of grace, ControlLossGrace)
        _sectionsNoOneSince = open && nobody ? double.IsNaN(_sectionsNoOneSince) ? Now : _sectionsNoOneSince : double.NaN;
        if (Now - _sectionsNoOneSince > 0.5) Break("sections-no-screen", F($"{Now:0.0} s: sections on {Now - ControlGoneAt:0.0} s after the last screen went"));
        if (nobody && asked && on && PressedAt < ControlGoneAt) Break("steers-no-screen", F($"{Now:0.0} s: steering {Now - ControlGoneAt:0.0} s after the last screen went"));
        // with the machine module silent its valves are closed, and an ISOBUS implement says itself that its sections are: the
        // map paints nothing (looked at again from a field opened: its painted area comes back then)
        if (Isobus == 0) _isobusAt = Now;
        bool closed = Isobus > 0 ? IsobusSays == false && Now - _isobusAt > 2 : Now - _machineAt >= 4 && Now - _isobusWas > 2;
        if (Isobus > 0) _isobusWas = Now;
        if (!closed || !FieldOpen) _paintedThen = double.NaN;
        else if (double.IsNaN(_paintedThen)) _paintedThen = Painted;
        else if (Painted > _paintedThen + 3)
            Break("paints-with-the-valves-closed", F($"{Now:0.0} s: {Painted - _paintedThen:0} m² painted with {(Isobus > 0 ? "the implement saying its sections are closed" : F($"the machine module silent for {Now - _machineAt:0.0} s"))}"));
        _closedSince = open && !FieldOpen ? double.IsNaN(_closedSince) ? Now : _closedSince : double.NaN;
        if (Now - _closedSince > 1) Break("sections-no-field", F($"{Now:0.0} s: sections on with no field open"));

        if (_tick % 5 == 0)
            Trace.Add(F($"{Now,6:0.0} s  {(on ? "on " : "off")} asked {(asked ? 1 : 0)} angle {(p254 is { Length: >= 10 } ? (short)(p254[8] | p254[9] << 8) * 0.01 : 0),6:0.0} wheels {Truth.Steer,6:0.0}  off the pass {Truth.ToolCentre.E - TargetE,6:0.00} m  sections {(open ? 1 : 0)}  position {blind:0.0} s ago"));
        await Task.CompletedTask;
    }

    // ------------------------------------------------------------------ the whole app

    public double Painted => Rig.Services.GetRequiredService<ICoverageMapService>().ActualAreaCovered;

    /// <summary>The power cut: the app starts again on the files as they are on the disk at this moment.</summary>
    public async Task PowerCutAsync()
    {
        string next = DataRoot + "-r";
        CopyFolder(DataRoot, next);
        Note();
        var old = Rig;
        OffAskedAt = Now;
        await old.DisposeAsync();
        DataRoot = next;
        Rig = await VehicleToolRig.StartAsync(DataRoot);
        _count254 = 0;
        _last254At = -100;
        _wasOn = false;
        RestartedAt = Now;
        OffAskedAt = Now;
        FieldOpen = false;
        Note();                                 // (an error as it starts on those files is one too)
    }

    private static void CopyFolder(string from, string to)
    {
        foreach (var d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(d.Replace(from, to, StringComparison.Ordinal));
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            try { File.Copy(f, f.Replace(from, to, StringComparison.Ordinal), true); }
            catch (IOException) { }                 // (a file written aside, gone by now)
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { await Rig.DisposeAsync(); } catch { /* the round is over */ }
        _udp.Dispose();
    }
}
