// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using AgOpenWeb.Models.Base;

namespace AgOpenWeb.Services.Coverage;

/// <summary>
/// The work trail (<see cref="WorkTrail"/>; fork only) goes with the painted area: cleared where the edge lines are
/// (<c>ClearEdges</c>), loaded and saved with the job's coverage, and taken off the ground erased by hand.
/// <para><b>Thread.</b> The trail guards its own state with its own lock (its class comment says who calls it). What is
/// kept here, the folder its file is in, is under <c>_coverageLock</c>: written by the thread that loads a job (the host
/// loop) and by the one that saves (the autosave's worker, or the host loop as a field closes, one at a time under
/// <c>_saveLock</c>). The file is written with <c>_coverageLock</c> let go, so the 100 Hz control tick never waits for
/// the disk.</para>
/// </summary>
public partial class CoverageMapService
{
    // The folder whose file the trail in memory is in step with, but for what was added since. Under _coverageLock.
    private string? _workTrailDirectory;

    /// <summary>The trail beside the job's coverage, when it changed. Never fails the coverage's save. Caller holds
    /// _saveLock.</summary>
    private void SaveWorkTrail(string dir, int? workedGeneration)
    {
        if (_workTrail == null) return;
        (IReadOnlyList<WorkTrailFile.Run> Runs, long Version)? save;
        lock (_coverageLock)
        {
            // A field closed: its trail is cleared, and that is not what the job's file should say.
            if (!_fieldBoundsSet || IsAnotherJobsNow(workedGeneration)) return;
            save = _workTrail.ForSave(always: dir != _workTrailDirectory);
            _workTrailDirectory = dir;
        }
        if (save == null) return;
        try
        {
            WorkTrailFile.Write(dir, save.Value.Runs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _workTrail.NotSaved();
            Console.WriteLine($"[Coverage] {WorkTrailFile.Name} not saved, tried again at the next save: {ex.Message}");
        }
    }

    /// <summary>The job's trail as its file has it (read before the lock). Caller holds _coverageLock.</summary>
    private void LoadWorkTrail(string dir, IReadOnlyList<WorkTrailFile.Run>? runs)
    {
        if (_workTrail == null || runs == null) return;
        _workTrail.Load(runs);
        _workTrailDirectory = dir;
    }

    /// <summary>The trail off the ground these stretches of cells no longer paint.</summary>
    private void EraseWorkTrail(List<(long Row, long From, long To)> runs)
    {
        if (_workTrail == null || runs.Count == 0) return;
        long minRow = long.MaxValue, maxRow = long.MinValue, minFrom = long.MaxValue, maxTo = long.MinValue;
        foreach (var (row, from, to) in runs)
        {
            minRow = Math.Min(minRow, row);
            maxRow = Math.Max(maxRow, row);
            minFrom = Math.Min(minFrom, from);
            maxTo = Math.Max(maxTo, to);
        }
        _workTrail.Erase(minFrom * BITMAP_CELL_SIZE, minRow * BITMAP_CELL_SIZE,
            maxTo * BITMAP_CELL_SIZE, (maxRow + 1) * BITMAP_CELL_SIZE, IsPointCovered);
    }
}
