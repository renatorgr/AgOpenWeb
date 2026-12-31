// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.Models;
using AgOpenWeb.Services.HandTests;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Storage;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging;

namespace AgOpenWeb.Services.DaySend;

/// <summary>What the page is sent: a number that changes with every change, and the state as JSON.</summary>
public sealed record DaySendSnapshot(long Version, string Json);

/// <summary>
/// The day's work sent to the shared folder (fork only; Renato, 27 Dec 2026: "nos extras haver um botão para fazer o envio
/// automático para uma pasta na drive dos trabalhos feitos nesse dia, bem como o zip dos logs gps e ficheiros
/// necessários"). The folder is the guided hand tests' (<see cref="HandTestService.SyncFolder"/>, a folder Google Drive
/// for desktop keeps in step); the files go to its <c>Work records</c> folder, packed by <see cref="DaySendFiles"/>.
/// The Fork Extras page has its box under the groups, <i>Send the Day's Work</i>: <i>Send Today's Work Now</i> (<c>daysend.now</c>) and
/// <i>Automatically when a field is closed</i> (<c>daysend.auto|1</c>, off by definition, this computer's own: kept in
/// <c>DaySend/daysend.json</c>). Automatically, the send starts <see cref="AfterFieldClosed"/> after a field is closed
/// (its saves are done by then) and when the app starts; each time today and the <see cref="CatchUpDays"/> days before it
/// whose files changed since they were last sent (<c>DaySend/sent.json</c>) are sent. Pressed, today is sent whatever.
/// <para>
/// Threads: the host loop owns the state (the setting, what was sent, whether a send runs, the status): written there
/// only (checked with <see cref="OwnerThread"/>), by the web commands, the field's change and this service's own timer.
/// A send runs on a worker thread of its own below normal priority (<see cref="RunAside"/>: zipping a day of GPS rows
/// takes seconds, and the GPS cycle and the control loop must not wait for it), one at a time, with what it was handed
/// (the folder, the roots, a copy of what was sent); what it did is posted back to the host loop, which keeps it and
/// writes <c>sent.json</c>. A send asked while one runs runs after it. The page reads <see cref="Snapshot"/>, made new on
/// the host loop after each change and swapped in whole, so the broadcaster's thread reads it without a lock. A send
/// still running when the backend stops is let finish; its record may be lost, and the day is sent again at the next start
/// (the same names, written over).
/// </para>
/// </summary>
public sealed class DaySendService
{
    public const string FolderName = "DaySend";
    public const string SettingsFile = "daysend.json";
    public const string SentFile = "sent.json";

    /// <summary>The days before today sent too when their files changed (the app closed before a send was done).</summary>
    public const int CatchUpDays = 3;

    /// <summary>The days kept in <see cref="SentFile"/>.</summary>
    public const int KeptDays = 30;

    /// <summary>How long after a field is closed the send starts automatically.</summary>
    public static readonly TimeSpan AfterFieldClosed = TimeSpan.FromSeconds(10);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly IUiDispatcher _host;
    private readonly IUiTimerFactory _timers;
    private readonly IFieldService? _fields;
    private readonly HandTestService _handTests;
    private readonly Func<DaySendRoots> _roots;
    private readonly ILogger? _log;
    private readonly Func<DateTimeOffset> _now;
    private readonly Dictionary<string, DaySendRecord> _sent = new(StringComparer.Ordinal);
    private IUiTimer? _timer;
    private Field? _field;
    private bool _busy, _again, _againForced, _started, _stopped, _toldNoFolder;
    private long _version;
    private volatile DaySendSnapshot _snapshot;

    public DaySendService(IUiDispatcher host, IUiTimerFactory timers, HandTestService handTests, IFieldService? fields = null,
        ISettingsService? settings = null, ILoggerFactory? logs = null, string? dataFolder = null,
        Func<DateTimeOffset>? now = null, Func<DaySendRoots>? roots = null)
    {
        _host = host;
        _timers = timers;
        _handTests = handTests;
        _fields = fields;
        _log = logs?.CreateLogger("DaySend");
        _now = now ?? (() => DateTimeOffset.Now);
        string data = dataFolder ?? AppDataRoot.Documents;
        Folder = Path.Combine(data, FolderName);
        _roots = roots ?? (() =>
        {
            var dir = settings?.Settings.FieldsDirectory;
            return new DaySendRoots(data, string.IsNullOrWhiteSpace(dir) ? Path.Combine(data, "Fields") : dir);
        });
        _snapshot = new DaySendSnapshot(0, BuildJson());
    }

    /// <summary>How a send is run: on a thread of its own below normal priority. A test runs it at once.</summary>
    internal Func<Action, Task> RunAside { get; set; } = work =>
    {
        var done = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            try { work(); done.SetResult(); }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true, Name = "Day's work send", Priority = ThreadPriority.BelowNormal };
        thread.Start();
        return done.Task;
    };

    /// <summary>The computer's name in the files' names (<see cref="HandTestSharedFolder.ComputerPart"/>).</summary>
    internal string Computer { get; set; } = Environment.MachineName;

    /// <summary>The folder this service keeps its two files in (<c>&lt;data folder&gt;/DaySend</c>).</summary>
    public string Folder { get; }

    /// <summary>Whether the day's work is sent by itself (this computer's own; off by definition).</summary>
    public bool Auto { get; private set; }

    /// <summary>What the last send did, in words for the screen ("" before any).</summary>
    public string Status { get; private set; } = "";

    /// <summary>Whether a send runs now.</summary>
    public bool Busy => _busy;

    /// <summary>The days sent, by day.</summary>
    public IReadOnlyDictionary<string, DaySendRecord> Sent => _sent;

    /// <summary>What to tell the operator (a toast), on the host loop.</summary>
    public event Action<string>? Notice;

    /// <summary>The state for the page, made new after every change (any thread may read it).</summary>
    public DaySendSnapshot Snapshot => _snapshot;

    /// <summary>Reads its files, follows the field closed and, sending by itself, sends what changed: on the host loop
    /// (the backend's start).</summary>
    public void Start() => _host.Post(StartNow);

    /// <summary>The start's work, on the host loop.</summary>
    public void StartNow()
    {
        OwnerThread.Assert(_host, "Day's work send");
        if (_started || _stopped) return;
        _started = true;
        ReadFiles();
        _timer = _timers.Create();
        _timer.Interval = AfterFieldClosed;
        _timer.Tick += OnTimer;
        if (_fields is not null)
        {
            _field = _fields.ActiveField;
            _fields.ActiveFieldChanged += OnFieldChanged;
        }
        _handTests.StateChanged += OnHandTestsChanged;
        Changed();
        if (Auto) Kick(force: false);
    }

    /// <summary>No longer follows the field or sends by itself (the backend's stop). A send running is let finish.</summary>
    public void Stop()
    {
        _stopped = true;
        if (_fields is not null) _fields.ActiveFieldChanged -= OnFieldChanged;
        _handTests.StateChanged -= OnHandTestsChanged;
        if (_timer is { } t)
        {
            t.Stop();
            t.Tick -= OnTimer;
        }
    }

    /// <summary>Sends today's work now, and the days before it not sent since they changed (<c>daysend.now</c>).</summary>
    public void SendNow()
    {
        OwnerThread.Assert(_host, "Day's work send");
        Kick(force: true);
    }

    /// <summary>Sends by itself or not (<c>daysend.auto|1|0</c>), kept on this computer. Switched on, what changed is
    /// sent at once.</summary>
    public void SetAuto(bool on)
    {
        OwnerThread.Assert(_host, "Day's work send");
        if (Auto == on) return;
        Auto = on;
        WriteSettings();
        _log?.LogInformation("Send the day's work automatically: {State}", on ? "on" : "off");
        if (!on) _timer?.Stop();
        Changed();
        if (on && !_stopped) Kick(force: false);
    }

    // The active field changed (raised on the host loop): from a field to none or to another is a field closed.
    private void OnFieldChanged(object? sender, Field? field)
    {
        if (!_host.CheckAccess()) { _host.Post(() => OnFieldChanged(sender, field)); return; }
        var was = _field;
        _field = field;
        if (_stopped || !Auto || was is null || ReferenceEquals(was, field)) return;
        _timer?.Stop();
        _timer?.Start(); // again from now: a field closed and another opened and closed sends once
    }

    private void OnTimer(object? sender, EventArgs e)
    {
        _timer?.Stop();
        if (!_stopped && Auto) Kick(force: false);
    }

    // A send of today (forced: whatever changed) and the days before it that changed; after the one running, if one is.
    private void Kick(bool force)
    {
        if (_busy)
        {
            _again = true;
            _againForced |= force;
            return;
        }
        string shared = _handTests.SyncFolder;
        if (shared.Length == 0)
        {
            Status = "No shared folder: find it (Find Drive Folder) or set it in Hand Tests.";
            Changed();
            if (force || !_toldNoFolder) Notice?.Invoke("The day's work was not sent: no shared folder is set. Find it in Fork Extras › Send the Day's Work.");
            _toldNoFolder = true;
            return;
        }
        _toldNoFolder = false;
        _busy = true;
        Status = "Sending…";
        Changed();

        var today = _now();
        string todayName = Day(today);
        var days = Enumerable.Range(0, CatchUpDays + 1).Select(i => Day(today.AddDays(-CatchUpDays + i))).ToList();
        var before = days.ToDictionary(d => d, d => _sent.TryGetValue(d, out var r) ? r : null);
        var roots = _roots();
        string computer = Computer, work = Path.Combine(Folder, "out"), build = AppBuild.Short();
        bool forced = force;
        _log?.LogInformation("Sending the day's work to {Folder} ({Why})", DaySendFiles.Destination(shared), force ? "pressed" : "automatically");
        RunAside(() =>
        {
            var outcomes = new List<DaySendOutcome>();
            try
            {
                foreach (var day in days)
                {
                    try { outcomes.Add(DaySendFiles.Send(roots, shared, day, computer, before[day], forced && day == todayName, work, build, _now())); }
                    catch (Exception ex) { outcomes.Add(new DaySendOutcome(day, null, false, false, ex.Message, 0, [])); }
                }
            }
            finally
            {
                try { _host.Post(() => Done(outcomes, forced, todayName)); }
                catch (ObjectDisposedException) { } // the backend is gone: the day is sent again at the next start
            }
        });
    }

    // What the send did, on the host loop: kept, written, told.
    private void Done(IReadOnlyList<DaySendOutcome> outcomes, bool forced, string today)
    {
        OwnerThread.Assert(_host, "Day's work send");
        _busy = false;
        var sent = outcomes.Where(o => o.Record is not null).ToList();
        var failed = outcomes.Where(o => o.Error is not null).ToList();
        foreach (var o in sent) _sent[o.Day] = o.Record!;
        foreach (var o in outcomes)
        {
            if (o.Record is { } r)
                _log?.LogInformation("{Day}: {Count} files, {Bytes} written: {Names}", o.Day, r.Names.Count, Size(o.Bytes), string.Join(", ", r.Names));
            else if (o.Error is { } why)
                _log?.LogWarning("{Day}: not sent: {Why}", o.Day, why);
            foreach (var l in o.LeftOut) _log?.LogInformation("{Day}: left out: {What}", o.Day, l);
        }
        if (sent.Count > 0) { Prune(); WriteSent(); }

        if (failed.Count > 0)
        {
            Status = "Not sent: " + string.Join("; ", failed.Select(f => f.Day + ": " + f.Error));
            Notice?.Invoke("The day's work was not sent to the shared folder: " + failed[0].Error);
        }
        else if (sent.Count > 0)
        {
            Status = string.Create(CultureInfo.InvariantCulture, $"Sent {_now():HH:mm}: {string.Join(", ", sent.Select(s => s.Day))} ({sent.Sum(s => s.Record!.Names.Count)} files, {Size(sent.Sum(s => s.Bytes))})");
            Notice?.Invoke(string.Create(CultureInfo.InvariantCulture, $"The day's work is in the shared folder ({DaySendFiles.SubFolder}): {string.Join(", ", sent.Select(s => s.Day))}, {Size(sent.Sum(s => s.Bytes))}."));
        }
        else if (forced && outcomes.FirstOrDefault(o => o.Day == today) is { Nothing: true })
        {
            Status = "Nothing to send for today.";
            Notice?.Invoke("Nothing to send for today: no day logs, implement GPS or job written today.");
        }
        else
            Status = string.Create(CultureInfo.InvariantCulture, $"Nothing new to send ({_now():HH:mm}).");
        Changed();

        if (_again && !_stopped)
        {
            bool force = _againForced;
            _again = _againForced = false;
            Kick(force);
        }
    }

    private void Prune()
    {
        string oldest = Day(_now().AddDays(-KeptDays));
        foreach (var day in _sent.Keys.Where(d => string.CompareOrdinal(d, oldest) < 0).ToList()) _sent.Remove(day);
    }

    private void ReadFiles()
    {
        try
        {
            string settings = Path.Combine(Folder, SettingsFile);
            if (File.Exists(settings) && JsonDocument.Parse(File.ReadAllText(settings)).RootElement is { ValueKind: JsonValueKind.Object } s
                && s.TryGetProperty("auto", out var auto))
                Auto = auto.ValueKind == JsonValueKind.True;
        }
        catch (Exception ex) when (ex is JsonException || DaySendFiles.IsFileError(ex)) { _log?.LogWarning("{File} could not be read: {Why}", SettingsFile, ex.Message); }
        try
        {
            string path = Path.Combine(Folder, SentFile);
            if (!File.Exists(path)) return;
            var records = JsonSerializer.Deserialize<List<DaySendRecord>>(File.ReadAllText(path), Json) ?? [];
            foreach (var r in records)
                if (r is { Day: { Length: 10 } day, Signature: not null, Folder: not null, Names: not null }) _sent[day] = r;
        }
        catch (Exception ex) when (ex is JsonException || ex is NotSupportedException || DaySendFiles.IsFileError(ex))
        {
            _log?.LogWarning("{File} could not be read: {Why}", SentFile, ex.Message);
        }
    }

    private void WriteSettings() => Write(SettingsFile, JsonSerializer.Serialize(new { auto = Auto }, Json));

    private void WriteSent() => Write(SentFile, JsonSerializer.Serialize(_sent.Values.OrderBy(r => r.Day, StringComparer.Ordinal).ToList(), Json));

    // Written aside and moved into place, on the host loop (a few hundred bytes).
    private void Write(string name, string text)
    {
        string path = Path.Combine(Folder, name), tmp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            AtomicJsonFile.MoveIntoPlace(tmp, path);
        }
        catch (Exception ex) when (DaySendFiles.IsFileError(ex)) { _log?.LogWarning("{File} could not be written: {Why}", name, ex.Message); }
    }

    private void Changed()
    {
        _version++;
        _snapshot = new DaySendSnapshot(_version, BuildJson());
    }

    private string BuildJson()
    {
        var last = _sent.Values.OrderByDescending(r => r.SentAt).FirstOrDefault();
        return JsonSerializer.Serialize(new
        {
            auto = Auto,
            folder = _handTests.SyncFolder,
            sub = DaySendFiles.SubFolder,
            busy = _busy,
            status = Status,
            last = last is null ? null : new
            {
                day = last.Day,
                at = last.SentAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                names = last.Names,
            },
        }, Json);
    }

    // The hand tests changed (raised on the host loop): their shared folder may be another, which the page shows.
    private void OnHandTestsChanged()
    {
        if (_snapshot.Json != BuildJson()) Changed();
    }

    private static string Day(DateTimeOffset at) => at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Size(long bytes) => bytes >= 1024 * 1024
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0 / 1024.0:0.0} MB")
        : string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, bytes / 1024)} kB");
}
