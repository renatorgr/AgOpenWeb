// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.RegularExpressions;
using static AgOpenWeb.VehicleToolScenarios.Tests.RandomWorld;

namespace AgOpenWeb.VehicleToolScenarios.Tests;

/// <summary>
/// One round of the random careless user: half a minute of work with 3 to 9 mistakes and failures drawn from the round's
/// number (which ones, when, for how long), then everything put right: AutoSteer must steer on the line again, the sections
/// work, and the field open again with all of its work. The other operators make the mistakes somebody thought of.
/// </summary>
internal sealed class RandomRound
{
    private sealed record Event(string What, double Lasts, Func<Task> Start, Func<Task>? End) { public double At; public int Index; public bool Screen; /* pressed on a screen */ }

    public int Number { get; }
    public string SetUp { get; private set; } = "";
    public List<string> Events { get; } = new();
    public RandomWorld World { get; private set; } = null!;

    private readonly SeededDraw _draw;
    private SeededDraw _own;                        // what an event draws as it runs: the same with other events left out
    private readonly List<(double At, double Area)> _painted = new();
    private List<string> _settings = new();

    public RandomRound(int number) { Number = number; _draw = new SeededDraw((ulong)number); _own = _draw; }

    public async Task RunAsync(string folder, IReadOnlySet<int>? keep)
    {
        var (v, t, _, sys) = Machines.CarefulMatrix[_draw.Int(0, Machines.CarefulMatrix.Length - 1)];
        SetUp = v.Name + ", " + t.Name + ", " + sys.Label;
        World = new RandomWorld(Path.Combine(folder, "round-" + Number.ToString(CultureInfo.InvariantCulture)), new TruthMachine(v, t, 0, sys) { SpeedKmh = 8 });
        _settings = Drive.Careful(v, t, sys);
        await World.StartAsync(_settings);
        World.Rig.Server.AuthorityChangedHandler?.Invoke(true, "the tablet");
        if (Number % 4 == 0) { await AnyButtonAsync(keep); return; }
        if (Number % 3 == 0)
        {
            SetUp += ", a steer switch on the module";
            _settings = [.. _settings, "autosteer.externalEnable:1"];
            World.SteerSwitch = false;
            await World.Rig.SendAsync("config.set", "autosteer.externalEnable:1");
        }

        var events = new List<Event>();
        int count = _draw.Int(3, 9);
        double before = 0;
        for (int i = 0; i < count; i++)
        {
            var e = DrawOne();
            // one in three within a second or so of the one before: that is where they meet
            e.At = i > 0 && _draw.Int(0, 2) == 0 ? before + _draw.Real(0, 1.5) : _draw.Real(6, 34);
            before = e.At;
            events.Add(e);
        }
        events = events.OrderBy(e => e.At).ToList();
        for (int i = 0; i < events.Count; i++)
        {
            events[i].Index = i;
            Events.Add(F($"[{i}] {events[i].At:0.0} s {events[i].What}{(events[i].Lasts > 0 ? F($" for {events[i].Lasts:0.0} s") : "")}"));
        }

        // at work: on the line with AutoSteer, the sections on
        double t0 = World.Now;
        await UntilAsync(t0 + 3);
        await EngageAsync();
        await World.Rig.SendAsync("section.master");
        await UntilAsync(t0 + 6);

        var open = new List<(double At, Event E)>();
        async Task EndAsync(double until)
        {
            while (open.Count > 0 && open.Min(o => o.At) is var at && at <= until)
            {
                var o = open.First(x => x.At == at);
                open.Remove(o);
                await UntilAsync(at);
                _own = new SeededDraw((ulong)(Number * 100L + o.E.Index * 2 + 1));
                await o.E.End!();
            }
            await UntilAsync(until);
        }
        foreach (var e in events.Where(e => keep == null || keep.Contains(e.Index)))
        {
            await EndAsync(t0 + e.At);
            if (e.Screen && !double.IsNaN(World.ControlGoneAt)) continue; // (no screen in control: nothing it sends is taken)
            _own = new SeededDraw((ulong)(Number * 100L + e.Index * 2));
            await e.Start();
            if (e.End != null) open.Add((World.Now + e.Lasts, e));
        }
        await EndAsync(Math.Max(Math.Max(World.Now, t0 + 34) + 9, open.Select(o => o.At).DefaultIfEmpty(0).Max()));
        await PutRightAsync();
    }

    // what any-button rounds leave alone: the internet, other programs' folders, the virtual terminal's own hardware
    private static readonly Regex NotHere = new("^(agshare|ntrip|webcard|net|vt|handtest|daysend|import)\\.|^app\\.(bugReport|resetSettings)|captureImagery|^field\\.from");
    private static readonly string[] Args =
    {
        "", "", "", "0", "0", "1", "1", "-1", "2", "7", "999999", "2147483648", "NaN", "1e308", "-0.5", "3.5", "abc", "0,1", "1,0", "0,0,0", "1,1,1,10", "0,off", "5.5,10.25", "-30,40,8",
        "-30,-60;60,-60;60,250;-30,250", "-5,80;15,80;15,95;-5,95", "0,0;0,0;0,0", "1,2;NaN,4;5,6", "0:goRound", "0:low", "0:soft", "rows:0", "right|0", "0|1", "Random", "Random\tSpraying", "Random\tSpraying\t\tOther",
        "tool\tOther", "vehicle\tOther", "../x", "é ñ ç", "South|-20,-60;60,-60", "n|points|0,0;20,80", "1|fence|0,0;10,10;5,5", "0\tx", ";", ",", "|",
    };

    /// <summary>The careless user presses whatever is on the screen, in any order, with whatever in the boxes: every command a
    /// screen can send and every setting, half of them nonsense, at 2 to 20 Hz while the tractor works. The app must
    /// never throw, hang or steer by itself, and it must start again after a power cut in the middle of it.</summary>
    private async Task AnyButtonAsync(IReadOnlySet<int>? keep)
    {
        string root = SettingKeys.RepoRoot() ?? throw new InvalidOperationException("the repository was not found");
        var commands = SettingKeys.Commands(root).Where(c => !NotHere.IsMatch(c)).ToArray();
        var settings = SettingKeys.Read(root).Host.ToArray();
        int n = _draw.Int(30, 120);
        double gap = _draw.Real(0.05, 0.5);
        var list = new List<(string Cmd, string Arg)>();
        for (int i = 0; i < n; i++)
        {
            bool setting = _draw.Int(0, 3) == 0;
            string cmd = setting ? "config.set" : _draw.Of(commands), arg = setting ? _draw.Of(settings) + ":" + _draw.Of(Args) : _draw.Of(Args);
            list.Add((cmd, arg));
            Events.Add(F($"[{i}] {cmd}|{arg.Replace("\t", "\\t", StringComparison.Ordinal)}"));
        }
        double t0 = World.Now;
        await UntilAsync(t0 + 3);
        await PressAsync();
        World.Command("section.master");
        await UntilAsync(t0 + 5);
        for (int i = 0; i < n; i++)
        {
            if (keep != null && !keep.Contains(i)) { await UntilAsync(World.Now + gap / 4); continue; }
            var (cmd, arg) = list[i];
            // (many buttons take AutoSteer off; only its own, or the module's switch put in use, may put it on)
            bool on = cmd == "autosteer.toggle" || arg.StartsWith("autosteer.externalEnable", StringComparison.Ordinal);
            World.OffAskedAt = World.Now;
            if (on) World.PressedAt = World.Now;
            World.Last = F($"[{i}] {cmd}|{arg}");
            World.Command(cmd, arg);
            await UntilAsync(World.Now + gap);
            World.OffAskedAt = World.Now;
            if (on) World.PressedAt = World.Now;
            World.FieldOpen = World.Rig.Vm.IsFieldOpen;
        }
        World.Last = "after the last one";
        await UntilAsync(World.Now + 3);
        await World.PowerCutAsync();
        World.Last = "started again after the power cut";
        await UntilAsync(World.Now + 1);
        World.Command("field.resumeLast");          // (its sections stay off: nobody switched them on)
        for (double t = World.Now + 10; World.Now < t && !World.Rig.Vm.IsFieldOpen;) await UntilAsync(World.Now + 0.5);
        World.FieldOpen = World.Rig.Vm.IsFieldOpen; // (none: opened, or a rule broken, as everything is put right)
        await UntilAsync(World.Now + 5);
    }

    private async Task UntilAsync(double until)
    {
        while (World.Now < until)
        {
            await World.TickAsync();
            if (_painted.Count == 0 || World.Now - _painted[^1].At > 1) _painted.Add((World.Now, World.Painted));
        }
    }

    private Task PressAsync()
    {
        World.PressedAt = World.OffAskedAt = World.Now;
        World.Command("autosteer.toggle");
        return Task.CompletedTask;
    }

    /// <summary>AutoSteer on as this tractor's driver does it: by its switch, where there is one.</summary>
    private Task EngageAsync()
    {
        if (World.SteerSwitch == null) return PressAsync();
        MoveSwitch(true);
        return Task.CompletedTask;
    }

    private void MoveSwitch(bool on)
    {
        World.PressedAt = World.OffAskedAt = World.Now;
        World.SteerSwitch = on;
    }

    private Event DrawOne()
    {
        double lasts = _draw.Int(0, 3) == 0 ? _draw.Real(0.1, 0.8) : _draw.Real(0.8, 8);        // one in four only a moment
        Event Fault(string what, Action on, Action off) => new(what, lasts, () => { on(); return Task.CompletedTask; }, () => { off(); return Task.CompletedTask; });
        Event Once(string what, Func<Task> start) => new(what, 0, start, null);
        Event Screen(Event e) { e.Screen = true; return e; }
        Event Pressed(string what, string cmd, string arg = "") => Screen(Once(what, () => { World.Command(cmd, arg); return Task.CompletedTask; }));
        var w = World;
        if (w.SteerSwitch != null && _draw.Int(0, 5) == 0)
        {
            bool on = _draw.Int(0, 2) > 0;
            return Once("the steer switch put " + (on ? "off and on" : "off"), async () => { MoveSwitch(false); if (!on) return; await UntilAsync(w.Now + 0.3); MoveSwitch(true); });
        }
        switch (_draw.Int(0, 26))
        {
            case 0: return Fault("the receiver sends nothing", () => w.ReceiverSilent++, () => w.ReceiverSilent--);
            case 1: return Fault("the receiver sees no satellites", () => w.NoSatellites++, () => w.NoSatellites--);
            case 2:
            {
                int q = _draw.Of(5, 2, 1);
                double jump = _draw.Real(-1.5, 1.5);
                return Fault(F($"no RTK (fix {q}), the position {jump:+0.0;-0.0} m off"), () => { w.RtkLost++; w.FixQuality = q; w.JumpE = jump; },
                             () => { if (--w.RtkLost == 0) { w.FixQuality = 4; w.JumpE = 0; } });
            }
            case 3: return Fault("the steer module silent", () => w.ModuleSilent++, () => w.ModuleSilent--);
            case 4: return Fault("the positions held up, then all at once", () => w.FixesHeld++, () => w.FixesHeld--);
            case 5:
            {
                double deg = _draw.Real(-20, 20);
                return Fault(F($"the driver holds the wheel at {deg:0} deg"), () => { w.HandOnWheel++; w.HandDeg = deg; }, () => w.HandOnWheel--);
            }
            case 6: case 7: return Screen(Once("AutoSteer pressed", PressAsync));
            case 8:
            {
                int n = _draw.Int(2, 6), gap = _draw.Int(60, 700);
                return Screen(Once(F($"AutoSteer pressed {n} times, {gap} ms apart"), async () => { for (int i = 0; i < n; i++) { await PressAsync(); await UntilAsync(w.Now + gap / 1000.0); } }));
            }
            case 9: return Pressed("the section master pressed", "section.master");
            case 10: return Pressed("the sections by hand pressed", "section.manual");
            case 11:    // (half of them for longer than the 10 s the app waits for it)
                return new Event("the screen in control let go", _draw.Coin() ? _draw.Real(13, 16) : lasts, () =>
                {
                    w.ControlGoneAt = w.OffAskedAt = w.Now;
                    w.Rig.Server.AuthorityChangedHandler?.Invoke(false, "");
                    return Task.CompletedTask;
                }, () =>
                {
                    w.ControlGoneAt = double.NaN;
                    w.Rig.Server.AuthorityChangedHandler?.Invoke(true, "the tablet");
                    return Task.CompletedTask;
                });
            case 12: return Pressed("the next line chosen", "track.cycle");
            case 13: return Pressed("the line nudged", _draw.Coin() ? "track.nudgeLeft" : "track.nudgeRight");
            case 14: return Pressed("the line snapped to the tractor", "track.snapPivot");
            case 15: return Pressed("A and B swapped", "track.swapAB", "0");
            case 16:
            {
                string s = _draw.Of("tool.offset:40", "tool.overlap:9", "vehicle.antennaOffset:-0.9", "autosteer.maxSteerAngle:5", "tool.numSections:3", "autosteer.maxSteerAngle:abc",
                                    "vehicle.wheelbase:0.1", "tool.type:trailing", "tool.type:front", "gps.isDualGps:0", "roll.isRollInvert:1", "vehicle.antennaPivot:NaN", "autosteer.wasOffset:3000");
                return Pressed("a setting changed: " + s, "config.set", s);
            }
            case 17:
                return Screen(new Event("the field closed, and opened again", Math.Max(1.5, lasts), () =>
                {
                    if (!w.FieldOpen) return Task.CompletedTask;
                    w.OffAskedAt = w.Now;
                    w.FieldOpen = false;
                    w.Command("field.close");
                    return Task.CompletedTask;
                }, OpenAgainAsync));
            case 18:
                return new Event("the power cut, and the app started again", Math.Max(1.5, lasts), w.PowerCutAsync, async () =>
                {
                    w.Rig.Server.AuthorityChangedHandler?.Invoke(true, "the tablet");
                    await OpenAgainAsync();
                });
            case 19:
                return Screen(new Event("the simulator switched on", lasts, () => { w.OffAskedAt = w.Now; w.Command("sim.toggleEnable"); return Task.CompletedTask; },
                                 async () => { w.OffAskedAt = w.Now; if (await w.Rig.ReadAsync(() => w.Rig.Vm.IsSimulatorEnabled)) w.Command("sim.toggleEnable"); }));
            case 20: return Screen(Once("Contour pressed", () => { w.OffAskedAt = w.Now; w.Command("contour.toggle"); return Task.CompletedTask; }));
            case 21:
                return Once("rubbish on the module port", () =>
                {
                    for (int i = 0; i < 20; i++)
                    {
                        var m = new byte[_own.Int(1, 60)];
                        for (int k = 0; k < m.Length; k++) m[k] = (byte)_own.Int(0, 255);
                        if (_own.Coin() && m.Length > 5) { m[0] = 0x80; m[1] = 0x81; m[2] = 0x7E; m[3] = (byte)_own.Of(253, 250, 211, 203, 161, 126); m[4] = (byte)_own.Int(0, 255); }
                        w.FromModule(m);
                    }
                    return Task.CompletedTask;
                });
            case 22: return Fault("the machine module silent", () => w.MachineSilent++, () => w.MachineSilent--);
            case 23: return Pressed("automatic U-turns pressed", "youturn.toggle");
            case 24: case 25:
            {
                bool? says = _draw.Int(0, 3) switch { 0 => true, 1 => false, _ => null };
                return new Event("an ISOBUS implement on the network" + (says switch { true => ", every section open whatever it is told", false => ", every section closed whatever it is told", _ => "" }),
                    Math.Max(1, lasts), () => { w.Isobus++; w.IsobusSays = says; return Task.CompletedTask; }, () => { w.Isobus--; return Task.CompletedTask; });
            }
            default: return Pressed("the ISOBUS section control pressed", "isobus.sectionControl");
        }
    }

    private async Task OpenAgainAsync()
    {
        var w = World;
        if (w.FieldOpen) return;
        bool cut = w.RestartedAt > w.ControlGoneAt || !double.IsNaN(w.RestartedAt);
        await w.Rig.SendAsync("field.resumeLast");
        bool open = await w.Rig.WaitUntilAsync(() => w.Rig.Vm.IsFieldOpen && !w.Rig.State.UI.IsBusy, 10000);
        w.FieldOpen = open;
        if (!open) { w.Break("field-opens-again", F($"{w.Now:0.0} s: the last job did not open")); return; }
        // the work of the job: all of it after a close, all but the last 35 s after a power cut (it is saved every 30 s)
        double most = _painted.Where(p => !cut || p.At < w.RestartedAt - 35).Select(p => p.Area).DefaultIfEmpty(0).Max(), now = w.Painted;
        if (now < most * 0.98 - 2) w.Break("work-lost", F($"{w.Now:0.0} s: {now:0} m² painted after opening again, {most:0} m² before"));
        w.RestartedAt = double.NaN;
        _painted.Clear();
    }

    /// <summary>Everything put right, as a careful operator does: then all of it must work, with no restart.</summary>
    private async Task PutRightAsync()
    {
        var w = World;
        w.ControlGoneAt = double.NaN;
        if (await w.Rig.ReadAsync(() => w.Rig.Vm.IsSimulatorEnabled)) await w.Rig.SendAsync("sim.toggleEnable");
        await OpenAgainAsync();
        if (w.SteerSwitch != null) { MoveSwitch(false); await UntilAsync(w.Now + 1); }
        if (w.AutoSteerOn) await PressAsync();
        foreach (var kv in _settings) await w.Rig.SendAsync("config.set", kv);
        await w.Rig.SendAsync("config.set", "autosteer.wasOffset:0");
        if (await w.Rig.ReadAsync(() => w.Rig.Vm.IsContourModeOn)) await w.Rig.SendAsync("contour.toggle");
        if (await w.Rig.ReadAsync(() => w.Rig.State.Field.Tracks.Count == 0 || w.Rig.Vm.SelectedTrack != w.Rig.State.Field.Tracks[0])) await w.Rig.SendAsync("track.activate", "0");
        await w.Rig.SendAsync("track.resetNudge");
        w.TargetE = Math.Round((w.Truth.E - w.Truth.T.Width / 2) / w.Truth.T.Width) * w.Truth.T.Width + w.Truth.T.Width / 2;
        await UntilAsync(w.Now + 10);
        await EngageAsync();
        await UntilAsync(w.Now + 15);
        var c = w.Rig.LastCycle;
        double xte = c?.Guidance?.CrossTrackError ?? double.NaN, off = w.Truth.ToolCentre.E - w.TargetE;
        string said = string.Join("; ", w.Said.TakeLast(4));
        if (!w.AutoSteerOn || !(Math.Abs(xte) < 0.15)) w.Break("steers-again", F($"{w.Now:0.0} s: AutoSteer {(w.AutoSteerOn ? "on" : "off")}, {xte:0.00} m off the line; said: {said}"));

        // the sections, from off to automatic
        for (int i = 0; i < 3 && await w.Rig.ReadAsync(() => w.Rig.Vm.IsSectionMasterOn) != true; i++) await w.Rig.SendAsync("section.master");
        double a0 = w.Painted;
        await UntilAsync(w.Now + 5);
        if (w.Painted < a0 + 3) w.Break("sections-again", F($"{w.Now:0.0} s: {w.Painted - a0:0.0} m² painted in 5 s with the section master on"));

        // closed and opened again: the work and the lines
        int lines = await w.Rig.ReadAsync(() => w.Rig.State.Field.Tracks.Count);
        w.OffAskedAt = w.Now;
        w.FieldOpen = false;
        _painted.Add((w.Now, w.Painted));
        await w.Rig.SendAsync("field.close");
        w.OffAskedAt = w.Now;
        await UntilAsync(w.Now + 1.5);
        await OpenAgainAsync();
        int after = await w.Rig.ReadAsync(() => w.Rig.State.Field.Tracks.Count);
        if (w.FieldOpen && after != lines) w.Break("lines-lost", F($"{after} lines after opening again, {lines} before"));
        await UntilAsync(w.Now + 1);
    }
}
