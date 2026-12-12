// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;

namespace AgOpenWeb.Services.Fields;

/// <summary>
/// The field card's count since AgOpenWeb was opened (fork only): the seconds of work and the ground painted, over
/// every field and job worked since then. Each is counted as the job's own is (<see cref="JobPace"/>): work is the
/// tractor moving on or near the field, turns included (the card's Work time), and the ground is painted for the first
/// time in the job, so overlap counts once (the card's Actual), kept within what the implement's strips covered
/// (<see cref="WorkedSqM"/>, overlap counted each time: the card's Worked), as the card keeps Actual within Worked. It
/// is never saved: a new start of the app (a new backend) starts it from nothing. A tester asked for it (12 Dec 2026).
/// Immutable: <see cref="FieldProgressService"/> puts a new one in place in one write, so the web server's threads
/// never read the time of one sample beside the ground of another.
/// </summary>
public sealed record SessionWorkTotals(double WorkSeconds, double NewSqM, double WorkedSqM)
{
    /// <summary>Nothing yet.</summary>
    public static readonly SessionWorkTotals None = new(0, 0, 0);

    /// <summary>The ground painted, m², as the card shows it: painted for the first time (<see cref="NewSqM"/>), never
    /// more than the strips covered (<see cref="WorkedSqM"/>). A cell on the implement's edge counts as painted a little
    /// before its strip does; with no overlap the cells alone read some 3 % over (a 3 m implement, 0.1 m cells).</summary>
    public double PaintedSqM => Math.Min(NewSqM, WorkedSqM);

    /// <summary>These totals with what one sample of the job's pace added. A step that is no number or that went down
    /// (the applied area deleted, the pace started on another job) adds nothing: the work done stays done. The same
    /// object when nothing is added.</summary>
    public SessionWorkTotals Plus(double workSeconds, double newSqM, double workedSqM)
    {
        double w = Step(workSeconds), a = Step(newSqM), s = Step(workedSqM);
        return w == 0 && a == 0 && s == 0 ? this : new SessionWorkTotals(WorkSeconds + w, NewSqM + a, WorkedSqM + s);
    }

    private static double Step(double v) => double.IsFinite(v) && v > 0 ? v : 0;
}
