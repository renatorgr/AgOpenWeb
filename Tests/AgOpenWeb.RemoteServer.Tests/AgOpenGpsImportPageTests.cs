// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using AgOpenWeb.Services.FromAgOpenGps;
using AgOpenWeb.Services.Interfaces;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// File › Import from AgOpenGPS (fork only): its frame as <c>transport.js</c> reads it, the .zip's route, and the page
/// (<c>js/aog-import.js</c>) run in node on lists as the service sends them.
/// </summary>
[TestFixture]
public class AgOpenGpsImportPageTests
{
    private const string List = """
        {"stage":"listed","source":"C:\\Docs\\AgOpenGPS","problem":"","list":3,"done":0,"of":0,"report":[],"items":[
         {"kind":"vehicle","name":"Maxxum","saved":1767225600000,"taken":false,"comesInAs":"Maxxum","why":"","ha":0,"tracks":0,"painted":false,"host":"","login":false},
         {"kind":"vehicle","name":"<b>Puma</b>","saved":1767225600000,"taken":true,"comesInAs":"Puma (AOG)","why":"","ha":0,"tracks":0,"painted":false,"host":"","login":false},
         {"kind":"tool","name":"Broken","saved":1767225600000,"taken":false,"comesInAs":"Broken","why":"unreadable","ha":0,"tracks":0,"painted":false,"host":"","login":false},
         {"kind":"combined","name":"Old one","saved":1767225600000,"taken":false,"comesInAs":"Old one","why":"","ha":0,"tracks":0,"painted":false,"host":"","login":false},
         {"kind":"field","name":"Vinha","saved":1767225600000,"taken":false,"comesInAs":"Vinha","why":"","ha":7.34,"tracks":2,"painted":true,"host":"","login":false},
         {"kind":"field","name":"Olival","saved":1767225600000,"taken":false,"comesInAs":"Olival","why":"","ha":0,"tracks":0,"painted":false,"host":"","login":false}]}
        """;

    [Test]
    public void What_is_new_is_ticked_what_is_taken_or_old_is_not_and_Import_sends_the_places()
    {
        string r = Run($$"""
            press('fm-aogimport');
            AogImport.set({{List}});
            out(AogImport.ticked(), el('ai-run').textContent, el('ai-source').hidden, el('ai-foot').hidden);
            click('ai-other'); out(el('ai-source').hidden, el('ai-run').hidden, el('ai-other').textContent); click('ai-other');
            tap(row(1)); tap(row(3)); tap(row(4));    // the one we have, the old one, and Vinha off
            tap(row(2));                               // one that does not read is never ticked
            out(AogImport.ticked());
            click('ai-run');
            out(sent);
            """);
        Assert.That(r, Is.EqualTo("[[0,4,5],\"Import (3)\",true,false][false,true,\"Back to the List\"][[0,5,1,3]][[\"aogimport.open\",\"aogimport.run|3;0,1,3,5\"]]"));
    }

    [Test]
    public void The_list_says_what_each_is_as_text_and_a_finger_that_scrolls_ticks_nothing()
    {
        string r = Run($$"""
            press('fm-aogimport');
            AogImport.set({{List}});
            const all = textOf(el('ai-list'));
            out(all.includes('<b>Puma</b>'), all.includes('comes in beside it as "Puma (AOG)"'), all.includes("Can't be read"),
                all.includes('7.34 ha, lines: 2, with worked area'), all.includes('no boundary, lines: 0'), all.includes('Vehicles (1 of 2)'));
            drag(row(0), 40); out(AogImport.ticked().length);
            tap(all_('field')); out(AogImport.ticked()); tap(all_('field')); out(AogImport.ticked());
            """);
        Assert.That(r, Is.EqualTo("[true,true,true,true,true,true][3][[0]][[0,4,5]]"));
    }

    [Test]
    public void The_report_says_what_came_in_and_what_did_not_and_the_lists_are_asked_for_again()
    {
        string r = Run($$"""
            press('fm-aogimport');
            AogImport.set({{List}});
            AogImport.set({ stage: 'copying', source: 'x', problem: '', list: 3, done: 4, of: 12, items: [], report: [] });
            out(el('ai-status').textContent, el('ai-foot').hidden, el('ai-list').hidden);
            AogImport.set({ stage: 'done', source: 'x', problem: '', list: 3, done: 12, of: 12, items: [], report: [
              { kind: 'vehicle', name: 'Puma', comesInAs: 'Puma (AOG)', why: '' }, { kind: 'field', name: 'Vinha', comesInAs: 'Vinha', why: '' },
              { kind: 'field', name: 'Olival', comesInAs: 'Olival', why: 'notSaved' }, { kind: 'tool', name: 'Drill', comesInAs: 'Drill', why: 'locked' }] });
            const all = textOf(el('ai-list'));
            out(el('ai-status').textContent, el('ai-status').className, all.includes('Puma, as "Puma (AOG)"'), all.includes('Olival: Could not be saved'),
                all.includes('Drill: Locked by the installer'), all.includes('before you steer'), el('ai-after').hidden, sent[sent.length - 1]);
            click('ai-again'); out(sent[sent.length - 1]);
            """);
        Assert.That(r, Is.EqualTo("[\"Importing: field 5 of 12…\",true,true]"
            + "[\"Imported: 2 of 4\",\"ai-status sa-hint send-ok\",true,true,true,true,false,\"lists.refresh\"][\"aogimport.open\"]"));
    }

    [Test]
    public void With_no_folder_the_page_says_so_and_sends_a_folder_or_a_zip_and_a_screen_that_only_looks_asks_for_nothing()
    {
        string r = Run("""
            iHoldControl = false; press('fm-aogimport'); out(sent, el('ai-source').hidden);
            iHoldControl = true; press('fm-aogimport');
            AogImport.set({ stage: 'none', source: 'D:\\x', problem: 'noData', list: 0, done: 0, of: 0, items: [], report: [] });
            out(el('ai-status').textContent);
            el('ai-folder').value = ' D:\\AgOpenGPS '; click('ai-look'); out(sent[sent.length - 1]);
            (async () => {
              await el('ai-file').handlers.change[0]({ target: { files: [{ name: 'huge.zip', size: 200 * 1048576 }], value: 'x' } });
              await settle(); out(fetched.length, el('ai-status').textContent.slice(0, 22));
              await el('ai-file').handlers.change[0]({ target: { files: [{ name: 'a b.zip', size: 10 }], value: 'x' } });
              await settle(); out(fetched, el('ai-status').textContent);
            })();
            """);
        Assert.That(r, Is.EqualTo("[[],false][\"D:\\\\x: No AgOpenGPS vehicles, tools or fields found there.\"][\"aogimport.look|D:\\\\AgOpenGPS\"]"
            + "[0,\"That .zip is too large\"][[\"/aog-import/zip?client=me&name=a+b.zip\"],\"That file is not a .zip that can be read.\"]"));
    }

    // Renato, 1 Jan 2027: a farmer coming from AgOpenGPS should be shown the import, not have to find it.
    [Test]
    public void At_a_first_start_the_screen_in_control_asks_with_nothing_else_going_on_and_opens_the_panel_on_the_answer()
    {
        string r = Run($$"""
            const none = { stage: 'none', source: '', problem: '', list: 0, done: 0, of: 0, items: [], report: [], offer: false, byItself: false };
            AogImport.set(none); AogImport.offer(); out(sent);                              // no AgOpenGPS here
            AogImport.set({ ...none, offer: true });
            iHoldControl = false; AogImport.offer(); iHoldControl = true;
            for (const q of ['.ln-panel.open', '#dialoghost.open', '#hostprompt.open', '#ht-win', '#exitbox', '.rf-panel', '#draw-toolbar.show', '#maptap-hint.show']) {
              atWork = q; AogImport.offer();                                                // a panel, a dialog, a line being drawn ...
            }
            atWork = '';
            scene = { hasField: true }; AogImport.offer(); scene = { hasField: false };
            lastTick = { speed: 3, op: { autoSteer: false } }; AogImport.offer();
            lastTick = { speed: 0, op: { autoSteer: true } }; AogImport.offer();
            out(sent, el('aogimport').open);
            lastTick = { speed: 0.1, op: { autoSteer: false } };
            AogImport.offer(); out(sent, el('aogimport').open);                             // asked, not open yet
            AogImport.set({ ...none, stage: 'reading', source: 'AgOpenGPS', byItself: true });
            out(el('aogimport').open, el('ai-status').textContent);
            AogImport.set({ ...{{List}}, offer: false, byItself: true });
            out(sent, AogImport.ticked(), el('ai-status').textContent.slice(0, 41));
            AogImport.closing(); el('aogimport').open = false; AogImport.set(none); AogImport.offer(); out(sent, el('aogimport').open);
            press('fm-aogimport'); AogImport.set({{List}}); out(el('ai-status').textContent.slice(0, 8)); // opened by the operator, it just lists
            """);
        Assert.That(r, Is.EqualTo("[[]][[],false][[\"aogimport.offer\"],false][true,\"Reading AgOpenGPS…\"]"
            + "[[\"aogimport.offer\",\"aogimport.open\"],[0,4,5],\"AgOpenGPS was found on this computer (C:\\\\\"]"
            + "[[\"aogimport.offer\",\"aogimport.open\",\"aogimport.close\"],false][\"Found in\"]"));
    }

    [Test]
    public void A_folder_read_for_another_screen_or_withdrawn_or_with_a_panel_opened_meanwhile_opens_nothing_here()
    {
        string r = Run($$"""
            const none = { stage: 'none', source: '', problem: '', list: 0, done: 0, of: 0, items: [], report: [], offer: false, byItself: false };
            AogImport.set({ ...none, offer: true });
            AogImport.set({ ...none, stage: 'reading', byItself: true }); out(el('aogimport').open); // another screen asked
            AogImport.set({ ...none, offer: true }); AogImport.offer(); AogImport.set(none);          // a field made meanwhile
            AogImport.set({ ...none, stage: 'reading', byItself: true }); out(el('aogimport').open);
            AogImport.set({ ...none, offer: true }); AogImport.offer(); atWork = '.ln-panel.open';
            sent.length = 0; AogImport.set({ ...none, stage: 'reading', byItself: true }); out(el('aogimport').open, sent);
            atWork = ''; AogImport.set({ ...none, offer: true }); AogImport.offer(); iHoldControl = false;
            AogImport.set({ ...none, stage: 'reading', byItself: true }); out(el('aogimport').open);  // control given up meanwhile
            """);
        Assert.That(r, Is.EqualTo("[false][false][false,[\"aogimport.close\"]][false]"));
    }

    // CodeRabbit on fork #904: the panel closed left a .zip's files, a login among them, on the disk.
    [Test]
    public void The_panel_closed_lets_the_list_go_but_not_an_import_under_way()
    {
        string r = Run($$"""
            click0('fm-aogimport'); out(sent);                     // Enter on the button opens it too
            AogImport.set({{List}});
            AogImport.closing(); el('aogimport').open = false; out(sent[sent.length - 1], sent.length);
            AogImport.closing(); out(sent.length);                 // closed already
            press('fm-aogimport');
            AogImport.set({ stage: 'copying', source: 'x', problem: '', list: 3, done: 0, of: 2, items: [], report: [] });
            AogImport.closing(); el('aogimport').open = false; out(sent.length);
            AogImport.set({ stage: 'done', source: 'x', problem: '', list: 3, done: 2, of: 2, items: [], report: [{ kind: 'field', name: 'Vinha', comesInAs: 'Vinha', why: '' }] });
            press('fm-aogimport'); out(sent[sent.length - 1], el('ai-status').textContent);   // its report is still there
            el('aogimport').open = false;
            AogImport.set({ stage: 'reading', source: 'x', problem: '', list: 3, done: 0, of: 0, items: [], report: [] });
            AogImport.set({ ...{{List}}, list: 4 }); out(sent[sent.length - 1]);             // closed while it was read
            AogImport.set({ stage: 'none', source: '', problem: '', list: 4, done: 0, of: 0, items: [], report: [] });
            press('fm-aogimport');
            AogImport.set({ stage: 'reading', source: 'x', problem: '', list: 4, done: 0, of: 0, items: [], report: [] });
            AogImport.closing(); out(sent[sent.length - 1]);                               // closed as it is read
            """);
        Assert.That(r, Is.EqualTo("[[\"aogimport.open\"]][\"aogimport.close\",2][2][3][\"lists.refresh\",\"Imported: 1\"][\"aogimport.close\"][\"aogimport.close\"]"));
    }

    [Test]
    public void The_names_are_never_translated_and_the_keyboard_keeps_its_place()
    {
        string r = Run($$"""
            press('fm-aogimport');
            AogImport.set({{List}});
            out(find(e => e.className === 'ai-name').attrs.translate, find(e => e.className === 'ai-sub').attrs.translate || '');
            document.activeElement = row(4);
            for (const f of el('ai-list').handlers.keydown) f({ target: row(4), key: ' ', preventDefault() {} });
            out(AogImport.ticked(), document.activeElement === row(4));
            """);
        Assert.That(r, Is.EqualTo("[\"no\",\"\"][[0,5],true]"));
    }

    [Test]
    public void A_fixed_text_joined_to_another_is_translated()
    {
        string r = Run($$"""
            Object.assign(words, { 'Vehicles': 'Veículos', 'Fields': 'Campos', "Can't be read": 'Não se lê', 'no login': 'sem login', 'no boundary': 'sem limite' });
            press('fm-aogimport');
            AogImport.set({{List}});
            const list = textOf(el('ai-list'));
            out(list.includes('Veículos ('), list.includes('Vehicles'), list.includes("Can't be read"), list.includes('no login'), list.includes('no boundary'));
            AogImport.set({ stage: 'done', source: 'x', problem: '', list: 3, done: 2, of: 2, items: [], report: [
              { kind: 'field', name: 'Fields', comesInAs: 'Fields', why: '' }, { kind: 'field', name: 'Olival', comesInAs: 'Olival', why: 'unreadable' }] });
            const all = textOf(el('ai-list'));
            out(all.includes('Campos (1)'), all.includes('Fields'), all.includes('Olival: Não se lê'));
            AogImport.set({ stage: 'done', source: 'x', problem: '', list: 3, done: 2, of: 2, items: [], report: [
              { kind: 'caster', name: 'NEAR', comesInAs: 'NEAR (AgIO)', why: '', connects: true }] });
            const caster = textOf(el('ai-list'));
            out(caster.includes('NEAR, as "NEAR (AgIO)"'), caster.includes('"NEAR (AgIO)" is now the default NTRIP profile'), all.includes('default NTRIP'));
            AogImport.set({ stage: 'none', source: 'D:\\x', problem: 'unreadable', list: 0, done: 0, of: 0, items: [], report: [] });
            out(el('ai-status').textContent);
            """);
        Assert.That(r, Is.EqualTo("[true,false,false,false,false][true,true,true][true,true,false][\"D:\\\\x: Não se lê\"]"));
    }

    [Test]
    public void Only_the_screen_in_control_sends_a_zip_and_its_list_comes_in_the_frame()
    {
        string data = Path.Combine(Path.GetTempPath(), "aow-aogroute-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = Substitute.For<ISettingsService>();
            settings.Settings.Returns(new Models.AppSettings());
            var loop = new Loop();
            var vehicles = Substitute.For<IVehicleProfileService>();
            vehicles.GetAvailableProfiles().Returns(new List<string>());
            var import = new AgOpenGpsImportService(loop, Substitute.For<IConfigurationService>(), vehicles,
                Substitute.For<IToolProfileService>(), Substitute.For<AgOpenWeb.Services.IFieldService>(), settings, dataRoot: data, places: Array.Empty<string>(), worker: job => job());
            var host = new RemoteServerHost { AgOpenGpsImport = import };
            var authority = new ControlAuthority();
            Guid holder = Guid.NewGuid();
            Assert.That(authority.Acquire(holder, "Cab"), Is.True);
            byte[] zip = Zip();
            SimpleWebServer.PostRequest Post(Guid client, byte[] body) => new(new Dictionary<string, string> { ["client"] = client.ToString(), ["name"] = "Farm.zip" }, body);

            Assert.That(host.TakeAgOpenGpsZip(Post(Guid.NewGuid(), zip), authority).Status, Is.EqualTo(403));
            Assert.That(Directory.Exists(data), Is.False, "nothing is unpacked for a screen that only looks");
            Assert.That(new RemoteServerHost().TakeAgOpenGpsZip(Post(holder, zip), authority).Status, Is.EqualTo(404));
            string Reply(byte[] body) => Encoding.UTF8.GetString(host.TakeAgOpenGpsZip(Post(holder, body), authority).Body);
            Assert.That(Reply("no"u8.ToArray()), Is.EqualTo("{\"ok\":false,\"why\":\"notAZip\"}"));
            Assert.That(Reply(zip), Is.EqualTo("{\"ok\":true,\"why\":\"\"}"));
            loop.RunAll();

            Assert.That(ReadByThePage(WireCodec.EncodeAgOpenGpsImport(import.Snapshot.Json)), Is.EqualTo("listed|Farm.zip|1|vehicle|Maxxum|true"));
        }
        finally { if (Directory.Exists(data)) Directory.Delete(data, true); }
    }

    // A .zip may be 128 MB: on a tablet a few held for anyone who asks could end the app while it steers.
    [Test]
    public async Task A_zip_not_wanted_is_turned_away_before_it_is_read()
    {
        bool steering = false;
        var import = new AgOpenGpsImportService(new Loop(), Substitute.For<IConfigurationService>(), Substitute.For<IVehicleProfileService>(),
            Substitute.For<IToolProfileService>(), Substitute.For<AgOpenWeb.Services.IFieldService>(), Substitute.For<ISettingsService>(),
            dataRoot: Path.GetTempPath(), places: Array.Empty<string>(), steering: () => steering);
        var host = new RemoteServerHost { AgOpenGpsImport = import };
        var authority = new ControlAuthority();
        Guid holder = Guid.NewGuid();
        Assert.That(authority.Acquire(holder, "Cab"), Is.True);

        int port;
        using (var free = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0)) { free.Start(); port = ((System.Net.IPEndPoint)free.LocalEndpoint).Port; }
        int taken = 0;
        var server = new SimpleWebServer(port);
        server.MapPost("/zip", 1 << 27, _ => { taken++; return Task.FromResult(SimpleWebServer.Response.Text("ok", "text/plain")); },
            query => host.RefuseAgOpenGpsZip(query, authority));
        await server.StartAsync();

        // The head alone, with a body of 128 MB said to come and none sent: the answer comes at once.
        async Task<string> Answer(Guid client, int length, string body = "")
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            await tcp.ConnectAsync(System.Net.IPAddress.Loopback, port);
            await tcp.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"POST /zip?client={client} HTTP/1.1\r\nHost: x\r\nContent-Length: {length}\r\n\r\n{body}"));
            using var reader = new StreamReader(tcp.GetStream());
            return (await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5))) ?? "";
        }
        try
        {
            Assert.That(await Answer(Guid.NewGuid(), 1 << 27), Does.Contain(" 403 "));
            steering = true;
            Assert.That(await Answer(holder, 1 << 27), Does.Contain(" 409 "));
            steering = false;
            Assert.That(await Answer(holder, 2, "ab"), Does.Contain(" 200 "));
            Assert.That(taken, Is.EqualTo(1));
        }
        finally { await server.StopAsync(); }
    }

    // The frame as the page's own transport.js reads it.
    private static string ReadByThePage(byte[] frame) => Node("""
        const sockets = [];
        globalThis.window = { addEventListener() {} };
        globalThis.document = { hidden: false, addEventListener() {} };
        globalThis.location = { protocol: 'http:', host: 'host', reload() {} };
        globalThis.setInterval = () => 0;
        globalThis.setTimeout = () => 0;
        class FakeSocket { constructor() { this.readyState = 0; sockets.push(this); } send() {} close() {} }
        FakeSocket.CONNECTING = 0; FakeSocket.OPEN = 1;
        globalThis.WebSocket = FakeSocket;
        """ + "\n" + File.ReadAllText(Path.Combine(WwwRoot(), "transport.js")) + $$"""

        const deliver = b64 => { const b = Buffer.from(b64, 'base64'); sockets[0].onmessage({ data: b.buffer.slice(b.byteOffset, b.byteOffset + b.length) }); };
        window.RemoteTransport.create({ onAogImport: s => process.stdout.write([s.stage, s.source, s.items.length, s.items[0].kind, s.items[0].name,
          s.items[0].why === '']. join('|')) }).start();
        sockets[0].readyState = 1; sockets[0].onopen();
        deliver('{{Convert.ToBase64String(WireCodec.EncodeHello("c1", Models.SwitchedFeature.WebCards))}}');
        deliver('{{Convert.ToBase64String(frame)}}');
        """);

    private static byte[] Zip()
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        using (var w = new StreamWriter(zip.CreateEntry("AgOpenGPS/VehicleProfiles/Maxxum.xml").Open()))
            w.Write("<configuration><userSettings><s><setting name=\"setVehicle_wheelbase\" serializeAs=\"String\"><value>2.7</value></setting></s></userSettings></configuration>");
        return ms.ToArray();
    }

    private sealed class Loop : IUiDispatcher
    {
        private readonly Queue<Action> _waiting = new();
        public bool CheckAccess() => true;
        public void Post(Action action, UiDispatcherPriority priority = UiDispatcherPriority.Default) => _waiting.Enqueue(action);
        public Task InvokeAsync(Action action, UiDispatcherPriority priority = UiDispatcherPriority.Default) { _waiting.Enqueue(action); return Task.CompletedTask; }
        public void RunAll() { while (_waiting.TryDequeue(out var a)) a(); }
    }

    // aog-import.js with the page's elements and helpers stood in for.
    private static string Run(string body) => Node("""
        let connState = 'connected', iHoldControl = true, myClientId = 'me';
        const sent = [], fetched = [];
        const transport = { send: c => sent.push(c) };
        // As the page's own: a text given no values is left in English for the page to translate whole.
        const words = {};
        const tr = (s, v) => ((v && words[s]) || s).replace(/\{(\w+)\}/g, (_, k) => (v && k in v ? String(v[k]) : '{' + k + '}'));
        const fmtArea = m2 => (m2 / 10000).toFixed(2) + ' ha';
        const LN_NAV_PANELS = [];
        const refreshHub = () => {}, renderFieldsAndJobs = () => {};
        const fetch = async url => { fetched.push(url); return { status: 200, ok: true, json: async () => ({ ok: false, why: 'notAZip' }) }; };
        class El {
          constructor(id) { this.id = id; this.children = []; this.handlers = {}; this.dataset = {}; this.className = ''; this.hidden = false; this.disabled = false;
            this.textContent = ''; this.value = ''; this.scrollTop = 0; this.open = false; }
          get classList() { const me = this; return { add: () => { me.open = true; }, contains: () => me.open }; }
          attrs = {};
          setAttribute(k, v) { this.attrs[k] = v; }
          all() { return this.children.flatMap(c => [c, ...c.all()]); }
          contains(e) { return this.all().includes(e); }
          querySelectorAll() { return this.all().filter(c => /ai-item|ai-all/.test(c.className)); }
          appendChild(c) { this.children.push(c); return c; }
          append(...cs) { this.children.push(...cs); }
          replaceChildren(...cs) { this.children = cs; }
          addEventListener(t, f) { (this.handlers[t] ||= []).push(f); }
          closest() { return /ai-item|ai-all/.test(this.className) ? this : null; }
          focus() { document.activeElement = this; }
        }
        const byId = new Map();
        const el = id => { if (!byId.has(id)) byId.set(id, new El(id)); return byId.get(id); };
        // What is open beside it, and the tractor: the offer of a first start looks at them.
        let atWork = '', lastTick = null, scene = null;
        const document = { getElementById: el, createElement: () => new El(''), activeElement: null,
          querySelector: q => ((atWork && q.includes(atWork)) || (/ln-panel/.test(q) && el('aogimport').open) ? {} : null) };
        const click0 = id => { for (const f of el(id).handlers.click || []) f({ detail: 0, stopPropagation() {} }); };
        const lnOpen = (id, nav, onOpen) => { el(id).open = true; if (onOpen) onOpen(); };
        const fire = (e, t, x) => { for (const f of e.handlers[t] || []) f(x); };
        const press = id => fire(el(id), 'pointerdown', { stopPropagation() {} });
        const click = id => fire(el(id), 'click', { stopPropagation() {} });
        const inList = (t, by) => { for (const [k, y] of [['pointerdown', 0], ['pointerup', by]]) fire(el('ai-list'), k, { target: t, clientX: 0, clientY: y }); };
        const tap = t => inList(t, 2), drag = (t, by) => inList(t, by);
        const find = f => { const walk = e => f(e) ? e : e.children.map(walk).find(Boolean); return walk(el('ai-list')); };
        const row = i => find(e => e.dataset.i === i);
        const all_ = kind => find(e => e.dataset.all === kind);
        const textOf = e => e.textContent + '\n' + e.children.map(textOf).join('\n');
        const settle = () => new Promise(r => setTimeout(r, 5));
        const out = (...a) => process.stdout.write(JSON.stringify(a.length === 1 && !Array.isArray(a[0]) ? [a[0]] : a));
        """ + "\n" + File.ReadAllText(Path.Combine(WwwRoot(), "js", "aog-import.js")) + "\n" + body);

    private static string Node(string script)
    {
        string path = Path.Combine(Path.GetTempPath(), "aow-aogimport-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script);
        try
        {
            var start = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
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
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir is not null; dir = dir.Parent)
            if (Path.Combine(dir.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot") is var www && Directory.Exists(www)) return www;
        throw new DirectoryNotFoundException("wwwroot");
    }
}
