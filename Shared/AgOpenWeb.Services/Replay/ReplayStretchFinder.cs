// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

namespace AgOpenWeb.Services.Replay;

/// <summary>
/// Cuts one file of a day into the pieces driven without a break, as its rows go by. A piece ends where the rows stop for
/// <see cref="GapS"/>, where the tractor stands for <see cref="ParkedS"/>, and where its place jumps (another field, with
/// another plane; the simulator switched on, off or put somewhere else); one shorter than <see cref="MinS"/> or <see cref="MinMetres"/> is left
/// out.
/// </summary>
internal sealed class ReplayStretchFinder(ReplaySource source, int file)
{
    public const double GapS = 60, ParkedS = 300, MinS = 30, MinMetres = 20;
    /// <summary>A place further than this from the one before, and further than a tractor drives in the time between.</summary>
    private const double JumpM = 30, FastestMps = 20;
    /// <summary>A tractor this near the place it stopped at has not driven on; a step counted in the metres.</summary>
    private const double StillM = 1.0, StepM = 0.3;
    /// <summary>How long after it stopped a piece goes on, when the tractor then stands for good.</summary>
    private const double TailS = 5;

    private readonly List<ReplayStretch> _found = [];
    private bool _open, _parked, _simulator;
    private long _from, _to, _tailTo;
    private double _start, _last, _lastE, _lastN, _tailEnd;
    private double _stillE, _stillN, _stillT, _stepE, _stepN, _metres, _steered;

    public void Add(in ReplayRow row, long rowAt, long nextAt)
    {
        if (_open || _parked)
        {
            double dt = row.T - _last, far = Math.Sqrt(Square(row.E - _lastE) + Square(row.N - _lastN));
            bool jump = far > JumpM && far > FastestMps * Math.Abs(dt);
            if (dt > GapS || dt < -1 || jump || row.Simulator != _simulator)
            {
                Close(_last, _to);
                _parked = false;
            }
        }
        _last = row.T;
        _lastE = row.E;
        _lastN = row.N;
        bool moved = Square(row.E - _stillE) + Square(row.N - _stillN) > StillM * StillM;
        if (_parked && moved) _parked = false;
        if (_parked) return;
        if (!_open)
        {
            _open = true;
            _simulator = row.Simulator;
            _from = rowAt;
            _start = row.T;
            _metres = _steered = 0;
            _stepE = row.E;
            _stepN = row.N;
            moved = true;
        }
        _to = nextAt;
        if (moved)
        {
            _stillE = row.E;
            _stillN = row.N;
            _stillT = row.T;
        }
        if (row.T - _stillT <= TailS)
        {
            _tailTo = nextAt;
            _tailEnd = row.T;
        }
        else if (row.T - _stillT > ParkedS)
        {
            Close(_tailEnd, _tailTo);
            _parked = true;
            return;
        }
        double step = Math.Sqrt(Square(row.E - _stepE) + Square(row.N - _stepN));
        if (step < StepM) return;
        _metres += step;
        if (row.AutoSteer) _steered += step;
        _stepE = row.E;
        _stepN = row.N;
    }

    /// <summary>The pieces found, in the order they were driven; the file has been read to its end.</summary>
    public List<ReplayStretch> Finish()
    {
        Close(_last, _to);
        return _found;
    }

    private void Close(double end, long to)
    {
        if (_open && end - _start >= MinS && _metres >= MinMetres)
            _found.Add(new ReplayStretch(source, file, _from, to, _start, end, _metres, _steered, _simulator));
        _open = false;
    }

    private static double Square(double v) => v * v;
}
