// AgOpenWeb
// Copyright (C) 2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The Vehicle &amp; Tool picker's lists show the profiles in use when it opens, and again when the
/// pair in use changes while it is open. Configure Vehicle… and Configure Tool… load the name picked
/// in the list (<c>profile.configureVehicle</c> / <c>profile.configureTool</c>, <c>ProfilePicker</c>),
/// and <c>fillHubList</c> kept whatever was picked last: a name picked on an earlier visit and not
/// loaded, or after New the profile in use before it. The operator then configured, and put in use,
/// another profile than the one the picker shows as Current. The picker's code (<c>js/wizards.js</c>)
/// is run in node, on lists that keep their options and the value picked as a browser's select does,
/// and a profiles frame reaches it as in the page: <c>onProfiles</c> (<c>js/core.js</c>) marks the
/// profiles changed and the next settings frame (<c>renderSettings</c>) refreshes the picker if open.
/// </summary>
[TestFixture]
public class VehicleToolHubPageTests
{
    [Test]
    public void The_picker_opens_on_the_profiles_in_use_whatever_was_picked_on_an_earlier_visit()
    {
        Assert.That(Run("""
            open(); pick('veh', 'Maxxum'); pick('tool', 'Boom'); close();
            open(); show();
            configure('tool');
            """), Is.EqualTo("veh=Puma tool=Drill sent=profile.configureTool|Drill"));
    }

    [Test]
    public void A_name_picked_stays_picked_while_the_profile_in_use_stays_the_same()
    {
        Assert.That(Run("""
            open(); pick('veh', 'Maxxum'); pick('tool', 'Boom');
            frame(); show();
            """), Is.EqualTo("veh=Maxxum tool=Boom"), "a profiles frame that changes nothing in use (another screen's rename)");
    }

    [Test]
    public void After_New_the_list_goes_to_the_new_profile_and_Configure_loads_it()
    {
        Assert.That(Run("""
            open(); pick('tool', 'Boom');
            frame({ activeTool: 'Seeder', tools: ['Drill', 'Boom', 'Seeder'] }); show();
            configure('tool');
            """), Is.EqualTo("veh=Puma tool=Seeder sent=profile.configureTool|Seeder"));
    }

    [Test]
    public void A_name_picked_after_the_profile_in_use_changed_stays_picked_on_the_next_frame()
    {
        // The lists remember the profile in use they were last filled with, so a pick made after a
        // change is kept by the next frame that changes nothing in use.
        Assert.That(Run("""
            open();
            frame({ activeVehicle: 'Maxxum', activeTool: 'Seeder', tools: ['Drill', 'Boom', 'Seeder'] });
            pick('veh', 'Puma'); pick('tool', 'Boom');
            frame({ activeVehicle: 'Maxxum', activeTool: 'Seeder', tools: ['Drill', 'Boom', 'Seeder'] }); show();
            configure('vehicle');
            """), Is.EqualTo("veh=Puma tool=Boom sent=profile.configureVehicle|Puma"));
    }

    [Test]
    public void A_name_picked_that_is_gone_from_the_list_gives_way_to_the_profile_in_use()
    {
        Assert.That(Run("""
            open(); pick('tool', 'Boom');
            frame({ tools: ['Drill'] }); show();
            """), Is.EqualTo("veh=Puma tool=Drill"), "the profile picked deleted from another screen");
    }

    [Test]
    public void A_name_box_showing_the_name_picked_follows_the_list_and_a_name_typed_is_kept()
    {
        // New and Rename read the name box; a pick puts its name there. A list moved back to the
        // profile in use took the box with it only when the box still showed the name picked.
        Assert.That(Run("""
            open(); pick('veh', 'Maxxum'); pick('tool', 'Boom'); type('tool', 'Boom 2'); close();
            open(); out(`vehName=${HUB.vehName.value} toolName=${HUB.toolName.value}`);
            """), Is.EqualTo("vehName=Puma toolName=Boom 2"));
    }

    [Test]
    public void A_name_typed_is_kept_even_when_it_is_the_name_picked()
    {
        // The box is the operator's once typed in, whatever it holds: here the same name the list
        // showed, typed for New, and the list then moving back to the profile in use.
        Assert.That(Run("""
            open(); pick('tool', 'Boom'); type('tool', 'Boom'); close();
            open(); out(`toolName=${HUB.toolName.value}`);
            """), Is.EqualTo("toolName=Boom"));
    }

    [Test]
    public void A_profiles_frame_with_the_picker_closed_leaves_it_for_the_next_open()
    {
        Assert.That(Run("""
            open(); pick('tool', 'Boom'); close();
            frame({ activeTool: 'Seeder', tools: ['Drill', 'Boom', 'Seeder'] }); show(); out(' | ');
            open(); show();
            """), Is.EqualTo("veh=Puma tool=Boom | veh=Puma tool=Seeder"));
    }

    // A new tool by its implement (fork only): the list above the tool's name box, on the page's own IMPLEMENT_PICTURES.
    [Test]
    public void An_implement_chosen_names_the_new_tool_and_New_sends_its_picture_and_type()
    {
        Assert.That(Run("""
            open(); implement(5); out(HUB.toolName.value + ' '); press('new', 'tool'); out(sent.join(','));
            """), Is.EqualTo("Manure spreader profile.new|tool\tManure spreader\t5\ttrailing"));
    }

    [Test]
    public void New_says_whether_the_tool_is_a_copy_of_the_one_in_use()
    {
        // An installer's rake had the 2.8 m offset of the side mower in use when it was made, and nothing said so.
        Assert.That(Run("""
            open(); implement(5); press('new', 'tool'); out(HUB.status.textContent + ' | ');
            implement(''); type('tool', 'Drill, narrow'); press('new', 'tool'); out(HUB.status.textContent + ' | ');
            type('veh', 'Old Joe'); press('new', 'vehicle'); out(HUB.status.textContent);
            """), Is.EqualTo("Creating Manure spreader… Set its width, sections and hitch in Configure Tool | "
                + "Creating Drill, narrow, a copy of Drill: check its width, offset and overlap | Creating Old Joe…"));
    }

    [Test]
    public void The_name_an_implement_gives_can_be_changed_and_a_name_already_typed_is_kept()
    {
        Assert.That(Run("""
            open(); implement(5); type('tool', 'Muckspreader'); press('new', 'tool');
            type('tool', 'Old Joe'); implement(30); press('new', 'tool');
            out(sent.join(','));
            """), Is.EqualTo("profile.new|tool\tMuckspreader\t5\ttrailing,profile.new|tool\tOld Joe\t30\trear"));
    }

    [Test]
    public void The_name_an_implement_gives_is_a_free_one_and_changes_with_the_implement()
    {
        Assert.That(Run("""
            frame({ tools: ['Drill', 'Boom', 'MANURE spreader', 'Manure spreader 2'] });
            open(); implement(5); out(HUB.toolName.value);
            implement(2); out(' | ' + HUB.toolName.value);
            implement(''); out(' | ' + HUB.toolName.value + ' | ');
            pick('tool', 'Boom'); implement(26); out(HUB.toolName.value);
            """), Is.EqualTo("Manure spreader 3 | Front sprayer boom |  | Power harrow + seed drill"));
    }

    [Test]
    public void The_name_of_the_tool_just_made_is_not_kept_for_the_next_one()
    {
        Assert.That(Run("""
            open(); implement(5); type('tool', 'Muckspreader'); press('new', 'tool');
            frame({ activeTool: 'Muckspreader', tools: ['Drill', 'Boom', 'Muckspreader'] });
            implement(2); out(HUB.toolName.value);
            """), Is.EqualTo("Front sprayer boom"));
    }

    [Test]
    public void The_implement_chosen_is_let_go_once_the_tool_is_made_a_profile_is_picked_or_the_picker_opens_again()
    {
        Assert.That(Run("""
            const row = () => out(`[${HUB.implement.value}]`);
            open(); implement(5); frame(); row();
            frame({ activeTool: 'Manure spreader', tools: ['Drill', 'Boom', 'Manure spreader'] }); row();
            implement(5); pick('tool', 'Boom'); row();
            implement(5); close(); open(); row();
            type('tool', 'Plain'); press('new', 'tool'); out(sent.join(','));
            """), Is.EqualTo("[5][][][]profile.new|tool\tPlain"), "a tool with no implement chosen is made as before");
    }

    // Renato (26 Dec 2026): the list was back on its first row and the name box still said "Seed drill" beside the manure
    // spreader in use. He pressed Configure Tool…, which opened the spreader's page, chose the seed drill's picture there
    // and saved it on the spreader. The name an implement put in the box goes when the implement is let go.
    [Test]
    public void The_name_an_implement_put_in_the_box_goes_with_it_and_a_name_typed_over_it_stays()
    {
        Assert.That(Run("""
            const box = () => out(`[${HUB.toolName.value}]`);
            open(); implement(1); close(); open(); box();
            implement(1); pick('tool', 'Boom'); box();
            implement(5); vehicleType = 1; settingsFrame(); box();
            vehicleType = 0; settingsFrame(); implement(5); type('tool', 'Muck'); close(); open(); box();
            pick('tool', 'Drill'); implement(5); frame({ activeTool: 'Boom' }); box();
            """), Is.EqualTo("[Drill][Boom][Boom][Muck][Boom]"), "back on the tool the list shows, the one picked or the one in use");
    }

    [Test]
    public void New_with_the_implement_let_go_copies_the_tool_in_use_under_its_own_name()
    {
        Assert.That(Run("""
            open(); implement(1); close(); open(); press('new', 'tool'); out(sent.join(','));
            """), Is.EqualTo("profile.new|tool\tDrill"), "the host refuses a name a tool has: nothing is made under the implement's name");
    }

    // An installer (26 Dec 2026): the implement chosen here, then Configure Tool… pressed without New, opened the page of
    // the tool in the list above, and he chose the implement again there, on the other tool's profile.
    [Test]
    public void With_an_implement_chosen_Configure_makes_the_tool_and_opens_its_page_once_it_is_in_use()
    {
        Assert.That(Run("""
            const label = () => out(document.getElementById('vth-toolconfig').textContent + ' ');
            open(); label(); implement(5); label(); configure('tool'); out(` opened=[${opened}]`);
            frame(); out(`[${opened}]`);
            frame({ activeTool: 'Manure spreader', tools: ['Drill', 'Boom', 'Manure spreader'] }); out(`[${opened}] `);
            open(); label(); frame(); out(`[${opened}]`);
            """), Is.EqualTo("Configure Tool… Create and Configure…  sent=profile.new|tool\tManure spreader\t5\ttrailing"
                + " opened=[][][toolcfg] Configure Tool… [toolcfg]"), "opened once, for the new tool and no other");
    }

    [Test]
    public void New_then_Configure_or_a_double_tap_makes_one_tool_and_opens_its_page()
    {
        Assert.That(Run("""
            open(); implement(5); press('new', 'tool'); configure('tool'); configure('tool');
            frame({ activeTool: 'Manure spreader', tools: ['Drill', 'Boom', 'Manure spreader'] }); out(` [${opened}] ${sent.length}`);
            """), Does.EndWith(" [toolcfg] 1"));
    }

    [Test]
    public void A_new_tool_the_host_refuses_or_with_no_name_opens_no_page()
    {
        Assert.That(Run("""
            open(); implement(5); type('tool', ' '); configure('tool'); out(` [${opened}] ${HUB.status.textContent} | `);
            sent.length = 0; type('tool', 'boom'); configure('tool'); frame(); out(` [${opened}] `);
            frame({ activeTool: 'Boom' }); out(`[${opened}]`);
            """), Is.EqualTo(" sent= [] Type a name, then New |  sent=profile.new|tool\tboom\t5\ttrailing [] []"),
            "a name a tool has is the host's to refuse, and that tool's page is not opened for it");
    }

    [Test]
    public void The_picker_closed_before_the_tool_is_made_opens_no_page_later()
    {
        Assert.That(Run("""
            open(); implement(5); configure('tool'); close();
            frame({ activeTool: 'Manure spreader', tools: ['Drill', 'Boom', 'Manure spreader'] });
            open(); frame(); out(` [${opened}]`);
            """), Does.EndWith(" []"));
    }

    [Test]
    public void A_tool_picked_after_the_implement_or_the_map_drawings_off_has_Configure_as_before()
    {
        Assert.That(Run("""
            open(); implement(5); pick('tool', 'Boom'); out(document.getElementById('vth-toolconfig').textContent);
            configure('tool'); out(` [${opened}] | `);
            sent.length = 0; open(); implement(5); drawings = false; configure('tool'); out(` [${opened}]`);
            """), Is.EqualTo("Configure Tool… sent=profile.configureTool|Boom [toolcfg] |  sent=profile.configureTool|Drill [toolcfg,toolcfg]"));
    }

    [Test]
    public void The_implements_are_those_of_the_vehicle_in_use()
    {
        Assert.That(Run("""
            const ids = () => out(HUB.implement.options.map(o => o.value).filter(v => v).length + ' ');
            open(); ids(); implement(5);
            vehicleType = 1; settingsFrame(); ids(); out(`[${HUB.implement.value}] `); implement(3); out(HUB.toolName.value);
            """), Is.EqualTo("29 2 [] Grain header"));
    }

    [Test]
    public void With_the_map_drawings_off_a_new_tool_has_no_implement()
    {
        Assert.That(Run("""
            open(); implement(5); drawings = false; press('new', 'tool'); out(sent.join(','));
            """), Is.EqualTo("profile.new|tool\tManure spreader"));
    }

    [Test]
    public void The_name_of_every_implement_can_name_a_profile_in_every_language()
    {
        // ProfileNames refuses what no file can be called; a translation may hold a colon, a slash or its own comma.
        var names = Run("""
            const fs = require('fs'), dir = process.env.AOW_I18N;
            for (const file of ['', ...fs.readdirSync(dir).filter(f => f.endsWith('.json'))]) {
              const words = file ? JSON.parse(fs.readFileSync(dir + '/' + file, 'utf8')) : {};
              globalThis.tr = s => words[s] || s;
              for (const q of IMPLEMENT_PICTURES) out(file + '\t' + q.id + '\t' + implementProfileName(q, []) + '\n');
            }
            """).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')).ToList();
        Assert.That(names, Has.Count.GreaterThan(31 * 10));
        Assert.Multiple(() =>
        {
            foreach (var n in names)
                Assert.That(AgOpenWeb.Services.Profile.ProfileNames.WhyNot(n[2]), Is.Null, string.Join(' ', n));
        });
    }

    [Test]
    public void A_profiles_frame_and_every_way_the_picker_opens_call_it_as_the_tests_do()
    {
        // The tests open the picker as lnOpen does (refreshHub(), no argument); a profiles frame runs
        // the page's own lines (FrameCode).
        foreach (var file in new[] { "left-nav.js", "field-builder.js", "aog-import.js" })
            Assert.That(Js(file), Does.Contain("lnOpen('vehtoolhub', 'ln-vehicle', refreshHub)"), file);
        Assert.That(Js("left-nav.js"), Does.Contain("if (onOpen) onOpen();"));
        var all = string.Concat(Directory.GetFiles(Path.Combine(WwwRoot(), "js"), "*.js").Select(File.ReadAllText));
        Assert.That(Regex.Matches(all, @"lnOpen\('vehtoolhub'").Count, Is.EqualTo(3),
            "a new way to open the picker: check it starts on the profiles in use");
    }

    // Fork (6 Dec 2026): the lines the fork wrote first, kept beside the tests that run them.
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
        foreach (var file in new[] { "left-nav.js", "field-builder.js", "aog-import.js" })
        {
            var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", file));
            Assert.That(js, Does.Contain("lnOpen('vehtoolhub', 'ln-vehicle', refreshHub)"), file);
        }
        var all = string.Concat(Directory.GetFiles(Path.Combine(WwwRoot(), "js"), "*.js").Select(File.ReadAllText));
        Assert.That(Regex.Matches(all, @"lnOpen\('vehtoolhub'").Count, Is.EqualTo(3),
            "a new way to open the picker: check it starts on the profiles in use");
    }

    private static string Run(string body)
    {
        var script = new StringBuilder("""
            const sent = [];
            let vehicleType = 0, drawings = true;
            const FX = { MAP_DRAWINGS: 1 }, extraOn = () => drawings;
            const cfgGet = key => key === 'vehicle.type' ? vehicleType : 0;
            const buttons = {};
            for (const kind of ['vehicle', 'tool']) for (const act of ['new', 'delete', 'rename', 'reset'])
              buttons[act + kind] = { dataset: { kind, act }, addEventListener(type, fn) { this.press = fn; } };
            // A select as a browser keeps one: its options, and a value that is one of them or ''.
            function element(id) {
              const el = {
                id, textContent: '', disabled: false, options: [], _value: '', listeners: {},
                classList: { open: false, contains(c) { return c === 'open' && this.open; } },
                set innerHTML(v) { this.options = []; this._value = ''; },
                appendChild(o) { this.options.push(o); if (this.options.length === 1) this._value = o.value; },
                get value() { return this._value; },
                set value(v) { this._value = this.options.length === 0 ? v : (this.options.some(o => o.value === v) ? v : ''); },
                replaceChildren(...rows) { this.innerHTML = ''; this.append(...rows); },
                append(...rows) { for (const r of rows) for (const o of r.rows || [r]) this.appendChild(o); },   // an optgroup's own
                blur() {},
                addEventListener(type, fn) { (this.listeners[type] ||= []).push(fn); },
                fire(type) { for (const fn of this.listeners[type] || []) fn({ stopPropagation() {} }); },
              };
              return el;
            }
            const elements = {};
            globalThis.document = {
              getElementById: id => (elements[id] ||= element(id)),
              querySelectorAll: q => q === '#vehtoolhub .hub-cbtn' ? Object.values(buttons) : [],
              createElement: tag => tag === 'optgroup' ? { rows: [], append(...o) { this.rows.push(...o); } } : { value: '', textContent: '' },
            };
            globalThis.tr = (s, v) => s.replace(/\{(\w+)\}/g, (_, k) => v && k in v ? v[k] : '');
            globalThis.transport = { send: m => sent.push(m) };
            const opened = [];   // the panels opened, as lnOpen opens one: the picker closes for it
            globalThis.lnOpen = id => { opened.push(id); elements.vehtoolhub.classList.open = id === 'vehtoolhub'; };
            globalThis.lnCloseAll = () => {};
            globalThis.showConfirm = () => {};
            const named = names => names.map(n => ({ name: n, preview: n }));
            let profiles = null, profilesDirty = false;
            const start = { activeVehicle: 'Puma', activeTool: 'Drill', vehicles: ['Puma', 'Maxxum'], tools: ['Drill', 'Boom'] };

            """);
        script.AppendLine(Pictures());
        script.AppendLine(HubCode());
        script.AppendLine(FrameCode());
        script.AppendLine("""
            const out = v => process.stdout.write(String(v));
            let last = { ...start };
            const hub = document.getElementById('vehtoolhub');
            const profilesFrame = p => { last = { ...last, ...p }; return { ...last, vehicles: named(last.vehicles), tools: named(last.tools) }; };
            profiles = profilesFrame({});
            const open = () => { hub.classList.open = true; refreshHub(); };   // lnOpen calls onOpen() with no argument
            const close = () => { hub.classList.open = false; };
            const frame = p => { handlers.onProfiles(profilesFrame(p || {})); settingsFrame(); };   // as the page takes one
            const pick = (kind, name) => { const l = kind === 'veh' ? HUB.vehList : HUB.toolList; l.value = name; l.fire('change'); };
            const type = (kind, name) => { const box = kind === 'veh' ? HUB.vehName : HUB.toolName; box.value = name; box.fire('input'); };
            const implement = id => { HUB.implement.value = String(id); HUB.implement.fire('change'); };
            const press = (act, kind) => buttons[act + kind].press({ stopPropagation() {} });
            const show = () => out(`veh=${HUB.vehList.value} tool=${HUB.toolList.value}`);
            const configure = kind => { document.getElementById(kind === 'vehicle' ? 'vth-vehconfig' : 'vth-toolconfig').fire('pointerdown'); out(' sent=' + sent.join(',')); };
            """);
        script.AppendLine(body);
        var path = Path.Combine(Path.GetTempPath(), "aow-hub-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script.ToString());
        try
        {
            var start = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true };
            start.Environment["AOW_I18N"] = Path.Combine(WwwRoot(), "i18n");
            start.ArgumentList.Add(path);   // one argument, whatever the temporary folder's name holds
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

    /// <summary>The picker's code in <c>js/wizards.js</c>, from its heading to the Configure buttons.</summary>
    private static string HubCode()
    {
        var m = Regex.Match(Js("wizards.js"),
            @"\n// ---- Vehicle & Tool picker hub ----\n.*?hubOpenToolCfg\(\);\n\}\);", RegexOptions.Singleline);
        Assert.That(m.Success, Is.True, "the picker's code is in js/wizards.js");
        return m.Value;
    }

    /// <summary>
    /// The page's own lines a profiles frame goes through: <c>onProfiles</c> in <c>js/core.js</c>'s
    /// frame handlers, and <c>renderSettings</c>' refresh of the picker in <c>js/wizards.js</c>.
    /// </summary>
    private static string FrameCode()
    {
        var onProfiles = Regex.Match(Js("core.js"), @"^\s*onProfiles\(p\) \{[^\n]*\},\r?$", RegexOptions.Multiline);
        Assert.That(onProfiles.Success, Is.True, "onProfiles is in js/core.js's frame handlers");
        var refresh = Regex.Match(Js("wizards.js"), @"^\s*if \(profilesDirty\) \{[^\n]*\}\r?$", RegexOptions.Multiline);
        Assert.That(refresh.Success, Is.True, "renderSettings refreshes the picker on a profiles frame");
        var config = Regex.Match(Js("wizards.js"), @"^\s*if \([^\n]*'vehtoolhub'[^\n]* fillHubImplements\(false\);\r?$", RegexOptions.Multiline);
        Assert.That(config.Success, Is.True, "renderSettings looks at the vehicle's implements on a config frame");
        return "const handlers = {\n" + onProfiles.Value + "\n};\nfunction settingsFrame() {\n" + config.Value + "\n" + refresh.Value + "\n}";
    }

    /// <summary>The page's own rows of implements (<c>js/map-draw.js</c>), their drawing left out.</summary>
    private static string Pictures()
    {
        var m = Regex.Match(Js("map-draw.js"), @"\nconst IMPLEMENT_PICTURES = \[\r?\n.*?\n\];", RegexOptions.Singleline);
        Assert.That(m.Success, Is.True, "IMPLEMENT_PICTURES is in js/map-draw.js");
        return Regex.Replace(m.Value, @", draw: \w+|, swaths: \w+", "");
    }

    private static string Js(string file) => File.ReadAllText(Path.Combine(WwwRoot(), "js", file));

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
