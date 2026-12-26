// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AgOpenWeb.Models.HandTests;

/// <summary>What the app reads as the tractor drives a hand test's pass (<see cref="HandTestPassGuide.Step"/>).</summary>
/// <param name="E">The tractor's point (the rear axle), field metres east of the field's origin.</param>
/// <param name="N">... and north.</param>
/// <param name="HeadingDeg">Its heading, degrees from north, clockwise.</param>
/// <param name="SpeedKmh">Its speed.</param>
/// <param name="AutoSteer">AutoSteer is on.</param>
/// <param name="InWork">The implement is in work (its work switch, or the sections with none); null when it is not heard.</param>
/// <param name="ImplementAngleDeg">The implement's heading less the tractor's; NaN when it is not known.</param>
/// <param name="Rtk">What has no RTK fixed now, for the operator ("the tractor"), or "" when all that matter have it.</param>
/// <param name="ToFix">What to put right in the settings (<see cref="HandTestWant.Fix"/>), "" when they are right.</param>
/// <param name="TurnLeft">The side of the U-turn planned at the end of the pass; null with none planned.</param>
/// <param name="Turning">The app is driving a U-turn.</param>
public readonly record struct HandTestPassFix(double E, double N, double HeadingDeg, double SpeedKmh, bool AutoSteer,
    bool? InWork, double ImplementAngleDeg, string Rtk, string ToFix, bool? TurnLeft = null, bool Turning = false);

/// <summary>How the guide's line is shown.</summary>
public enum HandTestCue { Info, Do, Warn, Good, Bad }

/// <summary>What the operator is told once, with a toast and a sound.</summary>
public enum HandTestTell { None, Lower, Warn, Good, Bad }

/// <summary>The metres still to go to something to be done, counted down on the screen (Renato, 26 Dec 2026: "baixar a
/// alfaia daqui a x m"): <paramref name="What"/> says what ("LOWER IN"). At zero it is NOW (<see cref="Now"/>), so metres
/// on the screen always mean wait: with the metres of leeway shown under "LOWER now" he waited for their zero (the same
/// day, in the field).</summary>
public readonly record struct HandTestCount(string What, double Metres)
{
    /// <summary>To be done at once: NOW is shown in the place of the metres (none, NaN).</summary>
    public static HandTestCount Now(string what) => new(what, double.NaN);
}

/// <summary>The guide's line now, what is told once with it (<paramref name="TellText"/>), and the metres counted down
/// under it, when there are any.</summary>
public readonly record struct HandTestGuideLine(HandTestCue Cue, string Text, HandTestTell Tell = HandTestTell.None, string TellText = "",
    HandTestCount? Count = null);

/// <summary>
/// Follows one pass of a hand test (<see cref="HandTestPass"/>) as the tractor drives it, and says what to do next: a
/// setting that is not as the pass needs it, AutoSteer to turn on, where to lower and to lift the implement, a U-turn
/// planned to the wrong side, and at the end whether the pass counts or is to be driven again, and why (Renato, 26 Dec 2026: "quero que saia tudo bem à
/// primeira", a slope test of 16 passes, each with an option on or off and the discs down early or late). It only looks:
/// nothing here steers, lowers or sets anything.
/// <para>
/// A pass counts when it was driven from before its measured part to its end on the pass, with AutoSteer on, RTK fixed,
/// the settings as asked, and the implement lowered in its place and kept down to the end. One driven again starts from
/// nothing: coming back onto the pass before its measured part.
/// </para>
/// Pure: the caller keeps the clock and the units (<see cref="Step"/>, about 5 Hz).
/// </summary>
public sealed class HandTestPassGuide
{
    /// <summary>The furthest beside the pass that is still on it, metres.</summary>
    public const double OnPassM = 1.0;
    /// <summary>The most the tractor may face off the pass and be on it, degrees.</summary>
    public const double OnPassDeg = 20;
    /// <summary>Along the pass and this far beside it is another pass, metres.</summary>
    public const double OtherPassM = 2.0;
    /// <summary>The most the implement may be turned to the tractor when it is lowered, degrees: some is fine, as round
    /// a tree; more scrapes discs sideways.</summary>
    public const double LowerMaxAngleDeg = 15;
    /// <summary>... and it must have been coming straighter for this long, seconds, with the tractor facing along the pass
    /// (<see cref="StraightDeg"/>): after a U-turn it swings through straight to the other side first.</summary>
    public const double ComingStraightS = 0.6;
    /// <summary>The tractor's own heading off the pass that is still along it, degrees.</summary>
    public const double StraightDeg = 8;
    /// <summary>Once told to lower it, only an implement turned more than this is waited for again, degrees.</summary>
    public const double LowerStopAngleDeg = 20;
    /// <summary>The work switch must say the implement is down for this long to count.</summary>
    public const double DownHoldS = 0.8;
    /// <summary>... and that it is up for this long: a sensor at the edge of its reach drops out with the implement down
    /// (up to 1.5 s in a tester's log of 24 Dec 2026, and 25 s or more each time it was really lifted).</summary>
    public const double UpHoldS = 3;
    /// <summary>The switch goes on and off as the implement comes down (2 to 5 s in the same log): the place it changed is
    /// where it first said so, unless it went back for longer than this, seconds.</summary>
    public const double SameAgainS = 2;
    /// <summary>The operator is told this long before the place, for the lever and the hydraulics.</summary>
    public const double LeadS = 1.0;
    /// <summary>How far past its place a lowering or a lifting still counts, metres.</summary>
    public const double SlackM = 3;
    /// <summary>This near the place, metres, the operator is told to get ready.</summary>
    public const double ReadyM = 15;
    /// <summary>RTK lost for longer than this on the measured part spoils the pass.</summary>
    public const double RtkLostS = 1.0;

    private readonly HandTestPass _pass;
    private readonly string _implement;
    private readonly List<string> _why = new();
    private bool _started, _verdict, _lowered, _toldLower;
    private string _toldWarn = "";
    private readonly HashSet<string> _kinds = new();
    private bool? _work, _workNext;             // the implement in work now, and what the switch says while it is held
    private double _workFor, _workSame = SameAgainS, _workFrom, _changedAt, _loweredAt, _rtkFor, _straightFor, _turnedWas = double.NaN;

    /// <param name="pass">The pass.</param>
    /// <param name="implement">What the implement is called ("the drill").</param>
    public HandTestPassGuide(HandTestPass pass, string implement = "the implement")
    {
        _pass = pass;
        _implement = implement;
    }

    /// <summary>The verdict once the measured part was driven: true it counts, false it does not (<see cref="Why"/>);
    /// null before.</summary>
    public bool? Counts => _verdict ? _why.Count == 0 : null;

    /// <summary>Why the pass does not count, or what is already wrong with it.</summary>
    public string Why => string.Join("; ", _why);

    /// <summary>The verdict is given and the implement is lifted, or the place to lift it is well behind: the test can go
    /// on to the next pass.</summary>
    public bool Finished { get; private set; }

    /// <summary>The implement's place along the pass when it was lowered, metres past the first place it may be lowered.</summary>
    public double LoweredAt => _loweredAt;

    /// <summary>One look, <paramref name="dt"/> seconds after the last.</summary>
    public HandTestGuideLine Step(in HandTestPassFix f, double dt)
    {
        var (along, right, passDeg) = _pass.At(f.E, f.N);
        double off = Math.Abs(Turn(f.HeadingDeg - passDeg));
        bool on = Math.Abs(right) <= OnPassM && off <= OnPassDeg && along <= _pass.LiftBy + 20;
        double lead = f.SpeedKmh / 3.6 * LeadS;
        Work(f.InWork, along, dt);

        // Driven again: back on the pass, the right way, before its measured part.
        if (_verdict && on && along < _pass.From - 5) Again();

        if (_verdict) return AfterVerdict(along, on);

        if (!_started)
        {
            if (f.ToFix.Length > 0) return Warned($"Before pass {_pass.Name}: {f.ToFix}");
            if (!on || along >= _pass.From) return Coming(f, along, right, off, on);
            _started = true;
        }

        double turned = Math.Abs(Turn(f.ImplementAngleDeg));
        // Half a degree more at a look is the heading's own noise.
        _straightFor = off <= StraightDeg && turned <= _turnedWas + 0.5 ? _straightFor + dt : 0;
        _turnedWas = turned;

        if (along < _pass.To) Look(f, along, on, dt);
        else
        {
            _verdict = true;
            // One toast for both: a second one would take its place at once.
            string told = Verdict + (_work == true ? $" Lift {_implement} now" : "");
            return new(VerdictCue, Verdict + LiftText, _why.Count == 0 ? HandTestTell.Good : HandTestTell.Bad, told, LiftNow);
        }

        if (f.ToFix.Length > 0) return Warned($"Pass {_pass.Name}: {f.ToFix}");
        if (!f.AutoSteer) return Warned("Turn AutoSteer on");
        if (f.Rtk.Length > 0) return Warned($"No RTK fixed on {f.Rtk}: stop and wait for it");
        var line = Implement(turned, along, lead);
        // The wrong side takes the tractor to another pass: said while there is time to swap it, but never in the place of
        // what is to be done with the implement now.
        if (line.Cue == HandTestCue.Info && _pass.NextTurnLeft is { } side && f.TurnLeft is { } planned && planned != side)
            return Warned($"The next U-turn must go {(side ? "LEFT" : "RIGHT")}: tap its arrow, at the top right of the map") with { Count = line.Count };
        if (line.Cue == HandTestCue.Info) _toldWarn = "";
        return line;
    }

    // On the way to the pass: where it is, and what not to do yet.
    private HandTestGuideLine Coming(in HandTestPassFix f, double along, double right, double off, bool on)
    {
        if (_work == true && f.SpeedKmh > 1)
            return Warned($"Lift {_implement}: pass {_pass.Name} has not begun");
        if (on)
            return Warned($"This is past the start of pass {_pass.Name}: come onto it from its beginning");
        if (off <= OnPassDeg && along > -30 && along < _pass.To && Math.Abs(right) < 25)
        {
            string side = right > 0 ? "left" : "right";
            // AutoSteer holds it on another pass (a U-turn to the wrong side, or two rows on), not the last of the turn.
            if (f.AutoSteer && !f.Turning && along > 0 && Math.Abs(right) > OtherPassM)
                return Warned(string.Create(CultureInfo.InvariantCulture, $"This is not pass {_pass.Name}: it is {Math.Abs(right):0} m to your {side}"),
                    $"This is not pass {_pass.Name}");
            _toldWarn = "";
            return new(HandTestCue.Info, string.Create(CultureInfo.InvariantCulture, $"Pass {_pass.Name} is {Math.Abs(right):0.0} m to your {side}"));
        }
        _toldWarn = "";
        double de = _pass.Path[0].E - f.E, dn = _pass.Path[0].N - f.N;
        return new(HandTestCue.Info, $"Next: pass {_pass.Name}, its start is {Metres(Math.Sqrt(de * de + dn * dn))} away. Keep {_implement} up");
    }

    // On the pass, up to the end of its measured part: lower, keep down, get ready to lift.
    private HandTestGuideLine Implement(double turned, double along, double lead)
    {
        double toLower = _pass.LowerFrom - along;
        HandTestCount lowerIn = new("LOWER IN", toLower), liftIn = new("LIFT IN", _pass.To - along);
        if (_work is null)
            return new(HandTestCue.Warn, $"{Capital(_implement)}'s work switch is not heard", Count: toLower > lead ? lowerIn : liftIn);
        if (_work == true)
            return _lowered || along >= _pass.LowerFrom - SlackM
                ? new(HandTestCue.Info, $"✓ {Capital(_implement)} is down.{(liftIn.Metres < ReadyM ? " Get ready, but keep it DOWN until NOW shows" : " Keep it DOWN")}", Count: liftIn)
                : new(HandTestCue.Info, $"Lift {_implement}: it is too soon to lower it", Count: lowerIn);
        if (toLower > lead)
            return new(toLower < ReadyM ? HandTestCue.Do : HandTestCue.Info, $"Keep {_implement} UP until NOW shows", Count: lowerIn);
        double left = _pass.LowerBy - along;
        if (turned > (_toldLower ? LowerStopAngleDeg : LowerMaxAngleDeg) && left > lead)
            return new(HandTestCue.Do, string.Create(CultureInfo.InvariantCulture,
                $"Keep {_implement} UP until NOW shows: it is still turned {turned:0}°"));
        if (!_toldLower && _straightFor < ComingStraightS && left > lead)
            return new(HandTestCue.Do, $"Get ready, but keep {_implement} UP until NOW shows");
        string text = $"LOWER {_implement} at once";
        var now = HandTestCount.Now("LOWER");
        if (_toldLower) return new(HandTestCue.Do, text, Count: now);
        _toldLower = true;
        return new(HandTestCue.Do, text, HandTestTell.Lower, $"Lower {_implement} now", now);
    }

    private HandTestGuideLine AfterVerdict(double along, bool on)
    {
        if (_work != true || along > _pass.LiftBy + SlackM || !on) Finished = true;
        if (!Finished) return new(VerdictCue, Verdict + LiftText, Count: LiftNow);
        return new(VerdictCue, Verdict);
    }

    private HandTestCue VerdictCue => _why.Count == 0 ? HandTestCue.Good : HandTestCue.Bad;

    private string Verdict => _why.Count == 0 ? $"✓ Pass {_pass.Name} is good."
        : $"✗ Pass {_pass.Name} does not count: {Why}. Go on, and drive it again at the end.";

    private string LiftText => _work == true ? $" LIFT {_implement} at once" : "";

    private HandTestCount? LiftNow => _work == true ? HandTestCount.Now("LIFT") : null;

    // What spoils the pass, kept from the first metre it matters.
    private void Look(in HandTestPassFix f, double along, bool on, double dt)
    {
        bool measured = along >= _pass.From;
        if (measured)
        {
            if (!on) Spoilt("off", $"the tractor left the pass at {At(along)}");
            if (!f.AutoSteer) Spoilt("AutoSteer", $"AutoSteer was off at {At(along)}");
            if (f.ToFix.Length > 0) Spoilt("setting", $"a setting was not right ({f.ToFix})");
            _rtkFor = f.Rtk.Length > 0 ? _rtkFor + dt : 0;
            if (_rtkFor > RtkLostS) Spoilt("RTK", $"no RTK fixed on {f.Rtk} at {At(along)}");
        }
        if (_work == true && !_lowered)
        {
            _lowered = true;
            _loweredAt = _changedAt - _pass.LowerFrom;
            if (_changedAt < _pass.LowerFrom - SlackM) Spoilt("early", $"{_implement} was lowered {Metres(_pass.LowerFrom - _changedAt)} too soon");
            else if (_changedAt > _pass.LowerBy + SlackM) Spoilt("late", $"{_implement} was lowered {Metres(_changedAt - _pass.LowerBy)} too late");
        }
        if (_work == false && along > _pass.LowerBy + SlackM)
        {
            if (_lowered && measured) Spoilt("up", $"{_implement} came up at {At(_changedAt)}");
            // Not lowered at all: told as it is still time to (LOWER now), counted when it goes down or at the end.
            else if (!_lowered && along > _pass.LowerBy + 4 * SlackM) Spoilt("late", $"{_implement} was not lowered in its place");
        }
        if (_work is null && measured) Spoilt("unheard", $"{_implement}'s work switch was not heard");
    }

    private void Spoilt(string kind, string why)
    {
        if (_kinds.Add(kind)) _why.Add(why);
    }

    // The implement's state, taken over once the switch said the same for long enough, from the place it first said so.
    private void Work(bool? now, double along, double dt)
    {
        if (now == _work)
        {
            _workFor = 0;
            _workSame += dt;
            return;
        }
        if (now != _workNext || _workSame >= SameAgainS) _workFrom = along;
        if (now != _workNext) _workFor = 0;
        _workNext = now;
        _workSame = 0;
        _workFor += dt;
        if (_workFor < (_work == true ? UpHoldS : DownHoldS)) return;
        _work = now;
        _changedAt = _workFrom;
        _workFor = 0;
        _workSame = SameAgainS;
    }

    // The same warning is told once, and again only after a line without one; told in other words where the line's own
    // change as the tractor moves.
    private HandTestGuideLine Warned(string text, string? told = null)
    {
        told ??= text;
        if (_toldWarn == told) return new(HandTestCue.Warn, text);
        _toldWarn = told;
        return new(HandTestCue.Warn, text, HandTestTell.Warn, told);
    }

    private void Again()
    {
        _why.Clear();
        _kinds.Clear();
        _started = _verdict = _lowered = _toldLower = Finished = false;
        _toldWarn = "";
        _rtkFor = _straightFor = 0;
        _turnedWas = double.NaN;
    }

    private string At(double along) => $"{Metres(Math.Max(0, along - _pass.From))} into the measured part";

    /// <summary>A distance in words: metres, to 5 m from 20 m on, so the line does not change at every metre.</summary>
    private static string Metres(double m) => string.Create(CultureInfo.InvariantCulture,
        $"{Math.Max(0, m < 20 ? Math.Round(m) : Math.Round(m / 5) * 5):0} m");

    private static double Turn(double deg)
    {
        if (!double.IsFinite(deg)) return 0;
        deg %= 360;
        return deg > 180 ? deg - 360 : deg < -180 ? deg + 360 : deg;
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
