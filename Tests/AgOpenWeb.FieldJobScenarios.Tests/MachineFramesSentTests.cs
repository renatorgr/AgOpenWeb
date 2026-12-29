// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Services;
using NUnit.Framework;

namespace AgOpenWeb.FieldJobScenarios.Tests;

/// <summary>
/// The count of the PGN 239 frames the app sends (it runs in milliseconds). Taken as ten a fix, with
/// the app sending one when it changes and every tenth tick (#802), the harness waited its whole 5 ms
/// at every fix and read nine of ten as lost, which excused every valve that did not follow.
/// </summary>
[TestFixture]
[Category("Unit")]
public class MachineFramesSentTests
{
    [Test]
    public void Only_the_239s_to_the_modules_count_and_every_call_reaches_the_service()
    {
        using var udp = new UdpCommunicationService(new NoNetworkInterfaces());
        var sent = new MachineFramesSent();
        var counting = sent.Counting(udp);

        counting.SendToModules([0x80, 0x81, 0x7F, PgnNumbers.MACHINE_DATA, 0]);
        counting.SendToModules([0x80, 0x81, 0x7F, 254, 0]);
        counting.SendToModules([]);
        counting.SendToLoopback([0x80, 0x81, 0x7F, PgnNumbers.MACHINE_DATA, 0]);

        Assert.That(sent.Count, Is.EqualTo(1));
        Assert.That(counting.DataSensors, Is.EqualTo(udp.DataSensors));
        Assert.That(counting.IsConnected, Is.EqualTo(udp.IsConnected));
    }
}
