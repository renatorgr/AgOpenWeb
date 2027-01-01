// AgOpenWeb
// Copyright (C) 2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// Menu panels stay on the screen at a bigger UI size: .ln-panel's max-height holds them and they
/// scroll. The AutoSteer panel set overflow: hidden over that scroll, so at 115 % and up on a
/// 1368x840 screen (and Full at 100 % on a 1280x800 tablet) Test Mode, Steer Wizard and the
/// Set/Act/Err bar were cut off. NTRIP Settings and Edit NTRIP Profile set their own max-height
/// (100vh - 72px), which left out the bar above them: Save was below the screen (24 Nov 2026).
/// </summary>
[TestFixture]
public class PanelFitTests
{
    [Test]
    public void The_AutoSteer_panes_scroll_between_the_title_bar_and_the_status_bar()
    {
        Assert.That(Html(), Does.Contain("<div id=\"autosteercfg\" class=\"ln-panel as-shell\">"),
            "the AutoSteer panel takes .ln-panel's max-height");
        var css = Css("panels.css");
        Assert.That(Decls(css, ".as-shell.open"), Is.SupersetOf(new[] { "display: flex", "flex-direction: column" }),
            "the open panel is a column: title bar, panes, status bar");
        Assert.That(Decls(css, ".as-titlebar"), Does.Contain("flex: none"), "the title bar keeps its height");
        Assert.That(Decls(css, ".as-statusbar"), Does.Contain("flex: none"), "the Set/Act/Err bar keeps its height");
        Assert.That(Decls(css, ".as-body"), Is.SupersetOf(new[] { "flex: 1 1 auto", "min-height: 0", "overflow: auto" }),
            "the panes take what is left and scroll");
    }

    /// <summary>
    /// The AutoSteer tabs are not all as tall: at a bigger UI size or on a shorter screen only the
    /// taller ones (Steering Sensor, Deadzone / Timing) scrolled, and their scroll bar took its width
    /// from the panes, so their sliders and + buttons ended a scroll bar short of the Pure Pursuit and
    /// Gain tabs' (a tester, 27 Nov 2026; 12 of 32 screen, UI size and Half/Full cases measured). The
    /// body keeps the scroll bar's room whether a tab scrolls or not.
    /// </summary>
    [Test]
    public void Every_AutoSteer_tab_keeps_the_scroll_bars_room()
    {
        Assert.That(Decls(Css("panels.css"), ".as-body"), Does.Contain("scrollbar-gutter: stable"),
            "a tab that scrolls is as wide as one that does not");
    }

    [Test]
    public void The_NTRIP_panels_take_the_menu_panels_max_height()
    {
        var html = Html();
        Assert.That(html, Does.Contain("<div id=\"ntripsettings\" class=\"ln-panel nio-ntset\">"));
        Assert.That(html, Does.Contain("<div id=\"ntripeditor\" class=\"ln-panel nio-ntedit\">"));
        var css = Css("panels.css");
        foreach (var sel in new[] { ".nio-ntset", ".nio-ntedit" })
        {
            var decls = Decls(css, sel);
            Assert.That(decls, Is.Not.Empty, sel);
            Assert.That(decls, Has.None.StartsWith("max-height"), sel + " leaves the max-height to .ln-panel");
        }
    }

    /// <summary>
    /// A sub-panel's header is ← Back, the title and ✕. Most sub-panels give the Back button the ✕'s class
    /// (.ln-x), which has no margin, so the title touched the arrow; only the two with .ln-back had a gap (a tester,
    /// 20 Dec 2026). The header's own gap spaces them, whichever class the button has, and .ln-back has no margin
    /// of its own, so every header is alike (official #1117, for issue #1115).
    /// </summary>
    [Test]
    public void The_back_arrow_keeps_a_gap_from_the_title()
    {
        var heads = Regex.Matches(Html(), @"<div class=""ln-hdr"">\s*<button[^>]*>←</button>\s*<span class=""ln-hdr-title""");
        Assert.That(heads.Count, Is.GreaterThan(20), "the sub-panels' headers start with the ← button, then the title");
        var css = Css("panels.css");
        Assert.That(Decls(css, ".ln-hdr"), Does.Contain("gap: 8px"), "the header keeps 8 px between the ← and the title");
        Assert.That(Decls(css, ".ln-back"), Has.None.StartsWith("margin"), ".ln-back adds no margin to the header's gap");
    }

    /// <summary>
    /// The menus' buttons sit in a grid (.fo-grid) that spaces them. Help has them one under the other with no
    /// grid, so they touched (a tester, 24 Dec 2026): it gives them the grid's gap.
    /// </summary>
    [Test]
    public void Helps_buttons_keep_the_gap_of_the_other_menus()
    {
        var help = Regex.Match(Html(), @"<div id=""help"" class=""[^""]*"">(.*?)\r?\n  </div>", RegexOptions.Singleline);
        Assert.That(help.Success, Is.True, "the Help panel");
        Assert.That(Regex.Matches(help.Groups[1].Value, @"\r?\n    <button class=""fo-btn").Count, Is.GreaterThan(1),
            "Help's buttons are the panel's own children, not in a grid");
        var css = Css("panels.css");
        Assert.That(Decls(css, ".fo-grid"), Does.Contain("gap: 6px"), "the other menus' gap");
        Assert.That(Decls(css, "#help > .fo-btn ~ .fo-btn"), Does.Contain("margin-top: 6px"), "Help's gap is the same");
    }

    /// <summary>
    /// The simulator bar is one row as wide as its buttons: at 150 % on a 1280 px screen it was wider than the
    /// screen, SIM and GPS under the left bar and Close at the screen's edge under the right one. It keeps between
    /// the side bars, on the map's own width with a card pane open, and goes on another row instead.
    /// </summary>
    [Test]
    public void The_simulator_bar_keeps_between_the_side_bars()
    {
        Assert.That(Decls(Css("map-hud.css"), "#simbar"), Is.SupersetOf(new[]
        {
            "flex-wrap: wrap", "width: max-content",
            "max-width: max(200px, calc(100 * var(--vw) - var(--map-l) - var(--map-r) - 144px))",
        }));
    }

    /// <summary>
    /// Extra Guides and the box with how many stand side by side in Screen &amp; Alerts' rows of three. Official's
    /// Direction Markers made eleven buttons before the box (Moving Parts is the fork's), and the box went on a row of
    /// its own under another button (1 Jan 2027). Worked out as the grid lays them, with Moving Parts shown or hidden.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void The_extra_guides_number_stands_beside_its_button(bool mapDrawingsOff)
    {
        var css = Css("panels.css");
        Assert.That(Decls(css, ".sa-grid"), Does.Contain("grid-template-columns: repeat(3, 1fr)"), "rows of three");
        Assert.That(Decls(css, ".sa-grid .sa-newrow"), Does.Contain("grid-column: 1"), "this class starts a row");

        var grid = Regex.Match(Html(), "<div class=\"sa-grid\">(.*?)</div>", RegexOptions.Singleline).Groups[1].Value;
        var places = new Dictionary<string, (int Row, int Column)>();
        int row = 0, column = 0;
        foreach (Match m in Regex.Matches(grid, "<(?:button|input) ([^>]*)>"))
        {
            string tag = m.Groups[1].Value;
            if (mapDrawingsOff && tag.Contains("data-fx=\"mapDrawings\"")) continue;
            if (column == 3 || (column > 0 && tag.Contains("sa-newrow"))) { row++; column = 0; }
            places[Regex.Match(tag, "(?:data-key|data-cmd|id)=\"([^\"]*)\"").Groups[1].Value] = (row, column++);
        }
        Assert.That(places, Does.ContainKey("display.extraGuidelines").And.ContainKey("sa-extracount"));
        var button = places["display.extraGuidelines"];
        Assert.That(places["sa-extracount"], Is.EqualTo((button.Row, button.Column + 1)), "the box right after its button");
    }

    /// <summary>Declarations of every rule whose selector list names <paramref name="selector"/> exactly.</summary>
    private static List<string> Decls(string css, string selector)
    {
        css = Regex.Replace(css, @"/\*.*?\*/", "", RegexOptions.Singleline);
        var decls = new List<string>();
        foreach (Match m in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}"))
        {
            if (!m.Groups[1].Value.Split(',').Any(s => s.Trim() == selector)) continue;
            decls.AddRange(m.Groups[2].Value.Split(';').Select(d => Regex.Replace(d.Trim(), @"\s+", " ")).Where(d => d.Length > 0));
        }
        return decls;
    }

    private static string Html() => MoveLockPageTests.WithoutMarks(File.ReadAllText(Path.Combine(WwwRoot(), "index.html")));

    private static string Css(string name) => File.ReadAllText(Path.Combine(WwwRoot(), "css", name));

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
