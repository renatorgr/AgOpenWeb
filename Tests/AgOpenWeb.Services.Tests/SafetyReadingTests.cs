// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using System.Diagnostics;
using System.Text;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Communication;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Services.AutoSteer;
using AgOpenWeb.Services.Coverage;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Pipeline;
using AgOpenWeb.Services.Section;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// What a reading of the whole steering and section code found (31 Dec 2026): loops that ended for good on one
/// failure, a stop undone by another thread, ground painted across a jump, and a job's painted area saved over another's.
/// </summary>
[TestFixture, NonParallelizable] // ConfigurationStore.Instance
public class SafetyReadingTests
{
    private string _dir = null!;

    [SetUp]
    public void SetUp()
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        Directory.CreateDirectory(_dir = Path.Combine(Path.GetTempPath(), "aow-reading-" + Guid.NewGuid().ToString("N")));
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Test]
    public void A_control_tick_that_throws_does_not_end_the_loop()
    {
        using var loop = new SteerMachineLoopService(100);
        int ticks = 0;
        using var after = new ManualResetEventSlim();
        loop.Ticked += _ =>
        {
            if (Interlocked.Increment(ref ticks) <= 3) throw new InvalidOperationException("one tick");
            after.Set();
        };
        loop.Start();
        Assert.That(after.Wait(5000), Is.True, "PGN 254, 239 and 229 go on after it");
    }

    [TestCase("PANDA,120000.00,4807.0380,N,01131.0000,W,4,12,0.8,340.0,1.0,5.4,1234,5,3,1.2")]
    [TestCase("PAOGI,120000.00,4807.0380,S,01131.0000,E,5,12,0.8,340.0,1.0,5.4,123.4,0.5,-0.3,1.2")]
    public void A_sentence_kept_brings_only_what_it_says(string body)
    {
        byte sum = 0;
        foreach (char c in body) sum ^= (byte)c;
        var read = default(VehicleState);
        Assume.That(NmeaParserServiceFast.ParseIntoState(Encoding.ASCII.GetBytes($"${body}*{sum:X2}"), ref read, ConfigurationStore.Instance), Is.True);

        var state = default(VehicleState);
        state.TakeSentence(read);
        foreach (var f in typeof(VehicleState).GetFields())
            Assert.That(f.GetValue(state), Is.EqualTo(f.GetValue(read)), f.Name + " of the sentence");

        // parsed into a copy while AutoSteer was still on, kept after another thread took it off
        read.IsAutoSteerEngaged = read.IsInFreeDriveMode = true;
        read.SteerAngle = 12;
        state.TakeSentence(read);
        Assert.That((state.IsAutoSteerEngaged, state.IsInFreeDriveMode, state.SteerAngle), Is.EqualTo((false, false, 0.0)));
    }

    /// <summary>The work switch and the steer switch both on, moving in one PGN 253 (the implement lifted as the steer
    /// switch goes off): each toggled the same master from the button as it was before, and the sections stayed on.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Two_switches_moving_together_change_the_sections_once(bool on)
    {
        var tool = ConfigurationStore.Instance.Tool;
        tool.IsWorkSwitchEnabled = tool.IsSteerSwitchEnabled = true;
        tool.IsWorkSwitchActiveLow = false;
        var mc = new ModuleCommunicationService(ConfigurationStore.Instance) { IsRemoteWorkSystemOn = true, WorkSwitchHigh = !on, SteerSwitchHigh = on };
        ModuleSwitchState Now(bool auto) => new() { AutoButtonState = auto ? ButtonStates.Auto : ButtonStates.Off };
        mc.CheckSwitches(Now(!on)); // as they stand
        int asked = 0;
        mc.SectionMasterToggleRequested += (_, _) => asked++;

        mc.WorkSwitchHigh = on;
        mc.SteerSwitchHigh = !on; // active low
        mc.CheckSwitches(Now(!on));

        Assert.That(asked, Is.EqualTo(1));
    }

    /// <summary>The simulator handing over to a receiver with a section on painted a band from one place to the other,
    /// walked cell by cell on the control tick.</summary>
    [Test]
    public void A_jump_of_the_place_is_no_ground_worked()
    {
        var config = ConfigurationStore.Instance;
        config.NumSections = 1;
        config.Tool.SetSectionWidth(0, 300);
        config.Tool.LookAheadOnSetting = config.Tool.LookAheadOffSetting = 0;
        var coverage = new CoverageMapService(config);
        coverage.SetFieldBounds(-1000, 1000, -1000, 1000);
        var sections = new SectionControlService(Substitute.For<IToolPositionService>(), coverage, config);
        sections.SetAllSections(SectionButtonState.On);
        void Drive(double e, double n0)
        {
            for (int i = 0; i < 60; i++) sections.Update(new Vec3(e, n0 + i * 0.2, 0), 0, 0, 2);
        }
        Drive(-800, -800);
        Assume.That(coverage.IsPointCovered(-800, -792), Is.True);
        double before = coverage.TotalWorkedArea;

        var clock = Stopwatch.StartNew();
        Drive(800, 800);

        Assert.That(clock.ElapsedMilliseconds, Is.LessThan(2000), "the control tick never walks the ground between");
        Assert.That(coverage.IsPointCovered(800, 808), Is.True, "painting goes on there");
        Assert.That(coverage.IsPointCovered(0, 0), Is.False, "nothing between");
        Assert.That(coverage.TotalWorkedArea - before, Is.EqualTo(3 * 59 * 0.2).Within(1.5));
    }

    private CoverageMapService Painted(double e)
    {
        var map = new CoverageMapService(ConfigurationStore.Instance);
        map.SetFieldBounds(-400, 400, -400, 400);
        Paint(map, e);
        return map;
    }

    private static void Paint(CoverageMapService map, double e)
    {
        map.StartMapping(0, new Vec2(e - 20, -390), new Vec2(e + 20, -390));
        for (int n = -389; n < 390; n += 2) map.AddCoveragePoint(0, new Vec2(e - 20, n), new Vec2(e + 20, n));
        map.StopMapping(0);
    }

    private int CellsOnDisk()
    {
        var map = new CoverageMapService(ConfigurationStore.Instance);
        map.SetFieldBounds(-400, 400, -400, 400);
        map.LoadFromFile(_dir, "First job");
        return map.PatchCount;
    }

    [Test]
    public void A_save_asked_for_one_job_never_writes_the_next_one_over_it()
    {
        var map = Painted(-200);
        map.SaveToFile(_dir, "First job");
        int first = CellsOnDisk();
        int asked = map.WorkedGeneration;

        // the job closed and another opened before the save asked for a bug report ran
        map.ClearAll();
        Paint(map, 300);
        map.SaveToFile(_dir, "First job", asked);

        Assert.That(CellsOnDisk(), Is.EqualTo(first).And.GreaterThan(0));
        Assert.That(new CoverageMapServiceProbe(_dir).Covered(300, 0), Is.False);
    }

    [Test]
    public void The_painted_area_is_not_cleared_nor_loaded_over_while_a_save_reads_it()
    {
        // The save writes its tiles outside the coverage lock, for as long as the disk takes; what stands for one here
        // is its own lock, held.
        var map = Painted(-200);
        map.SaveToFile(_dir, "First job");
        int whole = map.PatchCount;
        object saving = typeof(CoverageMapService).GetField("_saveLock", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(map)!;

        foreach (Action over in new Action[] { map.ClearAll, () => map.LoadFromFile(_dir, "Another job") })
        {
            Task change;
            lock (saving)
            {
                change = Task.Run(over);
                Assert.That(change.Wait(300), Is.False, "it waits for the save");
                Assert.That(map.PatchCount, Is.EqualTo(whole), "what the save reads is whole");
            }
            Assert.That(change.Wait(10_000), Is.True, "and goes on after it");
            map.LoadFromFile(_dir, "First job");
        }
    }

    private sealed class CoverageMapServiceProbe
    {
        private readonly CoverageMapService _map = new(ConfigurationStore.Instance);
        public CoverageMapServiceProbe(string dir)
        {
            _map.SetFieldBounds(-400, 400, -400, 400);
            _map.LoadFromFile(dir, "First job");
        }
        public bool Covered(double e, double n) => _map.IsPointCovered(e, n);
    }
}
