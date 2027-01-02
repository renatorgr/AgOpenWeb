// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json.Serialization;
using SharpIsoTerm;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Isobus;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.VirtualTerminal;

/// <summary>
/// The VT cards' terminals: SharpIsoTerm's terminal stack on the implement bus, one to four
/// terminals (AppSettings.VtCount; as displays in one cab, each implement choosing one), reached
/// through an AOW link gateway (AppSettings.VtGateway, TCP port 2323 unless given) or an slcan
/// adapter plugged into this device (AppSettings.VtAdapter, its serial port; it wins when set), or a CAN connection
/// on the network that several programs share (AppSettings.VtCanlink, Proemion's CANlink protocol, TCP port 30000 unless
/// given: a CANlink, can-tcp-hub, a steer-ready Teensy with its ISO-Bus hub on), so the terminals and
/// AOG-TaskController can use one connection.
/// Gateways announcing themselves on the network are listed for the gear (AowLinkBrowser); one
/// picked by name (AppSettings.VtGatewayName) is followed to a new address. Pools the
/// implements ask to keep are stored under VtPools in the data folder, by NAME and version
/// label, one store for all the terminals. The stack and the link each run their own thread
/// (the library's); this adds the held repeat of a key that is down. What an implement and the terminals say to
/// each other is kept for the bug report (IsobusTerminalRecorder), and an implement's screens taken, refused, loaded
/// but not let be shown (not selectable) or gone are in the log with the implement's address and, refused, the object
/// at fault, as is each change of the link (started, connected, not connected and why, in use by another terminal; 30 a
/// minute at most); the library's own lines come
/// from "info" up (its LogLevel 1): the VT version an implement asked for, how much it sent, the object types and
/// error codes of a refusal. They are few, a dozen for each implement that comes up.
/// </summary>
public sealed class VirtualTerminalService : IVirtualTerminalService, IDisposable
{
    private readonly ISettingsService _settings;
    private readonly ILogger<VirtualTerminalService>? _log;
    private readonly IsobusTerminalRecorder? _recorder;

    private readonly object _gate = new();      // the fields below
    private readonly object _connecting = new(); // one reconnect at a time
    private VirtualTerminalStack? _stack;
    private AowLink? _link;
    private SlcanLink? _adapter;
    private ProemionLink? _canlink;
    private KeyRepeater? _keys;
    private int _session, _count = 1;
    private bool _disposed;
    private string _gateway = "", _adapterPort = "", _canlinkAddress = "", _state = "off", _why = "", _gatewayName = "", _bus = "";
    private string[] _ports = [];
    private readonly AowLinkBrowser _browser = new();
    private FoundGateway[] _gateways = [];
    private double _rtt = double.NaN;
    private long _linkSentAt;
    private readonly object _linkLog = new(); // the three below
    private long _linkLinesFrom = long.MinValue;
    private int _linkLines, _linkLinesLeftOut;

    /// <summary>The clock the link's lines are counted by, in ms (tests set their own).</summary>
    internal Func<long> LinkLogClock { get; set; } = () => Environment.TickCount64;

    /// <summary>Lines about the link written in a minute at most: an adapter coming and going every second would push
    /// the rest of the log out (it keeps its last 10000 lines).</summary>
    internal const int LinkLinesPerMinute = 30;

    public event Action<int, string>? Message;
    public event Action<uint, int, int, byte[]>? Image;
    public event Action? InputRefused;

    public VirtualTerminalService(ISettingsService settings, ILogger<VirtualTerminalService>? log = null,
        IsobusTerminalRecorder? recorder = null)
    {
        _settings = settings;
        _log = log;
        _recorder = recorder;
    }

    public void Start()
    {
        _browser.Changed += OnGatewaysChanged;
        _browser.HandlerFailed += e => _log?.LogWarning(e, "VT gateway list handler failed");
        _browser.Start();
        Reconnect();
    }

    public void SetGateway(string gateway, string name = "")
    {
        _settings.Settings.VtGateway = gateway.Trim();
        _settings.Settings.VtGatewayName = gateway.Trim().Length == 0 ? "" : name.Trim();
        _settings.Settings.VtAdapter = "";
        _settings.Settings.VtCanlink = "";
        _settings.Save();
        Reconnect();
    }

    public void SetAdapter(string port)
    {
        _settings.Settings.VtAdapter = port.Trim();
        _settings.Settings.VtCanlink = "";
        _settings.Save();
        Reconnect();
    }

    public void SetCanlink(string address)
    {
        _settings.Settings.VtCanlink = address.Trim();
        _settings.Settings.VtAdapter = "";
        _settings.Save();
        Reconnect();
    }

    public void SetCount(int count)
    {
        count = Math.Clamp(count, 1, 4);
        if (count == _settings.Settings.VtCount) return;
        _settings.Settings.VtCount = count;
        _settings.Save();
        Reconnect();
    }

    public void RefreshPorts() => Task.Run(() =>
    {
        _browser.Refresh();
        var ports = ListPorts();
        lock (_gate) _ports = ports;
        PublishLink(force: true);
    });

    private string[] ListPorts()
    {
        try { return SerialPorts.List().ToArray(); }
        catch (Exception e)
        {
            _log?.LogDebug("VT serial ports: {Error}", e.Message);
            return [];
        }
    }

    private static string Address(AowLinkGateway g) =>
        g.Port == AowLink.DefaultPort ? g.Host : g.Host + ":" + g.Port.ToString(CultureInfo.InvariantCulture);

    // The gateways on the network changed. The one picked by name, seen at another address while
    // the terminal isn't connected: follow it there; seen at its address under a new name: rename.
    private void OnGatewaysChanged(IReadOnlyList<AowLinkGateway> list)
    {
        string state;
        lock (_gate)
        {
            _gateways = list.Select(g => new FoundGateway(g.Name, Address(g))).ToArray();
            state = _state;
        }
        var s = _settings.Settings;
        // Renamed on its own page: the same gateway at the same address, under a new name.
        bool onGateway = s.VtAdapter.Length == 0 && s.VtCanlink.Length == 0;
        var renamed = s.VtGatewayName.Length > 0 && onGateway && list.All(g => g.Name != s.VtGatewayName)
            ? list.FirstOrDefault(g => Address(g) == s.VtGateway) : null;
        if (renamed is not null)
        {
            _log?.LogInformation("VT gateway {Old} is now called {Name}", s.VtGatewayName, renamed.Name);
            s.VtGatewayName = renamed.Name;
            _settings.Save();
        }
        var moved = s.VtGatewayName.Length > 0 && onGateway && state != "connected"
            ? list.FirstOrDefault(g => g.Name == s.VtGatewayName && Address(g) != s.VtGateway) : null;
        if (moved is not null)
        {
            _log?.LogInformation("VT gateway {Name} is now at {Address}", moved.Name, Address(moved));
            s.VtGateway = Address(moved);
            _settings.Save();
            Reconnect();
        }
        else PublishLink(force: true);
    }

    // On a worker: stopping the old stack waits for a pool parsing.
    private void Reconnect()
    {
        var s = _settings.Settings;
        string gateway = s.VtGateway, adapter = s.VtAdapter, canlink = s.VtCanlink;
        int count = s.VtCount;
        Task.Run(() => Connect(gateway, adapter, canlink, count));
    }

    public void Key(int terminal, bool button, ushort objectId, VtKeyAction action) =>
        Key((terminal, button ? VtKey.Button : VtKey.SoftKey, objectId), action);

    public void AcknowledgeAlarm(int terminal, VtKeyAction action) => Key((terminal, VtKey.AlarmAck, 0), action);

    private void Key((int Terminal, VtKey Kind, ushort Id) key, VtKeyAction action)
    {
        var keys = Keys();
        if (keys is null) return;
        if (action == VtKeyAction.Press) keys.Press(key);
        else keys.Release(key, aborted: action == VtKeyAction.Abort);
    }

    public void Select(int terminal, ushort objectId) => Call(terminal, vt => vt.SelectAsync(objectId, open: true));
    public void SetNumber(int terminal, ushort objectId, uint value) => Call(terminal, vt => vt.SetNumberAsync(objectId, value), Entered);
    public void SetString(int terminal, ushort objectId, string text) => Call(terminal, vt => vt.SetStringAsync(objectId, text), Entered);
    public void Escape(int terminal) => Call(terminal, vt => vt.EscapeAsync());
    public void Activate(int terminal, ulong name) => Call(terminal, vt => vt.ActivateAsync(name));
    public void AbortKeys() => Keys()?.AbortAll();

    private KeyRepeater? Keys() { lock (_gate) return _keys; }

    private void Entered(InputResult r)
    {
        if (r == InputResult.Invalid) InputRefused?.Invoke();
    }

    private void Call<T>(int terminal, Func<SharpIsoTerm.VirtualTerminal, Task<T>> call, Action<T>? then = null)
    {
        VirtualTerminalStack? stack;
        lock (_gate) stack = _stack;
        if (stack is not null && terminal >= 0 && terminal < stack.Terminals.Count) Observe(call(stack.Terminals[terminal]), then);
    }

    private void Observe<T>(Task<T> call, Action<T>? then = null) =>
        call.ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) then?.Invoke(t.Result);
            else _log?.LogDebug("VT call failed: {Error}", t.Exception?.GetBaseException().Message);
        }, TaskScheduler.Default);

    // ── The terminals and their link ───────────────────────────────────────────────────────

    // The adapter wins over the shared connection, and that over the gateway.
    private void Connect(string gateway, string adapter, string canlink, int count)
    {
        lock (_connecting)
        {
            VirtualTerminalStack? oldStack;
            AowLink? oldLink;
            SlcanLink? oldAdapter;
            ProemionLink? oldCanlink;
            KeyRepeater? oldKeys;
            lock (_gate)
            {
                oldStack = _stack; oldLink = _link; oldAdapter = _adapter; oldCanlink = _canlink; oldKeys = _keys;
                _stack = null; _link = null; _adapter = null; _canlink = null; _keys = null;
            }
            // Keys released first, then the link, then the terminals (the library's order).
            oldKeys?.AbortAll();
            oldLink?.Stop();
            oldAdapter?.Stop();
            oldCanlink?.Stop();
            oldStack?.Stop();
            if (_disposed) return;

            count = Math.Clamp(count, 1, 4);
            if (adapter.Length > 0) canlink = "";
            bool any = adapter.Length > 0 || canlink.Length > 0 || gateway.Length > 0;
            var ports = ListPorts();
            bool wasOff;
            lock (_gate)
            {
                _session++;
                _count = count;
                _gateway = gateway;
                _adapterPort = adapter;
                _canlinkAddress = canlink;
                _ports = ports;
                wasOff = _state == "off";
                _state = any ? "connecting" : "off";
                _why = _gatewayName = _bus = "";
                _rtt = double.NaN;
            }
            // A new stack: its terminals start again from nothing, and the implements send their screens again.
            if (any)
                WriteLinkLine(LogLevel.Information, $"VT link: {(count == 1 ? "1 terminal" : $"{count} terminals")} started, on {Via(adapter, canlink, gateway, "", connected: false)}");
            else if (!wasOff) WriteLinkLine(LogLevel.Information, "VT link: off");
            PublishLink(force: true);
            if (adapter.Length > 0) ConnectAdapter(adapter, count);
            else if (canlink.Length > 0) ConnectCanlink(canlink, count);
            else if (gateway.Length > 0) ConnectGateway(gateway, count);
        }
    }

    /// <summary>Stops the terminals and their link: the backend is stopping. On Android and iOS
    /// the process outlives the backend, and the library allows one stack per process.</summary>
    public void Dispose()
    {
        _disposed = true;
        _browser.Stop();
        Connect("", "", "", 1);
    }

    /// <summary>Loads the library's native part, or throws (tests set their own). Called on the thread that starts the
    /// terminals, where a failure is caught and said on the card: before 0.1.7 the library loaded it first on a thread of
    /// its own, and one that can't be loaded there (the Linux library in the Android app, 31 Dec 2026) closed the whole
    /// app, again at every start as the adapter chosen is kept.</summary>
    internal Action LoadNativeLibrary { get; set; } = () => SharpIsoTerm.Interop.IsoShim.isoshim_version();

    internal const int NoObjectKnown = 0xFFFF; // the library's "no object at fault is known"

    internal VirtualTerminalStack NewStack(FrameSender send, Func<bool> isConnected, int count, byte packetsPerCts = 0,
        IPoolStore? store = null)
    {
        LoadNativeLibrary();
        var stack = new VirtualTerminalStack(new VirtualTerminalOptions
        {
            Send = _recorder is not { } recorder ? send : (channel, id, data, extended) =>
            {
                if (isConnected()) recorder.Sent(channel, id, data, extended); // with the link down it goes nowhere
                send(channel, id, data, extended);
            },
            PacketsPerCts = packetsPerCts,
            Store = store ?? new FilePoolStore(Path.Combine(AppDataRoot.Documents, "VtPools")),
            Count = count,
            PhysicalKeys = 12, // two columns of six, as newer terminals have
            // 0 debug, 1 info, 2 warning, 3 error, 4 critical. Information, not Debug: the log keeps far more of those.
            LogLevel = 1,
            Log = (level, text) => _log?.Log(level switch
            {
                >= 3 => LogLevel.Error,
                2 => LogLevel.Warning,
                1 => LogLevel.Information,
                _ => LogLevel.Debug,
            }, "{Text}", text),
        });
        foreach (var vt in stack.Terminals)
        {
            int index = vt.Index;
            vt.Message += json => Message?.Invoke(index, json);
            vt.Image += img => Image?.Invoke(img.Id, img.Width, img.Height, img.Rgba);
            // Beside the library's own line, which has the error codes but not which of the terminals it was.
            vt.PoolLoaded += (address, objects) => _log?.LogInformation(
                "VT {Terminal}: screens of implement 0x{Address:X2} taken, {Objects} objects", index + 1, address, objects);
            vt.PoolRejected += (address, objectId) => _log?.LogWarning(
                "VT {Terminal}: screens of implement 0x{Address:X2} refused at object {Object}", index + 1, address,
                objectId == NoObjectKnown ? "not known" : objectId.ToString(CultureInfo.InvariantCulture));
            vt.ImplementLost += (address, reason) => _log?.LogWarning(
                "VT {Terminal}: implement 0x{Address:X2} gone ({Reason})", index + 1, address,
                reason == 0 ? "silent" : reason == 1 ? "it started again" : reason == 2 ? "a key or an input left unanswered" : "reason " + reason.ToString(CultureInfo.InvariantCulture));
            // Screens loaded that the implement does not let be shown (not selectable): the card says so, and the log
            // once each time it comes to that (fork #830, #832: a sprayer waiting for the terminal's answer on the
            // language, which never came). By the implement's NAME, on the stack's thread only.
            var hidden = new HashSet<ulong>();
            vt.WorkingSetsChanged += (_, list) =>
            {
                foreach (var ws in list)
                {
                    bool now = ws.State == PoolState.Ready && ws.Selectable == false;
                    if (now && hidden.Add(ws.Name))
                        _log?.LogWarning("VT {Terminal}: screens of implement 0x{Address:X2} loaded, but it does not let them be shown (not selectable)",
                            index + 1, ws.Address);
                    else if (!now && hidden.Remove(ws.Name) && ws.State == PoolState.Ready)
                        _log?.LogInformation("VT {Terminal}: implement 0x{Address:X2} now lets its screens be shown", index + 1, ws.Address);
                }
                hidden.RemoveWhere(name => !list.Any(ws => ws.Name == name));
            };
        }
        stack.HandlerFailed += e => _log?.LogWarning(e, "VT handler failed");
        return stack;
    }

    // An slcan adapter on this device: no round trip or bus state to show; "connecting" while it
    // isn't there, with why (not plugged in, waiting for permission).
    private void ConnectAdapter(string adapter, int count)
    {
        try
        {
            var link = new SlcanLink(adapter);
            // An implement's upload 16 frames at a time, not 255: a USB adapter's reads (Android's
            // most) fall behind a long burst on a full bus, and a frame lost aborts the upload.
            var stack = NewStack(link.Send, () => link.IsConnected, count, packetsPerCts: 16);
            if (_recorder is { } recorder)
                link.FrameReceived += (channel, id, data, extended, _) => recorder.Received(channel, id, data, extended);
            stack.Attach(link);
            link.HandlerFailed += e => _log?.LogWarning(e, "VT adapter handler failed");
            link.Connected += info => SetLink("connected", "", info);
            link.Disconnected += (why, text) => SetLink("connecting", text.Length > 0 ? $"{why}: {text}" : why.ToString(), null);
            link.OpenFailed += why => SetLink("connecting", why, null);
            stack.Start();
            link.Start();
            lock (_gate) { _stack = stack; _adapter = link; _keys = new KeyRepeater(stack, Observe); }
        }
        catch (Exception e)
        {
            // No native library for this runtime, another stack in the process, ...
            _log?.LogError(e, "VT could not start");
            SetLink("failed", e.GetBaseException().Message, null);
        }
    }

    /// <summary>"host" or "host:port"; what follows the colon is a port only when it is one (1 to 65535).</summary>
    internal static (string Host, int Port) HostAndPort(string address, int defaultPort)
    {
        int colon = address.LastIndexOf(':');
        return colon > 0 && int.TryParse(address[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            && port is > 0 and <= 65535
            ? (address[..colon], port) : (address, defaultPort);
    }

    // A CAN connection on the network that several programs share: each program its own connection (on a Teensy its own
    // port, where a second program on the same one takes its place). No round trip to show; the device's own errors are.
    private void ConnectCanlink(string address, int count)
    {
        var (host, port) = HostAndPort(address, ProemionLink.DefaultPort);
        try
        {
            var link = new ProemionLink(host, port);
            var stack = NewStack(link.Send, () => link.IsConnected, count);
            if (_recorder is { } recorder)
                link.FrameReceived += (channel, id, data, extended, _) => recorder.Received(channel, id, data, extended);
            stack.Attach(link);
            link.HandlerFailed += e => _log?.LogWarning(e, "VT CANlink handler failed");
            link.Connected += info => SetLink("connected", "", info);
            void Down(LinkCloseReason why, string text) =>
                SetLink("connecting", text.Length > 0 ? $"{why}: {text}" : why.ToString(), null);
            link.Disconnected += Down;
            link.ConnectFailed += Down;
            // On connecting and at each change: a bus with nobody on it, frames lost.
            link.ErrorStatusReceived += (errors, _) =>
            {
                bool changed;
                string bus = errors == ProemionErrors.None ? "" : errors.ToString();
                lock (_gate) { changed = _bus != bus; _bus = bus; }
                if (!changed) return;
                WriteLinkLine(bus.Length > 0 ? LogLevel.Warning : LogLevel.Information,
                    bus.Length > 0 ? $"VT link: the CANlink at {address} reports {bus}" : $"VT link: the CANlink at {address} reports no errors");
                PublishLink(force: true);
            };
            stack.Start();
            link.Start();
            lock (_gate) { _stack = stack; _canlink = link; _keys = new KeyRepeater(stack, Observe); }
        }
        catch (Exception e)
        {
            // No native library for this runtime, another stack in the process, ...
            _log?.LogError(e, "VT could not start");
            SetLink("failed", e.GetBaseException().Message, null);
        }
    }

    private void ConnectGateway(string gateway, int count)
    {
        var (host, port) = HostAndPort(gateway, AowLink.DefaultPort);
        try
        {
            var link = new AowLink(host, port, name: "AgOpenWeb on " + DeviceName());
            var stack = NewStack(link.Send, () => link.IsConnected, count);
            if (_recorder is { } recorder)
                link.FrameReceived += (channel, id, data, extended, _) => recorder.Received(channel, id, data, extended);
            stack.Attach(link);
            link.HandlerFailed += e => _log?.LogWarning(e, "VT link handler failed");
            link.Connected += info => SetLink("connected", "", info.Name);
            // Down, or a try that never came up (refused while another terminal has the gateway: said
            // by its name, "in use by AgOpenWeb on ..."). Tries repeat every 250 ms on a gateway that
            // isn't there, so only a change is sent on.
            void Down(LinkCloseReason why, string text)
            {
                var (state, said) = why == LinkCloseReason.Busy
                    ? ("busy", text.StartsWith("in use by ", StringComparison.Ordinal) ? text[10..] : text)
                    : ("connecting", text.Length > 0 ? $"{why}: {text}" : why.ToString());
                lock (_gate) if (_state == state && _why == said) return;
                SetLink(state, said, null);
            }
            link.Disconnected += Down;
            link.ConnectFailed += Down;
            link.RoundTrip += ms => { lock (_gate) _rtt = ms; PublishLink(force: false); };
            link.StatusReceived += st => { lock (_gate) _bus = st.State.ToString(); PublishLink(force: false); };

            stack.Start();
            link.Start();
            lock (_gate) { _stack = stack; _link = link; _keys = new KeyRepeater(stack, Observe); }
        }
        catch (Exception e)
        {
            // No native library for this runtime, another stack in the process, ...
            _log?.LogError(e, "VT could not start");
            SetLink("failed", e.GetBaseException().Message, null);
        }
    }

    // This device, for the gateway's page and for another terminal refused while this one has it.
    private static string DeviceName()
    {
        try
        {
#if ANDROID
            return Android.OS.Build.Model ?? "Android";
#elif IOS
            return UIKit.UIDevice.CurrentDevice.Name;
#else
            return Environment.MachineName;
#endif
        }
        catch (Exception)
        {
            return "this device";
        }
    }

    internal void SetLink(string state, string why, string? gatewayName)
    {
        bool changed;
        string adapter, canlink, gateway, name;
        lock (_gate)
        {
            changed = _state != state || _why != why;
            _state = state;
            _why = why;
            if (gatewayName is not null) _gatewayName = gatewayName;
            if (state != "connected") _rtt = double.NaN;
            adapter = _adapterPort; canlink = _canlinkAddress; gateway = _gateway; name = _gatewayName;
        }
        if (changed && LinkLine(state, why, adapter, gateway, name, canlink) is { } line) WriteLinkLine(line.Level, line.Text);
        PublishLink(force: true);
    }

    /// <summary>What the log says of the link come to this state, or null for none ("failed": the line beside the
    /// exception says it). A bug report said nothing of an adapter that came and went (fork #830, #832).</summary>
    internal static (LogLevel Level, string Text)? LinkLine(string state, string why, string adapter, string gateway,
        string gatewayName, string canlink = "")
    {
        string via = Via(adapter, canlink, gateway, gatewayName, connected: state == "connected");
        return state switch
        {
            "connected" => (LogLevel.Information, $"VT link: connected to {via}"),
            "connecting" when why.Length == 0 => (LogLevel.Information, $"VT link: connecting to {via}"),
            "connecting" => (LogLevel.Warning, $"VT link: not connected to {via} ({why})"),
            "busy" => (LogLevel.Warning, $"VT link: {via} in use by {why}"),
            "off" => (LogLevel.Information, "VT link: off"),
            _ => null,
        };
    }

    // The adapter and the CANlink by their port or address (connected: by what they said of themselves too), the gateway
    // by its name and address.
    private static string Via(string adapter, string canlink, string gateway, string gatewayName, bool connected) =>
        adapter.Length > 0 ? connected && gatewayName.Length > 0 ? "the CAN adapter " + gatewayName : "the CAN adapter on " + adapter
        : canlink.Length > 0 ? "the CANlink at " + (connected && gatewayName.Length > 0 ? gatewayName : canlink)
        : gatewayName.Length > 0 ? $"the gateway {gatewayName} at {gateway}" : "the gateway at " + gateway;

    // At most LinkLinesPerMinute a minute; the ones left out are counted in the first line of the next minute.
    private void WriteLinkLine(LogLevel level, string text)
    {
        if (_log is null) return;
        int leftOut;
        lock (_linkLog)
        {
            long now = LinkLogClock();
            if (_linkLinesFrom == long.MinValue || now - _linkLinesFrom >= 60_000)
            {
                _linkLinesFrom = now;
                _linkLines = 0;
            }
            if (_linkLines >= LinkLinesPerMinute)
            {
                _linkLinesLeftOut++;
                return;
            }
            _linkLines++;
            leftOut = _linkLinesLeftOut;
            _linkLinesLeftOut = 0;
        }
        if (leftOut > 0)
            _log.LogWarning("VT link: {Count} more changes of the link not written in the minute before", leftOut);
        _log.Log(level, "{Text}", text);
    }

    // The link message: on any change of state, and with the round trip and the bus state at
    // most every 2 s (the gateway reports both every second). "session" changes with every new
    // stack: the cards then drop the old one's pictures and screens. "count": the terminals, one
    // card each. "adapter": the serial port when an adapter on this device is used instead of the
    // gateway; "canlink": the address of a CAN connection shared on the network, when that is used;
    // "ports": the serial ports there are, for choosing one; "adapters": false where an
    // app can't reach a USB adapter (iOS), so the gear offers only the gateway. "gatewayName": the
    // gateway's announced name when it was picked from "gateways", the ones found on the network.
    private void PublishLink(bool force)
    {
        string json;
        lock (_gate)
        {
            long now = Environment.TickCount64;
            if (!force && now - _linkSentAt < 2000) return;
            _linkSentAt = now;
            json = System.Text.Json.JsonSerializer.Serialize(new LinkMessage("link", _session, _count, _gateway,
                _settings.Settings.VtGatewayName, _gateways, _adapterPort, _canlinkAddress, _ports, !OperatingSystem.IsIOS(),
                _state, _why, _gatewayName, double.IsNaN(_rtt) ? null : Math.Round(_rtt, 1), _bus), LinkJsonContext.Default.LinkMessage);
        }
        Message?.Invoke(-1, json);
    }

    /// <summary>What was pressed: a soft key, a button on the mask, or the terminal's own ACK key (no object of the
    /// implement's).</summary>
    internal enum VtKey { SoftKey, Button, AlarmAck }

    /// <summary>A key's press, a held about every 200 ms while it is down (ISO 11783-6), and its
    /// release or abort. From SharpIsoTerm's integration guide.</summary>
    internal sealed class KeyRepeater(VirtualTerminalStack stack, Action<Task<bool>, Action<bool>?> observe)
    {
        private sealed class Down { public Timer? Timer; }
        private readonly Dictionary<(int Terminal, VtKey Kind, ushort Id), Down> _down = new();

        private void Send((int Terminal, VtKey Kind, ushort Id) key, KeyState state)
        {
            if (key.Terminal < 0 || key.Terminal >= stack.Terminals.Count) return;
            var vt = stack.Terminals[key.Terminal];
            observe(key.Kind switch
            {
                VtKey.Button => vt.ButtonAsync(key.Id, state),
                VtKey.AlarmAck => vt.AcknowledgeAlarmAsync(state),
                _ => vt.SoftKeyAsync(key.Id, state),
            }, null);
        }

        public void Press((int Terminal, VtKey Kind, ushort Id) key)
        {
            lock (_down)
            {
                if (_down.ContainsKey(key)) return;
                var d = new Down();
                _down[key] = d;
                Send(key, KeyState.Pressed);
                d.Timer = new Timer(_ =>
                {
                    lock (_down)
                        if (_down.TryGetValue(key, out var now) && now == d) Send(key, KeyState.Held);
                }, null, 200, 200);
            }
        }

        public void Release((int Terminal, VtKey Kind, ushort Id) key, bool aborted)
        {
            lock (_down)
            {
                if (!_down.Remove(key, out var d)) return;
                d.Timer?.Dispose();
                Send(key, aborted ? KeyState.Aborted : KeyState.Released);
            }
        }

        public void AbortAll()
        {
            lock (_down)
            {
                foreach (var (key, d) in _down)
                {
                    d.Timer?.Dispose();
                    Send(key, KeyState.Aborted);
                }
                _down.Clear();
            }
        }
    }
}

internal sealed record LinkMessage(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("session")] int Session,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("gateway")] string Gateway,
    [property: JsonPropertyName("gatewayName")] string GatewayName,
    [property: JsonPropertyName("gateways")] FoundGateway[] Gateways,
    [property: JsonPropertyName("adapter")] string Adapter,
    [property: JsonPropertyName("canlink")] string Canlink,
    [property: JsonPropertyName("ports")] string[] Ports,
    [property: JsonPropertyName("adapters")] bool Adapters,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("why")] string Why,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("rtt")] double? Rtt,
    [property: JsonPropertyName("bus")] string Bus);

/// <summary>A gateway announcing itself on the network: its name and its address.</summary>
internal sealed record FoundGateway(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("address")] string Address);

[JsonSerializable(typeof(LinkMessage))]
internal sealed partial class LinkJsonContext : JsonSerializerContext;
