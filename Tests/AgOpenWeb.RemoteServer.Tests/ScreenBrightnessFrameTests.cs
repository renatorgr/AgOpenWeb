// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Display;
using AgOpenWeb.Models.State;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// Screen &amp; Alerts › Screen Brightness (fork only; Renato, 28 Dec 2026: AgOpenGPS had only its + and − buttons, and
/// his tablets have a light sensor). The Config frame's tail ends with who sets the brightness and its three levels
/// (u8 each), the Status frame's tail with what the device has and does now (u8 bits, f32 lux, u8 percent);
/// <c>transport.js</c> reads each only when the frame has it, and <c>js/screen-brightness.js</c> shows the levels of the
/// way chosen and says why nothing changes on a device that can't.
/// </summary>
[TestFixture]
public class ScreenBrightnessFrameTests
{
    /// <summary>The Config frame's tail bytes this adds, last of all.</summary>
    public const int ConfigTail = 1 + 1 + 1 + 1;

    /// <summary>From its first byte to the frame's end: it and what follows it.</summary>
    public const int ToEnd = ConfigTail + MoveLockPageTests.ConfigTail;

    /// <summary>The Status frame's tail bytes this adds, last of all.</summary>
    public const int StatusTail = 1 + 4 + 1;

    // ---- The Config frame ----

    [Test]
    public void Its_settings_end_the_config_frame_and_a_page_reads_them_only_when_the_frame_has_them()
    {
        var config = new ConfigurationStore();
        var p = TramPassFrameTests.Projector(config, new ApplicationState());
        byte[] byDefinition = WireCodec.EncodeConfig(p.BuildConfig());
        long before = p.ConfigFingerprint();
        config.Display.ScreenBrightnessMode = ScreenBrightnessMode.FollowsLight;
        long mode = p.ConfigFingerprint();
        config.Display.ScreenBrightness = 60;
        long level = p.ConfigFingerprint();
        config.Display.ScreenBrightnessLow = 10;
        long low = p.ConfigFingerprint();
        config.Display.ScreenBrightnessHigh = 90;
        byte[] set = WireCodec.EncodeConfig(p.BuildConfig());
        Assert.Multiple(() =>
        {
            Assert.That(new[] { before, mode, level, low, p.ConfigFingerprint() }, Is.Unique, "each change sends the frame again");
            Assert.That(byDefinition[^ToEnd..^MoveLockPageTests.ConfigTail], Is.EqualTo(new byte[] { 0, 80, 20, 100 }), "the system's, by definition");
            Assert.That(set[^ToEnd..^MoveLockPageTests.ConfigTail], Is.EqualTo(new byte[] { 2, 60, 10, 90 }));
            Assert.That(set[..^ToEnd], Is.EqualTo(byDefinition[..^ToEnd]), "every byte before them as before");
            Assert.That(set[^MoveLockPageTests.ConfigTail..], Is.EqualTo(byDefinition[^MoveLockPageTests.ConfigTail..]), "and after them");
            Assert.That(ReadConfig(set), Is.EqualTo("2 60 10 90"));
            Assert.That(ReadConfig(set[..^MoveLockPageTests.ConfigTail]), Is.EqualTo("2 60 10 90"), "a host from before what follows");
            Assert.That(ReadConfig(set[..^ToEnd]), Is.EqualTo("0 80 20 100"), "a host from before them: the system's");
        });

        var codec = File.ReadAllText(Path.Combine(WwwRoot(), "..", "WireCodec.cs")).Replace("\r\n", "\n");
        var encode = codec[codec.IndexOf("public static byte[] EncodeConfig(", StringComparison.Ordinal)..];
        encode = encode[..encode.IndexOf("return ms.ToArray();", StringComparison.Ordinal)].TrimEnd();
        Assert.That(encode, Does.Contain("w.Write((byte)Math.Clamp(d.ScreenBrightnessHigh, 0, 100));"),
            "in the frame's tail (a setting added later goes after it: the buttons locked while moving, MoveLockPageTests)");
    }

    // ---- The Status frame ----

    internal static byte[] Status(ScreenBrightnessView? view)
    {
        var p = TramPassFrameTests.Projector(new ConfigurationStore(), new ApplicationState());
        if (view != null) p.ScreenBrightnessProvider = () => view;
        return WireCodec.EncodeStatus(p.BuildStatus());
    }

    [Test]
    public void What_the_device_has_ends_the_Status_frame_and_the_page_reads_it_only_when_it_is_there()
    {
        byte[] none = Status(null);
        byte[] following = Status(new ScreenBrightnessView(true, true, false, 312.4, 70, true));
        byte[] windowsToo = Status(new ScreenBrightnessView(true, true, true, double.NaN, -1, false));
        byte[] cannot = Status(new ScreenBrightnessView(false, false, null, -3, 150, false));
        Assert.Multiple(() =>
        {
            Assert.That(none[^StatusTail], Is.EqualTo(0), "nothing");
            Assert.That(float.IsNaN(BitConverter.ToSingle(none, none.Length - StatusTail + 1)), Is.True, "no light");
            Assert.That(none[^1], Is.EqualTo(255), "not known");
            Assert.That(following[^StatusTail], Is.EqualTo(1 + 2 + 4 + 16));
            Assert.That(windowsToo[^StatusTail], Is.EqualTo(1 + 2 + 4 + 8));
            Assert.That(following[..^StatusTail], Is.EqualTo(none[..^StatusTail]), "every byte before it as before");
            Assert.That(ReadStatus(none),
                Is.EqualTo("""{"sensor":false,"canSet":false,"systemAuto":null,"active":false,"lux":null,"percent":null}"""));
            Assert.That(ReadStatus(following),
                Is.EqualTo("""{"sensor":true,"canSet":true,"systemAuto":false,"active":true,"lux":312.3999938964844,"percent":70}"""));
            Assert.That(ReadStatus(windowsToo),
                Is.EqualTo("""{"sensor":true,"canSet":true,"systemAuto":true,"active":false,"lux":null,"percent":null}"""));
            Assert.That(ReadStatus(cannot),
                Is.EqualTo("""{"sensor":false,"canSet":false,"systemAuto":null,"active":false,"lux":null,"percent":null}"""),
                "a light under 0 and a percent over 100 are not told");
            Assert.That(ReadStatus(none[..^StatusTail]), Is.EqualTo("null"), "a host from before it");
        });
    }

    // ---- The page ----

    [Test]
    public void The_page_shows_it_only_where_it_works_and_the_levels_of_the_way_gone_by()
    {
        // Renato, 29 Dec 2026: only on the screen of the computer AgOpenWeb runs on, when its brightness can be set;
        // Follows Light only with a light sensor, and a way the device can't do shows as System.
        string said = Node(PageScript() + """

            const look = (mode, s, host = 'localhost') => {
              location.hostname = host;
              config.display.screenBrightnessMode = mode;
              statusBar = s == null ? null : { screenBrightness: s };
              populateScreenBrightness();
              if (el('sa-bright').hidden) return 'hidden';
              const modes = buttons.filter(b => b.cls === 'sa-bmode' && !b.hidden).map(b => b.dataset.mode).join('');
              const rows = ['sa-bfixed', 'sa-bdark', 'sa-bday'].filter(id => !el(id).hidden).join('+') || '-';
              const active = buttons.filter(b => b.classList.has('active')).map(b => b.dataset.mode ?? b.dataset.key.split('.')[1] + b.dataset.pct).join(',');
              const line = id => el(id).hidden ? '-' : el(id).textContent;
              return [modes, rows, active, line('sa-brightwarn'), line('sa-brightnow')].join(' | ');
            };
            const fine = { sensor: true, canSet: true, systemAuto: false, active: true, lux: 312.4, percent: 70 };
            process.stdout.write([
              look(0, fine),
              look(1, { ...fine, systemAuto: true }),
              look(2, fine),
              look(2, { ...fine, sensor: false, lux: null }),
              look(2, { ...fine, canSet: false }),
              look(2, { ...fine, lux: 4.46, percent: null }),
              look(2, null),
              look(1, fine, '192.168.1.20'),
              look(1, fine, '127.0.0.1'),
            ].join('\n'));
            """);
        const string levels = "brightness80,brightnessLow20,brightnessHigh100";
        Assert.That(said.Split('\n'), Is.EqualTo(new[]
        {
            $"012 | - | 0,{levels} | - | Light 312 lux · Screen 70%",
            $"012 | sa-bfixed | 1,{levels} | Windows' own automatic brightness is on too: switch it off in Windows (Settings › System › Display). | Light 312 lux · Screen 70%",
            $"012 | sa-bdark+sa-bday | 2,{levels} | - | Light 312 lux · Screen 70%",
            $"01 | - | 0,{levels} | - | Screen 70%", // no light sensor: Follows Light hidden, System lit
            "hidden", // a screen that can't be set
            $"012 | sa-bdark+sa-bday | 2,{levels} | - | Light 4.5 lux",
            "hidden", // a host without it
            "hidden", // a second screen (a phone's browser): it would set the host's screen, not its own
            $"012 | sa-bfixed | 1,{levels} | - | Light 312 lux · Screen 70%",
        }));
    }

    [Test]
    public void A_press_sends_the_setting_it_names()
    {
        string said = Node(PageScript() + """

            for (const b of first) b.handlers.pointerdown({ stopPropagation() {} });
            process.stdout.write(sent.join(' '));
            """);
        Assert.That(said, Is.EqualTo("display.brightnessMode=0 display.brightnessMode=1 display.brightnessMode=2 "
            + "display.brightness=40 display.brightnessLow=10 display.brightnessHigh=60"));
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
            Assert.That(html, Does.Contain("<div id=\"sa-bright\" hidden>\n    <div class=\"cfg-label\">Screen Brightness</div>"),
                "the whole block hidden until the host says its screen can be set");
            Assert.That(block, Is.LessThan(html.IndexOf("<div class=\"cfg-label fs-cardpane\">VT &amp; Web Cards</div>", StringComparison.Ordinal)));
            foreach (var mode in new[] { 0, 1, 2 })
                Assert.That(html, Does.Contain($"<button class=\"sa-scale sa-bmode\" data-mode=\"{mode}\""), mode.ToString());
            int script = html.IndexOf("/js/screen-brightness.js", StringComparison.Ordinal);
            Assert.That(script, Is.GreaterThan(html.IndexOf("/js/settings-panels.js", StringComparison.Ordinal)),
                "after the panel's own script, whose saPanel it uses");
            Assert.That(script, Is.LessThan(html.IndexOf("/js/overlays.js\"></script>", StringComparison.Ordinal)),
                "before the status bar's, which calls it");
            Assert.That(settings, Does.Contain("  populateScreenBrightness();"));
            Assert.That(overlays, Does.Contain("  renderScreenBrightness(s);"));
        });
    }

    /// <summary>The page's script in node over pretend elements: the panel's buttons from index.html, each with its
    /// data, and the lines by id.</summary>
    private static string PageScript()
    {
        string html = File.ReadAllText(Path.Combine(WwwRoot(), "index.html"));
        var buttons = System.Text.RegularExpressions.Regex.Matches(html,
                @"<button class=""sa-scale (sa-bmode|sa-bpct)"" (data-mode=""(\d)""|data-key=""([\w.]+)"" data-pct=""(\d+)"")")
            .Select(m => m.Groups[1].Value == "sa-bmode"
                ? $"{{ cls: 'sa-bmode', dataset: {{ mode: '{m.Groups[3].Value}' }} }}"
                : $"{{ cls: 'sa-bpct', dataset: {{ key: '{m.Groups[4].Value}', pct: '{m.Groups[5].Value}' }} }}");
        return """
            const els = {}, el = id => els[id] ??= { hidden: true, textContent: '' };
            globalThis.document = { getElementById: el };
            globalThis.location = { hostname: 'localhost' };
            const buttons = [
            """ + string.Join(",\n", buttons) + """
            ].map(b => ({ ...b, handlers: {}, classList: { set: new Set(), has(c) { return this.set.has(c); },
              toggle(c, on) { this.set[on ? 'add' : 'delete'](c); } },
              addEventListener(k, f) { this.handlers[k] = f; } }));
            // In the page each of the presets is one of four: the tests press the first of each row.
            const first = buttons.filter((b, i) => b.cls === 'sa-bmode' || buttons.findIndex(x => x.dataset.key === b.dataset.key) === i);
            const saPanel = { querySelectorAll: sel => (sel === '.sa-bmode' || sel === '.sa-bpct' ? buttons.filter(b => '.' + b.cls === sel) : []) };
            const sent = [];
            const cfgSend = (k, v) => sent.push(k + '=' + v);
            const tr = (s, v) => s.replace(/\{(\w+)\}/g, (_, k) => v[k]);
            let statusBar = null;
            const config = { display: { screenBrightnessMode: 0, screenBrightness: 80, screenBrightnessLow: 20, screenBrightnessHigh: 100 } };

            """ + File.ReadAllText(Path.Combine(WwwRoot(), "js", "screen-brightness.js"));
    }

    private static string ReadConfig(byte[] frame) => RunTransport(frame,
        "onConfig: c => process.stdout.write([c.display.screenBrightnessMode, c.display.screenBrightness, c.display.screenBrightnessLow, c.display.screenBrightnessHigh].join(' '))");

    private static string ReadStatus(byte[] frame) => RunTransport(frame,
        "onStatusBar: s => process.stdout.write(JSON.stringify(s.screenBrightness))");

    private static string RunTransport(byte[] frame, string handler)
    {
        string hello = Convert.ToBase64String(WireCodec.EncodeHello("c1", SwitchedFeature.WebCards));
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
