// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services;
using AgOpenWeb.Services.AllSettings;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// View All Settings (fork only; File / Application Menu, <c>js/view-settings.js</c>): every setting of the Config
/// frame by the name its settings page gives it, in columns that scroll down only, with a search and a button per
/// group; and AgOpenGPS's ways to share them, the list as a picture and as text, each saved by the screen in control in
/// the data folder's AllSettings folder and served back by name (<see cref="AllSettingsFiles"/>).
/// </summary>
[TestFixture]
public class ViewAllSettingsPageTests
{
    // ---- The host: saving and serving the files ----

    private static SimpleWebServer.PostRequest Post(string? client, string name, byte[] body)
    {
        var q = new Dictionary<string, string> { ["name"] = name };
        if (client != null) q["client"] = client;
        return new SimpleWebServer.PostRequest(q, body);
    }

    private static string TempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "aow-viewsettings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Test]
    public void Only_the_screen_in_control_saves_a_file_and_any_screen_downloads_it_by_its_name()
    {
        string root = TempRoot();
        try
        {
            var authority = new ControlAuthority();
            Guid holder = Guid.NewGuid(), other = Guid.NewGuid();
            Assert.That(authority.Acquire(holder, "Cab"), Is.True);
            byte[] text = Encoding.UTF8.GetBytes("AgOpenWeb – View All Settings\r\n[Vehicle]\r\nWheelbase: 2.7 m\r\n");

            var refused = RemoteServerHost.SaveAllSettings(Post(other.ToString(), "a.txt", text), authority, root);
            var noClient = RemoteServerHost.SaveAllSettings(Post(null, "a.txt", text), authority, root);
            Assert.Multiple(() =>
            {
                Assert.That(refused.Status, Is.EqualTo(403));
                Assert.That(Encoding.UTF8.GetString(refused.Body), Is.EqualTo("view only"));
                Assert.That(noClient.Status, Is.EqualTo(403));
                Assert.That(Directory.Exists(Path.Combine(root, AllSettingsFiles.Folder)), Is.False, "nothing written");
            });

            var ok = RemoteServerHost.SaveAllSettings(Post(holder.ToString(), "AllSettings_Puma 180.txt", text), authority, root);
            var again = RemoteServerHost.SaveAllSettings(Post(holder.ToString(), "AllSettings_Puma 180.txt", text), authority, root);
            var notPng = RemoteServerHost.SaveAllSettings(Post(holder.ToString(), "x.png", text), authority, root);
            using var okJson = JsonDocument.Parse(ok.Body);
            using var againJson = JsonDocument.Parse(again.Body);
            using var notPngJson = JsonDocument.Parse(notPng.Body);
            Assert.Multiple(() =>
            {
                Assert.That(ok.Status, Is.EqualTo(200));
                Assert.That(okJson.RootElement.GetProperty("file").GetString(), Is.EqualTo("AllSettings_Puma 180.txt"));
                Assert.That(okJson.RootElement.GetProperty("refusal").GetString(), Is.EqualTo("None"));
                Assert.That(againJson.RootElement.GetProperty("file").GetString(), Is.EqualTo("AllSettings_Puma 180_2.txt"),
                    "never over the file already there");
                Assert.That(notPngJson.RootElement.GetProperty("file").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(notPngJson.RootElement.GetProperty("refusal").GetString(), Is.EqualTo("NotPng"));
            });

            var served = RemoteServerHost.AllSettingsFile("AllSettings_Puma 180.txt", root);
            File.WriteAllText(Path.Combine(root, "appsettings.json"), "{}");
            Assert.Multiple(() =>
            {
                Assert.That(served.Status, Is.EqualTo(200));
                Assert.That(served.ContentType, Is.EqualTo("text/plain; charset=utf-8"));
                Assert.That(served.Body, Is.EqualTo(text));
                Assert.That(RemoteServerHost.AllSettingsFile("../appsettings.json", root).Status, Is.EqualTo(404));
                Assert.That(RemoteServerHost.AllSettingsFile("..%2Fappsettings.json", root).Status, Is.EqualTo(404));
                Assert.That(RemoteServerHost.AllSettingsFile("Missing.txt", root).Status, Is.EqualTo(404));
            });
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Test]
    public void A_picture_is_served_as_a_png()
    {
        string root = TempRoot();
        try
        {
            var authority = new ControlAuthority();
            Guid holder = Guid.NewGuid();
            authority.Acquire(holder, "Cab");
            byte[] png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 };
            var ok = RemoteServerHost.SaveAllSettings(Post(holder.ToString(), "AllSettings.png", png), authority, root);
            Assert.That(ok.Status, Is.EqualTo(200));
            var served = RemoteServerHost.AllSettingsFile("AllSettings.png", root);
            Assert.That(served.ContentType, Is.EqualTo("image/png"));
            Assert.That(served.Body, Is.EqualTo(png));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Test]
    public void The_routes_are_the_ones_the_page_asks()
    {
        var host = File.ReadAllText(Path.Combine(WwwRoot(), "..", "RemoteServerHost.cs"));
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "view-settings.js"));
        Assert.Multiple(() =>
        {
            Assert.That(host, Does.Contain("server.MapPost(\"/all-settings/save\""));
            Assert.That(host, Does.Contain("server.MapGetPrefix(\"/all-settings/\""));
            Assert.That(js, Does.Contain("new URLSearchParams({ name, client: myClientId || '' })"));
            Assert.That(js, Does.Contain("fetch('/all-settings/save?' + q, { method: 'POST', body })"));
            Assert.That(js, Does.Contain("'/all-settings/' + encodeURIComponent(vsSaved)"));
            Assert.That(Regex.Matches(js, @"transport\.send\(").Count,
                Is.EqualTo(Regex.Matches(js, @"transport\.send\('diag\.page\|").Count),
                "it only reads the settings: no command, only a note for the app's log when a picture fails");
        });
    }

    [Test]
    public void The_picture_is_drawn_on_a_canvas_and_a_failure_is_said_and_logged()
    {
        // The picture was an SVG of the whole list made by html-to-image, which the FZ-G1's WebView2 did not draw: Save
        // Image saved nothing and said nothing (28 Dec 2026). It is drawn with the canvas's 2D API now, and every
        // failure shows its reason in red and goes to the app's log.
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "view-settings.js"));
        Assert.Multiple(() =>
        {
            Assert.That(js, Does.Not.Contain("htmlToImage"));
            Assert.That(js, Does.Contain("canvas.getContext('2d')"));
            Assert.That(js, Does.Contain("canvas.toBlob("));
            Assert.That(js, Does.Contain("transport.send('diag.page|View All Settings: ' + what + ': ' + why)"));
            foreach (var what in new[] { "could not make the picture", "could not copy the picture", "could not save " })
                Assert.That(js, Does.Contain($"vsTell('{what}"), what);
            Assert.That(Regex.Matches(js, @"null, 'bad'\)").Count, Is.GreaterThanOrEqualTo(6), "every failure in red");
            Assert.That(js, Does.Contain("reply.file, 'ok')"), "a file saved in green");
        });
    }

    [Test]
    public void The_status_stands_out_and_never_covers_the_list()
    {
        // The rows above the list were flex items of the panel's column and shrank to their least, so a status of two
        // or three lines (a long file name) ran over the list's headings, and in the panel's colours it read as part of
        // the list (Renato's FZ-G1, 28 Dec 2026).
        var css = File.ReadAllText(Path.Combine(WwwRoot(), "css", "panels.css"));
        string Rule(string selector) => Regex.Match(css, Regex.Escape(selector) + @" \{[^}]*\}").Value;
        Assert.Multiple(() =>
        {
            Assert.That(Rule(".vs-bar, .vs-chips, .vs-info"), Does.Contain("flex: none"));
            Assert.That(Rule(".vs-status.vs-ok"), Does.Contain("background: #15803d"));
            Assert.That(Rule(".vs-status.vs-bad"), Does.Contain("background: #b91c1c"));
            Assert.That(Rule(".vs-status.vs-busy"), Does.Contain("border"));
            Assert.That(Rule(".vs-status"), Does.Contain("overflow-wrap: anywhere"));
            Assert.That(css, Does.Not.Contain("vs-shot"), "no off-screen copy of the list any more");
        });
    }

    // ---- The page ----

    [Test]
    public void The_panel_scrolls_down_only_and_has_its_search_its_group_buttons_and_its_exports()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        var css = File.ReadAllText(Path.Combine(WwwRoot(), "css", "panels.css"));
        var menu = File.ReadAllText(Path.Combine(WwwRoot(), "js", "app-menu.js"));
        int menuAt = html.IndexOf("<script src=\"/js/app-menu.js\"></script>", StringComparison.Ordinal);
        int viewAt = html.IndexOf("<script src=\"/js/view-settings.js\"></script>", StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            foreach (var id in new[] { "vs-search", "vs-copyimg", "vs-saveimg", "vs-savetxt", "vs-chips", "vs-head", "vs-status", "vs-download", "vs-tree" })
                Assert.That(html, Does.Contain($"id=\"{id}\""), id);
            Assert.That(viewAt, Is.GreaterThan(menuAt).And.GreaterThan(0), "after app-menu.js, which opens the panel");
            Assert.That(Regex.IsMatch(menu, @"function renderViewSettings\("), Is.False, "one panel, in its own file");
            var tree = Regex.Match(css, @"\.fm-full \.vs-tree \{[^}]*\}").Value;
            Assert.That(tree, Does.Contain("overflow-x: hidden").And.Contain("overflow-y: auto"));
            Assert.That(Regex.Match(css, @"\.vs-cols \{[^}]*\}").Value, Does.Not.Contain("height"),
                "columns of a fixed height ran off to the right");
            Assert.That(Regex.Match(css, @"\.vs-section \{[^}]*\}").Value, Does.Contain("break-inside: avoid"));
        });
    }

    private static SceneProjector Projector(ConfigurationStore config)
    {
        var settings = Substitute.For<ISettingsService>();
        settings.Settings.Returns(new AppSettings { FieldsDirectory = "" });
        var autoSteer = Substitute.For<IAutoSteerService>();
        autoSteer.LastSteerData.Returns(new SteerModuleData(0, 0, 0, false, false, false, false, 0));
        var persist = Substitute.For<IPersistentStateService>();
        persist.State.Returns(new PersistentAppState());
        var udp = Substitute.For<IUdpCommunicationService>();
        udp.GetLocalIpAddresses().Returns(new[] { "192.168.5.10" });
        var smartWas = Substitute.For<ISmartWasCalibrationService>();
        smartWas.GetSnapshot().Returns(default(SmartWasSnapshot));
        return new SceneProjector(new ApplicationState(), Substitute.For<ISectionControlService>(),
            Substitute.For<IToolPositionService>(), config, Substitute.For<ICoverageMapService>(),
            Substitute.For<IJobService>(), Substitute.For<IConfigurationService>(), autoSteer, smartWas, udp,
            Substitute.For<INtripProfileService>(), Substitute.For<IFieldService>(), settings,
            Substitute.For<IVehicleProfileService>(), persist);
    }

    [Test]
    public void Every_setting_of_the_config_frame_has_its_name_and_none_is_left_out()
    {
        // The frame as the host sends it, read by the page's own transport.js: a setting the table does not name would
        // still show by its key in words; this holds the table to the frame, so a new setting gets its page's name.
        var config = new ConfigurationStore();
        byte[] frame = WireCodec.EncodeConfig(Projector(config).BuildConfig());
        string result = RunPage(frame, """
            const groups = vsGroups(cfg);
            const named = new Map(VS_GROUPS.map(([id, , keys]) => [id, new Set(keys.map(k => k[0]))]));
            const unnamed = [], missing = [];
            for (const [id, , keys] of VS_GROUPS) {
              if (!cfg[id]) { missing.push(id); continue; }
              for (const k of Object.keys(cfg[id])) if (!named.get(id).has(k) && typeof cfg[id][k] !== 'object') unnamed.push(id + '.' + k);
              for (const k of keys) if (!(k[0] in cfg[id])) missing.push(id + '.' + k[0]);
            }
            const shown = groups.reduce((n, g) => n + g.rows.length, 0);
            out(['unnamed=' + unnamed.join(','), 'missing=' + missing.join(','), 'groups=' + groups.map(g => g.id).join(','),
              'sections=' + groups.find(g => g.id === 'tool').rows.find(r => r.key === 'tool.sectionWidths').text.split(', ').length,
              'shown=' + (shown > 150)].join('\n'));
            """);
        var lines = result.Split('\n');
        Assert.Multiple(() =>
        {
            Assert.That(lines[0], Is.EqualTo("unnamed="), "every setting of the frame named in VS_GROUPS");
            Assert.That(lines[1], Is.EqualTo("missing="), "every row of VS_GROUPS is a setting of the frame");
            Assert.That(lines[2], Is.EqualTo("groups=vehicle,gps,roll,tool,uturn,tram,machine,display,autosteer"));
            Assert.That(lines[3], Is.EqualTo("sections=" + config.NumSections), "the 64 widths cut to the sections there are");
            Assert.That(lines[4], Is.EqualTo("shown=true"));
        });
    }

    [Test]
    public void The_sprayers_own_settings_are_shown_for_a_self_propelled_sprayer_only()
    {
        string result = RunPage(null, """
            const rows = type => vsGroups({ vehicle: { type, wheelbase: 3.3, tankColor: 0xF4F6F7, allWheelSteering: true } })[0]
              .rows.map(r => r.key + '=' + r.text).join('|');
            out([0, 1, 2, 3].map(rows).join('\n'));
            """);
        var lines = result.Split('\n');
        Assert.Multiple(() =>
        {
            for (int type = 0; type < 3; type++)
                Assert.That(lines[type], Does.Contain("wheelbase").And.Not.Contain("tankColor").And.Not.Contain("allWheelSteering"),
                    $"type {type}: kept in the profile, and not a thing that machine has");
            Assert.That(lines[3], Does.Contain("vehicle.tankColor=#F4F6F7").And.Contain("vehicle.allWheelSteering=All four wheels"));
        });
    }

    [Test]
    public void Values_are_shown_in_words_and_units_and_the_text_file_and_its_name_say_what_they_are_of()
    {
        string result = RunPage(null, """
            const cfg = {
              vehicle: { name: 'Puma', type: 0, hitchType: 1, wheelbase: 2.7000000000000002, color: 0xC8102E, dualWheels: 2,
                frontTyre: '', rearTyre: '540/65R38', antennaHeight: 3.1 },
              tool: { numSections: 3, sectionWidths: [100, 150, 100, 900, 900, 900], sectionColors: [255, 65280, 16711680, 0], zones: 1,
                zoneRanges: [0, 2, 3, 3, 3], picture: 0, isTrailing: true },
              autosteer: { sideBalance: -12, sideMinExtra: 5 },
              display: { fieldCardOpacity: 0.6 },
            };
            const groups = vsGroups(cfg);
            const row = key => { for (const g of groups) for (const r of g.rows) if (r.key === key) return r.text; return '?'; };
            const head = { vehicle: 'Puma 180', tool: 'Gaspardo Diretta / 3 m', version: '26.7.9', when: '2026-12-26 18:37' };
            out([row('vehicle.type'), row('vehicle.hitchType'), row('vehicle.wheelbase'), row('vehicle.color'),
              row('vehicle.dualWheels'), row('vehicle.frontTyre'), row('vehicle.rearTyre'), row('tool.sectionWidths'),
              row('tool.sectionColors'), row('tool.zoneRanges'), row('tool.picture'), row('tool.isTrailing'),
              row('autosteer.sideBalance'), vsWords('isDualGps'), vsWords('maxXteCm'),
              vsFileName(head, 'png'), JSON.stringify(vsText(groups.slice(0, 1), head).split('\r\n').slice(0, 6))].join('\n'));
            """);
        var lines = result.Split('\n');
        Assert.Multiple(() =>
        {
            Assert.That(lines[0], Is.EqualTo("Tractor"));
            Assert.That(lines[1], Is.EqualTo("ISO 6489-3 Tractor drawbar"), "the coupling's name, as Vehicle › Hitch lists it");
            Assert.That(lines[2], Is.EqualTo("2.7 m"), "no float's tail");
            Assert.That(lines[3], Is.EqualTo("#C8102E"));
            Assert.That(lines[4], Is.EqualTo("Dual front and rear wheels"));
            Assert.That(lines[5], Is.EqualTo("—"), "a tyre not set");
            Assert.That(lines[6], Is.EqualTo("540/65R38"));
            Assert.That(lines[7], Is.EqualTo("100, 150, 100 cm"), "only the sections there are");
            Assert.That(lines[8], Is.EqualTo("#0000FF, #00FF00, #FF0000"));
            Assert.That(lines[9], Is.EqualTo("0, 2"), "only the zones there are");
            Assert.That(lines[10], Is.EqualTo("Sections only"));
            Assert.That(lines[11], Is.EqualTo("On"));
            Assert.That(lines[12], Is.EqualTo("Left 12"));
            Assert.That(lines[13], Is.EqualTo("Dual GPS"));
            Assert.That(lines[14], Is.EqualTo("Max XTE cm"));
            Assert.That(lines[15], Is.EqualTo("AllSettings_Puma 180_Gaspardo Diretta _ 3 m_2026-12-26_1837.png"));
            Assert.That(lines[16], Is.EqualTo("[\"AgOpenWeb – View All Settings\",\"Version 26.7.9\",\"Vehicle: Puma 180   Tool: Gaspardo Diretta / 3 m\",\"2026-12-26 18:37\",\"\",\"[Vehicle]\"]"));
        });
    }

    [Test]
    public void In_imperial_units_a_length_is_shown_in_feet()
    {
        string result = RunPage(null, """
            statusBar.isMetric = false;
            out(vsValue(3, 'm').text + '|' + vsValue(10, 'kmh').text + '|' + vsValue(25, '°').text + '|' + vsValue(true, 'onoff').text);
            """);
        Assert.That(result, Is.EqualTo("9.843 ft|6.214 mph|25°|On"));
    }

    [Test]
    public void The_picture_has_every_row_in_four_columns_its_groups_in_order_and_nothing_past_its_column()
    {
        string result = RunPage(null, """
            const measure = (font, t) => t.length * (font.includes('monospace') ? 7.2 : 6.4);
            const cfg = {
              vehicle: { name: 'Puma', type: 0, wheelbase: 2.7, color: 0xC8102E, frontTyre: '', rearTyre: '540/65R38' },
              gps: { isDualGps: true, headingOffset: 1.5 },
              tool: { numSections: 3, sectionWidths: [100, 150, 100], sectionColors: [255, 65280, 16711680], zones: 1,
                zoneRanges: [0, 2], picture: 0, isTrailing: true },
              autosteer: { sideBalance: -12, sideMinExtra: 5 },
              machine: { pinAssignments: [1, 2, 3, 4, 5, 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0] },
            };
            const groups = vsGroups(cfg);
            const pic = vsLayout(groups, { vehicle: 'Puma 180', tool: 'Gaspardo Diretta', version: '26.8.1', when: '2026-12-28 19:00' }, measure);
            const S = VS_SHOT, colW = (S.width - 2 * S.padX - (S.columns - 1) * S.gap) / S.columns;
            const columnOf = x => Math.floor((x - S.padX + 0.01) / (colW + S.gap));
            const past = [];
            for (const op of pic.ops) {
              if (op.t !== 'text' && op.t !== 'swatch') continue;
              const w = op.t === 'text' ? measure(op.font, op.text) : op.size;
              if (op.y + (op.h || op.size) > pic.height) past.push('below: ' + (op.text || op.fill));
              if (op.y < 70) { if (op.x + w > S.width - S.padX + 0.01) past.push('header: ' + op.text); continue; }
              const c = columnOf(op.x);
              if (op.x + w > S.padX + c * (colW + S.gap) + colW + 0.01) past.push('column ' + c + ': ' + (op.text || op.fill));
            }
            const headings = pic.ops.filter(o => o.t === 'text' && o.font === S.group.font)
              .sort((a, b) => columnOf(a.x) - columnOf(b.x) || a.y - b.y).map(o => o.text);
            const pins = pic.ops.filter(o => o.t === 'text' && o.font === S.value.font && /^\d/.test(o.text) && o.text.split(',').length > 3);
            out([pic.width, pic.ops[0].t + ' ' + pic.ops[0].fill, pic.ops[1].text,
              pic.ops[2].text,
              pic.ops.filter(o => o.t === 'rule').length + '=' + groups.reduce((n, g) => n + g.rows.length, 0),
              pic.ops.filter(o => o.t === 'swatch').map(o => o.fill).join(','),
              'past=' + past.join('|'),
              headings.join(',') + '=' + groups.map(g => g.title).join(','),
              new Set(pic.ops.filter(o => o.t === 'text' && o.font === S.group.font).map(o => columnOf(o.x))).size,
              'pins=' + pins.length].join('\n'));
            """);
        var lines = result.Split('\n');
        Assert.Multiple(() =>
        {
            Assert.That(lines[0], Is.EqualTo("1500"));
            Assert.That(lines[1], Is.EqualTo("rect #ffffff"), "day colours whatever the screen's theme");
            Assert.That(lines[2], Is.EqualTo("AgOpenWeb – View All Settings"));
            Assert.That(lines[3], Is.EqualTo("Vehicle: Puma 180   ·   Tool: Gaspardo Diretta   ·   Version 26.8.1   ·   2026-12-28 19:00"));
            var rows = lines[4].Split('=');
            Assert.That(rows[0], Is.EqualTo(rows[1]), "a line under every row");
            Assert.That(lines[5], Is.EqualTo("#C8102E,#0000FF,#00FF00,#FF0000"), "a colour setting's swatches");
            Assert.That(lines[6], Is.EqualTo("past="), "nothing past its column or below the picture");
            var order = lines[7].Split('=');
            Assert.That(order[0], Is.EqualTo(order[1]), "the groups in their order, column by column");
            Assert.That(lines[8], Is.EqualTo("4"), "in four columns");
            Assert.That(lines[9], Is.Not.EqualTo("pins=0").And.Not.EqualTo("pins=1"), "a long value wrapped on lines of its own");
        });
    }

    [Test]
    public void The_groups_are_put_in_columns_in_their_order_the_tallest_as_short_as_can_be()
    {
        string result = RunPage(null, """
            out([JSON.stringify(vsColumns([5, 5, 5, 5, 20, 1, 1, 1], 4)), JSON.stringify(vsColumns([5, 5], 4)),
              JSON.stringify(vsColumns([], 4)), JSON.stringify(vsColumns([300, 200, 500, 250, 400, 150, 300, 600, 350], 4)),
              JSON.stringify(vsWrap('Supercalifragilistic', 30, (f, t) => t.length * 5, 'x').map(l => l.text)),
              JSON.stringify(vsWrap('#0000FF, #00FF00', 80, (f, t) => t.length * 5, 'x', ['#00f', '#0f0']).map(l => l.swatches.length + ':' + l.text))
            ].join('\n'));
            """);
        var lines = result.Split('\n');
        Assert.Multiple(() =>
        {
            Assert.That(lines[0], Is.EqualTo("[[0,2],[2,4],[4,5],[5,8]]"), "the tall group alone in its column");
            Assert.That(lines[1], Is.EqualTo("[[0,1],[1,2],[2,2],[2,2]]"), "fewer groups than columns: the empty ones at the right");
            Assert.That(lines[2], Is.EqualTo("[[0,0],[0,0],[0,0],[0,0]]"));
            Assert.That(lines[3], Is.EqualTo("[[0,2],[2,4],[4,7],[7,9]]"));
            Assert.That(lines[4], Is.EqualTo("[\"Superc\",\"alifra\",\"gilist\",\"ic\"]"), "a word wider than a line is broken");
            Assert.That(lines[5], Is.EqualTo("[\"2:#0000FF,\",\"0:#00FF00\"]"), "the swatches first, then the text broken after a comma");
        });
    }

    [Test]
    public void A_group_button_puts_the_groups_heading_at_the_top_of_the_list_at_any_UI_size()
    {
        // The list's rects are in screen pixels when the panel is zoomed (UI size), and scrollTop counts its own pixels:
        // taken as its own, a group was scrolled past by the zoom's share of its place, and at UI size 130 % AutoSteer,
        // low in the last column, went to the bottom of its list (Renato's FZ-G1, 28 Dec 2026, hand test 298 b).
        string result = RunPage(null, """
            out([
              // UI size 130 %: the list 300 px high in its own pixels is 390 on the screen; the group 800 px down it.
              vsScrollTo(100 + 1.3 * 800, 100, 390, 300, 0),
              // scrolled 200 px already: the group 600 own pixels below the list's top
              vsScrollTo(100 + 1.3 * 600, 100, 390, 300, 200),
              // no zoom, or an engine that gives a zoomed element's rects in its own pixels
              vsScrollTo(900, 100, 300, 300, 0),
              // a group above the list's top, and the first group: never below 0
              vsScrollTo(100 + 1.3 * -100, 100, 390, 300, 50), vsScrollTo(102, 100, 390, 300, 0),
              // a list not laid out (hidden): taken as no zoom
              vsScrollTo(900, 100, 0, 0, 0),
            ].join(','));
            """);
        var view = File.ReadAllText(Path.Combine(WwwRoot(), "js", "view-settings.js"));
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo("796,796,796,0,0,796"));
            Assert.That(view, Does.Contain("vsTree.scrollTop = vsScrollTo(sec.getBoundingClientRect().top, list.top, list.height, vsTree.offsetHeight, vsTree.scrollTop)"),
                "the group buttons scroll by it, with the list's own height");
        });
    }

    // The page's pure part (everything above its panel) in node, on a Config frame read by transport.js when one is
    // given, else on what the body makes.
    private static string RunPage(byte[]? frame, string body)
    {
        var root = WwwRoot();
        var core = File.ReadAllText(Path.Combine(root, "js", "core.js"));
        var panels = File.ReadAllText(Path.Combine(root, "js", "settings-panels.js"));
        var view = File.ReadAllText(Path.Combine(root, "js", "view-settings.js"));
        int panelAt = view.IndexOf("// ---- The panel", StringComparison.Ordinal);
        Assert.That(panelAt, Is.GreaterThan(0));
        var script = new StringBuilder();
        script.AppendLine("const statusBar = { isMetric: true };");
        script.AppendLine("const tr = (s, v) => s.replace(/\\{(\\w+)\\}/g, (_, k) => v[k]);");
        script.AppendLine("const out = s => process.stdout.write(String(s));");
        script.AppendLine("const IMPLEMENT_PICTURES = [{ id: 1, name: () => 'Seed drill' }];");
        script.AppendLine(Regex.Match(core, @"const UNIT_DEFS = \{.*?\n\};", RegexOptions.Singleline).Value);
        foreach (var name in new[] { "isMetric", "unitLabel", "toDisplayUnit" })
            script.AppendLine(Regex.Match(core, $@"function {name}\(.*").Value);
        script.AppendLine(Regex.Match(panels, @"const HITCH_OPTS = \[.*?\];", RegexOptions.Singleline).Value);
        script.AppendLine(view[..panelAt]);
        if (frame == null)
        {
            script.AppendLine(body);
            return Node(script.ToString());
        }
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.WebCards));
        script.AppendLine("""
            const sockets = [];
            globalThis.window = { addEventListener() {} };
            globalThis.document = { hidden: false, addEventListener() {} };
            globalThis.location = { protocol: 'http:', host: 'host', reload() {} };
            globalThis.setInterval = () => 0;
            globalThis.setTimeout = () => 0;
            class FakeSocket {
              constructor() { this.readyState = 0; sockets.push(this); }
              send() {}
              close() {}
            }
            FakeSocket.CONNECTING = 0; FakeSocket.OPEN = 1;
            globalThis.WebSocket = FakeSocket;
            """);
        script.AppendLine(File.ReadAllText(Path.Combine(root, "transport.js")));
        script.AppendLine("const deliver = (s, b64) => { const b = Buffer.from(b64, 'base64'); s.onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };");
        script.AppendLine("window.RemoteTransport.create({ onConfig: cfg => {");
        script.AppendLine(body);
        script.AppendLine("} }).start();");
        script.AppendLine("sockets[0].readyState = 1; sockets[0].onopen();");
        script.AppendLine($"deliver(sockets[0], '{hello}');");
        script.AppendLine($"deliver(sockets[0], '{Convert.ToBase64String(frame)}');");
        return Node(script.ToString());
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-viewsettings-" + Guid.NewGuid().ToString("N") + ".js");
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
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
