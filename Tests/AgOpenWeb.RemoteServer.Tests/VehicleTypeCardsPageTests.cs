// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>Every vehicle type is offered on the Vehicle page and in the steer wizard, and each has its own setup pictures
/// (fork only: the self-propelled sprayer is the fourth). A type added to <see cref="VehicleType"/> without its card, or a
/// list of pictures one short, showed the tractor's card picked and a broken picture.</summary>
[TestFixture]
public class VehicleTypeCardsPageTests
{
    private static readonly int[] Types = Enum.GetValues<VehicleType>().Select(t => (int)t).ToArray();

    [Test]
    public void The_Vehicle_page_has_a_card_for_every_type()
    {
        var html = Read("index.html");
        var cards = Regex.Matches(html, @"<button[^>]*data-key=""vehicle\.type""[^>]*data-val=""(\d)""[^>]*>\s*<img[^>]*src=""/icons/([^""]+)""");
        Assert.That(cards.Select(m => int.Parse(m.Groups[1].Value)), Is.EqualTo(Types));
        foreach (Match m in cards) Assert.That(Icon(m.Groups[2].Value), Does.Exist);
    }

    [Test]
    public void The_steer_wizard_has_a_card_for_every_type()
    {
        var line = Regex.Match(Read("js", "wizards.js"), @"<div class=""wz-cards four"">.*(?:\n.*)?").Value;
        Assert.That(Regex.Matches(line, @"\bc\((\d), '").Select(m => int.Parse(m.Groups[1].Value)), Is.EqualTo(Types));
    }

    // Each list of setup pictures the pages index by the vehicle type, '' where a type has none.
    [TestCase("settings-panels.js")]
    [TestCase("wizards.js")]
    public void Each_setup_picture_is_there_for_every_type(string file)
    {
        var lists = Regex.Matches(Read("js", file), @"\[((?:'\w*', )*'(?:Wheelbase|TrackWidth|Antenna)Tractor\w*'(?:, '\w*')*)\]");
        Assert.That(lists, Has.Count.EqualTo(4), "the wheelbase, the track width and the antenna's two");
        foreach (Match list in lists)
        {
            var names = list.Groups[1].Value.Split(", ").Select(n => n.Trim('\'')).ToList();
            Assert.That(names, Has.Count.EqualTo(Types.Length), list.Value);
            foreach (var name in names.Where(n => n.Length > 0)) Assert.That(Icon(name + ".png"), Does.Exist);
        }
    }

    private static string Icon(string name) => Path.Combine(WwwRoot(), "icons", name);

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([WwwRoot(), .. path]));

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
