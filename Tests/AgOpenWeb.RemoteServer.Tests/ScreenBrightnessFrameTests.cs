// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Display;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// Screen &amp; Alerts › Screen Brightness (#731: AgOpenGPS has brightness buttons on Windows, AgOpenWeb's Windows app had
/// none). The Config frame's tail ends with who sets the brightness and the level set here (u8 each), the Status frame's
/// tail with what the device's screen can do and its brightness now (u8 bits, u8 percent); <c>transport.js</c> reads each
/// only when the frame has it, and <c>js/screen-brightness.js</c> shows the level with its − and + (10 % at a time, from
/// 10 % to 100 %, as AgOpenGPS's buttons) and says why nothing changes on a device that can't.
/// </summary>
[TestFixture]
public class ScreenBrightnessFrameTests
{
    /// <summary>The Config frame's tail bytes this adds, last of all.</summary>
    public const int ConfigTail = 1 + 1;

    /// <summary>The Status frame's tail bytes this adds, last of all.</summary>
    public const int StatusTail = 1 + 1;

    private static SceneProjector Projector(ConfigurationStore config)
    {
        var settings = Substitute.For<ISettingsService>();
        settings.Settings.Returns(new AppSettings { FieldsDirectory = "" });
        var persist = Substitute.For<IPersistentStateService>();
        persist.State.Returns(new PersistentAppState());
        var autoSteer = Substitute.For<IAutoSteerService>();
        autoSteer.LastSteerData.Returns(new SteerModuleData(0, 0, 0, false, false, false, false, 0));
        return new SceneProjector(new ApplicationState(), Substitute.For<ISectionControlService>(),
            Substitute.For<IToolPositionService>(), config, Substitute.For<ICoverageMapService>(),
            Substitute.For<IJobService>(), Substitute.For<IConfigurationService>(), autoSteer,
            Substitute.For<ISmartWasCalibrationService>(), Substitute.For<IUdpCommunicationService>(),
            Substitute.For<INtripProfileService>(), Substitute.For<IFieldService>(), settings,
            Substitute.For<IVehicleProfileService>(), persist);
    }

    // ---- The Config frame ----

    [Test]
    public void Its_settings_end_the_config_frame_and_a_page_reads_them_only_when_the_frame_has_them()
    {
        var config = new ConfigurationStore();
        var p = Projector(config);
        byte[] byDefinition = WireCodec.EncodeConfig(p.BuildConfig());
        long before = p.ConfigFingerprint();
        config.Display.ScreenBrightnessMode = ScreenBrightnessMode.Fixed;
        long mode = p.ConfigFingerprint();
        config.Display.ScreenBrightness = 60;
        byte[] set = WireCodec.EncodeConfig(p.BuildConfig());
        Assert.Multiple(() =>
        {
            Assert.That(new[] { before, mode, p.ConfigFingerprint() }, Is.Unique, "each change sends the frame again");
            Assert.That(byDefinition[^ConfigTail..], Is.EqualTo(new byte[] { 0, 80 }), "the system's, by definition");
            Assert.That(set[^ConfigTail..], Is.EqualTo(new byte[] { 1, 60 }));
            Assert.That(set[..^ConfigTail], Is.EqualTo(byDefinition[..^ConfigTail]), "every byte before them as before");
            Assert.That(ReadConfig(set), Is.EqualTo("1 60"));
            Assert.That(ReadConfig(set[..^ConfigTail]), Is.EqualTo("0 80"), "a host from before them: the system's");
        });

        var codec = File.ReadAllText(Path.Combine(WwwRoot(), "..", "WireCodec.cs")).Replace("\r\n", "\n");
        var encode = codec[codec.IndexOf("public static byte[] EncodeConfig(", StringComparison.Ordinal)..];
        encode = encode[..encode.IndexOf("return ms.ToArray();", StringComparison.Ordinal)].TrimEnd();
        Assert.That(encode, Does.EndWith("w.Write((byte)Math.Clamp(d.ScreenBrightness, 0, 100));"),
            "last in the frame's tail (a setting added later goes after it)");
    }

    // ---- The Status frame ----

    internal static byte[] Status(ScreenBrightnessView? view)
    {
        var p = Projector(new ConfigurationStore());
        if (view != null) p.ScreenBrightnessProvider = () => view;
        return WireCodec.EncodeStatus(p.BuildStatus());
    }

    [Test]
    public void What_the_screen_can_do_ends_the_Status_frame_and_the_page_reads_it_only_when_it_is_there()
    {
        byte[] none = Status(null);
        byte[] fixedAt70 = Status(new ScreenBrightnessView(true, false, 70, true));
        byte[] windowsToo = Status(new ScreenBrightnessView(true, true, -1, false));
        byte[] cannot = Status(new ScreenBrightnessView(false, null, 150, false));
        Assert.Multiple(() =>
        {
            Assert.That(none[^StatusTail], Is.EqualTo(0), "nothing");
            Assert.That(none[^1], Is.EqualTo(255), "not known");
            Assert.That(fixedAt70[^StatusTail], Is.EqualTo(1 + 2 + 8));
            Assert.That(windowsToo[^StatusTail], Is.EqualTo(1 + 2 + 4));
            Assert.That(fixedAt70[..^StatusTail], Is.EqualTo(none[..^StatusTail]), "every byte before it as before");
            Assert.That(ReadStatus(none), Is.EqualTo("""{"canSet":false,"systemAuto":null,"active":false,"percent":null}"""));
            Assert.That(ReadStatus(fixedAt70), Is.EqualTo("""{"canSet":true,"systemAuto":false,"active":true,"percent":70}"""));
            Assert.That(ReadStatus(windowsToo), Is.EqualTo("""{"canSet":true,"systemAuto":true,"active":false,"percent":null}"""));
            Assert.That(ReadStatus(cannot), Is.EqualTo("""{"canSet":false,"systemAuto":null,"active":false,"percent":null}"""),
                "a percent over 100 is not told");
            Assert.That(ReadStatus(none[..^StatusTail]), Is.EqualTo("null"), "a host from before it");
        });
    }

    // ---- The page ----

    [Test]
    public void The_page_shows_the_level_with_Fixed_and_says_why_nothing_changes()
    {
        string said = Node(PageScript() + """

            const look = (mode, level, s) => {
              config.display.screenBrightnessMode = mode;
              config.display.screenBrightness = level;
              statusBar = s == null ? null : { screenBrightness: s };
              populateScreenBrightness();
              const line = id => el(id).hidden ? '-' : el(id).textContent;
              const active = modes.filter(b => b.classList.has('active')).map(b => b.dataset.mode).join(',');
              const off = steps.filter(b => b.disabled).map(b => b.dataset.step).join(',') || '-';
              return [active, el('sa-blevel').hidden ? '-' : el('sa-bpct').textContent, off, line('sa-brightwarn'), line('sa-brightnow')].join(' | ');
            };
            const fine = { canSet: true, systemAuto: false, active: true, percent: 70 };
            process.stdout.write([
              look(0, 80, fine),
              look(1, 70, fine),
              look(1, 100, { ...fine, systemAuto: true }),
              look(1, 10, { ...fine, canSet: false, active: false, percent: null }),
              look(0, 80, { ...fine, canSet: false, active: false, percent: null }),
              look(1, 80, null),
            ].join('\n'));
            """);
        Assert.That(said.Split('\n'), Is.EqualTo(new[]
        {
            "0 | - | - | - | Screen now 70%",
            "1 | 70% | - | - | Screen now 70%",
            "1 | 100% | 10 | Windows' own automatic brightness is on too: switch it off in Windows (Settings › System › Display). | Screen now 70%",
            "1 | 10% | -10 | AgOpenWeb can't set this screen's brightness: only the built-in screen of a Windows tablet or laptop. Use the device's own brightness control. | -",
            "0 | - | - | - | -", // System: nothing to warn of
            "1 | 80% | - | - | -", // a host without it says nothing
        }));
    }

    [Test]
    public void The_buttons_send_the_way_and_the_level_ten_percent_at_a_time_from_10_to_100()
    {
        string said = Node(PageScript() + """

            const press = b => b.handlers.pointerdown({ stopPropagation() {} });
            const [down, up] = steps;
            for (const b of modes) press(b);
            config.display.screenBrightnessMode = 1;
            config.display.screenBrightness = 80;
            press(up); press(up); press(up);             // pressed again before the host's frame: 90, then 100, and no more
            const top = el('sa-bpct').textContent;
            config.display.screenBrightness = 100;       // the host's frame
            populateScreenBrightness();
            for (let i = 0; i < 11; i++) press(down);    // to 10, and no lower
            process.stdout.write(sent.join(' ') + ' | ' + top + ' ' + el('sa-bpct').textContent);
            """);
        Assert.That(said, Is.EqualTo("display.brightnessMode=0 display.brightnessMode=1 "
            + "display.brightness=90 display.brightness=100 display.brightness=100 "
            + "display.brightness=90 display.brightness=80 display.brightness=70 display.brightness=60 display.brightness=50 "
            + "display.brightness=40 display.brightness=30 display.brightness=20 display.brightness=10 display.brightness=10 "
            + "display.brightness=10 | 100% 10%"));
    }

    [Test]
    public void The_panel_holds_it_and_the_scripts_call_it()
    {
        string html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        string settings = File.ReadAllText(Path.Combine(WwwRoot(), "js", "settings-panels.js"));
        string overlays = File.ReadAllText(Path.Combine(WwwRoot(), "js", "overlays.js"));
        int panel = html.IndexOf("id=\"screenalerts\"", StringComparison.Ordinal);
        int block = html.IndexOf("<div class=\"cfg-label\">Screen Brightness</div>", StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(block, Is.GreaterThan(panel), "in Screen & Alerts");
            Assert.That(block, Is.LessThan(html.IndexOf("<div class=\"cfg-label fs-cardpane\">VT &amp; Web Cards</div>", StringComparison.Ordinal)));
            foreach (var mode in new[] { 0, 1 })
                Assert.That(html, Does.Contain($"<button class=\"sa-scale sa-bmode\" data-mode=\"{mode}\""), mode.ToString());
            foreach (var step in new[] { -10, 10 })
                Assert.That(html, Does.Contain($"<button class=\"sa-scale sa-bstep\" data-step=\"{step}\""), step.ToString());
            int script = html.IndexOf("/js/screen-brightness.js", StringComparison.Ordinal);
            Assert.That(script, Is.GreaterThan(html.IndexOf("/js/settings-panels.js", StringComparison.Ordinal)),
                "after the panel's own script, whose saPanel it uses");
            Assert.That(script, Is.LessThan(html.IndexOf("/js/overlays.js\"></script>", StringComparison.Ordinal)),
                "before the status bar's, which calls it");
            Assert.That(settings, Does.Contain("  populateScreenBrightness();"));
            Assert.That(settings, Does.Contain("querySelectorAll('.sa-scale[data-scale]')"),
                "the UI Size buttons are the ones with a scale: the brightness buttons share their look, not their command");
            Assert.That(overlays, Does.Contain("  renderScreenBrightness(s);"));
        });
    }

    /// <summary>The page's script in node over pretend elements: the panel's buttons from index.html, each with its
    /// data, and the lines by id.</summary>
    private static string PageScript()
    {
        string html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        var buttons = System.Text.RegularExpressions.Regex.Matches(html,
                @"<button class=""sa-scale (sa-bmode|sa-bstep)"" data-(mode|step)=""(-?\d+)""")
            .Select(m => $"{{ cls: '{m.Groups[1].Value}', dataset: {{ {m.Groups[2].Value}: '{m.Groups[3].Value}' }} }}");
        return """
            const els = {}, el = id => els[id] ??= { hidden: true, textContent: '' };
            globalThis.document = { getElementById: el };
            const buttons = [
            """ + string.Join(",\n", buttons) + """
            ].map(b => ({ ...b, disabled: false, handlers: {}, classList: { set: new Set(), has(c) { return this.set.has(c); },
              toggle(c, on) { this.set[on ? 'add' : 'delete'](c); } },
              addEventListener(k, f) { this.handlers[k] = f; } }));
            const modes = buttons.filter(b => b.cls === 'sa-bmode'), steps = buttons.filter(b => b.cls === 'sa-bstep');
            const saPanel = { querySelectorAll: sel => buttons.filter(b => '.' + b.cls === sel) };
            const sent = [];
            const cfgSend = (k, v) => sent.push(k + '=' + v);
            const tr = (s, v) => s.replace(/\{(\w+)\}/g, (_, k) => v[k]);
            let statusBar = null;
            const config = { display: { screenBrightnessMode: 0, screenBrightness: 80 } };

            """ + File.ReadAllText(Path.Combine(WwwRoot(), "js", "screen-brightness.js"));
    }

    private static string ReadConfig(byte[] frame) => RunTransport(frame,
        "onConfig: c => process.stdout.write([c.display.screenBrightnessMode, c.display.screenBrightness].join(' '))");

    private static string ReadStatus(byte[] frame) => RunTransport(frame,
        "onStatusBar: s => process.stdout.write(JSON.stringify(s.screenBrightness))");

    private static string RunTransport(byte[] frame, string handler)
    {
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.None));
        return Node("""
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

            """ + File.ReadAllText(Path.Combine(WwwRoot(), "transport.js")) + $$"""

            const deliver = (s, b64) => { const b = Buffer.from(b64, 'base64'); s.onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
            window.RemoteTransport.create({ {{handler}} }).start();
            sockets[0].readyState = 1; sockets[0].onopen();
            deliver(sockets[0], '{{hello}}');
            deliver(sockets[0], '{{Convert.ToBase64String(frame)}}');
            """);
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-brightness-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script);
        try
        {
            var start = new ProcessStartInfo("node")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            start.ArgumentList.Add(path);
            using var p = Process.Start(start)!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            Assert.That(p.WaitForExit(30_000), Is.True, "node did not finish");
            Assert.That(p.ExitCode, Is.EqualTo(0), stderr.Result);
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
