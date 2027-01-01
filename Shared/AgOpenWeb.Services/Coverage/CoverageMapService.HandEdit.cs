// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Threading;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Services.Interfaces;

namespace AgOpenWeb.Services.Coverage;

/// <summary>
/// The painted area fixed by hand (fork only): an area drawn on the map marked as painted, or its painting erased, and
/// that change taken back once (<c>CoverageHandEditService</c>). A tester's coverage was put right from files at least
/// seven times in a week (8 to 16 Dec 2026: a WORK sensor that let go on a slope left strips unpainted, a pass painted
/// while lifted, a day without RTK), with AgOpenWeb closed.
/// <para>The cells are the detection grid's (0.1 m), a cell taken when its centre is inside the area
/// (<see cref="CoverageAreaCount.ForEachRun"/>). A display pixel is painted, in the first zone's colour, when a cell
/// under it is painted and it was not; cleared when none is painted any more; a pixel already painted keeps its colour.
/// The work goes a display row at a time under the map's lock, so the 100 Hz control tick, which paints under the same
/// lock, waits a few microseconds and never the whole area. The worked area (the field card's Worked) grows by the
/// ground painted; an erase takes the ground erased off it, never below the ground still painted. The tiles touched are
/// saved by the next save; the screens get the whole coverage again (a full reload), as after a job loaded.</para>
/// <para>An erase takes worked area away, which painting never does: it moves <see cref="WorkedGeneration"/> and
/// <see cref="TimesCleared"/> on, so what judged ground worked by the map (the way through the headland, the U-turn
/// planner's worked stretches) judges it again, and the crisp edge lines inside the area go.</para>
/// <para><b>Thread.</b> The host loop calls <see cref="EditByHand"/> and <see cref="UndoHandEdit"/>
/// (<c>CoverageHandEditService</c>); every cell, pixel, count and edge line they change is changed under
/// <c>_coverageLock</c>, a display row at a time, as the control tick's painting is. A change's record
/// (<see cref="CoverageHandEdit"/>) is written once, before it is handed out; only its <c>Undone</c> is set later, under
/// the lock. <see cref="CanUndoHandEdit"/> is plain reads, for any thread.</para>
/// </summary>
public partial class CoverageMapService
{
    /// <inheritdoc/>
    public CoverageHandEdit? EditByHand(IReadOnlyList<IReadOnlyList<Vec2>> area,
        IReadOnlyList<IReadOnlyList<Vec2>>? clip, bool paint)
    {
        // The stretches of cells first, off the lock: geometry only.
        var runs = new List<(long Row, long From, long To)>();
        CoverageAreaCount.ForEachRun(BITMAP_CELL_SIZE, area, clip, (r, f, t) => runs.Add((r, f, t)));

        double displayCell;
        lock (_coverageLock)
        {
            // Painting gets a grid that holds it: a field with no boundary has none until the first fix makes one round
            // the tractor, and an area past the grid's edge grows it, as painting near the edge does.
            if (paint && runs.Count > 0)
            {
                long minRow = runs[0].Row, maxRow = runs[^1].Row, minFrom = long.MaxValue, maxTo = long.MinValue;
                foreach (var (_, from, to) in runs) { minFrom = Math.Min(minFrom, from); maxTo = Math.Max(maxTo, to); }
                double minE = minFrom * BITMAP_CELL_SIZE, maxE = maxTo * BITMAP_CELL_SIZE;
                double minN = minRow * BITMAP_CELL_SIZE, maxN = (maxRow + 1) * BITMAP_CELL_SIZE;
                if (!_fieldBoundsSet)
                    SetFieldBoundsCore(minE - EXPAND_AMOUNT, maxE + EXPAND_AMOUNT, minN - EXPAND_AMOUNT, maxN + EXPAND_AMOUNT);
                else
                    GrowBoundsToHold(minE - EXPAND_MARGIN, maxE + EXPAND_MARGIN, minN - EXPAND_MARGIN, maxN + EXPAND_MARGIN);
            }
            if (!_fieldBoundsSet || _detectionBits == null) return null;
            displayCell = _displayCellSize;
            _coverageGeneration++; // a snapshot walk under way starts again
        }

        var log = new EditLog();
        ApplyRuns(runs, paint, log, displayCell);

        long cells = log.CellsChanged;
        double changedSqM = cells * BITMAP_CELL_SIZE * BITMAP_CELL_SIZE;
        CoverageHandEdit edit;
        lock (_coverageLock)
        {
            // (the sections may have painted elsewhere between two rows: only what the edit itself adds is kept to undo)
            double workedBefore = Volatile.Read(ref _totalWorkedArea), worked = workedBefore;
            if (paint) worked += changedSqM;
            else worked = Math.Max(ActualAreaCovered, worked - changedSqM);
            Volatile.Write(ref _totalWorkedArea, worked);
            if (!paint && cells > 0)
            {
                PruneEdgesInside(area);
                _directionMarks.RemoveWhere(m => InsideRings(area, m.Easting, m.Northing));
                Interlocked.Increment(ref _workedGeneration);
                Interlocked.Increment(ref _timesCleared);
            }
            _coverageGeneration++;
            edit = new CoverageHandEdit(paint, cells, log.Changed.ToArray(), log.Display.ToArray(), displayCell,
                worked - workedBefore, worked, Interlocked.Read(ref _coveredCells), Volatile.Read(ref _workedGeneration));
        }
        if (!paint && cells > 0) EraseWorkTrail(runs);
        RaiseFullReload();
        return edit;
    }

    /// <inheritdoc/>
    public bool CanUndoHandEdit(CoverageHandEdit? edit) =>
        edit is { Undone: false }
        && edit.WorkedGenerationAfter == Volatile.Read(ref _workedGeneration)
        && edit.CoveredCellsAfter == Interlocked.Read(ref _coveredCells)
        && edit.WorkedAfter.Equals(Volatile.Read(ref _totalWorkedArea));

    /// <inheritdoc/>
    public bool UndoHandEdit(CoverageHandEdit edit)
    {
        double displayCell;
        lock (_coverageLock)
        {
            // Nothing painted, cleared or loaded since: the cells it changed are as it left them.
            if (!_fieldBoundsSet || _detectionBits == null || !CanUndoHandEdit(edit)) return false;
            edit.Undone = true;
            displayCell = _displayCellSize;
            _coverageGeneration++;
        }

        // The stretches it changed, each turned back; the pixels it cleared given their colours again (with the display
        // grid still at its cell size), then every pixel over them put in step with the cells.
        var runs = new List<(long Row, long From, long To)>(edit.Changed.Length / 3);
        for (int i = 0; i + 2 < edit.Changed.Length; i += 3)
            runs.Add((edit.Changed[i], edit.Changed[i + 1], edit.Changed[i + 2]));
        if (!edit.Painted && displayCell == edit.DisplayCellSize)
            RestoreDisplay(edit.Display);
        ApplyRuns(runs, !edit.Painted, new EditLog(), displayCell);

        lock (_coverageLock)
        {
            // What the edit added or took off, no more: the sections may be painting elsewhere meanwhile.
            Volatile.Write(ref _totalWorkedArea, Math.Max(0, Volatile.Read(ref _totalWorkedArea) - edit.WorkedChange));
            if (edit.Painted && edit.CellsChanged > 0)
            {
                Interlocked.Increment(ref _workedGeneration);
                Interlocked.Increment(ref _timesCleared);
            }
            _coverageGeneration++;
        }
        if (edit.Painted && edit.CellsChanged > 0) EraseWorkTrail(runs);
        RaiseFullReload();
        return true;
    }

    /// <summary>What an edit changed, as it goes: the cells (row, from, end; absolute cells) and the display pixels
    /// with the value each had (y, x, count, value: a run of one value; absolute pixels).</summary>
    private sealed class EditLog
    {
        public readonly List<int> Changed = new();
        public readonly List<int> Display = new();
        public long CellsChanged;

        public void AddCells(long row, long from, long to)
        {
            CellsChanged += to - from;
            int n = Changed.Count;
            // One stretch with the one just before it on the row when they touch.
            if (n >= 3 && Changed[n - 3] == row && Changed[n - 1] == from) { Changed[n - 1] = (int)to; return; }
            Changed.Add((int)row); Changed.Add((int)from); Changed.Add((int)to);
        }

        public void AddPixel(int y, int x, ushort value)
        {
            int n = Display.Count;
            if (n >= 4 && Display[n - 4] == y && Display[n - 3] + Display[n - 2] == x && Display[n - 1] == value)
            {
                Display[n - 2]++;
                return;
            }
            Display.Add(y); Display.Add(x); Display.Add(1); Display.Add(value);
        }
    }

    /// <summary>
    /// Paints (or clears) the cells of each stretch that are not (or are) painted, keeping the counts, the coverage's
    /// box and the tiles to save, then puts the display pixels over them in step. A display row at a time, each under
    /// the lock. The stretches come a row at a time, the rows going up (<see cref="CoverageAreaCount.ForEachRun"/>, or
    /// an edit's own log, kept in that order).
    /// </summary>
    private void ApplyRuns(List<(long Row, long From, long To)> runs, bool paint, EditLog log, double displayCell)
    {
        int i = 0;
        while (i < runs.Count)
        {
            long dy = DisplayIndexOf(runs[i].Row, displayCell);
            int j = i;
            while (j < runs.Count && DisplayIndexOf(runs[j].Row, displayCell) == dy) j++;
            lock (_coverageLock)
            {
                if (_detectionBits == null || !_fieldBoundsSet) return;
                // The sections painting near the edge grew the grid between two rows, and its display cells with it: the
                // rows left are taken by the new ones (looked at by the old size, their pixels were never put in step).
                if (_displayCellSize != displayCell)
                {
                    displayCell = _displayCellSize;
                    continue;
                }
                long minFrom = long.MaxValue, maxTo = long.MinValue;
                for (int k = i; k < j; k++)
                {
                    var (row, from, to) = runs[k];
                    ApplyRun(row, from, to, paint, log);
                    minFrom = Math.Min(minFrom, from);
                    maxTo = Math.Max(maxTo, to);
                }
                SyncDisplayRow((int)dy, minFrom, maxTo, log);
            }
            i = j;
            HandEditRowDone?.Invoke();
        }
    }

    /// <summary>For the tests: between two rows of an edit, off the lock, where the sections may paint.</summary>
    internal Action? HandEditRowDone { get; set; }

    private static long DisplayIndexOf(long cell, double displayCell) =>
        (long)Math.Floor((cell + 0.5) * BITMAP_CELL_SIZE / displayCell);

    /// <summary>One stretch of one row: the cells changed logged. Caller holds _coverageLock.</summary>
    private void ApplyRun(long row, long from, long to, bool paint, EditLog log)
    {
        var bits = _detectionBits!;
        var marginOnly = _marginOnlyBits; // painted or erased by hand, no longer a neighbour's margin (#1277)
        long localRow = row - _bitmapOriginN;
        if (localRow < 0 || localRow >= _bitmapHeight) return;
        long a = Math.Max(from - _bitmapOriginE, 0), b = Math.Min(to - _bitmapOriginE, _bitmapWidth);
        if (b <= a) return;
        long rowStart = localRow * _bitmapWidth;
        long changedFrom = -1, changedCount = 0;
        for (long c = a; c <= b; c++)
        {
            bool change = false;
            if (c < b)
            {
                long bit = rowStart + c;
                int byteIndex = (int)(bit >> 3);
                byte mask = (byte)(1 << (int)(bit & 7));
                bool was = (bits[byteIndex] & mask) != 0;
                if (marginOnly != null) marginOnly[byteIndex] &= (byte)~mask;
                if (paint && !was) { bits[byteIndex] |= mask; change = true; }
                else if (!paint && was) { bits[byteIndex] &= (byte)~mask; change = true; }
            }
            if (change)
            {
                if (changedFrom < 0) changedFrom = c;
                continue;
            }
            if (changedFrom < 0) continue;
            // The stretch changed ends here.
            long absFrom = changedFrom + _bitmapOriginE, absTo = c + _bitmapOriginE;
            log.AddCells(row, absFrom, absTo);
            changedCount += absTo - absFrom;
            for (long tx = absFrom >> CoverageTileStore.DetectTileShift; tx <= (absTo - 1) >> CoverageTileStore.DetectTileShift; tx++)
                _dirtyDetectTiles.Add(CoverageTileStore.Key((int)tx, (int)(row >> CoverageTileStore.DetectTileShift)));
            if (paint)
            {
                UpdateBounds((int)absFrom, (int)row);
                UpdateBounds((int)absTo - 1, (int)row);
            }
            changedFrom = -1;
        }
        if (changedCount == 0) return;
        _lastDetectTileKey = long.MinValue;
        if (paint)
        {
            _cellCountPerZone[0] = (_cellCountPerZone.TryGetValue(0, out long z) ? z : 0) + changedCount;
            Interlocked.Add(ref _coveredCells, changedCount);
        }
        else
        {
            // The grid keeps no zone for a cell: the counts are taken down zone by zone.
            long left = changedCount;
            foreach (var zone in new List<int>(_cellCountPerZone.Keys))
            {
                if (left <= 0) break;
                long take = Math.Min(left, _cellCountPerZone[zone]);
                _cellCountPerZone[zone] -= take;
                left -= take;
            }
            Interlocked.Add(ref _coveredCells, -changedCount);
        }
    }

    /// <summary>The display pixels of row <paramref name="dy"/> (absolute) over the cells
    /// [<paramref name="from"/>, <paramref name="to"/>) put in step with the cells: painted when one under it is and it
    /// is not, cleared when none is. Caller holds _coverageLock.</summary>
    private void SyncDisplayRow(int dy, long from, long to, EditLog log)
    {
        if (_displayPixels == null || from >= to) return;
        int localY = dy - _displayOriginY;
        if (localY < 0 || localY >= _displayHeight) return;
        int x0 = (int)DisplayIndexOf(from, _displayCellSize), x1 = (int)DisplayIndexOf(to - 1, _displayCellSize);
        var (cn0, cn1) = DetectionRange(dy);
        ushort colour = GetZoneColorRgb565(0);
        for (int x = x0; x <= x1; x++)
        {
            int localX = x - _displayOriginX;
            if (localX < 0 || localX >= _displayWidth) continue;
            var (ce0, ce1) = DetectionRange(x);
            bool any = false;
            for (int cn = cn0; cn < cn1 && !any; cn++)
            {
                long localRow = cn - _bitmapOriginN;
                if (localRow < 0 || localRow >= _bitmapHeight) continue;
                long a = Math.Max(ce0 - _bitmapOriginE, 0), b = Math.Min(ce1 - _bitmapOriginE, _bitmapWidth);
                if (b > a && CoverageAreaCount.CountBits(_detectionBits!, localRow * _bitmapWidth + a, localRow * _bitmapWidth + b) > 0)
                    any = true;
            }
            long index = (long)localY * _displayWidth + localX;
            ushort now = _displayPixels[index];
            ushort next = any ? (now == 0 ? colour : now) : (ushort)0;
            if (next == now) continue;
            log.AddPixel(dy, x, now);
            _displayPixels[index] = next;
            // Its ground starts again: what was painted twice there is no longer counted (#1306).
            if (ReferenceEquals(_againCountsFor, _displayPixels)) _againCounts![index] = 0;
            ExpandDirty(localX, localY);
            _dirtyDisplayTiles.Add(CoverageTileStore.Key(x >> CoverageTileStore.DisplayTileShift, dy >> CoverageTileStore.DisplayTileShift));
            _lastDisplayTileKey = long.MinValue;
        }
    }

    /// <summary>The pixels an erase cleared given their colours again (each still clear). A display row at a time
    /// under the lock.</summary>
    private void RestoreDisplay(int[] display)
    {
        int i = 0;
        while (i + 3 < display.Length)
        {
            int y = display[i];
            lock (_coverageLock)
            {
                for (; i + 3 < display.Length && display[i] == y; i += 4)
                {
                    if (_displayPixels == null) continue;
                    int localY = y - _displayOriginY;
                    if (localY < 0 || localY >= _displayHeight) continue;
                    int x = display[i + 1], count = display[i + 2];
                    ushort value = (ushort)display[i + 3];
                    for (int k = 0; k < count; k++)
                    {
                        int localX = x + k - _displayOriginX;
                        if (localX < 0 || localX >= _displayWidth) continue;
                        long index = (long)localY * _displayWidth + localX;
                        if (_displayPixels[index] != 0) continue;
                        _displayPixels[index] = value;
                        ExpandDirty(localX, localY);
                        _dirtyDisplayTiles.Add(CoverageTileStore.Key((x + k) >> CoverageTileStore.DisplayTileShift, y >> CoverageTileStore.DisplayTileShift));
                    }
                }
                _lastDisplayTileKey = long.MinValue;
            }
        }
    }

    /// <summary>The crisp edge lines' vertices inside an area erased taken out: the edge drawn round ground no longer
    /// painted. A vertex missing breaks its line there (<see cref="EmitPerimeterSide"/>), and a zone still painting whose
    /// last pair went lays its next one at once (<see cref="AccumulateEdge"/>). A vertex the walk had let go, with worked
    /// ground outside it, does not come back when that ground is erased: the page's cut keeps that edge sharp, as in a
    /// job opened again. Caller holds _coverageLock.</summary>
    private void PruneEdgesInside(IReadOnlyList<IReadOnlyList<Vec2>> area)
    {
        bool Inside(EdgeVertex v) =>
            InsideRings(area, (v.Edge.Easting + v.Other.Easting) * 0.5, (v.Edge.Northing + v.Other.Northing) * 0.5)
            || InsideRings(area, v.Edge.Easting, v.Edge.Northing) || InsideRings(area, v.Other.Easting, v.Other.Northing);

        var open = new Dictionary<EdgeRun, int>();
        foreach (var (zone, run) in _edgeRunByZone) open[run] = zone;
        int vertices = 0;
        foreach (var run in _edgeRuns)
        {
            int gone = run.LeftSide.RemoveAll(Inside) + run.RightSide.RemoveAll(Inside);
            vertices += run.LeftSide.Count + run.RightSide.Count;
            if (gone > 0 && open.TryGetValue(run, out int zone)
                && !(run.LeftSide.Count > 0 && run.LeftSide[^1].Index == run.Count - 1)
                && !(run.RightSide.Count > 0 && run.RightSide[^1].Index == run.Count - 1))
                _edgeGateLast.Remove(zone);
        }
        _edgeRuns.RemoveAll(run => run.LeftSide.Count + run.RightSide.Count == 0 && !open.ContainsKey(run));
        _edgeVertexCount = vertices;
    }

    /// <summary>Inside the rings, even-odd: a hole's ring inside the outer one is outside.</summary>
    private static bool InsideRings(IReadOnlyList<IReadOnlyList<Vec2>> rings, double x, double y)
    {
        bool inside = false;
        foreach (var ring in rings)
            if (ring is { Count: >= 3 }) inside ^= GeometryMath.IsPointInPolygon(ring, x, y);
        return inside;
    }

    private void RaiseFullReload() =>
        CoverageUpdated?.Invoke(this, new CoverageUpdatedEventArgs
        {
            TotalArea = TotalWorkedArea,
            PatchCount = PatchCount,
            AreaAdded = 0,
            IsFullReload = true,
        });
}

/// <summary>
/// A change of the painted area made by hand (fork only; <see cref="Interfaces.ICoverageMapService.EditByHand"/>): what
/// it changed, to take it back once (<see cref="Interfaces.ICoverageMapService.UndoHandEdit"/>), and the state of the map
/// it left, so it is taken back only while the map is still that one: nothing painted, cleared or loaded since.
/// </summary>
public sealed class CoverageHandEdit
{
    internal CoverageHandEdit(bool painted, long cellsChanged, int[] changed, int[] display, double displayCellSize,
        double workedChange, double workedAfter, long coveredCellsAfter, int workedGenerationAfter)
    {
        Painted = painted;
        CellsChanged = cellsChanged;
        Changed = changed;
        Display = display;
        DisplayCellSize = displayCellSize;
        WorkedChange = workedChange;
        WorkedAfter = workedAfter;
        CoveredCellsAfter = coveredCellsAfter;
        WorkedGenerationAfter = workedGenerationAfter;
    }

    /// <summary>True: the area was marked as painted; false: its painting was erased.</summary>
    public bool Painted { get; }

    /// <summary>The detection cells (0.1 m) it painted or erased.</summary>
    public long CellsChanged { get; }

    /// <summary>The ground it painted or erased, m².</summary>
    public double AreaSqM => CellsChanged * 0.01;

    internal int[] Changed { get; }
    internal int[] Display { get; }
    internal double DisplayCellSize { get; }
    /// <summary>What it added to the worked area, m² (under 0: an erase).</summary>
    internal double WorkedChange { get; }
    internal double WorkedAfter { get; }
    internal long CoveredCellsAfter { get; }
    internal int WorkedGenerationAfter { get; }
    internal bool Undone { get; set; }
}
