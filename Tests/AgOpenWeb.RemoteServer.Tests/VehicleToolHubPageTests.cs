// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The Vehicle &amp; Tool picker's lists show the profiles in use when it opens, and again when the
/// pair in use changes while it is open. A name picked on an earlier visit stayed picked, and
/// Configure Tool… loads the name picked: a hand test set up with the sprayer's boom was driven with
/// the seed drill the app had started with (6 Dec 2026). Fork only.
/// </summary>
[TestFixture]
public class VehicleToolHubPageTests
{
    [Test]
    public void Opening_the_picker_shows_the_profiles_in_use_and_a_frame_keeps_a_pick_only_while_they_stay()
    {
        var wizards = File.ReadAllText(Path.Combine(WwwRoot(), "js", "wizards.js"));
        // A name picked is kept only when asked, and only if it is still in the list.
        Assert.That(wizards, Does.Contain("sel.value = keepPick && entries.some(e => e.name === prev) ? prev : activeName;"));
        // Kept only by a profiles frame, and only while that column's profile in use is the one shown.
        Assert.That(wizards, Does.Contain("const keepVeh = keepPick === true && profiles.activeVehicle === hubShownVeh;"));
        Assert.That(wizards, Does.Contain("const keepTool = keepPick === true && profiles.activeTool === hubShownTool;"));
        Assert.That(wizards, Does.Contain("if (document.getElementById('vehtoolhub').classList.contains('open')) refreshHub(true); }"));

        // Every way the picker opens calls refreshHub with no argument (lnOpen calls onOpen()): the
        // lists start on the profiles in use.
        foreach (var file in new[] { "left-nav.js", "field-builder.js" })
        {
            var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", file));
            Assert.That(js, Does.Contain("lnOpen('vehtoolhub', 'ln-vehicle', refreshHub)"), file);
        }
        var all = string.Concat(Directory.GetFiles(Path.Combine(WwwRoot(), "js"), "*.js").Select(File.ReadAllText));
        Assert.That(System.Text.RegularExpressions.Regex.Matches(all, @"lnOpen\('vehtoolhub'").Count, Is.EqualTo(2),
            "a new way to open the picker: check it starts on the profiles in use");
    }

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot")))
            dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "the repository's wwwroot");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
