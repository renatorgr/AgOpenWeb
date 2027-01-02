// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// Import from AgOpenGPS (File / Application Menu › Import from AgOpenGPS; fork only). The host (AgOpenGpsImportService)
// reads an AgOpenGPS folder on its own computer, or a .zip of one sent from here (POST /aog-import/zip), and sends what it
// holds in the AgOpenGpsImport frame (onAogImport): vehicles, tools, files from before AgOpenGPS 6.8.2, AgIO's caster and
// the fields. Each has a tick box here; Import sends the places ticked (aogimport.run), and the frame then says what came in
// and what did not, and why. Nothing of AgOpenGPS's is changed, and a name AgOpenWeb has already comes in beside it, under
// another name, only if ticked.

const AogImport = (() => {
  const panel = document.getElementById('aogimport');
  const $ = id => document.getElementById(id);
  const MAX_ZIP_BYTES = 128 * 1048576; // AgOpenGpsFolder.MaxZipBytes: a larger file is not sent
  // The groups, in the order listed: the host's kind and its title.
  const GROUPS = [
    { kind: 'vehicle', title: () => tr('Vehicles', {}) },
    { kind: 'tool', title: () => tr('Tools', {}) },
    { kind: 'combined', title: () => tr('From before AgOpenGPS 6.8.2 (vehicle and tool in one)', {}) },
    { kind: 'caster', title: () => tr('NTRIP caster (AgIO)', {}) },
    { kind: 'field', title: () => tr('Fields', {}) },
  ];
  // Why an item does not come in (AgOpenGpsReason), and why a folder or a .zip gives nothing.
  const WHY = {
    unreadable: () => tr("Can't be read", {}),
    badName: () => tr("AgOpenWeb can't use this name: rename it in AgOpenGPS first", {}),
    haveCaster: () => tr('Already in AgOpenWeb', {}),
    notSaved: () => tr('Could not be saved: is the disk full?', {}),
    locked: () => tr('Locked by the installer (File › Installer Lock)', {}),
    noData: () => tr('No AgOpenGPS vehicles, tools or fields found there.', {}),
    notAZip: () => tr('That file is not a .zip that can be read.', {}),
    tooLarge: () => tr('That .zip is too large: put only the folders VehicleProfiles, ToolProfiles, Environment, AgIO and Fields in it.', {}),
    tooMany: () => tr('That .zip is too large: put only the folders VehicleProfiles, ToolProfiles, Environment, AgIO and Fields in it.', {}),
    twoFolders: () => tr('That .zip has more than one AgOpenGPS folder in it: put only the one to import in it.', {}),
    busy: () => tr('Another folder is being read: try again in a moment.', {}),
  };
  const why = key => (WHY[key] ? WHY[key]() : String(key || ''));

  let state = null;         // the host's last frame
  let ticked = new Set();   // the places ticked in the list numbered listOf
  let listOf = -1;
  let choosing = false;     // another folder is being chosen over a list
  let asked = false;        // this screen asked to open by itself at a first start: it does on the host's answer
  let said = '';            // what this page says of a .zip (sending, refused), until the next frame

  const isOpen = () => panel.classList.contains('open');
  const stage = () => (state && state.stage) || 'none';
  const busy = () => stage() === 'reading' || stage() === 'copying';
  const items = () => (state && state.items) || [];

  function send(cmd) {
    if (connState !== 'connected') return false;
    transport.send(cmd);
    return true;
  }

  // Ticked by definition: all that AgOpenWeb does not have yet; a file from before 6.8.2 only where AgOpenGPS has no newer ones.
  function tickNew() {
    const newer = items().some(i => i.kind === 'vehicle');
    ticked = new Set();
    items().forEach((it, i) => { if (!it.why && !it.taken && !(it.kind === 'combined' && newer)) ticked.add(i); });
  }

  const day = ms => {
    const d = new Date(ms);
    return isNaN(d) ? '' : d.toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
  };
  // The line under an item's name.
  function about(it) {
    const parts = [];
    if (it.kind === 'field') {
      parts.push(it.ha > 0 ? fmtArea(it.ha * 10000) : tr('no boundary', {}));
      parts.push(tr('lines: {n}', { n: it.tracks }));
      if (it.painted) parts.push(tr('with worked area', {}));
    } else if (it.kind === 'caster') {
      parts.push(it.host);
      parts.push(it.login ? tr('with its login', {}) : tr('no login', {}));
    }
    parts.push(tr('saved {day}', { day: day(it.saved) }));
    return parts.join(', ');
  }

  function el(tag, cls, text) {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text !== undefined) e.textContent = text;
    return e;
  }
  // An element with the operator's own names in it: never translated (translate="no", i18n.js).
  function named(tag, cls, text) {
    const e = el(tag, cls, text);
    e.setAttribute('translate', 'no');
    return e;
  }

  function itemRow(it, i) {
    const row = el('div', 'ai-item' + (it.why ? ' off' : '') + (ticked.has(i) ? ' on' : ''));
    row.dataset.i = i;
    row.tabIndex = it.why ? -1 : 0;
    row.setAttribute('role', 'checkbox');
    row.setAttribute('aria-checked', ticked.has(i) ? 'true' : 'false');
    row.appendChild(el('span', 'ai-box', ticked.has(i) ? '✓' : ''));
    const text = el('div', 'ai-text');
    text.appendChild(named('div', 'ai-name', it.name));
    text.appendChild(el('div', 'ai-sub', about(it)));
    if (it.why) text.appendChild(el('div', 'ai-note', why(it.why)));
    else if (it.taken) text.appendChild(el('div', 'ai-note', tr('Already in AgOpenWeb: ticked, it comes in beside it as "{name}"', { name: it.comesInAs })));
    row.appendChild(text);
    return row;
  }

  function renderList() {
    const list = $('ai-list');
    const top = panel.scrollTop;
    const rows = [];
    for (const g of GROUPS) {
      const of = items().map((it, i) => ({ it, i })).filter(x => x.it.kind === g.kind);
      if (!of.length) continue;
      const can = of.filter(x => !x.it.why);
      const head = el('div', 'ai-group');
      head.appendChild(el('span', 'ai-grouptitle', tr('{title} ({a} of {b})', { title: g.title(), a: can.filter(x => ticked.has(x.i)).length, b: of.length })));
      if (can.length > 1) {
        const all = can.every(x => ticked.has(x.i));
        const b = el('button', 'cfg-act ai-all', all ? tr('Untick All') : tr('Tick All'));
        b.dataset.all = g.kind;
        head.appendChild(b);
      }
      rows.push(head, ...of.map(x => itemRow(x.it, x.i)));
    }
    // The row or button the keyboard is on is made again: it keeps the focus.
    const on = document.activeElement, key = on && on.dataset && list.contains(on) ? on.dataset.i || on.dataset.all : undefined;
    list.replaceChildren(...rows);
    panel.scrollTop = top;
    const same = key === undefined ? null : [...list.querySelectorAll('.ai-item, .ai-all')].find(e => (e.dataset.i || e.dataset.all) === key);
    if (same) same.focus({ preventScroll: true });
  }

  function renderReport() {
    const report = (state && state.report) || [];
    const came = report.filter(r => !r.why), not = report.filter(r => r.why);
    const rows = [];
    const line = r => r.comesInAs && r.comesInAs !== r.name ? tr('{name}, as "{as}"', { name: r.name, as: r.comesInAs }) : r.name;
    for (const g of GROUPS) {
      const of = came.filter(r => r.kind === g.kind);
      if (!of.length) continue;
      const head = el('div', 'ai-group');
      head.appendChild(el('span', 'ai-grouptitle', g.title() + ' (' + of.length + ')'));
      rows.push(head, named('div', 'ai-came', of.map(line).join(', ')));
    }
    if (not.length) {
      const head = el('div', 'ai-group');
      head.appendChild(el('span', 'ai-grouptitle', tr('Not imported')));
      rows.push(head, ...not.map(r => named('div', 'ai-note', r.name + ': ' + why(r.why))));
    }
    const next = el('div', 'ai-next');
    if (came.some(r => r.kind !== 'field' && r.kind !== 'caster'))
      next.appendChild(el('div', '', tr('Choose the vehicle and the tool in Vehicle & Tool, and check their measures, the side the antenna is on and the wheel angle sensor before you steer.')));
    for (const r of came.filter(c => c.connects))
      next.appendChild(named('div', '', tr('NTRIP was on in AgIO: "{name}" is now the default NTRIP profile here too, and connects by itself from the next start on (Network IO).', { name: r.comesInAs })));
    if (came.some(r => r.kind === 'field')) next.appendChild(el('div', '', tr('A field is converted the first time it is opened, and its worked area becomes a job of its own.')));
    next.appendChild(el('div', '', tr('Not brought over: units, language, colours, hotkeys, sounds, window layout, tram lines drawn, the network settings of AgIO, the AgShare key and the rows skipped.')));
    next.appendChild(el('div', '', tr('Run only one of the two programs at a time: both talk to the modules on the same network ports.')));
    rows.push(next);
    $('ai-list').replaceChildren(...rows);
  }

  function statusText() {
    const s = state || {};
    if (stage() === 'reading') return s.of ? tr('Reading {source}: field {n} of {of}…', { source: s.source, n: s.done + 1, of: s.of }) : tr('Reading {source}…', { source: s.source });
    if (stage() === 'copying') return s.of ? tr('Importing: field {n} of {of}…', { n: s.done + 1, of: s.of }) : tr('Importing…');
    if (said) return said;
    if (stage() === 'done') {
      const came = (s.report || []).filter(r => !r.why).length, of = (s.report || []).length;
      return came === of ? tr('Imported: {n}', { n: came }) : tr('Imported: {a} of {b}', { a: came, b: of });
    }
    if (s.problem) return (s.source ? s.source + ': ' : '') + why(s.problem);
    if (stage() === 'listed' && s.byItself) return tr('AgOpenGPS was found on this computer ({source}). Tick what to bring over and press Import, or close this to start with nothing: it stays in File › Import from AgOpenGPS.', { source: s.source });
    if (stage() === 'listed') return tr('Found in {source}. Tick what to import.', { source: s.source });
    return tr('No AgOpenGPS folder was found on this computer by itself.');
  }

  function render() {
    const st = stage(), has = st === 'listed' && items().length > 0;
    const status = $('ai-status');
    status.textContent = statusText();
    const ok = st === 'done' && (state.report || []).some(r => !r.why) && !said;
    status.className = 'ai-status' + (ok ? ' sa-hint send-ok' : '') + ((st === 'listed' && state.problem) || (said && !busy()) ? ' bad' : '');
    $('ai-source').hidden = busy() || st === 'done' || (has && !choosing);
    $('ai-list').hidden = busy() || (st === 'listed' ? !has || choosing : st !== 'done');
    $('ai-foot').hidden = !has;
    $('ai-other').textContent = choosing ? tr('Back to the List') : tr('Another Folder…');
    $('ai-run').hidden = choosing;
    $('ai-after').hidden = st !== 'done';
    if (has) {
      renderList();
      const n = ticked.size;
      $('ai-run').textContent = tr('Import ({n})', { n });
      $('ai-run').disabled = !n;
    } else if (st === 'done') renderReport();
    else $('ai-list').replaceChildren();
  }

  function set(s) {
    const before = stage();
    state = s;
    if (stage() !== before || s.list !== listOf) said = '';
    if (stage() === 'listed' && s.list !== listOf) {
      listOf = s.list;
      choosing = false;
      tickNew();
    }
    if (before === 'copying' && stage() === 'done') send('lists.refresh'); // the profiles and fields lists of every panel
    if (asked && !s.offer) { // answered: the folder is being read for this screen, or there is something here by now
      asked = false;
      if (s.byItself && !isOpen()) {
        if (iHoldControl && free()) openPanel(); else letGo(); // another screen has control by now
        return;
      }
    }
    if (isOpen()) render();
    else if (before === 'reading' && stage() === 'listed') letGo(); // closed while it was read
  }

  // The panel goes (its ✕ or Back, a tap beside it, another panel): the host lets the list go, and a .zip's files with it.
  // One being read goes as its list comes; an import under way goes on, and its report waits for the panel to be opened again.
  function letGo() { if (iHoldControl && stage() !== 'copying' && stage() !== 'none') send('aogimport.close'); }
  function closing() { if (isOpen()) letGo(); }

  function toggle(row) {
    const i = Number(row.dataset.i);
    if (!items()[i] || items()[i].why) return;
    if (!ticked.delete(i)) ticked.add(i);
    render();
  }
  function toggleAll(kind) {
    const can = items().map((it, i) => ({ it, i })).filter(x => x.it.kind === kind && !x.it.why);
    const all = can.every(x => ticked.has(x.i));
    for (const x of can) { if (all) ticked.delete(x.i); else ticked.add(x.i); }
    render();
  }

  // A tap in the list: pressed and let go on the same thing without moving (a finger that scrolls the list ticks nothing).
  let press = null;
  const target = e => e.target.closest('.ai-item, .ai-all');
  $('ai-list').addEventListener('pointerdown', e => { const t = target(e); press = t ? { key: t.dataset.i || t.dataset.all, x: e.clientX, y: e.clientY } : null; });
  $('ai-list').addEventListener('pointercancel', () => { press = null; });
  $('ai-list').addEventListener('pointerup', e => {
    const t = target(e), p = press;
    press = null;
    if (!t || !p || p.key !== (t.dataset.i || t.dataset.all) || Math.hypot(e.clientX - p.x, e.clientY - p.y) > 12) return;
    if (t.dataset.all) toggleAll(t.dataset.all); else toggle(t);
  });
  $('ai-list').addEventListener('keydown', e => {
    const t = target(e);
    if (!t || (e.key !== 'Enter' && e.key !== ' ')) return;
    e.preventDefault();
    if (t.dataset.all) toggleAll(t.dataset.all); else toggle(t);
  });

  async function sendZip(file) {
    if (!file) return;
    if (file.size > MAX_ZIP_BYTES) { said = why('tooLarge'); render(); return; }
    said = tr('Sending {name}…', { name: file.name });
    render();
    let res;
    try {
      res = await fetch('/aog-import/zip?' + new URLSearchParams({ client: myClientId || '', name: file.name }), { method: 'POST', body: file });
    } catch (_) { said = tr('The file could not be sent: is the link to the app down?'); render(); return; }
    if (res.status === 403) said = tr('View only: another screen has control');
    else if (res.status === 409) said = tr('Turn AutoSteer off before importing.');
    else if (res.status === 413) said = why('tooLarge');
    else if (!res.ok) said = tr('This app does not import from AgOpenGPS.');
    else {
      const reply = await res.json().catch(() => null);
      said = reply && !reply.ok ? why(reply.why) : '';
    }
    render();
  }

  function look() {
    const folder = $('ai-folder').value.trim();
    if (!folder) { $('ai-folder').focus(); return; }
    said = '';
    send('aogimport.look|' + folder);
  }

  const on = (id, f) => $(id).addEventListener('click', e => { e.stopPropagation(); f(); });
  on('ai-look', look);
  $('ai-folder').addEventListener('keydown', e => { if (e.key === 'Enter') look(); });
  on('ai-zip', () => $('ai-file').click());
  $('ai-file').addEventListener('change', e => { const f = e.target.files[0]; e.target.value = ''; sendZip(f); });
  on('ai-other', () => { choosing = !choosing; said = ''; render(); });
  on('ai-run', () => { if (ticked.size) send('aogimport.run|' + listOf + ';' + [...ticked].sort((a, b) => a - b).join(',')); });
  on('ai-again', () => send('aogimport.open'));
  on('ai-hub', () => lnOpen('vehtoolhub', 'ln-vehicle', refreshHub));
  on('ai-fields', () => lnOpen('fieldsandjobs', 'ln-fieldops', renderFieldsAndJobs));

  LN_NAV_PANELS.push('aogimport');
  panel.addEventListener('pointerdown', e => e.stopPropagation());
  const openPanel = () => lnOpen('aogimport', 'ln-filemenu', () => {
    choosing = false;
    said = '';
    if (iHoldControl && stage() !== 'done') send('aogimport.open'); // the host looks for AgOpenGPS's folder on its computer, unless a list is there
    render();
  });
  $('fm-aogimport').addEventListener('pointerdown', e => { e.stopPropagation(); openPanel(); });
  $('fm-aogimport').addEventListener('click', e => { if (e.detail === 0) openPanel(); }); // Enter on the button

  // A first start beside AgOpenGPS (the host's `offer`): the panel opens by itself, once, on the screen in control, with
  // nothing else open, nothing being drawn or tapped on the map, no field open and the tractor standing. The host is asked
  // first: it looks again at whether there is still nothing of the operator's here, and then reads the folder.
  const AT_WORK = '.ln-panel.open, #dialoghost.open, #hostprompt.open, #wizard-overlay.open, .bn-flyout.open, #osk:not([hidden]), #ht-win:not([hidden]), '
    + '#exitbox:not([hidden]), .rf-panel:not([hidden]), #draw-toolbar.show, #maptap-hint.show';
  function free() {
    const t = lastTick;
    return !document.querySelector(AT_WORK) && !(scene && scene.hasField) && !(t && (Math.abs(t.speed || 0) * 3.6 > 2 || (t.op && t.op.autoSteer)));
  }
  function offer() {
    if (!state || !state.offer || !iHoldControl || connState !== 'connected' || !free()) return;
    asked = true;
    send('aogimport.offer');
  }

  return { set, render, offer, closing, ticked: () => [...ticked] };
})();
