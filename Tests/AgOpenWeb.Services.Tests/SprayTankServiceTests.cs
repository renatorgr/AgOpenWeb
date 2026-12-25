// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Sprayer;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NTrack = AgOpenWeb.Models.Track.Track;
using VehicleState = AgOpenWeb.Models.State.VehicleState;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// The sprayer's tank (fork only; <see cref="SprayTankService"/>): what is left as the sections and the module say, what
/// the operator is told and when, the mark where spraying stopped, each tool's own tank and the file it is kept in.
/// </summary>
[TestFixture]
public class SprayTankServiceTests
{
    private string _dir = null!;
    private ConfigurationStore _store = null!;
    private ISprayerService _sprayer = null!;
    private ISectionControlService _sections = null!;
    private IToolPositionService _tool = null!;
    private IConfigurationService _configService = null!;
    private FieldState _field = null!;
    private VehicleState _vehicle = null!;
    private GuidanceState _guidance = null!;
    private SprayTankService _svc = null!;
    private readonly List<string> _said = new();
    private long _now;
    private double _north;
    private SprayerStatus? _status;
    private SectionControlState[] _states = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "aow-tank-" + Guid.NewGuid().ToString("N"));
        _store = new ConfigurationStore { ActiveToolProfileName = "Sprayer", ActiveVehicleProfileName = "Tractor" };
        _store.Tool.TankLitres = 600;
        _store.Tool.TankPlannedLha = 300;
        _sprayer = Substitute.For<ISprayerService>();
        _sprayer.Status.Returns(_ => _status);
        _status = null;
        _states = Enumerable.Range(0, 5).Select(i => new SectionControlState { Index = i, PositionLeft = -4 + 1.6 * i, PositionRight = -2.4 + 1.6 * i }).ToArray();
        _sections = Substitute.For<ISectionControlService>();
        _sections.NumSections.Returns(5);
        _sections.SectionStates.Returns(_ => _states);
        _tool = Substitute.For<IToolPositionService>();
        _tool.Pose.Returns(_ => new ToolPose(new Vec3(0, _north, 0), 0, true));
        _configService = Substitute.For<IConfigurationService>();
        _field = new FieldState { ActiveField = new Field { Name = "Olival" } };
        _vehicle = new VehicleState();
        _guidance = new GuidanceState { ActiveTrack = new NTrack { Name = "A" } };
        _said.Clear();
        _now = 0; _north = 0;
        _svc = Make();
        _svc.Start();
    }

    [TearDown]
    public void TearDown()
    {
        _svc.Stop();
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private SprayTankService Make()
    {
        var host = Substitute.For<IUiDispatcher>();
        host.CheckAccess().Returns(true);
        var svc = new SprayTankService(_sprayer, _sections, _tool, _store, _configService, _field, _vehicle, _guidance, host,
            Substitute.For<IUiTimerFactory>(), NullLogger<SprayTankService>.Instance, _dir)
        {
            NowMs = () => _now,
            MotionMs = () => _now,
        };
        svc.Notice += _said.Add;
        return svc;
    }

    // Drives north at 2 m/s (7.2 km/h) with every section on or off; the module, when it counts, at lha.
    private void Drive(double metres, bool on = true, double lha = double.NaN)
    {
        foreach (var s in _states) s.IsOn = on;
        _vehicle.Speed = 2;
        for (double m = 0; m < metres; m += 0.5)
        {
            _now += SprayTankService.TickMs;
            _north += 0.5;
            if (double.IsFinite(lha))
            {
                double l = on ? 0.5 * 8 / 10_000 * lha : 0;
                _status = new SprayerStatus(3, on ? l * 240 : 0, (_status?.TotalLitres ?? 5000) + l, true, on ? 31 : 0, on ? 8 : 0, SprayerAlarms.None);
            }
            _svc.Tick();
        }
    }

    private JsonElement View() => JsonDocument.Parse(_svc.Snapshot.Json).RootElement;

    [Test]
    public void The_ground_sprayed_takes_the_tank_down_and_the_page_is_told()
    {
        _svc.Fill(null);
        Drive(1000); // 0.8 ha at 300 L/ha
        var v = View();
        Assert.Multiple(() =>
        {
            Assert.That(v.GetProperty("leftL").GetDouble(), Is.EqualTo(360).Within(1));
            Assert.That(v.GetProperty("leftHa").GetDouble(), Is.EqualTo(1.2).Within(0.01));
            Assert.That(v.GetProperty("by").GetString(), Is.EqualTo("ground"));
            Assert.That(_said, Is.Empty);
        });
        Drive(200, on: false);
        Assert.That(View().GetProperty("leftL").GetDouble(), Is.EqualTo(360).Within(1), "sections off: nothing goes out");
    }

    [Test]
    public void The_modules_litres_are_believed_before_the_planned_rate()
    {
        _svc.Fill(null);
        Drive(1000, lha: 200); // really 200 L/ha, 300 planned
        var v = View();
        Assert.Multiple(() =>
        {
            Assert.That(v.GetProperty("leftL").GetDouble(), Is.EqualTo(440).Within(1));
            Assert.That(v.GetProperty("rateLha").GetDouble(), Is.EqualTo(200).Within(1));
            Assert.That(v.GetProperty("by").GetString(), Is.EqualTo("module"));
        });
    }

    [Test]
    public void The_operator_is_told_once_before_the_pass_that_would_not_be_done()
    {
        _svc.Fill(null);
        Drive(300); // 72 L: the first pass was under way when the tank was filled
        for (int pass = 1; pass <= 9; pass++)
        {
            _guidance.HowManyPathsAway = pass;
            _guidance.IsHeadingSameWay = pass % 2 == 0;
            Drive(500); // 120 L a pass
            if (pass == 2) Assert.That(_said, Is.Empty, "288 L left");
        }
        Assert.Multiple(() =>
        {
            Assert.That(_said, Has.Count.EqualTo(3), string.Join("\n", _said));
            // Pass 4 starts with 168 L: this one, not the next.
            Assert.That(_said[0], Is.EqualTo("Tank: enough for this pass, not for the next one (about 168 L left, the last pass took 120 L)"));
            Assert.That(_said[1], Does.StartWith("Tank: about 48 L left and the last pass took 120 L: it runs out on this pass"));
            Assert.That(_said[2], Is.EqualTo("Tank: empty by the count"));
        });
    }

    [Test]
    public void Little_left_is_told_when_no_pass_says_it()
    {
        _svc.Fill(100);
        Drive(200); // 48 L
        Assert.That(_said, Is.EqualTo(new[] { "Tank: about 60 L left, 0.2 ha" }).Or.EqualTo(new[] { "Tank: about 59 L left, 0.2 ha" }));
    }

    [Test]
    public void Where_spraying_stopped_is_marked_at_the_fill_and_goes_when_it_is_taken_up_there()
    {
        _svc.Fill(null);
        Drive(100);
        Drive(400, on: false); // to the water
        Assert.That(View().GetProperty("stopped").ValueKind, Is.EqualTo(JsonValueKind.Null), "nothing to go back to yet");
        _svc.Fill(null);
        var at = View().GetProperty("stopped");
        Assert.That(at[1].GetDouble(), Is.EqualTo(100).Within(0.01));
        _field.ActiveField = new Field { Name = "Another" };
        _svc.Tick();
        Assert.That(View().GetProperty("stopped").ValueKind, Is.EqualTo(JsonValueKind.Null), "another field's map");
        _field.ActiveField = new Field { Name = "Olival" };
        Drive(10); // far from it
        Assert.That(_svc.State!.Stopped, Is.Not.Null);
        _north = 97;
        Drive(1);
        Assert.That(_svc.State!.Stopped, Is.Null);
    }

    [Test]
    public void A_tank_run_dry_is_marked_where_the_flow_stopped_not_where_the_sections_did()
    {
        _svc.Fill(null);
        Drive(300, lha: 300);
        for (int i = 0; i < 40; i++) // the sections still on, no flow
        {
            _now += SprayTankService.TickMs;
            _north += 0.5;
            _status = _status!.Value with { FlowLpm = 0 };
            _svc.Tick();
        }
        _svc.Fill(null);
        Assert.That(_svc.State!.Stopped!.Northing, Is.EqualTo(300).Within(0.6));
    }

    [Test]
    public void The_tank_is_kept_over_a_restart_and_each_tool_has_its_own()
    {
        _svc.Fill(null);
        Drive(500);
        double left = _svc.State!.LeftL(0);
        _svc.Stop();
        var again = Make();
        again.Start();
        Assert.That(again.State!.LeftL(0), Is.EqualTo(left).Within(1e-9));
        _store.ActiveToolProfileName = "Drill";
        again.Tick();
        Assert.That(again.State, Is.Null, "the drill has no tank filled");
        _store.ActiveToolProfileName = "Sprayer";
        Assert.That(again.State, Is.Not.Null);
        again.Stop();
    }

    [TestCase("not json")]
    [TestCase("{\"format\":\"agopenweb-spray-tank\",\"version\":2,\"tanks\":{}}")]
    [TestCase("{\"format\":\"agopenweb-spray-tank\",\"version\":1,\"tanks\":{\"Sprayer\":{\"startL\":-5}}}")]
    public void A_file_that_does_not_read_starts_with_no_tank(string text)
    {
        _svc.Stop();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, SprayTankService.FileName), text);
        var again = Make();
        Assert.DoesNotThrow(again.Start);
        Assert.That(again.State, Is.Null);
        again.Stop();
    }

    [Test]
    public void The_settings_are_held_to_their_limits_and_saved_with_the_tool()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_svc.Setup(600, 600, 300), Does.Contain("must be less"));
            Assert.That(_svc.Setup(-1, 0, 300), Does.Contain("out of range"));
            Assert.That(_svc.Fill(601), Does.Contain("from 0 to 600"));
        });
        _configService.DidNotReceive().SaveProfiles(Arg.Any<string>(), Arg.Any<string>());
        Assert.That(_svc.Setup(800, 15, 250), Is.EqualTo("Tank of 800 L saved with Sprayer"));
        _configService.Received(1).SaveProfiles("Tractor", "Sprayer");
        Assert.That((_store.Tool.TankLitres, _store.Tool.TankUnusableLitres, _store.Tool.TankPlannedLha), Is.EqualTo((800.0, 15.0, 250.0)));
        _svc.Setup(0, 0, 0);
        Assert.That(_svc.Fill(null), Is.EqualTo("Give the tank's size first"));
    }

    [Test]
    public void A_gap_between_two_looks_is_no_ground()
    {
        _svc.Fill(null);
        Drive(10);
        double used = _svc.State!.UsedL;
        _now += 60_000; // the tablet asleep, the tractor still "moving"
        _svc.Tick();
        Assert.That(_svc.State!.UsedL, Is.EqualTo(used));
    }
}
