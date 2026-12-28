// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using NUnit.Framework;

namespace AgOpenWeb.Models.Tests;

/// <summary>The steer module's firmware read from its own web page's answer (fork only).</summary>
[TestFixture]
public class SteerFirmwareTests
{
    private const string Fw = "v4.5_AiO_WEB 4.5";

    [TestCase("Nov 30 2026 00:00:01", SteerFirmwareSides.Taken, "30 Nov 2026")]
    [TestCase("Dec 23 2026 05:56:25", SteerFirmwareSides.Taken, "23 Dec 2026")]
    [TestCase("Nov 29 2026 23:59:59", SteerFirmwareSides.TooOld, "29 Nov 2026")]
    [TestCase("Nov  3 2026 09:00:00", SteerFirmwareSides.TooOld, "3 Nov 2026")] // the compiler's date, a day under 10
    [SetCulture("pt-PT")]
    public void The_forks_firmware_takes_the_settings_from_the_build_that_added_them(string built, SteerFirmwareSides sides, string date) =>
        Assert.That(SteerFirmware.Read($$"""{"fw":"{{Fw}}","built":"{{built}}","target":"TEENSY_MICROMOD","uptime":12}"""),
            Is.EqualTo(new SteerFirmware(sides, $"{Fw}, {date}")));

    [Test]
    public void The_Wi_Fi_add_on_gives_it_inside_its_own_answer_and_none_before_it_has_heard_the_board()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SteerFirmware.Read($$$"""{"ago":0.4,"s":{"fw":"{{{Fw}}}","built":"Dec 23 2026 05:56:25"}}""").Sides, Is.EqualTo(SteerFirmwareSides.Taken));
            Assert.That(SteerFirmware.Read("""{"ago":-1}"""), Is.EqualTo(SteerFirmware.Unknown));
        });
    }

    [TestCase("""{"fw":"SomethingElse 2.0","built":"Dec 23 2026 05:56:25"}""", SteerFirmwareSides.NotTaken, "SomethingElse 2.0, 23 Dec 2026")]
    [TestCase("<html>a router's page</html>", SteerFirmwareSides.NotTaken, "")]
    [TestCase("", SteerFirmwareSides.NotTaken, "")]
    [TestCase("""{"fw":"v4.5_AiO_WEB 4.5","built":"yesterday"}""", SteerFirmwareSides.Unknown, Fw)] // nothing locked on a guess
    public void Any_other_answer_is_another_firmware_and_a_date_that_does_not_read_is_not_known(string answer, SteerFirmwareSides sides, string name) =>
        Assert.That(SteerFirmware.Read(answer), Is.EqualTo(new SteerFirmware(sides, name)));

    [Test]
    public void Another_firmware_says_that_it_takes_them_with_a_code_in_its_answer()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SteerFirmware.Read("""{"fw":"Other 2.0","aow":["somethingElse", "steerSides"],"up":12}"""), Is.EqualTo(new SteerFirmware(SteerFirmwareSides.Taken, "Other 2.0 (steerSides)")));
            Assert.That(SteerFirmware.Read("""{"fw":"Other 2.0","built":"Jan  5 2027 10:00:00","aow":["steerSides"]}"""), Is.EqualTo(new SteerFirmware(SteerFirmwareSides.Taken, "Other 2.0, 5 Jan 2027 (steerSides)")));
            Assert.That(SteerFirmware.Read("""{"aow":["steerSides"]}"""), Is.EqualTo(new SteerFirmware(SteerFirmwareSides.Taken, "(steerSides)")));
            Assert.That(SteerFirmware.Read($$"""{"fw":"{{Fw}}","built":"Dec 28 2026 05:56:25","aow":["steerSides"]}""").Name, Does.EndWith(", 28 Dec 2026 (steerSides)"));
            Assert.That(SteerFirmware.Read($$"""{"fw":"{{Fw}}","built":"Dec 28 2026 05:56:25","aow":["somethingElse"]}""").Sides, Is.EqualTo(SteerFirmwareSides.NotTaken));
            Assert.That(SteerFirmware.Read("""{"fw":"Other 2.0","aow":["somethingElse"],"note":"steerSides"}""").Sides, Is.EqualTo(SteerFirmwareSides.NotTaken));
        });
    }

    [Test]
    public void A_name_is_cut_short() =>
        Assert.That(SteerFirmware.Read($$"""{"fw":"{{new string('x', 500)}}"}""").Name, Has.Length.EqualTo(40));
}
