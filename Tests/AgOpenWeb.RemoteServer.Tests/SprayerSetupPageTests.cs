// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgOpenWeb.Models.Configuration;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// A self-propelled sprayer's own setup on the page (fork only): the one measure of its boom in place of the hitch fields a
/// sprayer does not have, and its tank's colour, which ends the Config frame. The page's own functions run in node.
/// </summary>
[TestFixture]
public class SprayerSetupPageTests
{
    /// <summary>The tank colour's bytes: the last of the Config frame's tail. A setting added later goes after it, and its
    /// test makes room for it here.</summary>
    public const int ConfigTail = 4;

    [Test]
    public void The_tank_colour_ends_the_config_frame()
    {
        var config = new ConfigurationStore();
        var p = TramPassFrameTests.Projector(config, new AgOpenWeb.Models.State.ApplicationState());
        byte[] white = WireCodec.EncodeConfig(p.BuildConfig());
        long before = p.ConfigFingerprint();
        config.Vehicle.TankColor = 0x12AB34;
        byte[] green = WireCodec.EncodeConfig(p.BuildConfig());
        Assert.Multiple(() =>
        {
            Assert.That(p.ConfigFingerprint(), Is.Not.EqualTo(before), "the change sends the frame again");
            Assert.That(BitConverter.ToUInt32(white.AsSpan()[^ConfigTail..]), Is.EqualTo(VehicleConfig.DefaultTankColor));
            Assert.That(BitConverter.ToUInt32(green.AsSpan()[^ConfigTail..]), Is.EqualTo(0x12AB34u));
            Assert.That(green[..^ConfigTail], Is.EqualTo(white[..^ConfigTail]), "every byte before it as before");
            Assert.That(Read("transport.js"), Does.Match(
                @"directionMarkersVisible = u8\(\) !== 0;\s*(?://[^\n]*\n\s*)*if \(o \+ 4 <= dv\.byteLength\) vehicle\.tankColor = i32\(\) & 0xFFFFFF;"),
                "read where WireCodec.EncodeConfig writes it, only when the frame has it");
        });
    }

    // The tool types of the page: 0 front, 1 rear, 2 TBT, 3 trailing. A tractor (0) is asked what it always was.
    [TestCase(3, 1, "vehicle.boomBehindAxle")]
    [TestCase(3, 0, "vehicle.frontHitchLength")]
    [TestCase(3, 3, "vehicle.hitchType,vehicle.hitchLength")]
    [TestCase(3, 2, "vehicle.hitchType,vehicle.hitchLength")]
    [TestCase(0, 1, "vehicle.hitchType,vehicle.threePointHitchLength,vehicle.hitchLength")]
    [TestCase(0, 0, "vehicle.hitchType,vehicle.threePointHitchLength,vehicle.hitchLength,vehicle.frontHitchLength")]
    [TestCase(1, 0, "vehicle.hitchType,vehicle.threePointHitchLength,vehicle.hitchLength,vehicle.frontHitchLength")]
    public void The_vehicle_page_asks_a_sprayer_only_for_the_measure_its_tool_takes(int vehicle, int tool, string expected)
    {
        string html = Read("index.html");
        string[] keys = ["vehicle.hitchType", "vehicle.boomBehindAxle", "vehicle.threePointHitchLength", "vehicle.hitchLength", "vehicle.frontHitchLength"];
        var shown = JsonDocument.Parse(Node(Function("settings-panels.js", "vcShown") + $"process.stdout.write(JSON.stringify(vcShown({vehicle}, {tool})));")).RootElement;
        var asked = keys.Where(key =>
        {
            var field = Regex.Match(html, $@"<(?:input|select)[^>]*data-key=""{Regex.Escape(key)}""[^>]*>").Value;
            var when = Regex.Match(field, @"data-vshow=""(\w+)""");
            return !when.Success || shown.GetProperty(when.Groups[1].Value).GetBoolean();
        });
        Assert.That(string.Join(",", asked), Is.EqualTo(expected));
    }

    [Test]
    public void Every_mark_on_the_vehicle_page_is_one_the_page_knows()
    {
        var known = JsonDocument.Parse(Node(Function("settings-panels.js", "vcShown") + "process.stdout.write(JSON.stringify(Object.keys(vcShown(0, 0))));"))
            .RootElement.EnumerateArray().Select(k => k.GetString()).ToList();
        Assert.That(Regex.Matches(Read("index.html"), @"data-vshow=""(\w+)""").Select(m => m.Groups[1].Value).Distinct(), Is.SubsetOf(known));
    }

    [TestCase("{ threePointHitchLength: 1.2 }", "{ workingPointFromHitch: 0.7 }", 1.9)]
    [TestCase("{ threePointHitchLength: -1.2 }", "{ workingPointFromHitch: 0 }", 1.2, Description = "an older profile's sign")]
    public void The_booms_measure_is_the_hitch_and_the_working_point_added_up(string vehicle, string tool, double expected)
    {
        var read = Node($"const config = {{ vehicle: {vehicle}, tool: {tool} }};\n" + Function("cfg-controls.js", "cfgGet")
            + "process.stdout.write(String(cfgGet('vehicle.boomBehindAxle')));");
        Assert.That(double.Parse(read, System.Globalization.CultureInfo.InvariantCulture), Is.EqualTo(expected).Within(1e-9));
    }

    [TestCase("{ tankColor: 0x2D7A32 }", true, 0x2D7A32u)]
    [TestCase("{ tankColor: 0x2D7A32 }", false, VehicleConfig.DefaultTankColor, Description = "Map drawings off")]
    [TestCase("{}", true, VehicleConfig.DefaultTankColor, Description = "a host from before the setting")]
    public void The_map_draws_the_tank_in_its_colour(string vehicle, bool drawings, uint expected)
    {
        string map = Read("js", "map-draw.js");
        string white = Regex.Match(map, @"const SPRAYER_TANK = 0x[0-9A-F]{6};").Value;
        string drawn = Node($"const FX = {{ MAP_DRAWINGS: 1 }}, extraOn = () => {(drawings ? "true" : "false")};\n{white}\n"
            + Function("map-draw.js", "sprayerTankColour") + $"process.stdout.write(String(sprayerTankColour({vehicle})));");
        Assert.That(uint.Parse(drawn), Is.EqualTo(expected));
        Assert.That(Regex.Match(map, @"function sprayerBodySk\(.*?\n\}", RegexOptions.Singleline).Value, Does.Contain("sprayerTankColour(veh)"));
    }

    private static string Function(string file, string name)
    {
        var m = Regex.Match(Read("js", file), $@"^function {name}\(.*?^\}}\n", RegexOptions.Singleline | RegexOptions.Multiline);
        Assert.That(m.Success, $"{name} in js/{file}");
        return m.Value;
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-sprayer-setup-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script);
        try
        {
            var start = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(path);
            Process p;
            try { p = Process.Start(start)!; }
            catch (System.ComponentModel.Win32Exception) { Assert.Ignore("node is not installed"); throw; }
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEnd();
            Assert.That(p.WaitForExit(30_000), Is.True, "node did not finish");
            Assert.That(p.ExitCode, Is.Zero, stderr);
            return stdout.Result;
        }
        finally { File.Delete(path); }
    }

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([WwwRoot(), .. path])).Replace("\r\n", "\n");

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "the repo root (AgOpenWeb.sln) above the test's folder");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
