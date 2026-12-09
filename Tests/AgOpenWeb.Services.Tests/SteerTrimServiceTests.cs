// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Timing;
using AgOpenWeb.Models.Tool;
using AgOpenWeb.Services.AutoSteer;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using NSubstitute;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// Each implement's own steer angle in work (fork only): the service steps the rule on the host loop from the work switch
/// and the tool, and AutoSteer adds the angle to what the guidance asks, in the PGN 254 the module steers by. A tester's
/// no-till drill needed 1.4° in work and 0.15° lifted (Monte, 9 Dec 2026).
/// </summary>
[TestFixture]
[NonParallelizable] // ConfigurationStore singleton (AutoSteerService reads it).
public class SteerTrimServiceTests
{
    private ConfigurationStore _store = null!;
    private IModuleCommunicationService _modules = null!;
    private IUdpCommunicationService _udp = null!;
    private AutoSteerService _autoSteer = null!;
    private ManualUiTimer _timer = null!;
    private TestClock _clock = null!;
    private SteerTrimService _service = null!;
    private readonly List<double> _sentAngles = new();

    private sealed class OneTimerFactory(ManualUiTimer timer) : IUiTimerFactory
    {
        public IUiTimer Create() => timer;
    }

    [SetUp]
    public void SetUp()
    {
        ConfigurationStore.SetInstance(new ConfigurationStore());
        _store = ConfigurationStore.Instance;
        _store.Tool.IsWorkSwitchEnabled = true;
        _store.Tool.IsWorkSwitchActiveLow = false; // in work while the switch reads high
        _store.Tool.SteerTrimInWork = 1.4;
        _store.Vehicle.MaxSteerAngle = 35;

        _modules = Substitute.For<IModuleCommunicationService>();
        _udp = Substitute.For<IUdpCommunicationService>();
        _sentAngles.Clear();
        _udp.When(u => u.SendToModules(Arg.Any<byte[]>())).Do(c =>
        {
            var b = c.Arg<byte[]>();
            if (b.Length > 9 && b[3] == 0xFE) _sentAngles.Add((short)(b[8] | b[9] << 8) / 100.0);
        });
        _autoSteer = new AutoSteerService(Substitute.For<ITrackGuidanceService>(), _udp, Substitute.For<IGpsService>(), _store);
        _autoSteer.Start();
        _autoSteer.Engage();

        _timer = new ManualUiTimer();
        _clock = new TestClock();
        _service = new SteerTrimService(_store, _modules, _autoSteer, new InlineUiDispatcher(), new OneTimerFactory(_timer),
            _clock);
        _service.Start();
    }

    [TearDown]
    public void TearDown() => _autoSteer.Stop();

    private void Seconds(double s, bool inWork)
    {
        _modules.WorkSwitchHigh.Returns(inWork);
        for (double t = 0; t < s - 1e-9; t += 0.1)
        {
            _clock.AdvanceSeconds(0.1);
            _timer.Fire();
        }
    }

    // The angle PGN 254 carries after a guidance result asking for this one.
    private double Sent(double guidance)
    {
        _autoSteer.UpdateGuidanceResults(guidance, 0.02);
        _sentAngles.Clear();
        // A few ticks: one with the same status just after it changed is held back (AutoSteerService.SteerStatusHoldTicks).
        for (int i = 0; i <= AutoSteerService.SteerStatusHoldTicks + 1; i++) _autoSteer.SendPgnsForControlTick();
        return _sentAngles.Last();
    }

    [Test]
    public void In_work_the_implements_angle_is_added_to_what_the_guidance_asks_and_lifted_it_is_not()
    {
        Seconds(10, inWork: false);
        Assert.That(Sent(0.3), Is.EqualTo(0.3).Within(0.011), "lifted: the guidance's own");
        Assert.That(_service.Work, Is.EqualTo(SteerWork.Lifted));

        Seconds(10, inWork: true);
        Assert.That(_service.AppliedDeg, Is.EqualTo(1.4).Within(1e-9));
        Assert.That(Sent(0.3), Is.EqualTo(1.7).Within(0.011), "in work: 0.3 + 1.4");
        Assert.That(_service.Work, Is.EqualTo(SteerWork.InWork));

        Seconds(10, inWork: false);
        Assert.That(Sent(0.3), Is.EqualTo(0.3).Within(0.011), "lifted again");
    }

    [Test]
    public void The_work_switch_read_active_low_is_in_work_while_it_reads_low()
    {
        _store.Tool.IsWorkSwitchActiveLow = true;
        Seconds(10, inWork: false); // reads low: in work
        Assert.That(_service.AppliedDeg, Is.EqualTo(1.4).Within(1e-9));
    }

    [Test]
    public void Nothing_is_added_with_the_extra_off_or_no_work_switch_and_the_readings_are_not_told_apart()
    {
        Seconds(10, inWork: true);
        Assert.That(_service.AppliedDeg, Is.EqualTo(1.4).Within(1e-9));

        _store.ForkExtras.Off = ForkExtra.SteerTrim;
        Seconds(3, inWork: true);
        Assert.That(_service.AppliedDeg, Is.EqualTo(0).Within(1e-9), "eased out");
        Assert.That(_service.Work, Is.EqualTo(SteerWork.NotSplit));
        Assert.That(Sent(0.3), Is.EqualTo(0.3).Within(0.011));

        _store.ForkExtras.Off = ForkExtra.None;
        _store.Tool.IsWorkSwitchEnabled = false;
        Seconds(10, inWork: true);
        Assert.That(_service.AppliedDeg, Is.EqualTo(0));
        Assert.That(_service.Work, Is.EqualTo(SteerWork.NotSplit));
    }

    [Test]
    public void Not_added_in_reverse_nor_with_AutoSteer_off_and_the_sum_held_to_the_lock()
    {
        Seconds(10, inWork: true);
        _autoSteer.SetReverse(true);
        Assert.That(Sent(0.3), Is.EqualTo(0.3).Within(0.011), "reversing: the guidance's own");
        _autoSteer.SetReverse(false);

        Assert.That(Sent(34.5), Is.EqualTo(35).Within(0.011), "held to Max Steer Angle");
        Assert.That(Sent(-35), Is.EqualTo(-33.6).Within(0.011));

        _autoSteer.Disengage();
        Assert.That(Sent(0.3), Is.EqualTo(0.3).Within(0.011), "AutoSteer off: nothing added");
    }

    [Test]
    public void Stopping_the_backend_adds_nothing_more()
    {
        Seconds(10, inWork: true);
        _service.Stop();
        Assert.That(Sent(0.3), Is.EqualTo(0.3).Within(0.011));
        Assert.That(_service.Work, Is.EqualTo(SteerWork.NotSplit));
        Assert.That(_timer.IsEnabled, Is.False);
    }

    [Test]
    public void A_step_off_the_host_loop_is_refused_in_a_test_build()
    {
        var stuck = Substitute.For<IUiDispatcher>();
        stuck.CheckAccess().Returns(false);
        var other = new SteerTrimService(_store, _modules, _autoSteer, stuck, new OneTimerFactory(new ManualUiTimer()), _clock);
        Assert.Throws<InvalidOperationException>(() => other.Tick());
    }
}
