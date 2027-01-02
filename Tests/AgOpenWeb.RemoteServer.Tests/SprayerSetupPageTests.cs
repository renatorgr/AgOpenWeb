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
    /// <summary>A sprayer's own bytes near the end of the Config frame's tail, the tank's colour, then the wheels it steers
    /// with, and what follows them (MachinePictureFrameTests.LinksTail).</summary>
    public const int ConfigTail = 4 + 1 + After;
    private const int After = MachinePictureFrameTests.LinksTail;

    [Test]
    public void A_sprayers_tank_colour_and_steering_end_the_config_frame()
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
            Assert.That(white[^(1 + After)], Is.Zero, "the front wheels, by definition");
        });

        before = p.ConfigFingerprint();
        config.Vehicle.AllWheelSteering = true;
        byte[] four = WireCodec.EncodeConfig(p.BuildConfig());
        Assert.Multiple(() =>
        {
            Assert.That(p.ConfigFingerprint(), Is.Not.EqualTo(before), "the change sends the frame again");
            Assert.That(four[^(1 + After)], Is.EqualTo(1));
            Assert.That(four[..^(1 + After)], Is.EqualTo(green[..^(1 + After)]), "every byte before it as before");
            Assert.That(Read("transport.js"), Does.Match(
                @"directionMarkersVisible = u8\(\) !== 0;\s*(?://[^\n]*\n\s*)*if \(o \+ 4 <= dv\.byteLength\) vehicle\.tankColor = i32\(\) & 0xFFFFFF;\s*(?://[^\n]*\n\s*)*if \(o \+ 1 <= dv\.byteLength\) vehicle\.allWheelSteering = u8\(\) !== 0;"),
                "read where WireCodec.EncodeConfig writes them, only when the frame has them");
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

    // The page's own functions, drawn on a canvas that keeps only where the frame is and each wheel's angle.
    [TestCase(3, true, "{\"wheels\":[[-0.9,-1.65,-12],[-0.9,1.65,12],[0.9,-1.65,-12],[0.9,1.65,12]],\"ahead\":1.65}")]
    [TestCase(3, false, "{\"wheels\":[[-0.9,0,0],[-0.9,3.3,12],[0.9,0,0],[0.9,3.3,12]],\"ahead\":0}")]
    [TestCase(0, true, "{\"wheels\":[[-0.9,0,0],[-0.9,3.3,12],[0.9,0,0],[0.9,3.3,12]],\"ahead\":0}", Description = "another machine with it kept")]
    public void With_all_four_wheels_the_rear_ones_turn_the_other_way_about_the_machines_middle(int type, bool all, string expected)
    {
        string map = Read("js", "map-draw.js");
        string drawn = Node($$"""
            const veh = { type: {{type}}, allWheelSteering: {{(all ? "true" : "false")}}, wheelbase: 3.3, trackWidth: 1.8 }, tick = { vehicleSteerAngle: 12 };
            const SPRAYER_TYRE = { w: 0.42, d: 1.57 }, vehTyresDrawn = () => false, wheels = [];
            let at = [0, 0], dir = 0;
            const canvas = { save() { at = [0, 0]; dir = 0; }, restore() {}, translate(x, y) { at = [x, y]; }, rotate(a) { dir = -a || 0; } };
            const iTyre = () => wheels.push([at[0], at[1], dir]);
            {{Regex.Match(map, @"function vehSteersAll\(.*").Value}}
            {{Regex.Match(map, @"function vehPivotAhead\(.*").Value}}
            {{Function("map-draw.js", "sprayerWheelsSk")}}
            sprayerWheelsSk(canvas, veh.trackWidth, veh.wheelbase, {}, vehPivotAhead(veh), vehSteersAll(veh));
            process.stdout.write(JSON.stringify({ wheels: wheels.map(w => w.map(n => Math.round(n * 1000) / 1000 || 0)), ahead: vehPivotAhead(veh) }));
            """);
        Assert.That(drawn, Is.EqualTo(expected));
    }

    [Test]
    public void The_choice_is_asked_of_a_sprayer_only_and_says_to_keep_the_counts_per_degree()
    {
        string html = Read("index.html");
        var buttons = Regex.Matches(html, @"<button[^>]*data-key=""vehicle\.allWheelSteering""[^>]*>").Select(m => m.Value).ToList();
        Assert.That(buttons, Has.Count.EqualTo(2));
        Assert.That(buttons.Select(b => Regex.Match(b, @"data-val=""(\d)""").Groups[1].Value), Is.EqualTo(new[] { "0", "1" }));
        int first = html.IndexOf(buttons[0], StringComparison.Ordinal);
        string around = html.Substring(first - 600, 1900);
        Assert.That(around, Does.Contain("data-vshow=\"sprayer\"").And.Contain("Steering with AutoSteer on").And.Contain("don't halve them for four wheels"));
    }

    // hidden is display: none of the browser's own sheet, which any display in the page's css beats: the two buttons showed on
    // a tractor's page.
    [Test]
    public void A_row_of_another_machine_is_really_hidden_whatever_its_class_shows_it_as()
    {
        string css = string.Concat(Directory.GetFiles(Path.Combine(WwwRoot(), "css"), "*.css").Select(File.ReadAllText));
        bool Shown(string c) => Regex.IsMatch(css, $@"(^|\}}|,)\s*\.{Regex.Escape(c)}\s*(,[^{{}}]*)?\{{[^}}]*display:\s*(flex|grid|block)", RegexOptions.Multiline);
        bool Hides(string c) => Regex.IsMatch(css, $@"\.{Regex.Escape(c)}\[hidden\][^{{}}]*\{{\s*display:\s*none");
        var rows = Regex.Matches(Read("index.html"), @"<\w+[^>]*\bdata-vshow=""[^>]*>").Select(m => m.Value).ToList();
        Assert.That(rows, Has.Count.GreaterThan(10));
        foreach (string row in rows)
        {
            string[] classes = Regex.Match(row, @"\bclass=""([^""]*)""").Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (classes.Any(Shown)) Assert.That(classes.Any(Hides), Is.True, row);
        }
        Assert.That(Shown("ln-seg") && Shown("vc-colourrow"), Is.True, "the rows that made this needed are read");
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
