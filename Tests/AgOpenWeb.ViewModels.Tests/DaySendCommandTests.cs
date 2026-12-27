// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services.DaySend;
using AgOpenWeb.Services.HandTests;
using AgOpenWeb.Services.Threading;
using NUnit.Framework;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// The Fork Extras page's box for the day's work (fork only): <c>daysend.now</c> and <c>daysend.auto|1|0</c> reach
/// <see cref="DaySendService"/> through the wiring; anything else after <c>daysend.auto|</c> changes nothing.
/// </summary>
[TestFixture]
public class DaySendCommandTests
{
    private string _root = "";

    [SetUp]
    public void SetUp() => _root = Path.Combine(Path.GetTempPath(), "aow-daysend-cmd-" + Guid.NewGuid().ToString("N"));

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Test]
    public void The_commands_switch_the_setting_and_send()
    {
        string data = Path.Combine(_root, "AgOpenWeb");
        var handTests = new HandTestService(new InlineUiDispatcher(), null, Path.Combine(data, "HandTests"));
        handTests.ReadFolder();
        var s = new DaySendService(new InlineUiDispatcher(), new ManualUiTimerFactory(), handTests, dataFolder: data,
            roots: () => new DaySendRoots(data, Path.Combine(data, "Fields")));
        var told = new List<string>();
        s.Notice += told.Add;
        s.StartNow();

        RemoteServerWiring.DaySendCommand(s, "daysend.auto", "yes");
        Assert.That(s.Auto, Is.False);
        RemoteServerWiring.DaySendCommand(s, "daysend.auto", "1");
        Assert.That(s.Auto, Is.True);
        told.Clear();
        RemoteServerWiring.DaySendCommand(s, "daysend.now", "");
        Assert.That(s.Status, Does.StartWith("No shared folder"), "pressed with no shared folder: said");
        Assert.That(told, Has.Count.EqualTo(1));
        RemoteServerWiring.DaySendCommand(s, "daysend.auto", "0");
        Assert.That(s.Auto, Is.False);
    }
}
