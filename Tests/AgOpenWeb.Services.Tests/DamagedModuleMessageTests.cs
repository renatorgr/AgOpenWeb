// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using AgOpenWeb.Models.Communication;
using AgOpenWeb.Services.Interfaces;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// A message of the steer module that did not arrive whole was used all the same: one bit of a PGN 253 is the operator's
/// steer switch, and it turned AutoSteer on by itself (the random careless user, round 10002 of 1 January 2027).
/// AgOpenGPS looks at the checksum of every message first (ReceiveFromAgIO).
/// </summary>
[TestFixture]
public class DamagedModuleMessageTests
{
    private sealed class NoNetwork : ILocalNetworkInfoProvider
    {
        public IReadOnlyList<LocalNetworkAddress> GetIPv4Addresses() => Array.Empty<LocalNetworkAddress>();
        public bool LoopbackOnly => true;
    }

    private static readonly IPEndPoint Module = new(IPAddress.Parse("192.168.5.126"), 5126);

    private static int Heard(params byte[][] messages)
    {
        var udp = new UdpCommunicationService(new NoNetwork());
        int heard = 0;
        udp.DataReceived += (_, _) => heard++;
        foreach (var m in messages) udp.ProcessReceivedData(m, Module, 1);
        return heard;
    }

    private static byte[] Message(byte pgn) => PgnProtocol.BuildPacket(pgn, new byte[] { 10, 0, 0, 0, 0, 0, 3, 0 });

    [TestCase(253)]
    [TestCase(250)]
    [TestCase(211)]
    [TestCase(234)]
    [TestCase(240)]
    [TestCase(221)]
    [TestCase(160)]
    [TestCase(161)]
    public void A_message_that_steers_or_switches_is_used_only_whole(byte pgn)
    {
        byte[] whole = Message(pgn), bit = Message(pgn), cut = Message(pgn)[..^1], longer = [.. Message(pgn), 0, 0];
        bit[11] ^= 1;
        byte[] length = Message(pgn);
        length[4] = 200;

        Assert.Multiple(() =>
        {
            Assert.That(Heard(whole), Is.EqualTo(1));
            Assert.That(Heard(longer), Is.EqualTo(1), "bytes after the checksum, as AgOpenGPS");
            Assert.That(Heard(bit), Is.Zero, "one bit changed on the way");
            Assert.That(Heard(cut), Is.Zero, "the end missing");
            Assert.That(Heard(length), Is.Zero, "a length longer than what came");
        });
    }

    /// <summary>Many firmwares write a fixed last byte in their hello, and AgOpenGPS has never looked at it, nor used 237.</summary>
    [TestCase(126)]
    [TestCase(123)]
    [TestCase(121)]
    [TestCase(203)]
    [TestCase(237)]
    public void The_others_are_used_as_before(byte pgn)
    {
        var m = Message(pgn);
        m[^1] = 71;
        Assert.That(Heard(m), Is.EqualTo(1));
    }

    [Test]
    public void A_damaged_message_does_not_count_as_the_module_heard()
    {
        var udp = new UdpCommunicationService(new NoNetwork());
        var bad = Message(253);
        bad[11] ^= 1;
        udp.ProcessReceivedData(bad, Module, 1);
        Assert.That(udp.GetModuleIpAddress(ModuleType.AutoSteer), Is.Null);
        udp.ProcessReceivedData(Message(253), Module, 1);
        Assert.That(udp.GetModuleIpAddress(ModuleType.AutoSteer), Is.EqualTo("192.168.5.126"));
    }

    /// <summary>With the sprayer module silent, rubbish with its number in it kept the map painting (the random careless user,
    /// round 11311 of 2 Jan 2027).</summary>
    [TestCase(160)]
    [TestCase(161)]
    public void Rubbish_with_a_sprayer_s_number_is_not_the_machine_module_heard(byte pgn)
    {
        var udp = new UdpCommunicationService(new NoNetwork());
        udp.ProcessReceivedData([0x80, 0x81, 0x7E, pgn, 177, 4, 90, 211, 3, 8], Module, 1);
        Assert.That(udp.IsModuleDataOk(ModuleType.Machine), Is.False);
    }
}
