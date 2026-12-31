// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// "GPS data lost" says why: nothing is heard, or a receiver is heard that sees no satellites (the lost byte is 2 then,
/// still "lost" to a page that reads it as yes or no). Told to reconnect the GPS module, the operator looked at the cable.
/// </summary>
[TestFixture]
public class GpsLostWhyTests
{
    [Test]
    public void The_frame_and_the_page_say_whether_the_receiver_is_heard()
    {
        byte[] Frame(bool lost, bool heard) => BatterySignTests.Frame(null, change: (state, projector) =>
        {
            state.Connections.IsGpsLost = lost;
            projector.GpsHasNoPositionProvider = () => heard;
        });
        Assert.That(new[] { Frame(false, true), Frame(true, false), Frame(true, true) }.Select(f => BatterySignTests.RunTransport(f, "gpsLost")),
            Is.EqualTo(new[] { "0", "1", "2" }));

        string js = Regex.Match(BatterySignTests.Js("alerts.js"), @"function syncGpsLost\(s\) \{.*?\n\}", RegexOptions.Singleline).Value;
        string said = BatterySignTests.Node("""
            const els = {}, tr = t => t;
            globalThis.document = { getElementById: id => els[id] ??= { textContent: '', classList: { toggle(c, on) { els[id].on = on; } } } };

            """ + js + """

            process.stdout.write([0, 1, 2].map(gpsLost => { syncGpsLost({ gpsLost }); return els.gpslost.on + ' ' + els['gpslost-why'].textContent; }).join('|'));
            """);
        Assert.That(said, Is.EqualTo("false Reconnect the GPS module, or start the simulator.|true Reconnect the GPS module, or start the simulator."
            + "|true The receiver sees no satellites. Look at its antenna and the sky above it."));
    }
}
