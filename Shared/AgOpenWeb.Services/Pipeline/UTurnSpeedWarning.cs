// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;

using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.YouTurn;
using AgOpenWeb.Services.YouTurn;

namespace AgOpenWeb.Services.Pipeline;

/// <summary>
/// The warning to slow down before a U-turn (fork only). With AutoSteer on and an automatic U-turn planned ahead,
/// when the tractor comes within <see cref="LeadSeconds"/> of the turn's start (never under <see cref="MinLead"/>),
/// the turn is driven in a model of the app's own U-turn steering at the tractor's speed (<see cref="UTurnSpeed"/>);
/// when it would go past the turn's far end, toward the fence, by more than the U-turn distance from boundary
/// allows, or hand the turn back more than <see cref="UTurnSpeed.LandTolerance"/> from the next pass, the operator is
/// told the speed to slow down to, once for each pass end (again there only for a turn planned again that asks for a
/// slower speed). It only warns: it never steers nor changes speed. A manual turn starts at once, so it has no
/// warning; a K-turn backs up in the middle, which the model does not drive, and a tractor under
/// <see cref="UTurnSpeed.LowestKmh"/> is not looked at.
/// <para>
/// <b>One message for a U-turn</b> (Renato, 31 Dec 2026, hand test 79): the official app tells "Slow to N for the turn."
/// 20 m before a turn it is not comfortable to sit through at that speed (<see cref="TurnSpeed"/>). When both are due,
/// the operator reads one message, this one, with the lower of the two speeds (<see cref="Check"/>'s
/// <c>plannerRadius</c>, <see cref="PlannerKmhAt"/>), and the official one is left out at that end
/// (<see cref="TellPlanner"/>); each alone is told as before. The lowest speed told at an end, by either, is what a later message there must beat.
/// </para>
/// <para>
/// Slow steering (a hydraulic valve turning the wheels at 15°/s) goes wide toward the fence above about 10 km/h
/// (the closed-loop obstacle rig, 23 Nov 2026), so the warning comes from the tractor's own wheel speed, measured by
/// Tune steering (<c>AutoSteerConfig.WheelSpeedDegS</c>).
/// </para>
/// </summary>
public sealed class UTurnSpeedWarning
{
    /// <summary>How far ahead of the turn the tractor is warned, seconds of travel, never under <see cref="MinLead"/>.</summary>
    public const double LeadSeconds = 8;

    /// <summary>The least distance ahead of the turn the tractor is warned, metres.</summary>
    public const double MinLead = 25;

    /// <summary>The tractor must be this much faster than the safe speed to be warned, km/h.</summary>
    public const double ToleranceKmh = 0.5;

    private readonly YouTurnGuidanceService _guidance = new();
    private readonly YouTurnGuidanceInput _scratch = new();

    // The turn the drives below are of (and its stations), and each drive by speed (half km/h), for these settings.
    private List<Vec3>? _path;
    private double[]? _stations;
    private UTurnSpeed.Tractor _tractor;
    private double _room;
    private readonly Dictionary<int, UTurnSpeed.Drive> _drives = new();
    // The drives' look-ahead, from the tractor's look-ahead settings the drives are kept by (one delegate).
    private Func<double, double, double>? _lookAhead;

    // The pass end already told about, and the lowest speed told there, by this warning or the official turn-speed
    // notice (TellPlanner): told again only at another pass, or the other end, or for a turn planned again there that
    // asks for a slower speed, or once a turn was driven (Forget).
    private (object? Track, int Pass, bool SameWay, int Kmh)? _told;

    // The official turn-speed notice's sentence, as its wire starts (TurnSpeed.Notice): its speed is read from there.
    private const string PlannerTemplate = "Slow to {speed} for the turn.";
    private static readonly string PlannerSpeedKey = PlannerTemplate + OperatorText.ValueMark + "speed:kmh=";

    /// <summary>How many drives were made in the model (the tests: none made again for nothing).</summary>
    internal int DrivesRun { get; private set; }

    /// <summary>What a warning found, for the operator and the log.</summary>
    /// <param name="SafeKmh">The fastest whole km/h the model drives the turn well at; 0: none from 2 km/h.</param>
    /// <param name="PlannerKmh">The official turn-speed notice's speed, when it is due at this speed too; else null.</param>
    public readonly record struct Warning(double AheadM, double Kmh, UTurnSpeed.Drive Drive, double Room, int SafeKmh,
        UTurnSpeed.Drive AtSafe, double WheelSpeed, bool WheelSpeedKnown, int? PlannerKmh = null)
    {
        /// <summary>The speed told: the lower of the two (none from 2 km/h is the lowest).</summary>
        public int ToldKmh => SafeKmh > 0 && PlannerKmh is int p && p > 0 && p < SafeKmh ? p : SafeKmh;

        /// <summary>What the operator is told.</summary>
        public string Notice => ToldKmh > 0
            ? $"Slow down to {ToldKmh} km/h for the U-turn"
            : "Slow right down for this U-turn: the steering can't follow it well even at 2 km/h";

        /// <summary>The numbers behind it, for the log.</summary>
        public string LogLine => FormattableString.Invariant(
            $"U-turn {AheadM:F0} m ahead at {Kmh:F1} km/h, wheels {WheelSpeed:F0}°/s{(WheelSpeedKnown ? "" : " (not measured: Tune steering measures it)")}: ")
            + What(Drive)
            + FormattableString.Invariant($"; {Room:F2} m allowed past the turn, {UTurnSpeed.LandTolerance:F1} m off the next pass; ")
            + (SafeKmh > 0 ? FormattableString.Invariant($"at {SafeKmh} km/h ") + What(AtSafe) : "no speed from 2 km/h drives it well")
            + (PlannerKmh is int p
                ? FormattableString.Invariant($"; the turn is comfortable up to {p} km/h") + (ToldKmh < SafeKmh ? ", the lower: told" : "")
                    + " (one message for both)"
                : "");

        private static string What(UTurnSpeed.Drive d) => d.Lost
            ? FormattableString.Invariant($"the steering would lose the turn ({d.OffPath:F1} m off it)")
            : FormattableString.Invariant($"{Math.Max(0, d.Wide):F2} m past the turn, lands {d.LandOff:F2} m off the next pass");
    }

    /// <summary>Forgets the turn: none planned, or AutoSteer off.</summary>
    public void Reset()
    {
        _path = null;
        _stations = null;
        _drives.Clear();
    }

    /// <summary>Forgets the turn and the pass end told about: the cycle that found the warning took AutoSteer off,
    /// so nothing was said, and the end is told again if AutoSteer goes on before the turn; or a turn is driven, and the
    /// next end, on the same pass too (a pass cut in stretches by obstacles), is another one.</summary>
    public void Forget()
    {
        Reset();
        _told = null;
    }

    /// <summary>
    /// The cycle's look at the turn planned ahead, <paramref name="path"/>, on <paramref name="pass"/> of
    /// <paramref name="track"/> driven <paramref name="sameWay"/>: the tractor's pivot at (<paramref name="e"/>,
    /// <paramref name="n"/>) heading <paramref name="headingRad"/> at <paramref name="kmh"/>. Returns the warning to
    /// give now, or null. The drives are steered with the look-ahead worked out from <paramref name="tractor"/>'s
    /// <see cref="UTurnSpeed.Tractor.LookAhead"/>, the settings they are kept by, so a drive kept is never one made
    /// with other settings (Sourcery on fork #462). <paramref name="plannerRadius"/> is the U-turn radius the official
    /// turn-speed notice is worked out from: when that notice is due at this speed too (<see cref="PlannerKmhAt"/>),
    /// the warning tells the lower of the two speeds, as one message. NaN: the warning alone.
    /// </summary>
    public Warning? Check(object track, int pass, bool sameWay, List<Vec3> path, double e, double n, double headingRad,
        double kmh, UTurnSpeed.Tractor tractor, double uTurnDistanceFromBoundary, double plannerRadius = double.NaN)
    {
        if (path.Count < 3 || kmh < UTurnSpeed.LowestKmh || tractor.IsKTurn) return null;
        bool toldHere = _told is { } told && ReferenceEquals(told.Track, track) && told.Pass == pass && told.SameWay == sameWay;

        // Ahead of the turn's start, within the lead.
        var p0 = path[0];
        double de = p0.Easting - e, dn = p0.Northing - n;
        double ahead = de * Math.Sin(headingRad) + dn * Math.Cos(headingRad);
        double lead = Math.Max(MinLead, LeadSeconds * kmh / 3.6);
        if (ahead < -1 || Math.Sqrt(de * de + dn * dn) > lead) return null;

        double room = UTurnSpeed.Room(uTurnDistanceFromBoundary);
        if (!ReferenceEquals(path, _path) || !_tractor.Equals(tractor) || _room != room)
        {
            _path = path;
            _stations = UTurnSpeed.Stations(path);
            _tractor = tractor;
            _room = room;
            _drives.Clear();
        }

        var drive = DriveAt(kmh);
        if (drive.Fine(room)) return null;
        // The fastest whole km/h at or below the speed (a whole km/h within the tolerance below it is fine too).
        int safe = UTurnSpeed.SafeKmh(v => DriveAt(v).Fine(room), kmh);
        if (safe > 0 && kmh <= safe + ToleranceKmh) return null;
        var warning = new Warning(Math.Max(0, ahead), kmh, drive, room, safe, safe > 0 ? DriveAt(safe) : default,
            tractor.WheelSpeed, tractor.WheelSpeedKnown, PlannerKmhAt(kmh, plannerRadius));
        // Told at this end already (the turn planned again: a nudge, the skip, the arrow; or the official notice told
        // first): again only for a slower speed.
        if (toldHere && warning.ToldKmh >= _told!.Value.Kmh) return null;
        _told = (track, pass, sameWay, warning.ToldKmh);
        return warning;
    }

    /// <summary>
    /// Whether the official turn-speed notice ("Slow to <paramref name="kmh"/> km/h for the turn.") is told at this
    /// end of <paramref name="pass"/> of <paramref name="track"/> driven <paramref name="sameWay"/>: not when this
    /// warning, or the notice itself, already told a speed no faster there, so the operator reads one message for
    /// the U-turn. Told, its speed is the one a later message at this end must beat.
    /// </summary>
    public bool TellPlanner(object track, int pass, bool sameWay, int kmh)
    {
        if (_told is { } told && ReferenceEquals(told.Track, track) && told.Pass == pass && told.SameWay == sameWay
            && kmh >= told.Kmh)
            return false;
        _told = (track, pass, sameWay, kmh);
        return true;
    }

    /// <summary>The speed the official turn-speed notice tells at <paramref name="kmh"/> before a turn of
    /// <paramref name="radius"/> metres, whole km/h as the operator reads it (<see cref="OperatorText.Speed"/>
    /// rounds), or null when it is not due (<see cref="TurnSpeed.Notice"/>'s rule). Worked out with nothing made, as it
    /// is asked in the GPS cycle; the tests hold it to the notice's own wire (<see cref="PlannerKmhOf"/>).</summary>
    public static int? PlannerKmhAt(double kmh, double radius)
    {
        if (!(radius > 0) || !double.IsFinite(kmh)) return null;
        double comfortableKmh = TurnSpeed.Comfortable(radius) * 3.6;
        if (Math.Abs(kmh) < comfortableKmh + TurnSpeed.NoticeOverKmh) return null;
        return (int)Math.Round(comfortableKmh, MidpointRounding.AwayFromZero);
    }

    /// <summary>The speed of the official turn-speed notice (<see cref="TurnSpeed.Notice"/>'s wire), whole km/h as the
    /// operator reads it; null for any other message (a change of its words there: each is then told on its own).</summary>
    public static int? PlannerKmhOf(string? wire)
    {
        if (wire == null || !wire.StartsWith(PlannerSpeedKey, StringComparison.Ordinal)) return null;
        int end = PlannerSpeedKey.Length;
        while (end < wire.Length && char.IsAsciiDigit(wire[end])) end++;
        return end > PlannerSpeedKey.Length && end == wire.Length
            && int.TryParse(wire.AsSpan(PlannerSpeedKey.Length, end - PlannerSpeedKey.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out int kmh)
            ? kmh : null;
    }

    private UTurnSpeed.Drive DriveAt(double kmh)
    {
        int halves = (int)Math.Round(kmh * 2);
        if (_drives.TryGetValue(halves, out var d)) return d;
        _lookAhead ??= (speedKmh, lastXte) => _tractor.LookAhead.At(speedKmh, lastXte);
        d = UTurnSpeed.Run(_path!, halves / 2.0, _tractor, _lookAhead, _guidance, _scratch, _stations);
        _drives[halves] = d;
        DrivesRun++;
        return d;
    }
}
