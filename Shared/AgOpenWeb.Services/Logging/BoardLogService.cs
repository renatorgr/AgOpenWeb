// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.Models.Boards;
using AgOpenWeb.Models.Timing;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Logging;

/// <summary>
/// The boards' own logs in the app's (fork only): the steer module, the board on the implement, the sprayer and the seed
/// drill modules (renatorgr/Boards) each keep only their last lines (60 on a Teensy, 12 on an ESP32), so what a board said
/// in the morning was gone by the time anyone looked. They send each line to UDP <see cref="Port"/> of the computer
/// AgOpenWeb runs on, and it goes into the app's log as <c>[Board] AiO tractor: ...</c>: the whole day's file and a bug
/// report have it beside what the app did. It only listens and writes down: nothing is sent, and no line changes anything.
/// <para>A board sends again the lines it still has when AgOpenWeb is heard (again): the ones already written are known by
/// their number and by when the board started, and left out; numbers that never came are said. A line older than
/// <see cref="OldMs"/> as it comes says its own time. A board that started again is said, as a restart in the field is what
/// one looks for.</para>
/// <para>What comes is text from the network: held to its length, its control characters taken out, at most
/// <see cref="MaxBoards"/> boards and <see cref="MaxLinesPerSecond"/> lines a second, the rest counted and said.</para>
/// <para><b>Thread.</b> The host loop owns the port: <see cref="Look"/> opens it, on its own timer started and stopped by
/// the backend. The receive task hands each datagram to <see cref="Take"/>, which keeps what is known of each board under
/// <c>_gate</c> and writes to the log.</para>
/// </summary>
public sealed class BoardLogService : IDisposable
{
    /// <summary>The port the boards send their lines to.</summary>
    public const int Port = 9991;

    /// <summary>A line this old as it comes says its own time, ms.</summary>
    public const uint OldMs = 2000;

    /// <summary>The most boards followed at once.</summary>
    public const int MaxBoards = 8;

    /// <summary>The highest rate of lines written, every board together (Hz): one board sends at 40 Hz at most as it sends its old ones.</summary>
    public const int MaxLinesPerSecond = 200;

    /// <summary>How often the port is tried again when it could not be opened.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    // A board's start worked out from two datagrams differs by the network's delay and its clock's error; two starts are
    // further apart than this, ms.
    private const long SameStartMs = 5000;

    private sealed class Board
    {
        public long StartedMs;   // on this computer's monotonic clock
        public uint Last;        // the last line written
        public long HeardMs;
    }

    private readonly IUiDispatcher _host;
    private readonly IUiTimer _timer;
    private readonly ILogger<BoardLogService> _logger;
    private readonly bool _loopbackOnly;
    private readonly IClock? _clock;
    private readonly object _gate = new();
    private readonly Dictionary<(IPAddress Address, string Name), Board> _boards = new();
    private long _second = long.MinValue;
    private int _inSecond, _leftOut;
    private Socket? _socket;                     // the host loop's, as what follows
    private CancellationTokenSource? _receiving;
    private bool _failed;

    public BoardLogService(IUiDispatcher host, IUiTimerFactory timers, ILogger<BoardLogService> logger,
        ILocalNetworkInfoProvider? network = null, IClock? clock = null)
    {
        _host = host;
        _logger = logger;
        _loopbackOnly = network?.LoopbackOnly ?? false;
        _clock = clock;
        _timer = timers.Create();
        _timer.Interval = RetryInterval;
        _timer.Tick += (_, _) => Look();
    }

    /// <summary>The port listened on. The tests take a free one (0).</summary>
    internal int ListenPort { get; init; } = Port;

    /// <summary>The port open now; 0 with none.</summary>
    internal int OpenPort => (_socket?.LocalEndPoint as IPEndPoint)?.Port ?? 0;

    /// <summary>The time of day (the tests set it).</summary>
    internal Func<DateTime> Now { get; init; } = () => DateTime.Now;

    private long NowMs
    {
        get { var c = _clock ?? Clock.Current; return (long)(c.GetTimestamp() * 1000.0 / c.Frequency); }
    }

    /// <summary>Opens the port, and tries again while it can't. Called once, on the host loop, by the backend.</summary>
    public void Start()
    {
        Look();
        _timer.Start();
    }

    /// <summary>The port let go, when the backend stops.</summary>
    public void Stop()
    {
        _timer.Stop();
        if (_socket == null) return;
        _receiving!.Cancel();
        _receiving.Dispose();
        _receiving = null;
        _socket.Dispose();
        _socket = null;
    }

    /// <summary>Opens the port when it is not, on the host loop.</summary>
    public void Look()
    {
        OwnerThread.Assert(_host, "The boards' log port");
        if (_socket != null) return;
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            socket.Bind(new IPEndPoint(_loopbackOnly ? IPAddress.Loopback : IPAddress.Any, ListenPort));
        }
        catch (SocketException ex)
        {   // another program (a second AgOpenWeb) has it: the boards' lines are not written, and nothing else is missing
            socket.Dispose();
            if (!_failed) _logger.LogInformation("[Board] UDP {Port} could not be opened, so the boards' own lines are not in this log: {Why}", ListenPort, ex.Message);
            _failed = true;
            return;
        }
        _failed = false;
        _socket = socket;
        _receiving = new CancellationTokenSource();
        var token = _receiving.Token;
        _ = Task.Run(() => ReceiveLoopAsync(socket, token));
    }

    private async Task ReceiveLoopAsync(Socket socket, CancellationToken token)
    {
        var buffer = new byte[1024];
        EndPoint any = new IPEndPoint(IPAddress.Any, 0);
        while (!token.IsCancellationRequested)
        {
            SocketReceiveFromResult got;
            try { got = await socket.ReceiveFromAsync(buffer, SocketFlags.None, any, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException)
            {   // one datagram's (too long, on Windows), or the port's own: not asked again without a breath
                if (token.IsCancellationRequested) return;
                await Task.Delay(100, CancellationToken.None).ConfigureAwait(false);
                continue;
            }
            if (got.RemoteEndPoint is IPEndPoint from) Take(buffer.AsSpan(0, got.ReceivedBytes), from.Address);
        }
    }

    /// <summary>One datagram, on the receive task. The tests hand theirs in.</summary>
    internal void Take(ReadOnlySpan<byte> datagram, IPAddress from)
    {
        if (!BoardLogLine.TryParse(datagram, out var line)) return;
        lock (_gate)
        {
            long now = NowMs;
            var key = (from, line.Name);
            long started = now - line.NowMs;
            if (!_boards.TryGetValue(key, out var board))
            {
                if (_boards.Count >= MaxBoards && !ForgetSilent(now)) return;
                _boards[key] = board = new Board { StartedMs = started };
                Write("{Name} at {Address}: its log from line {Number}", line.Name, from, line.Number);
            }
            else if (Math.Abs(started - board.StartedMs) > SameStartMs)
            {
                board.Last = 0;
                Write("{Name} at {Address}: the board started again at {At}", line.Name, from, Time(line.NowMs));
            }
            board.StartedMs = started;
            board.HeardMs = now;
            if (line.Number <= board.Last) return;       // sent again: written already
            if (!Allowed(now)) { _leftOut++; return; }
            if (board.Last > 0 && line.Number > board.Last + 1)
                Write("{Name}: {Count} lines did not come", line.Name, line.Number - board.Last - 1);
            board.Last = line.Number;
            if (line.AgeMs > OldMs) Write("{Name} (at {At}): {Text}", line.Name, Time(line.AgeMs), line.Text);
            else Write("{Name}: {Text}", line.Name, line.Text);
        }
    }

    // The time of day some ms ago.
    private string Time(uint agoMs) => Now().AddMilliseconds(-(double)agoMs).ToString("HH:mm:ss", CultureInfo.InvariantCulture);

#pragma warning disable CA2254 // the templates are this class's own
    private void Write(string template, params object?[] values) => _logger.LogInformation("[Board] " + template, values);
#pragma warning restore CA2254

    // No more than MaxLinesPerSecond a second; what was left out is said once the next second begins.
    private bool Allowed(long now)
    {
        long second = now / 1000;
        if (second != _second)
        {
            _second = second;
            _inSecond = 0;
            if (_leftOut > 0)
            {
                Write("{Count} lines left out: more than {Most} came in a second", _leftOut, MaxLinesPerSecond);
                _leftOut = 0;
            }
        }
        return ++_inSecond <= MaxLinesPerSecond;
    }

    // The board not heard for the longest gives its place, when that is over a minute.
    private bool ForgetSilent(long now)
    {
        (IPAddress, string)? oldest = null;
        long at = now - 60_000;
        foreach (var (key, board) in _boards)
            if (board.HeardMs < at) { at = board.HeardMs; oldest = key; }
        return oldest is { } k && _boards.Remove(k);
    }

    public void Dispose() => Stop();
}
