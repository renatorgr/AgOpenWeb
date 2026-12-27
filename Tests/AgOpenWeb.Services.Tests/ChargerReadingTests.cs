// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Services.Battery;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests;

/// <summary>
/// Fork: whether the device is on its charger, as each system tells it (<see cref="ChargerReading"/>). The status bar's
/// battery goes red without a charger, so a battery that takes no charge with the charger in (full, or held at 80 or
/// 85 % by the system) must not read as one without it.
/// </summary>
[TestFixture]
public class ChargerReadingTests
{
    [TestCase("Now drawing from 'AC Power'\n -InternalBattery-0 (id=1)\t73%; charging; 1:02 remaining present: true", ExpectedResult = true)]
    [TestCase("Now drawing from 'AC Power'\n -InternalBattery-0 (id=1)\t100%; charged; 0:00 remaining present: true", ExpectedResult = true, TestName = "macOS, full on the charger")]
    [TestCase("Now drawing from 'AC Power'\n -InternalBattery-0 (id=1)\t80%; AC attached; not charging present: true", ExpectedResult = true, TestName = "macOS, held at 80 %")]
    [TestCase("Now drawing from 'Battery Power'\n -InternalBattery-0 (id=1)\t73%; discharging; 4:10 remaining present: true", ExpectedResult = false)]
    [TestCase("Now drawing from 'Battery Power'\n -InternalBattery-0 (id=1)\t99%; (no estimate) present: true", ExpectedResult = false, TestName = "macOS, just unplugged")]
    public bool MacOS(string pmset) => ChargerReading.FromPmset(pmset);

    [TestCase("Charging\n", ExpectedResult = true)]
    [TestCase("Full\n", ExpectedResult = true)]
    [TestCase("Not charging\n", ExpectedResult = true)]
    [TestCase("Unknown\n", ExpectedResult = true)]
    [TestCase("Discharging\n", ExpectedResult = false)]
    [TestCase(null, ExpectedResult = true)]
    public bool Linux(string? status) => ChargerReading.FromLinuxStatus(status);

    // EXTRA_PLUGGED, then EXTRA_STATUS: 2 charging, 3 discharging, 4 not charging, 5 full.
    [TestCase(1, 2, ExpectedResult = true)]
    [TestCase(1, 4, ExpectedResult = true, TestName = "Android, held at 85 % on the charger")]
    [TestCase(2, 3, ExpectedResult = true, TestName = "Android, a USB port too weak to charge it")]
    [TestCase(8, 5, ExpectedResult = true, TestName = "Android, full in a dock")]
    [TestCase(0, 3, ExpectedResult = false)]
    [TestCase(0, 5, ExpectedResult = false, TestName = "Android, full and just unplugged")]
    [TestCase(-1, 2, ExpectedResult = true, TestName = "Android, what feeds it not told, charging")]
    [TestCase(-1, 3, ExpectedResult = false, TestName = "Android, what feeds it not told, discharging")]
    public bool Android(int plugged, int status) => ChargerReading.FromAndroid(plugged, status);
}
