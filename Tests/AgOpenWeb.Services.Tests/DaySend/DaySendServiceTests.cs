// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using AgOpenWeb.Models;
using AgOpenWeb.Services.DaySend;
using AgOpenWeb.Services.HandTests;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using NSubstitute;

namespace AgOpenWeb.Services.Tests.DaySend;

/// <summary>
/// When the day's work goes to the shared folder (<see cref="DaySendService"/>): on Fork Extras' press, and, switched on
/// (off by definition, this computer's own), when the app starts and ten seconds after a field is closed. Renato,
/// 27 Dec 2026: "nos extras haver um botão para fazer o envio automático para uma pasta na drive dos trabalhos feitos
/// nesse dia, bem como o zip dos logs gps e ficheiros necessários". Fork only.
/// </summary>
public class DaySendServiceTests
{
    private const string Day = "2026-12-27";
    private string _root = "", _data = "", _shared = "";
    private DateTimeOffset _now;
    private readonly List<ManualUiTimer> _timers = [];
    private readonly List<string> _told = [];
    private IFieldService _fields = null!;

    private sealed class Timers(List<ManualUiTimer> made) : IUiTimerFactory
    {
        public IUiTimer Create() { var t = new ManualUiTimer(); made.Add(t); return t; }
    }

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "aow-daysend-svc-" + Guid.NewGuid().ToString("N"));
        _data = Path.Combine(_root, "AgOpenWeb");
        _shared = Path.Combine(_root, "My Drive", "Agopenweb");
        Directory.CreateDirectory(_shared);
        _now = new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
        _timers.Clear();
        _told.Clear();
        _fields = Substitute.For<IFieldService>();
        Log("[AutoSteer] on\n");
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private void Log(string line)
    {
        string path = Path.Combine(_data, "DayLogs", $"log_{Day}.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.AppendAllText(path, line);
        File.SetLastWriteTime(path, new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Local).AddSeconds(new FileInfo(path).Length));
    }

    private HandTestService HandTests(bool withFolder = true)
    {
        var h = new HandTestService(new InlineUiDispatcher(), null, Path.Combine(_data, "HandTests"), () => _now)
        {
            RunAside = work => { work(); return Task.CompletedTask; },
            Computer = "SURFACE 4",
            DriveRoots = () => [],
        };
        h.ReadFolder();
        if (withFolder) Assert.That(h.SetSyncFolder(_shared), Is.Null);
        return h;
    }

    private DaySendService New(HandTestService? handTests = null)
    {
        var s = new DaySendService(new InlineUiDispatcher(), new Timers(_timers), handTests ?? HandTests(), _fields,
            dataFolder: _data, now: () => _now, roots: () => new DaySendRoots(_data, Path.Combine(_data, "Fields")))
        {
            RunAside = work => { work(); return Task.CompletedTask; },
            Computer = "SURFACE 4",
        };
        s.Notice += _told.Add;
        s.StartNow();
        return s;
    }

    private string LogZip => Path.Combine(_shared, DaySendFiles.SubFolder, $"log_{Day}_SURFACE_4.zip");

    [Test]
    public void Off_by_definition_nothing_goes_by_itself_and_the_press_sends_today()
    {
        var s = New();
        Assert.That(s.Auto, Is.False);
        _fields.ActiveFieldChanged += Raise.Event<EventHandler<Field?>>(_fields, new Field());
        _fields.ActiveFieldChanged += Raise.Event<EventHandler<Field?>>(_fields, (Field?)null);
        Assert.That(_timers.Single().IsEnabled, Is.False, "a field closed starts nothing while it is off");
        Assert.That(File.Exists(LogZip), Is.False);

        s.SendNow();

        Assert.That(File.Exists(LogZip), Is.True);
        Assert.That(s.Status, Does.StartWith("Sent 18:00: 2026-12-27 (2 files"));
        Assert.That(_told.Single(), Does.StartWith("The day's work is in the shared folder (Work records): 2026-12-27,"));
        Assert.That(s.Sent[Day].Names, Does.Contain($"day_{Day}_SURFACE_4.txt"));
    }

    [Test]
    public void Switched_on_it_sends_at_once_and_again_ten_seconds_after_a_field_is_closed()
    {
        var s = New();
        s.SetAuto(true);
        Assert.That(File.ReadAllText(Path.Combine(_data, DaySendService.FolderName, DaySendService.SettingsFile)), Does.Contain("\"auto\":true"));
        Assert.That(File.Exists(LogZip), Is.True, "what was not sent yet goes when it is switched on");
        var first = s.Sent[Day];

        var field = new Field();
        _fields.ActiveFieldChanged += Raise.Event<EventHandler<Field?>>(_fields, field);
        Assert.That(_timers.Single().IsEnabled, Is.False, "a field opened is not a field closed");
        Log("[AutoSteer] off\n");
        _now = _now.AddMinutes(30);
        _fields.ActiveFieldChanged += Raise.Event<EventHandler<Field?>>(_fields, (Field?)null);
        var timer = _timers.Single();
        Assert.That(timer.IsEnabled, Is.True);
        Assert.That(timer.Interval, Is.EqualTo(TimeSpan.FromSeconds(10)), "its saves are done by then");
        Assert.That(s.Sent[Day], Is.SameAs(first), "not yet");

        timer.Fire();

        Assert.That(timer.IsEnabled, Is.False);
        Assert.That(s.Sent[Day].SentAt, Is.EqualTo(_now));
        Assert.That(s.Sent[Day].Signature, Is.Not.EqualTo(first.Signature));
    }

    [Test]
    public void A_day_sent_already_is_not_sent_again_by_itself_and_a_new_start_reads_what_was_sent()
    {
        var s = New();
        s.SetAuto(true);
        var sentAt = s.Sent[Day].SentAt;
        s.Stop();
        _now = _now.AddHours(1);
        _told.Clear();

        var again = New();

        Assert.That(again.Auto, Is.True, "kept on this computer");
        Assert.That(again.Sent[Day].SentAt, Is.EqualTo(sentAt), "nothing changed since: not sent again at the start");
        Assert.That(again.Status, Is.EqualTo("Nothing new to send (19:00)."));
        Assert.That(_told, Is.Empty, "said nothing over the map");
    }

    [Test]
    public void With_no_shared_folder_it_says_where_to_set_it()
    {
        var s = New(HandTests(withFolder: false));
        s.SendNow();
        Assert.That(s.Status, Does.StartWith("No shared folder"));
        Assert.That(_told.Single(), Does.Contain("no shared folder is set").And.Contain("Fork Extras"));
        Assert.That(Directory.Exists(Path.Combine(_shared, DaySendFiles.SubFolder)), Is.False);
    }

    [Test]
    public void The_page_is_told_the_setting_the_folder_and_the_last_send()
    {
        var s = New();
        var before = s.Snapshot.Version;
        s.SendNow();
        Assert.That(s.Snapshot.Version, Is.GreaterThan(before));
        var json = JsonDocument.Parse(s.Snapshot.Json).RootElement;
        Assert.That(json.GetProperty("auto").GetBoolean(), Is.False);
        Assert.That(json.GetProperty("folder").GetString(), Is.EqualTo(_shared));
        Assert.That(json.GetProperty("sub").GetString(), Is.EqualTo("Work records"));
        Assert.That(json.GetProperty("busy").GetBoolean(), Is.False);
        Assert.That(json.GetProperty("last").GetProperty("day").GetString(), Is.EqualTo(Day));
        Assert.That(json.GetProperty("last").GetProperty("names").EnumerateArray().Select(n => n.GetString()),
            Does.Contain($"log_{Day}_SURFACE_4.zip"));
    }

    [Test]
    public void Stopped_a_field_closed_sends_nothing()
    {
        var s = New();
        s.SetAuto(true);
        s.Stop();
        _fields.ActiveFieldChanged += Raise.Event<EventHandler<Field?>>(_fields, new Field());
        _fields.ActiveFieldChanged += Raise.Event<EventHandler<Field?>>(_fields, (Field?)null);
        Assert.That(_timers.Single().IsEnabled, Is.False);
    }

    [Test]
    public void A_press_while_a_send_runs_sends_once_more_after_it()
    {
        Action? running = null;
        var s = New();
        s.RunAside = work => { running = work; return Task.CompletedTask; };
        s.SendNow();
        Assert.That(s.Busy, Is.True);
        Assert.That(s.Status, Is.EqualTo("Sending…"));
        s.SendNow();
        var first = running!;
        running = null;
        first();
        Assert.That(running, Is.Not.Null, "the second press runs after the first");
        running!();
        Assert.That(s.Busy, Is.False);
    }
}
