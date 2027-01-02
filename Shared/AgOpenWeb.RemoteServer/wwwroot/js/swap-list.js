// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

// The right bar's two swap buttons, and the list of lines they open when held (fork only; an installer asked for it on a
// field with 4 to 8 headland lines, 30 Dec 2026). A press and release swaps to the next or previous line, as before; held
// HOLD_MS it opens the list instead: the lines ticked in Tracks, each On or Off. One Off is left out by the swap buttons
// and by Auto Track until the field is closed (SwapListService on the host): its tick in Tracks stays, so every line is On
// again the next time the field opens. The host keeps the choice and every screen shows it.
const SwapList = (() => {
  const HOLD_MS = 600;     // held this long, the list opens
  const SLIP_PX = 40;      // a finger may slip this far in a shaking cab; further, the press is let go
  const PENDING_MS = 3000; // a tap shows at once; the host's answer is shown once it agrees, or after this
  const panel = document.getElementById('swaplist');
  const rows = document.getElementById('sl-rows'), allOn = document.getElementById('sl-all');
  const buttons = { 'rn-cycle': 'track.cycle', 'rn-cycleback': 'track.cycleBack' };
  const pending = new Map(); // line's place in the list -> { name, on, at }
  let press = null;          // { id, x, y, timer } while a swap button is down
  let drawn = '';            // what the rows show now

  // The lines the swap buttons can take: ticked in Tracks (or in use), no recorded path or contour (Track.IsGuidanceTrack).
  function lines(list) {
    return (list || []).filter(t => (t.visible || t.active) && t.type !== 'Path' && t.type !== 'Contour');
  }
  function letGo() {
    if (press) clearTimeout(press.timer);
    press = null;
  }
  function down(e, id) {
    e.preventDefault();
    letGo();
    if (!iHoldControl) return;
    const b = e.currentTarget;
    if (b.setPointerCapture) try { b.setPointerCapture(e.pointerId); } catch { /* the pointer is gone already */ }
    press = { id, x: e.clientX, y: e.clientY, timer: setTimeout(held, HOLD_MS) };
  }
  function move(e) {
    if (press && Math.hypot(e.clientX - press.x, e.clientY - press.y) > SLIP_PX) letGo();
  }
  function up(id) {
    const swap = press && press.id === id;
    letGo();
    if (!swap || !iHoldControl) return;
    rnCycleAt = Date.now(); // renderRightNav shows the new line's name
    transport.send(buttons[id]);
  }
  function held() {
    press = null; // the release does nothing
    if (!iHoldControl || MoveLock.refuses('steer')) return;
    open();
  }
  function open() {
    pending.clear();
    drawn = '';
    panel.hidden = false;
    draw();
    rows.scrollTop = 0;
  }
  function close() { panel.hidden = true; }

  function isOn(t, i) {
    const p = pending.get(i);
    if (p && (p.name !== t.name || p.on === !t.leftOut || Date.now() - p.at > PENDING_MS)) pending.delete(i);
    return pending.has(i) ? p.on : !t.leftOut;
  }
  function send(arg) {
    if (!iHoldControl || connState !== 'connected') return false;
    transport.send('track.inSwap|' + arg);
    return true;
  }
  // Drawn again only when what it shows changed: the rows keep their place while the list is scrolled.
  function draw() {
    const list = lines(scene && scene.trackList).map(t => ({ index: t.index, name: t.name, inUse: t.active, on: t.active || isOn(t, t.index) }));
    const now = JSON.stringify(list);
    if (now === drawn) return;
    drawn = now;
    rows.replaceChildren(...list.map(t => {
      const row = document.createElement('div'), name = document.createElement('span');
      row.className = 'sl-row';
      name.className = 'sl-name';
      name.textContent = t.name;
      name.title = t.name;
      const b = document.createElement(t.inUse ? 'span' : 'button');
      b.className = t.inUse ? 'sl-inuse' : 'rc-tgl sl-tgl' + (t.on ? ' on' : '');
      b.textContent = t.inUse ? tr('In use') : t.on ? tr('On') : tr('Off');
      if (!t.inUse) {
        b.setAttribute('aria-label', t.name);
        b.setAttribute('aria-pressed', String(t.on));
        b.addEventListener('pointerdown', e => {
          e.preventDefault();
          if (!send(t.index + ',' + (t.on ? 0 : 1))) return;
          pending.set(t.index, { name: t.name, on: !t.on, at: Date.now() });
          draw();
        });
      }
      row.append(name, b);
      return row;
    }));
    allOn.disabled = list.every(t => t.on);
  }
  // From renderRightNav, every frame: the list goes with the buttons (one line left, contour, the field closed) and with
  // control of the machine.
  function frame(buttonsShown) {
    if (panel.hidden) return;
    if (!buttonsShown || !iHoldControl) { close(); return; }
    draw();
  }

  for (const id in buttons) {
    const b = document.getElementById(id);
    b.addEventListener('pointerdown', e => down(e, id));
    b.addEventListener('pointermove', move);
    b.addEventListener('pointerup', () => up(id));
    b.addEventListener('pointercancel', letGo);
    b.addEventListener('contextmenu', e => e.preventDefault()); // a finger held down is a right click to the browser
  }
  panel.addEventListener('pointerdown', e => e.stopPropagation()); // don't pan the map
  document.getElementById('sl-close').addEventListener('pointerdown', e => { e.preventDefault(); close(); });
  allOn.addEventListener('pointerdown', e => {
    e.preventDefault();
    if (allOn.disabled || !send('all')) return;
    for (const t of lines(scene && scene.trackList)) if (t.leftOut) pending.set(t.index, { name: t.name, on: true, at: Date.now() });
    draw();
  });
  // A press anywhere else closes it and does what it does; the swap buttons leave it open, to swap and see the line in use.
  addEventListener('pointerdown', e => {
    if (!panel.hidden && !panel.contains(e.target) && !(e.target.closest && e.target.closest('#rn-cycle, #rn-cycleback'))) close();
  }, true);
  addEventListener('keydown', e => { if (e.key === 'Escape' && !panel.hidden) close(); });
  return { HOLD_MS, SLIP_PX, lines, frame, close };
})();
