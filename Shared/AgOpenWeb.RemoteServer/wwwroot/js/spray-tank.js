// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// The sprayer's tank (fork only). The operator gives the tank's size once and taps Tank Full each time it is filled (or
// types the litres in it); the host takes off what the sprayer's module counts, or what the ground sprayed says when it
// counts nothing (SprayTankService), and sends what is left in the SprayTank frame. Here: its part of the sprayer's box
// over the bottom bar (syncSprayerBox in js/overlays.js), its panel, and on the map a red bar across the pass where the
// tank runs out and a blue ring where spraying stopped
// before the last fill. Nothing of it shows until a size is given.

// Where the tank runs out on the line followed: `metres` on from the tool along it, the way the tool faces. Null when the
// tool is not on the line (further than `offMost` from it), when the line ends first or when that place is outside
// `ring` (the field): the tank does this pass. Points are { e, n }.
function tankRunOut(line, tool, metres, ring, offMost) {
  if (!line || line.length < 2 || !(metres >= 0)) return null;
  let best = Infinity, at = 0, be = 0, bn = 0;
  for (let i = 0; i + 1 < line.length; i++) {
    const a = line[i], b = line[i + 1], dx = b.e - a.e, dy = b.n - a.n, l2 = dx * dx + dy * dy;
    if (!(l2 > 1e-12)) continue;
    const t = Math.max(0, Math.min(1, ((tool.e - a.e) * dx + (tool.n - a.n) * dy) / l2));
    const e = a.e + dx * t, n = a.n + dy * t, d = Math.hypot(tool.e - e, tool.n - n);
    if (d < best) { best = d; at = i; be = e; bn = n; }
  }
  if (!(best <= offMost)) return null;
  const s = line[at], u = line[at + 1];
  const ahead = (u.e - s.e) * Math.sin(tool.heading) + (u.n - s.n) * Math.cos(tool.heading) >= 0;
  let left = metres;
  for (let i = ahead ? at + 1 : at; i >= 0 && i < line.length; i += ahead ? 1 : -1) {
    const dx = line[i].e - be, dy = line[i].n - bn, len = Math.hypot(dx, dy);
    if (len < 1e-9) continue;
    if (left <= len) {
      const p = { e: be + dx * left / len, n: bn + dy * left / len, dE: dx / len, dN: dy / len };
      return ring && !insideRing(p.e, p.n, ring) ? null : p;
    }
    left -= len; be = line[i].e; bn = line[i].n;
  }
  return null;
}

// Whether Tool › Type shows Sprayer Tank… for the tool in use. Hidden only when its picture says it is an implement that
// does not spray (`row`, its row of IMPLEMENT_PICTURES: a work other than 'sprayed'): a manure spreader showed it
// (Renato, 26 Dec 2026). Shown for a sprayer, with no picture chosen (Sections only: nothing says what it is), with the
// pictures switched off (`drawingsOn`, Fork Extras › Map drawings: the operator can't choose one), and while the tool has
// a tank size (`sizeL`), so a size given by mistake can still be taken away. The sprayer's box over the bottom bar opens
// the panel too, whatever this says.
function tankRowShown(row, drawingsOn, sizeL) {
  return !drawingsOn || sizeL > 0 || !row || row.work === 'sprayed';
}

const SprayTank = (() => {
  const $ = id => document.getElementById(id);
  const bar = $('tankbar'), panel = $('spraytank'), toolRow = $('tc-tankrow');
  const num = x => typeof x === 'number' && isFinite(x);
  let view = null;     // the host's last answer
  let shown = '';      // the box's text, so it is written only when it changes
  const isOpen = () => panel.classList.contains('open');

  const widthM = () => Math.max(0, toolWidthM() - ((config && config.tool && config.tool.overlap) || 0));
  // The metres the tank still does with the whole boom on.
  const metresLeft = () => view && view.filled && num(view.leftHa) && widthM() > 0 ? view.leftHa * 10000 / widthM() : NaN;
  function runOut() {
    const m = metresLeft();
    if (!num(m) || !scene || !scene.guidanceLine || !tick || !tick.tool || (tick.op && tick.op.executing)) return null;
    return tankRunOut(extendAbLine(scene.guidanceLine), tick.tool, m, outerBoundary(), widthM());
  }
  function litres(v) { return (view.by === 'ground' ? '≈ ' : '') + Math.round(v) + ' L'; }

  // Tool › Type's row, from the Tool page's refresh and from each SprayTank frame (the tank's size comes only there).
  function syncToolRow() {
    const t = config && config.tool;
    if (!t) return;
    const row = IMPLEMENT_PICTURES.find(q => q.id === (t.picture | 0));
    const hide = !tankRowShown(row, extraOn(FX.MAP_DRAWINGS), view ? view.sizeL : 0);
    if (toolRow.hidden !== hide) toolRow.hidden = hide;
  }

  // Its part of the box: with a field open and a tank followed.
  function render() {
    syncToolRow();
    const on = !!(view && view.sizeL > 0 && scene && scene.hasField);
    bar.classList.toggle('open', on);
    syncSprayerBox();
    if (on) {
      let text;
      if (!view.filled) text = tr('Tank: tap here when it is filled');
      else {
        text = tr('Tank {l}', { l: litres(view.leftL) });
        if (num(view.leftHa)) text += ' · ' + fmtArea(view.leftHa * 10000);
        const out = view.leftL > 0 ? runOut() : null;
        if (out) text += ' · ' + tr('runs out in {m}', { m: fmtUnit(Math.round(metresLeft() / 10) * 10, 'm', 0) });
      }
      const share = view.filled ? Math.max(0, Math.min(1, view.leftL / view.sizeL)) : 0;
      if (text !== shown) { shown = text; $('tk-text').textContent = text; }
      $('tk-fill').style.width = (share * 100).toFixed(0) + '%';
      bar.classList.toggle('low', view.filled && share <= 0.1);
    }
    if (isOpen()) renderPanel();
  }
  function renderPanel() {
    if (!view) return;
    const has = view.sizeL > 0;
    $('tkp-left').textContent = !has ? tr('Give the tank its size below')
      : view.filled ? tr('{l} left of {s} L', { l: litres(view.leftL), s: Math.round(view.sizeL) }) : tr('Not filled yet');
    const how = [];
    if (has && view.filled) {
      how.push(view.by === 'module' ? tr("Counted by the sprayer's module")
        : view.by === 'ground' ? tr("An estimate: the ground sprayed, as the sprayer's module does not count the litres")
        : tr("Not counted: no litres from the sprayer's module and no planned L/ha"));
      if (num(view.leftHa)) how.push(tr('enough for {a} at {r} L/ha', { a: fmtArea(view.leftHa * 10000), r: view.rateLha }));
    }
    const sp = statusBar && statusBar.sprayer;
    if (sp) how.push(tr('{l} L sprayed', { l: sp.totalLitres.toFixed(0) }) + ' (' + tr("the module's count") + ')');
    $('tkp-how').textContent = how.join(' · ');
    $('tkp-full').textContent = has ? tr('Tank Full ({s} L)', { s: Math.round(view.sizeL) }) : tr('Tank Full');
    $('tkp-full').disabled = $('tkp-set').disabled = !has;
    $('tkp-stop').hidden = !view.stopped;
  }
  function fillSettings() {
    if (!view) return;
    $('tkp-size').value = view.sizeL || '';
    $('tkp-unusable').value = view.unusableL || '';
    $('tkp-planned').value = view.plannedLha || '';
    for (const id of ['tkp-size', 'tkp-unusable', 'tkp-planned', 'tkp-now']) $(id).classList.remove('trt-bad');
    $('tkp-now').value = '';
  }
  // A number typed in a box, its frame red when it is none; `empty` for an empty box.
  function typed(id, empty) {
    const v = treatmentNumber($(id).value), n = v === null ? empty : v;
    $(id).classList.toggle('trt-bad', !num(n));
    return n;
  }
  function open() { lnOpen('spraytank', null, () => { fillSettings(); renderPanel(); }); }

  LN_NAV_PANELS.push('spraytank');
  panel.addEventListener('pointerdown', e => e.stopPropagation());
  bar.addEventListener('pointerdown', e => { e.stopPropagation(); if (isOpen()) lnCloseAll(); else open(); });
  $('tc-tank').addEventListener('pointerdown', e => { e.stopPropagation(); open(); });
  $('tkp-full').addEventListener('pointerdown', e => {
    e.stopPropagation();
    if (!view || !(view.sizeL > 0)) return;
    const full = () => transport.send('tank.fill|');
    // A tap by mistake in the middle of a tank would lose its count: asked first while there is plenty left.
    if (view.filled && view.leftL > view.sizeL * 0.3) showConfirm(tr('Tank full?'), tr('By the count there are still {l} in it.', { l: litres(view.leftL) }), full);
    else full();
  });
  $('tkp-set').addEventListener('pointerdown', e => {
    e.stopPropagation();
    const n = typed('tkp-now', NaN);
    if (!num(n)) return;
    transport.send('tank.fill|' + n);
    $('tkp-now').value = '';
  });
  $('tkp-unmark').addEventListener('pointerdown', e => { e.stopPropagation(); transport.send('tank.forgetStop'); });
  $('tkp-save').addEventListener('pointerdown', e => {
    e.stopPropagation();
    const v = ['tkp-size', 'tkp-unusable', 'tkp-planned'].map(id => typed(id, 0));
    if (v.every(num)) transport.send('tank.setup|' + v.join(','));
  });

  return {
    set(v) { view = v; render(); },
    syncToolRow,
    filled: () => !!(view && view.sizeL > 0 && view.filled && scene && scene.hasField), // what is left stands in the box
    render,
    // On the map: the bar across the pass, as wide as the implement, and the ring.
    draw(canvas) {
      if (!view || !view.filled || !(view.sizeL > 0)) return;
      const out = runOut(), half = widthM() / 2;
      if (out) strokePtsSk(canvas, [{ e: out.e - out.dN * half, n: out.n + out.dE * half }, { e: out.e + out.dN * half, n: out.n - out.dE * half }],
        false, [SKP.tankEdge, SKP.tankOut]);
      if (view.stopped) {
        const ring = [], r = 1.5;
        for (let i = 0; i < 24; i++) ring.push({ e: view.stopped[0] + r * Math.cos(i * Math.PI / 12), n: view.stopped[1] + r * Math.sin(i * Math.PI / 12) });
        strokePtsSk(canvas, ring, true, [SKP.tankEdge, SKP.tankStop]);
      }
    },
  };
})();
