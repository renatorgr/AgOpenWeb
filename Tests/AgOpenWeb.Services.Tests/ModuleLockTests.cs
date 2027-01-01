// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// #1088: where the module PGNs go once a module has answered. A module that answers from
/// loopback (the HAT's daemon, the simulator) was never counted as found, so every PGN (254 at
/// 100 Hz, 239, ...) kept going to the broadcast of every interface, the Wi-Fi the tablets use
/// included. Found, the PGNs go to the module only; the hello still goes everywhere once a
/// second, so a module on the cable beside the HAT is still found.
/// </summary>
[TestFixture]
public class ModuleLockTests
{
    private static readonly IPEndPoint Loopback = new(IPAddress.Loopback, 8888);
    private static readonly IPEndPoint WifiBroadcast = new(IPAddress.Parse("10.42.0.255"), 8888);
    private static readonly IPEndPoint CableBroadcast = new(IPAddress.Parse("192.168.5.255"), 8888);

    private static UdpCommunicationService Service()
    {
        var service = new UdpCommunicationService(new Interfaces(
            new LocalNetworkAddress(IPAddress.Parse("10.42.0.1"), 24, "wlan0"),
            new LocalNetworkAddress(IPAddress.Parse("192.168.5.10"), 24, "eth0")));
        service.RefreshDiscoveryForTest();
        return service;
    }

    // A module's hello reply: 0x80 0x81, source, PGN, length 5, five zero bytes, crc.
    private static byte[] Hello(byte pgn) => new byte[] { 0x80, 0x81, pgn, pgn, 5, 0, 0, 0, 0, 0, 0 };

    private static void HeardFrom(UdpCommunicationService service, byte pgn, string from) =>
        service.UpdateModuleConnection(Hello(pgn), new IPEndPoint(IPAddress.Parse(from), 8888));

    [Test]
    public void Before_any_module_answers_the_PGNs_go_to_every_interface()
    {
        var service = Service();

        Assert.That(service.ModuleTargets(hello: false), Is.EquivalentTo(new[] { Loopback, WifiBroadcast, CableBroadcast }));
    }

    [Test]
    public void A_module_that_answers_from_loopback_gets_the_PGNs_and_the_interfaces_do_not()
    {
        var service = Service();
        HeardFrom(service, 126, "127.0.0.1");

        Assert.That(service.ModuleTargets(hello: false), Is.EqualTo(new[] { Loopback }));
    }

    [Test]
    public void The_hello_still_goes_to_every_interface_when_a_module_is_found()
    {
        var service = Service();
        HeardFrom(service, 126, "127.0.0.1");

        Assert.That(service.ModuleTargets(hello: true), Is.EquivalentTo(new[] { Loopback, WifiBroadcast, CableBroadcast }));
    }

    [Test]
    public void A_module_on_the_cable_after_one_on_loopback_moves_the_PGNs_to_the_cable_and_loopback_keeps_them()
    {
        var service = Service();
        HeardFrom(service, 126, "127.0.0.1");
        HeardFrom(service, 123, "192.168.5.123");

        Assert.That(service.ModuleTargets(hello: false), Is.EquivalentTo(new[] { CableBroadcast, Loopback }));
    }

    [Test]
    public void A_module_on_the_cable_locks_to_its_subnet_as_before()
    {
        var service = Service();
        HeardFrom(service, 126, "192.168.5.126");

        Assert.That(service.ModuleTargets(hello: false), Is.EquivalentTo(new[] { CableBroadcast, Loopback }));
        Assert.That(service.GetActiveModuleSubnet(), Is.EqualTo("192.168.5"));
    }

    [Test]
    public void Loopback_after_a_module_on_the_cable_does_not_take_the_cable_away()
    {
        var service = Service();
        HeardFrom(service, 126, "192.168.5.126");
        HeardFrom(service, 121, "127.0.0.1");

        Assert.That(service.ModuleTargets(hello: false), Is.EquivalentTo(new[] { CableBroadcast, Loopback }));
    }

    [Test]
    public void The_corrections_are_not_sent_to_the_loopback_subnet()
    {
        var service = Service();
        HeardFrom(service, 126, "127.0.0.1");

        Assert.That(service.GetActiveModuleSubnet(), Is.Not.EqualTo("127.0.0"));
    }

    [Test]
    public void With_no_answer_for_the_timeout_the_PGNs_go_to_every_interface_again()
    {
        var service = Service();
        HeardFrom(service, 126, "127.0.0.1");
        service.ModuleLastHeardForTest(DateTime.UtcNow.AddSeconds(-6));

        Assert.That(service.ModuleTargets(hello: false), Is.EquivalentTo(new[] { Loopback, WifiBroadcast, CableBroadcast }));
    }

    [Test]
    public void A_module_that_answers_on_another_subnet_does_not_keep_the_PGNs_on_the_one_gone_silent()
    {
        var service = Service();
        HeardFrom(service, 126, "192.168.5.126");
        service.ModuleLastHeardForTest(DateTime.UtcNow.AddSeconds(-6));
        HeardFrom(service, 126, "10.42.0.126");   // the board is back with another address: it answers the hello only

        Assert.That(service.ModuleTargets(hello: false), Is.EquivalentTo(new[] { Loopback, WifiBroadcast, CableBroadcast }));
        HeardFrom(service, 126, "10.42.0.126");
        Assert.That(service.ModuleTargets(hello: false), Is.EquivalentTo(new[] { WifiBroadcast, Loopback }), "found there");
    }

    [Test]
    public void One_on_loopback_does_not_keep_the_PGNs_on_a_cable_gone_silent()
    {
        var service = Service();
        HeardFrom(service, 126, "192.168.5.126");
        service.ModuleLastHeardForTest(DateTime.UtcNow.AddSeconds(-6));
        HeardFrom(service, 121, "127.0.0.1");

        Assert.That(service.ModuleTargets(hello: false), Is.EquivalentTo(new[] { Loopback, WifiBroadcast, CableBroadcast }));
    }

    [Test]
    public void A_cable_found_after_a_loopback_that_had_gone_quiet_is_kept()
    {
        var service = Service();
        HeardFrom(service, 126, "127.0.0.1");
        service.ModuleLastHeardForTest(DateTime.UtcNow.AddSeconds(-4.9));
        HeardFrom(service, 123, "192.168.5.123");
        Thread.Sleep(200);

        Assert.That(service.ModuleTargets(hello: false), Is.EquivalentTo(new[] { CableBroadcast, Loopback }));
    }

    // The task controller's heartbeat: 0x80 0x81, source 0x80, PGN 240, its two bytes, crc.
    private static void TaskControllerHeard(UdpCommunicationService service, string from) =>
        service.UpdateModuleConnection(new byte[] { 0x80, 0x81, 0x80, 240, 2, 0, 0, 0 }, new IPEndPoint(IPAddress.Parse(from), 8888));

    [TestCase((byte)229, true)]    // the sections
    [TestCase((byte)241, true)]    // section control on, off
    [TestCase((byte)243, true)]    // the open field's name
    [TestCase((byte)254, false)]   // the steering: the modules' only
    [TestCase((byte)239, false)]
    public void With_the_modules_on_loopback_the_task_controller_gets_its_own_packets_where_it_is(byte pgn, bool sent)
    {
        var service = Service();
        HeardFrom(service, 126, "127.0.0.1");
        TaskControllerHeard(service, "192.168.5.20");

        var copy = service.TaskControllerCopy(new byte[] { 0x80, 0x81, 0x7F, pgn, 1, 0, 0 }, service.ModuleTargets(hello: false));

        Assert.That(copy, Is.EqualTo(sent ? new IPEndPoint(IPAddress.Parse("192.168.5.20"), 8888) : null));
    }

    [Test]
    public void The_task_controller_gets_no_second_copy_where_the_modules_packets_reach_it()
    {
        var sections = new byte[] { 0x80, 0x81, 0x7F, 229, 1, 0, 0 };
        var service = Service();
        TaskControllerHeard(service, "192.168.5.20");
        Assert.That(service.TaskControllerCopy(sections, service.ModuleTargets(hello: false)), Is.Null, "every interface's broadcast");

        HeardFrom(service, 126, "192.168.5.126");
        Assert.That(service.TaskControllerCopy(sections, service.ModuleTargets(hello: false)), Is.Null, "the modules' subnet is its own");

        TaskControllerHeard(service, "10.42.0.20");
        Assert.That(service.TaskControllerCopy(sections, service.ModuleTargets(hello: false)), Is.Not.Null, "on another subnet");
    }

    private sealed class Interfaces(params LocalNetworkAddress[] addresses) : ILocalNetworkInfoProvider
    {
        public IReadOnlyList<LocalNetworkAddress> GetIPv4Addresses() => addresses;
    }
}
