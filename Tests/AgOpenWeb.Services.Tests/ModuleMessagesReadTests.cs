// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Services.AutoSteer;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// What the steer module and the IMU module say, read from the bytes AgOpenGPS's firmware sends: the low byte first, a
/// negative number in two bytes, each switch its own bit.
/// </summary>
[TestFixture]
public class ModuleMessagesReadTests
{
    private static byte[] Message(byte pgn, params byte[] data) => [0x80, 0x81, 126, pgn, (byte)data.Length, .. data, 0];

    /// <summary>-12.34 deg = 0xFB2E, 271.5 deg = 0x0A9B, -3.7 deg = 0xFFDB.</summary>
    [Test]
    public void Pgn253_angle_heading_roll_and_pwm()
    {
        Assert.That(PgnBuilder.TryParseSteerData(Message(253, 0x2E, 0xFB, 0x9B, 0x0A, 0xDB, 0xFF, 0x01, 87), out var d), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(d.ActualSteerAngle, Is.EqualTo(-12.34).Within(1e-9));
            Assert.That(d.ImuHeading, Is.EqualTo(271.5).Within(1e-9));
            Assert.That(d.ImuRoll, Is.EqualTo(-3.7).Within(1e-9));
            Assert.That((d.HasImuHeading, d.HasImuRoll), Is.EqualTo((true, true)));
            Assert.That(d.PwmDisplay, Is.EqualTo(87));
        });
    }

    /// <summary>9999 and 8888: the module has no IMU.</summary>
    [Test]
    public void Pgn253_without_an_IMU()
    {
        Assert.That(PgnBuilder.TryParseSteerData(Message(253, 0x10, 0x27, 0x0F, 0x27, 0xB8, 0x22, 0x01, 0), out var d), Is.True);
        Assert.That(d.ActualSteerAngle, Is.EqualTo(100).Within(1e-9));
        Assert.That((d.HasImuHeading, d.HasImuRoll), Is.EqualTo((false, false)));
    }

    /// <summary>Bit 0 the work switch (1 = not at work), 1 the steer switch, 2 the remote button, 5 the virtual WAS.</summary>
    [TestCase(0x00, true, false, false, false)]
    [TestCase(0x01, false, false, false, false)]
    [TestCase(0x03, false, true, false, false)]
    [TestCase(0x05, false, false, true, false)]
    [TestCase(0x21, false, false, false, true)]
    [TestCase(0xD9, false, false, false, false)]
    [TestCase(0x26, true, true, true, true)]
    public void Pgn253_each_switch_is_its_own_bit(byte switches, bool work, bool steer, bool button, bool vwas)
    {
        Assert.That(PgnBuilder.TryParseSteerData(Message(253, 0, 0, 0x0F, 0x27, 0xB8, 0x22, switches, 0), out var d), Is.True);
        Assert.That((d.WorkSwitchActive, d.SteerSwitchActive, d.RemoteButtonPressed, d.VwasFusionActive), Is.EqualTo((work, steer, button, vwas)));
    }

    [Test]
    public void Pgn211_heading_and_roll()
    {
        Assert.That(PgnBuilder.TryParseImuData(Message(211, 0x9B, 0x0A, 0xDB, 0xFF, 0, 0, 0, 0), out double heading, out double roll), Is.True);
        Assert.That(heading, Is.EqualTo(271.5).Within(1e-9));
        Assert.That(roll, Is.EqualTo(-3.7).Within(1e-9));
    }

    [Test]
    public void Pgn250_the_sensor()
    {
        Assert.That(PgnBuilder.TryParseSensorData(Message(250, 200, 1, 2, 3, 4, 5, 6, 7), out var d), Is.True);
        Assert.That(d.SensorValue, Is.EqualTo(200));
    }

    /// <summary>Another message, one cut short, or one with another header is none of them.</summary>
    [Test]
    public void Nothing_is_read_from_another_message()
    {
        byte[] data = [1, 2, 3, 4, 5, 6, 7, 8];
        foreach (byte pgn in new byte[] { 253, 211, 250 })
        {
            byte[] other = Message(252, data), cut = Message(pgn, data)[..13], header1 = Message(pgn, data), header2 = Message(pgn, data);
            header1[0] = 0x81;
            header2[1] = 0x80;
            foreach (var m in new[] { other, cut, header1, header2 })
                Assert.That((PgnBuilder.TryParseSteerData(m, out _), PgnBuilder.TryParseImuData(m, out _, out _), PgnBuilder.TryParseSensorData(m, out _)),
                    Is.EqualTo((false, false, false)), $"{pgn}: {Convert.ToHexString(m)}");
        }
    }
}
