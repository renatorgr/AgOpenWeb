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
            Assert.That(js, Does.Not.Contain("transport.send("), "it only reads the settings: no command");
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
