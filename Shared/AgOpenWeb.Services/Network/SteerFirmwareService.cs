// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.Models;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.Network;

/// <summary>
/// Which firmware the steer module has (fork only): two settings do nothing with any firmware but the fork's own, and the
/// page locks them when the board connected has another one or an older build (<see cref="SteerFirmware"/>, js/own-firmware.js).
/// Asked of the module's own web page when it is heard, when it is heard again after a silence (a restart, an update) and
/// when it has another address; again every <see cref="AgainSeconds"/> while the answer is not that it takes them.
/// <list type="bullet">
/// <item>A module that does not answer in <see cref="Tries"/> tries has another firmware: the official one has no web
/// page.</item>
/// <item>No module heard for <see cref="ForgetSeconds"/>: not known, nothing locked.</item>
/// <item>A module on this computer (127.x: the harnesses' and the simulators' emulated ones) is never asked.</item>
/// </list>
/// <para>It only asks: nothing is sent to the module, and no setting is changed.</para>
/// <para><b>Thread.</b> The host loop owns its state: the look on its own timer, and each answer posted to it
/// (<see cref="OwnerThread"/> checks in debug and test builds). The asking runs on the thread pool and touches none of it.
/// What the web server's threads read is one object replaced whole (<see cref="View"/>).</para>
/// </summary>
public sealed class SteerFirmwareService
{
    /// <summary>The time between two looks, ms.</summary>
    public const int LookMs = 1000;
    /// <summary>Tries with no answer before it counts as another firmware.</summary>
    public const int Tries = 3;
    /// <summary>The time between two of those tries, s.</summary>
    public const double RetrySeconds = 5;
    /// <summary>The time before a firmware that does not take the settings is asked again, s.</summary>
    public const double AgainSeconds = 60;
    /// <summary>The module silent this long is no module, s.</summary>
    public const double ForgetSeconds = 10;

    private const int Port = 80;
    private const string Owner = "The steer module's firmware";
    private static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(3);

    private readonly IUdpCommunicationService _udp;
    private readonly IUiTimerFactory _timers;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<SteerFirmwareService> _logger;
    private readonly CancellationTokenSource _stop = new();
    private IUiTimer? _timer;
    private volatile SteerFirmware _view = SteerFirmware.Unknown;

    private string? _address;
    private bool _heard, _asking;
    private int _round, _misses;
    private double _askAt, _silentFrom;

    public SteerFirmwareService(IUdpCommunicationService udp, IUiTimerFactory timers, IUiDispatcher dispatcher,
        ILogger<SteerFirmwareService> logger)
    {
        _udp = udp;
        _timers = timers;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    /// <summary>The firmware of the module heard now (any thread).</summary>
    public SteerFirmware View => _view;

    /// <summary>Asks the module at an address; null is no answer. The tests give their own.</summary>
    internal Func<string, CancellationToken, Task<SteerFirmware?>> Ask { get; init; } = (address, ct) => AskAsync(address, Port, ct);

    /// <summary>An answer is on its way (the tests).</summary>
    internal bool IsAsking => _asking;

    /// <summary>The clock, s. The tests give their own.</summary>
    internal Func<double> Now { get; init; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>Starts looking (host loop).</summary>
    public void Start()
    {
        if (_timer != null || _stop.IsCancellationRequested) return;
        _timer = _timers.Create();
        _timer.Interval = TimeSpan.FromMilliseconds(LookMs);
        _timer.Tick += (_, _) => Look();
        _timer.Start();
    }

    /// <summary>The backend stops: no more looks, and an answer on its way is dropped.</summary>
    public void Stop()
    {
        _timer?.Stop();
        _stop.Cancel();
    }

    /// <summary>One look (host loop, the timer's; the tests call it).</summary>
    internal void Look()
    {
        OwnerThread.Assert(_dispatcher, Owner);
        double now = Now();
        string? address = _udp.GetModuleIpAddress(ModuleType.AutoSteer);
        if (!_udp.IsModuleHelloOk(ModuleType.AutoSteer) || !IPAddress.TryParse(address, out var ip) || IPAddress.IsLoopback(ip))
        {
            if (_heard) { _heard = false; _silentFrom = now; }
            else if (now - _silentFrom >= ForgetSeconds) Set(SteerFirmware.Unknown);
            return;
        }
        if (address != _address) Set(SteerFirmware.Unknown); // another board: its answer first
        if (!_heard || address != _address)
        {
            _heard = true;
            _address = address;
            _round++;
            _misses = 0;
            _askAt = now;
        }
        if (_asking || now < _askAt) return;
        _asking = true;
        int round = _round;
        var ct = _stop.Token;
        _ = Task.Run(async () =>
        {
            SteerFirmware? answer = null;
            try { answer = await Ask(address!, ct).ConfigureAwait(false); }
            catch (Exception ex) { _logger.LogDebug(ex, "[Steer module] Asking {Address} for its firmware failed", address); }
            _dispatcher.Post(() => Answered(round, answer));
        });
    }

    private void Answered(int round, SteerFirmware? answer)
    {
        OwnerThread.Assert(_dispatcher, Owner);
        _asking = false;
        if (_stop.IsCancellationRequested || round != _round) return; // the module before this one, or before its restart
        if (answer == null && ++_misses < Tries) { _askAt = Now() + RetrySeconds; return; }
        if (answer != null) _misses = 0;
        Set(answer ?? SteerFirmware.Another);
        _askAt = _view.Sides == SteerFirmwareSides.Taken ? double.PositiveInfinity : Now() + AgainSeconds;
    }

    private void Set(SteerFirmware firmware)
    {
        if (_view == firmware) return;
        _view = firmware;
        if (firmware.Sides == SteerFirmwareSides.Unknown) return;
        _logger.LogInformation("[Steer module] Firmware at {Address}: {Name}; left / right settings {Sides}", _address,
            firmware.Name.Length > 0 ? firmware.Name : "not AiO_WEB (no answer from its web page)", firmware.Sides switch
            {
                SteerFirmwareSides.Taken => "taken",
                SteerFirmwareSides.TooOld => "locked: an older build",
                _ => "locked: another firmware",
            });
    }

    /// <summary>The module's own page asked for its firmware: <c>/api/status</c>, or <c>/api/teensy</c> where the address is
    /// its Wi-Fi add-on's. Null when there is no answer in <see cref="AskTimeout"/>.</summary>
    internal static async Task<SteerFirmware?> AskAsync(string address, int port, CancellationToken ct)
    {
        using var handler = new SocketsHttpHandler { ConnectTimeout = AskTimeout, AllowAutoRedirect = false, UseProxy = false };
        using var http = new HttpClient(handler) { Timeout = AskTimeout, MaxResponseContentBufferSize = 64 * 1024 };
        http.DefaultRequestHeaders.ConnectionClose = true;
        try
        {
            foreach (string path in new[] { "/api/status", "/api/teensy" })
            {
                using var res = await http.GetAsync($"http://{address}:{port}{path}", ct).ConfigureAwait(false);
                if (res.IsSuccessStatusCode)
                    return SteerFirmware.Read(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            }
            return SteerFirmware.Another; // a web page of its own, and none of these
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return null; }
    }
}
