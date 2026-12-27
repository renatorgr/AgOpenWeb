// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The sections drawn as a strip over an implement's picture (<c>toolFootprintSk</c> and <c>sectionStripHalf</c> in
/// <c>js/map-layers.js</c>, run in node): deep enough on the screen for the colour of each to be seen however far the
/// map is zoomed out, as thin as the picture asks once that can be seen, and never deeper than the bars drawn with no
/// picture. A sprayer's strip is the deep one; over any other implement it is thin, so the machine shows.
/// </summary>
[TestFixture]
public class SectionStripTests
{
    private const double PictureHalf = 0.05; // m: the strip of the pictures drawn from shapes

    [TestCase(28, 0, 10, TestName = "A_32_m_sprayer_fitted_to_the_screen_has_a_strip_10_px_deep")]
    [TestCase(12, 0, 10, TestName = "Zoomed_further_out_it_is_still_10_px_deep")]
    [TestCase(150, 0, 15, TestName = "Zoomed_in_it_is_as_thin_as_the_picture_asks")]
    [TestCase(3, 0, 6, TestName = "It_is_never_deeper_than_the_2_m_bars")]
    [TestCase(28, 90, 10, TestName = "Driving_across_the_screen_it_is_10_px_deep_too")]
    [TestCase(28, 37, 10, TestName = "And_at_an_angle_across_it")]
    public void From_above(double pxPerM, double headingDeg, double depthPx)
        => Assert.That(Depth(TopDown(pxPerM), headingDeg), Is.EqualTo(depthPx).Within(0.01));

    [Test]
    public void On_a_tilted_map_it_is_10_px_deep_as_seen()
        => Assert.That(Depth(Tilted(60, 30, 700), 0), Is.EqualTo(10).Within(0.3)); // the far edge is a little smaller

    [TestCase(8, 0, 4, false, TestName = "Over_a_mower_zoomed_out_it_is_4_px_deep_with_no_outline")]
    [TestCase(28, 0, 4, false, TestName = "Over_a_mower_seen_from_nearer_it_is_4_px_deep_too")]
    [TestCase(28, 37, 4, false, TestName = "Over_a_mower_at_an_angle_across_the_screen_it_is_4_px_deep")]
    [TestCase(60, 0, 6, false, TestName = "Over_a_mower_it_is_as_thin_as_the_picture_asks_once_that_is_more")]
    [TestCase(150, 0, 15, true, TestName = "Over_a_mower_zoomed_in_the_sections_have_their_outline")]
    public void Over_an_implement_that_does_not_spray(double pxPerM, double headingDeg, double depthPx, bool outlined)
    {
        Assert.That(Depth(TopDown(pxPerM), headingDeg, sprays: false), Is.EqualTo(depthPx).Within(0.01));
        Assert.That(Outlined(TopDown(pxPerM), sprays: false), Is.EqualTo(outlined));
    }

    [Test]
    public void A_sprayers_sections_and_the_bars_with_no_picture_keep_their_outline()
    {
        Assert.That(Outlined(TopDown(8), sprays: true));
        Assert.That(Outlined(TopDown(8), sprays: false, picture: false));
    }

    [Test]
    public void Only_the_sprayers_pictures_have_the_deep_strip()
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "map-draw.js"));
        Assert.That(js.Contains("implementSprays = pic.work === 'sprayed';", StringComparison.Ordinal), "by the work of the picture drawn");
        Assert.That(Regex.Match(js, @"\nfunction implementPictureSk\(canvas\) \{\n  implementPictureOn = false;\n  implementSprays = false;").Success,
            "a frame starts with no sprayer");
    }

    [Test]
    public void With_no_picture_the_bars_are_2_m_deep_as_before()
        => Assert.That(Depth(TopDown(28), 0, picture: false), Is.EqualTo(56).Within(0.01));

    [Test]
    public void The_strip_stays_centred_where_the_picture_puts_it()
    {
        // 9.5 cm behind the tool's point, as the front sprayer's: from above, down the screen
        var y = Draw(TopDown(28), 0, true, ahead: -0.095).Select(p => p[1]).ToList();
        Assert.That((y.Min() + y.Max()) / 2, Is.EqualTo(400 + 0.095 * 28).Within(0.01));
    }

    [Test]
    public void Beside_the_cameras_own_plane_it_is_as_the_picture_asks()
    {
        // The point a metre ahead of the implement is behind the near plane: nothing to measure by, and no number
        // that is not one.
        double[] m = [28, 0, 0, 640, 0, -28, 0, 400, 0, 0, 1, 0, 0, -1, 0, 1.5];
        var p = Draw(m, 0, true);
        Assert.That(p.SelectMany(v => v).All(double.IsFinite));
        Assert.That(Half(m, 0), Is.EqualTo(PictureHalf));
    }

    /// <summary>How deep the first section is drawn on the screen, across the strip (px).</summary>
    private static double Depth(double[] perspM, double headingDeg, bool picture = true, bool sprays = true)
    {
        var p = Draw(perspM, headingDeg, picture, sprays: sprays);
        double wx = p[1][0] - p[0][0], wy = p[1][1] - p[0][1], dx = p[3][0] - p[0][0], dy = p[3][1] - p[0][1];
        return Math.Abs(wx * dy - wy * dx) / Math.Sqrt(wx * wx + wy * wy);
    }

    /// <summary>The corners of the section drawn round the tool's point, in screen pixels.</summary>
    private static List<double[]> Draw(double[] perspM, double headingDeg, bool picture, double ahead = 0, bool sprays = true)
        => JsonDocument.Parse(Node(Script(perspM, headingDeg, picture, ahead, sprays) + "toolFootprintSk(canvas); out(JSON.stringify(quads[0]));"))
            .RootElement.EnumerateArray().Select(v => new[] { v[0].GetDouble(), v[1].GetDouble() }).ToList();

    private static double Half(double[] perspM, double headingDeg)
        => double.Parse(Node(Script(perspM, headingDeg, true, 0, true) + "out(sectionStripHalf(tool, implementStrip.half, SECTION_STRIP_PX).half);"), CultureInfo.InvariantCulture);

    /// <summary>Whether a section is drawn with its black outline.</summary>
    private static bool Outlined(double[] perspM, bool sprays, bool picture = true)
        => Node(Script(perspM, 0, picture, 0, sprays) + "toolFootprintSk(canvas); out(outlines);") == "1";

    private static double[] TopDown(double pxPerM) => [pxPerM, 0, 0, 640, 0, -pxPerM, 0, 400, 0, 0, 1, 0, 0, 0, 0, 1];

    // Looking north, tilted from straight down, from `height` up: w is the depth in metres (as CoverageEdgeClipTests).
    private static double[] Tilted(double tiltDeg, double height, double focal)
    {
        double s = Math.Sin(tiltDeg * Math.PI / 180), c = Math.Cos(tiltDeg * Math.PI / 180);
        return [focal, 640 * s, 0, 640 * height * c,
                0, -focal * c + 400 * s, 0, focal * height * s + 400 * height * c,
                0, 0, 1, 0,
                0, s, 0, height * c];
    }

    private static string Script(double[] perspM, double headingDeg, bool picture, double ahead, bool sprays)
    {
        string Js(string file, string pattern)
        {
            var m = Regex.Match(File.ReadAllText(Path.Combine(WwwRoot(), "js", file)), pattern, RegexOptions.Singleline);
            Assert.That(m.Success, pattern + " in js/" + file);
            return m.Value;
        }
        return string.Create(CultureInfo.InvariantCulture, $$"""
            const tool = { e: 0, n: 0.001, heading: {{headingDeg}} * Math.PI / 180 }, camE = 0, camN = 0.001;
            const perspM = [{{string.Join(", ", perspM.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))}}];
            const scene = { toolSections: [{ left: -2, right: 2 }] }, tick = { sections: [1] };
            const implementPictureOn = {{(picture ? "true" : "false")}}, implementStrip = { half: {{PictureHalf}}, ahead: {{ahead}} };
            const implementSprays = {{(sprays ? "true" : "false")}};
            let outlines = 0;
            const SKP = { sectionFill: ['off', 'on'], sectionOutline: 'line' }, quads = [];
            const CK = { MOVE_VERB: 0, LINE_VERB: 1, CLOSE_VERB: 5,
              Path: { MakeFromCmds(c) { const p = []; for (let i = 0; c[i] !== 5; i += 3) p.push([c[i + 1], c[i + 2]]); p.delete = () => {}; return p; } } };
            const canvas = { drawPath(p, paint) { if (paint === 'on') quads.push(p.slice()); if (paint === 'line') outlines++; } };
            function renderTool() { return tool; }
            const out = v => process.stdout.write(String(v));
            """)
            + Js("projection.js", @"\nfunction applyM\(M, e, n\) \{.*?\n\}\n") + Js("projection.js", @"\nfunction w2s\(e, n\) \{.*?\n\}\n")
            + Js("projection.js", @"\nfunction pw\(e, n\) \{.*?\n\}\n") + Js("map-layers.js", @"\nconst SECTION_STRIP_PX = .*?\n\}\n")
            + Js("map-layers.js", @"\nfunction toolFootprintSk\(canvas\) \{.*?\n\}\n");
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-section-strip-" + Guid.NewGuid().ToString("N") + ".js");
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

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "the repo root (AgOpenWeb.sln) above the test's folder");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
