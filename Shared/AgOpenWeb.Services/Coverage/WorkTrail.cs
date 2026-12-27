// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace AgOpenWeb.Services.Coverage;

/// <summary>A width that is working, across the implement (m, + right of the middle of all its sections).</summary>
public readonly record struct WorkTrailSpan(double Left, double Right);

/// <summary>What the drawing needs to know of a run beside its place.</summary>
[Flags]
public enum WorkTrailKind : byte
{
    None = 0,

    /// <summary>The pass was driven from B to A: a roller leaves its light and its dark stripe by the way driven.</summary>
    DrivenBtoA = 1,

    /// <summary>The implement worked to its left (a plough turned over): its furrows lie the other way across it.</summary>
    WorksLeft = 2,
}

/// <summary>A place the implement worked at: the middle of all its sections, its heading (rad) and the way driven to it
/// (m, counted on through the job, taken back when it backs up). In the field's plane.</summary>
public readonly record struct WorkTrailPoint(float Easting, float Northing, float Heading, float Way);

/// <summary>Points of a run to send: those from <paramref name="From"/> on, and where the implement is now while the run
/// goes on.</summary>
public sealed record WorkTrailPart(int Run, float Left, float Right, WorkTrailKind Kind, int From,
    WorkTrailPoint[] Points, WorkTrailPoint? Now);

/// <summary>What changed since a reader last looked. <paramref name="StartsOver"/>: forget the runs had before.</summary>
public sealed record WorkTrailUpdate(int Generation, bool StartsOver, IReadOnlyList<WorkTrailPart> Parts);

/// <summary>How far one reader has read (<see cref="WorkTrail.Read"/>). Each reader keeps its own.</summary>
public sealed class WorkTrailReader
{
    internal int Generation = -1;
    internal long Version = -1;
    internal readonly List<int> Sent = new();
}

/// <summary>
/// Where the implement went while it worked (fork only): the map draws the work's pattern (furrows, rows, swaths) along
/// it, so the pattern follows a curve and a U-turn. The coverage map knows which ground is painted, not which way the
/// implement went over it, and the pattern was laid straight over the whole field: right on straight passes, wrong on
/// every curve (an installer's rake and triple mower, 27 Dec 2026).
/// <para>A run is a width of the implement that worked without a change: its sections side by side with the same ones on.
/// It holds a point where the implement has turned <see cref="TurnRad"/> or gone <see cref="StraightM"/> since the last
/// one: between two such points the ground worked is within a few centimetres of a straight piece. A day's work with a
/// 3 m drill is some 15 000 points, 16 bytes each.</para>
/// <para>It belongs to the painted area: <see cref="CoverageMapService"/> clears it, loads it and saves it with the
/// coverage, and takes out of it what is erased by hand. Drawing only: nothing that steers, switches a section or counts
/// an area reads it.</para>
/// <para><b>Thread.</b> The 100 Hz control tick adds to it (<see cref="Step"/>, from <c>SectionControlService</c>), the
/// host loop and the autosave's worker clear, load, erase and save it through the coverage map, and the broadcaster reads
/// it (<see cref="Read"/>). All of its state is under its own lock, held for a few microseconds, and it calls
/// nothing while it holds it.</para>
/// </summary>
public sealed class WorkTrail
{
    /// <summary>On a straight pass, a point this often (m).</summary>
    public const double StraightM = 5;

    /// <summary>Turned this much since the last point (rad, 2°), and gone <see cref="TurnMinM"/>, there is another.</summary>
    public const double TurnRad = 2 * Math.PI / 180;

    /// <summary>The least way between two points in a bend (m).</summary>
    public const double TurnMinM = 0.3;

    /// <summary>Turned this much, a point whatever the way gone (rad, 6°): an implement that swings on the spot.</summary>
    public const double SwingRad = 6 * Math.PI / 180;

    /// <summary>Further than this from one tick to the next is no way driven (m): the run ends and another starts.</summary>
    public const double JumpM = 5;

    /// <summary>The most points kept (about 16 MB on a page). Past them the painted area goes on with no pattern.</summary>
    public const int MostPoints = 500_000;

    /// <summary>The most widths apart that can work at once (every other one of 64 sections).</summary>
    public const int MostSpans = 32;

    private const double SameSpanM = 0.001;

    private sealed class Run
    {
        public required float Left, Right;
        public required WorkTrailKind Kind;
        public readonly List<WorkTrailPoint> Points = new();
        public bool Open = true;
        public long ChangedAt;
    }

    private readonly object _lock = new();
    private readonly List<Run> _runs = new();
    private readonly List<Run> _open = new();
    private int _generation = 1;
    private long _version;
    private int _pointCount;
    private bool _dirty;

    // The implement at the last tick that worked, and at the last point kept.
    private double _nowE, _nowN, _nowHeading, _way;
    private double _keptHeading, _keptWay;

    /// <summary>Changes each time what a page has is no longer good: cleared, loaded, some of it erased.</summary>
    public int Generation { get { lock (_lock) return _generation; } }

    /// <summary>The runs and the points kept.</summary>
    public (int Runs, int Points) Count { get { lock (_lock) return (_runs.Count, _pointCount); } }

    /// <summary>
    /// The implement at this control tick: the middle of all its sections, its heading (rad) and the widths of it that
    /// are painting, from left to right (none: the runs end). Allocates only when a run starts or a point is kept.
    /// </summary>
    public void Step(double easting, double northing, double heading, ReadOnlySpan<WorkTrailSpan> working, WorkTrailKind kind)
    {
        lock (_lock)
        {
            if (working.Length == 0 && _open.Count == 0) return;
            if (!double.IsFinite(easting) || !double.IsFinite(northing) || !double.IsFinite(heading))
            {
                EndAll();
                return;
            }

            bool wasWorking = _open.Count > 0;
            if (wasWorking)
            {
                double dE = easting - _nowE, dN = northing - _nowN;
                double step = Math.Sqrt(dE * dE + dN * dN);
                // A jump, or the heading turned round (a tractor that backs up): not one piece with what was before.
                if (step > JumpM || Math.Abs(Turned(heading, _nowHeading)) > Math.PI / 2)
                {
                    EndAll();
                    wasWorking = false;
                }
                else if (working.Length == 0)
                {
                    EndAll();
                    return;
                }
                else
                {
                    if (!Same(working, kind)) Change(working, kind);
                    _way += dE * Math.Sin(heading) + dN * Math.Cos(heading) >= 0 ? step : -step;
                }
            }
            if (working.Length == 0) return;

            _nowE = easting; _nowN = northing; _nowHeading = heading;
            _version++;
            if (!wasWorking)
            {
                foreach (var span in working) Start(span, kind);
                Kept();
            }
            else
            {
                double gone = Math.Abs(_way - _keptWay);
                double turned = Math.Abs(Turned(heading, _keptHeading));
                if (gone >= StraightM || (turned >= TurnRad && gone >= TurnMinM) || turned >= SwingRad)
                {
                    if (_pointCount >= MostPoints) { EndAll(); return; }
                    foreach (var run in _open) Add(run);
                    Kept();
                }
            }
            foreach (var run in _open) run.ChangedAt = _version;
        }
    }

    /// <summary>Forgets it all (the applied area deleted, a field closed, another job's coverage). A run going on starts
    /// again at the next tick.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            if (_runs.Count == 0) return;
            _runs.Clear();
            StartOver();
        }
    }

    /// <summary>
    /// Takes out the pieces that lie on ground no longer painted, in the box given: <paramref name="painted"/> is asked
    /// every half metre of each piece, a third of a metre inside its edges. The piece goes whole and what is still painted
    /// of it is drawn plain. The runs going on end, and start again at the next tick. The ground is looked at off the lock,
    /// so the control tick never waits for a big area.
    /// </summary>
    public void Erase(double minE, double minN, double maxE, double maxN, Func<double, double, bool> painted)
    {
        Run[] before;
        int generation;
        lock (_lock)
        {
            EndAll(); // a run that has ended never changes
            before = _runs.ToArray();
            generation = _generation;
        }

        var kept = new List<Run>(before.Length);
        bool changed = false;
        foreach (var run in before)
        {
            var parts = new List<Run>();
            Run? part = null;
            bool cut = false;
            for (int i = 0; i + 1 < run.Points.Count; i++)
            {
                var a = run.Points[i];
                var b = run.Points[i + 1];
                if (Meets(run, a, b, minE, minN, maxE, maxN) && !IsPainted(run, a, b, painted))
                {
                    cut = true;
                    part = null;
                    continue;
                }
                if (part == null)
                {
                    part = new Run { Left = run.Left, Right = run.Right, Kind = run.Kind, Open = false };
                    part.Points.Add(a);
                    parts.Add(part);
                }
                part.Points.Add(b);
            }
            if (cut) { changed = true; kept.AddRange(parts); }
            else kept.Add(run);
        }
        if (!changed) return;

        lock (_lock)
        {
            if (generation != _generation) return; // cleared or loaded meanwhile: another trail
            EndAll();
            kept.AddRange(_runs.GetRange(before.Length, _runs.Count - before.Length)); // worked meanwhile
            _runs.Clear();
            _runs.AddRange(kept);
            StartOver();
        }
    }

    /// <summary>What changed since <paramref name="reader"/> last looked; null when nothing did.</summary>
    public WorkTrailUpdate? Read(WorkTrailReader reader)
    {
        lock (_lock)
        {
            bool startsOver = reader.Generation != _generation;
            if (!startsOver && reader.Version == _version) return null;
            if (startsOver) { reader.Sent.Clear(); reader.Version = -1; }
            var parts = new List<WorkTrailPart>();
            for (int i = 0; i < _runs.Count; i++)
            {
                var run = _runs[i];
                bool isNew = i >= reader.Sent.Count;
                if (!isNew && run.ChangedAt <= reader.Version) continue;
                int from = isNew ? 0 : reader.Sent[i];
                parts.Add(new WorkTrailPart(i, run.Left, run.Right, run.Kind, from,
                    run.Points.GetRange(from, run.Points.Count - from).ToArray(), run.Open ? Now() : null));
                if (isNew) reader.Sent.Add(run.Points.Count);
                else reader.Sent[i] = run.Points.Count;
            }
            reader.Generation = _generation;
            reader.Version = _version;
            if (!startsOver && parts.Count == 0) return null;
            return new WorkTrailUpdate(_generation, startsOver, parts);
        }
    }

    /// <summary>The runs as they are, for the job's file (<see cref="WorkTrailFile"/>): one going on up to now. Null when
    /// nothing changed since the last <see cref="Saved"/> and <paramref name="always"/> is not asked for.</summary>
    internal (IReadOnlyList<WorkTrailFile.Run> Runs, long Version)? ForSave(bool always)
    {
        lock (_lock)
        {
            if (!_dirty && !always) return null;
            var runs = new List<WorkTrailFile.Run>(_runs.Count);
            foreach (var run in _runs)
            {
                var points = new List<WorkTrailPoint>(run.Points.Count + 1);
                points.AddRange(run.Points);
                if (run.Open && Now() != run.Points[^1]) points.Add(Now());
                if (points.Count > 1) runs.Add(new WorkTrailFile.Run(run.Left, run.Right, run.Kind, points));
            }
            _dirty = false;
            return (runs, _version);
        }
    }

    /// <summary>The save of <see cref="ForSave"/> did not reach the disk: the next one writes it.</summary>
    internal void NotSaved() { lock (_lock) _dirty = true; }

    /// <summary>A job's trail as its file has it, in the place of this one.</summary>
    internal void Load(IReadOnlyList<WorkTrailFile.Run> runs)
    {
        lock (_lock)
        {
            _runs.Clear();
            foreach (var saved in runs)
            {
                var run = new Run { Left = saved.Left, Right = saved.Right, Kind = saved.Kind, Open = false };
                run.Points.AddRange(saved.Points);
                _runs.Add(run);
            }
            StartOver();
            if (_runs.Count > 0 && _runs[^1].Points.Count > 0) _way = _runs[^1].Points[^1].Way;
            _dirty = false; // as on the disk
        }
    }

    private WorkTrailPoint Now() => new((float)_nowE, (float)_nowN, (float)_nowHeading, (float)_way);

    private void Kept()
    {
        _keptHeading = _nowHeading;
        _keptWay = _way;
    }

    private void Start(WorkTrailSpan span, WorkTrailKind kind)
    {
        if (_pointCount >= MostPoints) return;
        var run = new Run { Left = (float)span.Left, Right = (float)span.Right, Kind = kind };
        _runs.Add(run);
        _open.Add(run);
        Add(run);
    }

    private void Add(Run run)
    {
        run.Points.Add(Now());
        run.ChangedAt = _version;
        _pointCount++;
        _dirty = true;
    }

    /// <summary>The same widths, worked the same way, as the runs going on.</summary>
    private bool Same(ReadOnlySpan<WorkTrailSpan> working, WorkTrailKind kind)
    {
        if (working.Length != _open.Count) return false;
        for (int i = 0; i < working.Length; i++)
            if (!IsFor(_open[i], working[i], kind)) return false;
        return true;
    }

    private static bool IsFor(Run run, WorkTrailSpan span, WorkTrailKind kind) =>
        run.Kind == kind && Math.Abs(run.Left - span.Left) < SameSpanM && Math.Abs(run.Right - span.Right) < SameSpanM;

    /// <summary>A section went on or off beside others that go on: the runs that are no more end where the implement was
    /// at the last tick, and the new ones start there, so no line shows between them.</summary>
    private void Change(ReadOnlySpan<WorkTrailSpan> working, WorkTrailKind kind)
    {
        _version++;
        var goOn = new List<Run>(working.Length);
        foreach (var span in working)
        {
            Run? same = null;
            foreach (var run in _open) if (IsFor(run, span, kind)) { same = run; break; }
            if (same != null) goOn.Add(same);
        }
        foreach (var run in _open)
            if (!goOn.Contains(run)) End(run);
        _open.Clear();
        foreach (var span in working)
        {
            Run? same = null;
            foreach (var run in goOn) if (IsFor(run, span, kind)) { same = run; break; }
            if (same != null) _open.Add(same);
            else Start(span, kind);
        }
    }

    private void End(Run run)
    {
        if (run.Points[^1] != Now()) Add(run);
        run.Open = false;
        run.ChangedAt = _version;
    }

    private void EndAll()
    {
        if (_open.Count == 0) return;
        _version++;
        foreach (var run in _open) End(run);
        _open.Clear();
    }

    /// <summary>What every page has is no longer good. Caller holds the lock.</summary>
    private void StartOver()
    {
        _open.Clear();
        _generation++;
        _version++;
        _dirty = true;
        _pointCount = 0;
        foreach (var run in _runs)
        {
            _pointCount += run.Points.Count;
            run.ChangedAt = _version;
        }
    }

    /// <summary>From one heading to another, the short way round (rad).</summary>
    private static double Turned(double to, double from) => Math.IEEERemainder(to - from, 2 * Math.PI);

    private static (double E, double N) PlaceOf(WorkTrailPoint a, WorkTrailPoint b, double t, double across)
    {
        double heading = a.Heading + Turned(b.Heading, a.Heading) * t;
        return (a.Easting + (b.Easting - a.Easting) * t + Math.Cos(heading) * across,
            a.Northing + (b.Northing - a.Northing) * t - Math.Sin(heading) * across);
    }

    private static bool Meets(Run run, WorkTrailPoint a, WorkTrailPoint b, double minE, double minN, double maxE, double maxN)
    {
        double e0 = double.MaxValue, e1 = double.MinValue, n0 = double.MaxValue, n1 = double.MinValue;
        for (int k = 0; k < 4; k++)
        {
            var (e, n) = PlaceOf(a, b, k >> 1, (k & 1) == 0 ? run.Left : run.Right);
            e0 = Math.Min(e0, e); e1 = Math.Max(e1, e); n0 = Math.Min(n0, n); n1 = Math.Max(n1, n);
        }
        return e0 <= maxE && e1 >= minE && n0 <= maxN && n1 >= minN;
    }

    private static bool IsPainted(Run run, WorkTrailPoint a, WorkTrailPoint b, Func<double, double, bool> painted)
    {
        const double Every = 0.5, Inside = 0.33;
        double from = run.Left + Inside, to = run.Right - Inside;
        if (to < from) from = to = (run.Left + run.Right) / 2.0;
        int across = 1 + (int)Math.Ceiling((to - from) / Every);
        double length = Math.Sqrt(Math.Pow(b.Easting - a.Easting, 2) + Math.Pow(b.Northing - a.Northing, 2));
        int along = 1 + (int)Math.Ceiling(length / Every);
        for (int i = 0; i < along; i++)
            for (int j = 0; j < across; j++)
            {
                var (e, n) = PlaceOf(a, b, (i + 0.5) / along, across == 1 ? from : from + (to - from) * j / (across - 1));
                if (!painted(e, n)) return false;
            }
        return true;
    }
}
