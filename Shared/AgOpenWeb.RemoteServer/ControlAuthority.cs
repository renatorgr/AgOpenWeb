// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

// Remote actuation authority (Phase 2 safety layer). A single client may hold
// "control" at a time; only the fresh holder's commands are honored by the hub
// (everyone else is an observer). Presence must be refreshed (heartbeat) within the
// deadman window or the hold is revoked. A socket drop or a stale hold fires
// Revoked → the host runs its failsafe (Phase 3: disengage what the remote
// actuated). All state behind a lock; touched from the hub (per-connection) and
// the broadcaster sweep.

namespace AgOpenWeb.RemoteServer;

public sealed class ControlAuthority
{
    // No presence for this long (ms) while holding → deadman revoke. The client
    // heartbeats at ~2 Hz, so 1.5 s tolerates a missed beat without nuisance loss.
    private const long DeadmanMs = 1500;

    // The seat kept for a screen that lost control by accident, at most this long (ms): the host frees it sooner,
    // when the work it left on has ended (ControlLossGrace: a 10 s grace, a U-turn landing). A bound for a host
    // that never does.
    private const long KeptSeatMaxMs = 90_000;

    private readonly object _lock = new();
    private Guid? _holder;
    private string _holderName = "";
    private long _lastPresenceTicks;
    // Each connection's screen (a browser tab, kept over a reload: control.screen), once it has said it.
    private readonly Dictionary<Guid, string> _screens = new();
    private string? _keptFor;
    private long _keptAt;

    // What the host is told of each change, in the order the changes were made: noted under the lock with the change,
    // told outside it, one thread at a time. Told from the state as it was then: a screen that took the seat between a
    // release and its telling had the host told "held" twice, and the work the last screen left on was never ended.
    private readonly record struct News(ControlStateDto State, string? Revoked = null, Guid Tripped = default, long SilentMs = 0);
    private static readonly ControlStateDto Nobody = new(false, "", "");
    private readonly Queue<News> _news = new();
    private readonly object _telling = new();

    /// <summary>Authority state changed (acquired / released / revoked). Carries the
    /// new state so the host can broadcast it and drive the native banner.</summary>
    public event Action<ControlStateDto>? Changed;

    /// <summary>Authority lost involuntarily (disconnect / deadman). The host runs
    /// its failsafe. Not raised on a voluntary Release.</summary>
    public event Action<string>? Revoked;

    /// <summary>The seat kept for a screen was freed (<see cref="FreeKeptSeat"/>, or it lapsed): any screen may take
    /// it now. Carries the state, to tell the screens; not a change of holder.</summary>
    public event Action<ControlStateDto>? SeatFreed;

    /// <summary>The screen the empty seat is kept for, or null.</summary>
    public string? KeptFor
    {
        get { lock (_lock) return _keptFor; }
    }

    /// <summary>The deadman revoked this connection's hold: no presence for this many ms.
    /// Raised before <see cref="Revoked"/>, for the log (the hub adds the link's state).</summary>
    public event Action<Guid, long>? DeadmanTripped;

    /// <summary>True when <paramref name="conn"/> holds control, fresh or not.</summary>
    public bool IsHolder(Guid conn)
    {
        lock (_lock) return _holder == conn;
    }

    public ControlStateDto Snapshot()
    {
        lock (_lock)
            return new ControlStateDto(_holder.HasValue, _holder?.ToString() ?? "", _holderName);
    }

    /// <summary>True only when <paramref name="conn"/> holds control AND its presence
    /// is fresh — the gate the hub applies to every restricted command.</summary>
    public bool HoldsFresh(Guid conn)
    {
        lock (_lock)
            return _holder == conn && (Environment.TickCount64 - _lastPresenceTicks) <= DeadmanMs;
    }

    /// <summary>Runs <paramref name="post"/> when <paramref name="conn"/> holds control, fresh; false when it does not.
    /// The look and the post are one step: control lost is told after it. Looked at first and posted after, a command
    /// could be put behind the end of control, and Free Drive went on with no screen (CodeRabbit on fork #913).
    /// <paramref name="post"/> only queues: the authority waits for it.</summary>
    public bool IfHoldsFresh(Guid conn, Action post)
    {
        lock (_lock)
        {
            if (!HoldsFresh(conn)) return false;
            post();
            return true;
        }
    }

    /// <summary>Take control. Granted if free or already held by this connection;
    /// denied if another connection holds it (first-come, single authority), or the empty seat is kept for
    /// another screen (#1221: the work its screen left on goes on, and only that screen picks it up).</summary>
    public bool Acquire(Guid conn, string name)
    {
        lock (_lock)
        {
            if (_holder.HasValue && _holder != conn) return false;
            if (_holder == null && _keptFor != null)
            {
                if (!_screens.TryGetValue(conn, out var screen) || screen != _keptFor) return false;
                _keptFor = null;
            }
            _holder = conn;
            _holderName = string.IsNullOrWhiteSpace(name) ? "Remote" : name.Trim();
            _lastPresenceTicks = Environment.TickCount64;
            _news.Enqueue(new(new ControlStateDto(true, _holder.ToString()!, _holderName)));
        }
        Tell();
        return true;
    }

    /// <summary>The screen this connection belongs to (a browser tab; the same over its reloads and new links). The
    /// seat kept for that screen goes to it: returns true when it took control so.</summary>
    public bool SetScreen(Guid conn, string screen)
    {
        if (string.IsNullOrEmpty(screen)) return false;
        lock (_lock)
        {
            _screens[conn] = screen;
            if (_holder.HasValue || _keptFor != screen) return false;
        }
        return Acquire(conn, "Browser");
    }

    /// <summary>The work the lost screen left on has ended: free its seat for any screen.</summary>
    public void FreeKeptSeat()
    {
        lock (_lock)
        {
            if (_keptFor == null) return;
            _keptFor = null;
        }
        SeatFreed?.Invoke(Snapshot());
    }

    /// <summary>Heartbeat — keeps a hold alive (deadman reset). No-op for non-holders.</summary>
    public void Refresh(Guid conn)
    {
        lock (_lock) { if (_holder == conn) _lastPresenceTicks = Environment.TickCount64; }
    }

    /// <summary>Voluntary release. No failsafe (the holder chose to let go).</summary>
    public void Release(Guid conn)
    {
        if (ClearIfHolder(conn)) Tell();
    }

    /// <summary>Socket dropped. If it held control, fire the failsafe.</summary>
    public void Drop(Guid conn)
    {
        bool held = ClearIfHolder(conn, lost: "client disconnected");
        lock (_lock) _screens.Remove(conn);
        if (held) Tell();
    }

    /// <summary>Called periodically by the broadcaster. Revokes a stale holder
    /// (deadman) and fires the failsafe. Returns true if it revoked one.</summary>
    public bool SweepStale()
    {
        bool revoked, lapsed;
        lock (_lock)
        {
            long now = Environment.TickCount64;
            long silent = now - _lastPresenceTicks;
            revoked = _holder.HasValue && silent > DeadmanMs;
            if (revoked)
            {
                var holder = _holder!.Value;
                Keep(holder, now);
                _holder = null; _holderName = "";
                _news.Enqueue(new(Nobody, "presence lost (deadman)", holder, silent));
            }
            lapsed = !revoked && _keptFor != null && now - _keptAt > KeptSeatMaxMs;
        }
        if (lapsed) FreeKeptSeat();
        if (revoked) Tell();
        return revoked;
    }

    /// <param name="lost">How it was lost by accident: the seat is kept for its screen. Null: let go on purpose.</param>
    private bool ClearIfHolder(Guid conn, string? lost = null)
    {
        lock (_lock)
        {
            if (_holder != conn) return false;
            if (lost != null) Keep(conn, Environment.TickCount64);
            _holder = null; _holderName = "";
            _news.Enqueue(new(Nobody, lost));
            return true;
        }
    }

    /// <summary>Tells what is noted, oldest first. A change made by a listener is told after the one it is hearing of.</summary>
    private void Tell()
    {
        if (Monitor.IsEntered(_telling)) return;
        lock (_telling)
        {
            while (true)
            {
                News n;
                lock (_lock)
                {
                    if (!_news.TryDequeue(out n)) return;
                }
                if (n.Tripped != default) DeadmanTripped?.Invoke(n.Tripped, n.SilentMs);
                if (n.Revoked != null) Revoked?.Invoke(n.Revoked);
                Changed?.Invoke(n.State);
            }
        }
    }

    /// <summary>Keep the seat for the screen of <paramref name="conn"/>, if it said which (under the lock). A connection
    /// that never did leaves the seat to any screen.</summary>
    private void Keep(Guid conn, long now)
    {
        _keptFor = _screens.TryGetValue(conn, out var screen) ? screen : null;
        _keptAt = now;
    }
}
