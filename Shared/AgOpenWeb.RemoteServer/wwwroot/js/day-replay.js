// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// Replay a Day (File / Application Menu › Replay a Day; fork only): a day recorded on this computer played over again, on
// a screen of its own: the plan from above at the left, and at the right what was measured, the distance off the line, the
// roll, each pass's results and what the screen said, with a time bar under them. The host reads the records
// (DayReplayService, /replay/...); the page only draws them. It changes nothing: no command is sent.
// The map is not drawn while it is open (frame.js). On the screen in control it does not open, and closes by itself, with
// AutoSteer on or the tractor moving: that screen is the one the tractor is driven by.
//
// Everything that takes no page is in `calc`, which the tests run in node.
const DayReplay = (() => {
  // The bits of a row's flags (DayReplayService).
  const STEER = 1, TURN = 2, WORK_KNOWN = 4, WORK = 8;
  const SPEEDS = [1, 2, 5, 10, 30];
  const CHUNK = 64;            // rows in one piece of a track on the plan
  const GAP_MS = 2000;         // a longer wait between two rows: nothing drawn across it
  const TOLD_MS = 6000;        // how long a line the screen said stays on the plan
  const MOVING_KMH = 2;        // the screen in control: faster is driving
  const WINDOW_MARGIN_MS = 5000;
  const LONG_MS = 600000;      // a chart longer than this shows each pass only as it is counted

  // ---- worked out without the page ----
  const calc = {
    // The last row at or before `ms` (0 before the first).
    rowAt(t, ms) {
      let lo = 0, hi = t.length - 1;
      while (lo < hi) { const mid = (lo + hi + 1) >> 1; if (t[mid] <= ms) lo = mid; else hi = mid - 1; }
      return lo;
    },
    // A column's value between two rows (null when it was not recorded).
    between(col, i, f) {
      const a = col[i], b = i + 1 < col.length ? col[i + 1] : null;
      return a == null ? null : b == null || f <= 0 ? a : a + (b - a) * f;
    },
    // A heading (0.1 deg) between two rows, the short way round.
    headingBetween(col, i, f) {
      const a = col[i], b = i + 1 < col.length ? col[i + 1] : null;
      if (a == null) return null;
      if (b == null || f <= 0) return a;
      const d = ((b - a) % 3600 + 5400) % 3600 - 1800;
      return (a + d * f + 3600) % 3600;
    },
    // 0 = 1R, -1 = 1L, as the map's pass label.
    passName: p => p == null ? '' : p >= 0 ? (p + 1) + 'R' : (-p) + 'L',
    // The pass the cursor is on, else the next one, else the last (-1 with none). Seconds from the start.
    passNear(passes, s) {
      for (let i = 0; i < passes.length; i++) if (s < passes[i].to) return i;
      return passes.length - 1;
    },
    // A round step that gives about `want` parts of `span`.
    niceStep(span, want) {
      const raw = span / want, p = Math.pow(10, Math.floor(Math.log10(raw))), m = raw / p;
      return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10) * p;
    },
    // The scale of the distance off the line, in cm (or inches), the same either side: 98 % of the values fit in it, the
    // rest is cut at its edge.
    offScale(values) {
      const v = values.map(Math.abs).sort((a, b) => a - b);
      const most = v.length ? v[Math.min(v.length - 1, Math.floor(v.length * 0.98))] : 0;
      return [5, 10, 15, 20, 30, 50, 100].find(x => most <= x) || 200;
    },
    // Whole steps round the lowest and the highest value, 0 always in it.
    rollScale(lo, hi) {
      const step = calc.niceStep(Math.max(2, hi - lo), 4);
      return { step, lo: Math.min(0, Math.floor(lo / step) * step), hi: Math.max(step, Math.ceil(hi / step) * step) };
    },
    // The step of a time axis: labels at least `px` apart.
    timeStep(spanS, width, px) {
      const steps = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200];
      return steps.find(s => s / spanS * width >= px) || 14400;
    },
    // Seconds of the day as a clock. A piece past midnight goes on from 0:00.
    clock(s, seconds) {
      const n = ((Math.floor(s + 1e-6) % 86400) + 86400) % 86400, two = x => String(x).padStart(2, '0');
      const hm = Math.floor(n / 3600) + ':' + two(Math.floor(n / 60) % 60);
      return seconds ? hm + ':' + two(n % 60) : hm;
    },
    // What the charts show: `mode` 'pass' (the pass the cursor is on or goes to), '5' (minutes, a page at a time: it moves
    // on only as the cursor gets to its edge) or 'all'. `last` is the window shown until now. Milliseconds from the start.
    windowOf(mode, at, end, passes, last) {
      if (mode === 'pass' && passes.length) {
        const p = passes[calc.passNear(passes, at / 1000)];
        const from = Math.max(0, p.from * 1000 - WINDOW_MARGIN_MS), to = Math.min(end, p.to * 1000 + WINDOW_MARGIN_MS);
        if (at >= from && at <= to) return [from, to];
        return [Math.max(0, Math.min(from, at)), Math.min(end, Math.max(to, at))];
      }
      if (mode === '5' && end > 300000) {
        const span = 300000;
        if (last && last[1] - last[0] === span && at >= last[0] && at <= last[1]) return last;
        const from = Math.max(0, Math.min(end - span, at - span * 0.1));
        return [from, from + span];
      }
      return [0, end];
    },
    // The line a chart draws: for each pixel across, what the column did in it. A list of pieces, each a flat list x, y.
    // `value(i)` is null where there is nothing to draw (no line, a U-turn).
    trace(t, value, from, to, x) {
      const out = []; let piece = null, px = -1, lo, hi, first, last, lastT = 0;
      const flush = () => {
        if (!piece || px < 0) return;
        piece.push(px, first);
        if (lo !== first && lo !== last) piece.push(px, lo);
        if (hi !== first && hi !== last) piece.push(px, hi);
        if (last !== first) piece.push(px, last);
        px = -1;
      };
      for (let i = Math.max(0, calc.rowAt(t, from)); i < t.length && t[i] <= to; i++) {
        const v = value(i);
        if (v == null || t[i] < from || (piece && t[i] - lastT > GAP_MS)) {
          flush();
          if (piece && piece.length) out.push(piece);
          piece = null;
          if (v == null || t[i] < from) continue;
        }
        lastT = t[i];
        if (!piece) piece = [];
        const c = Math.round(x(t[i]));
        if (c !== px) { flush(); px = c; lo = hi = first = last = v; } else { last = v; if (v < lo) lo = v; if (v > hi) hi = v; }
      }
      flush();
      if (piece && piece.length) out.push(piece);
      return out;
    },
    // Stretches of rows with a flag set, [from, to] in ms.
    stretches(t, on) {
      const out = []; let from = -1;
      for (let i = 0; i < t.length; i++) {
        const is = on(i) && !(from >= 0 && t[i] - t[i - 1] > GAP_MS);
        if (is && from < 0) from = t[i];
        else if (!is && from >= 0) { out.push([from, t[i - 1]]); from = on(i) ? t[i] : -1; }
      }
      if (from >= 0) out.push([from, t[t.length - 1]]);
      return out;
    },
  };

  const $ = id => document.getElementById(id);
  let open = false;
  let days = null, day = null, run = null, wanted = 0;  // wanted: the last thing asked for; an older answer is let go
  let at = 0, end = 0, playing = false, speed = 1, lastNow = 0;
  let mode = 'pass', win = [0, 1], dirty = true, look = '';
  let follow = true, scale = 14, centre = [0, 0];        // the plan: pixels a metre, its middle
  let plan = null, bars = null, shownPass = -2, told = -1;
  const layers = {};                                    // what a canvas shows that does not move with the cursor

  // ---- opening and closing ----
  // Why the screen in control can't have it over the map now ('' when it can). A screen that only looks always can.
  function whyNot() {
    if (!iHoldControl || !lastTick) return '';
    if (tick && tick.op && tick.op.autoSteer) return tr('AutoSteer is on.');
    if (lastTick.speed * 3.6 > MOVING_KMH && !(statusBar && statusBar.simEnabled)) return tr('The tractor is moving.');
    return '';
  }
  function show() {
    const why = whyNot();
    if (why) { showToast(tr('A day can be replayed with the tractor stopped and AutoSteer off.') + ' ' + why); return; }
    open = true; run = null; day = null; days = null; playing = false; dirty = true;
    $('dayreplay').classList.add('open');
    showList();
    ask('days', d => {
      days = d.days; renderDays();
      if (days.length) pickDay(days[0].day); else message(noDays());
    });
  }
  function close() { open = false; playing = false; run = null; day = null; plan = null; wanted++; $('dayreplay').classList.remove('open'); }
  const noDays = () => tr('No recorded days on this computer yet.') + ' ' +
    tr("A day is recorded while Network IO › Implement GPS is on, or with Fork Extras › Whole day's logs kept on.");

  function ask(path, got) {
    const n = ++wanted;
    message(tr('Reading…'));
    fetch('/replay/' + path, { cache: 'no-store' }).then(r => {
      if (r.status === 409) throw new Error(tr('A day can be replayed with the tractor stopped and AutoSteer off.') + ' ' + tr('AutoSteer is on.'));
      if (!r.ok) throw new Error(tr('That recording can no longer be read.'));
      return r.json();
    }).then(d => { if (n === wanted && open) { message(''); got(d); } })
      .catch(e => { if (n === wanted && open) message(e instanceof TypeError ? tr('No answer from AgOpenWeb.') : e.message); });
  }
  function message(text) { $('dr-msg').textContent = text; $('dr-msg').hidden = !text; }

  // ---- the list ----
  const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
  const press = (e, f) => e.addEventListener('click', ev => { ev.stopPropagation(); f(); });
  function dayName(d, long) {
    const [y, m, n] = d.split('-').map(Number);
    return new Date(y, m - 1, n).toLocaleDateString(undefined, long ? { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }
      : { day: 'numeric', month: 'short', year: 'numeric' });
  }
  function showList() {
    run = null; playing = false;
    $('dr-list').hidden = false; $('dr-show').hidden = true;
    renderDays(); renderRuns();
  }
  function renderDays() {
    $('dr-cols').hidden = !days || !days.length;
    $('dr-days').replaceChildren(...(days || []).map(d => {
      const b = el('button', 'dr-row' + (day && day.day === d.day ? ' on' : ''));
      b.append(el('b', '', dayName(d.day)), el('span', 'dr-sub', d.gps && d.implement ? tr("Whole day's logs, implement GPS")
        : d.gps ? tr("Whole day's logs") : tr('Implement GPS')));
      press(b, () => pickDay(d.day));
      return b;
    }));
  }
  function pickDay(d) { ask('day/' + d, x => { day = x; renderDays(); renderRuns(); }); }
  const fieldName = r => !r.field ? '' : r.fieldMayBeCopy ? tr('{name} (or a copy of it)', { name: r.field }) : r.field;
  function lengthText(m) { return m >= 1000 ? fmtUnit(m / 1000, 'km', 1) : fmtUnit(m, 'm', 0); }
  function renderRuns() {
    $('dr-runshead').textContent = day ? dayName(day.day, true) : '';
    if (!day) { $('dr-runs').replaceChildren(); return; }
    if (!day.runs.length) { $('dr-runs').replaceChildren(el('div', 'dr-note', tr('Nothing driven that day.'))); return; }
    $('dr-runs').replaceChildren(...day.runs.map(r => {
      const b = el('button', 'dr-row');
      const top = el('span', 'dr-line');
      top.append(el('b', '', calc.clock(r.start) + ' – ' + calc.clock(r.end)), el('span', '', fieldName(r)));
      const bits = [lengthText(r.metres), tr('AutoSteer on {n} % of the way', { n: r.metres > 0 ? Math.round(100 * r.steered / r.metres) : 0 })];
      if (r.implement) bits.push(tr('with the implement’s GPS'));
      if (r.simulator) bits.push(tr('Simulator'));
      b.append(top, el('span', 'dr-sub', bits.join(' · ')));
      press(b, () => ask('run/' + day.day + '/' + r.id, startRun));
      return b;
    }));
  }

  // ---- one piece ----
  function startRun(r) {
    run = r; at = 0; end = r.t.length ? r.t[r.t.length - 1] : 0; playing = false; told = -2; shownPass = -2;
    followTractor(true); scale = 14; win = [0, end]; dirty = true;
    $('dr-list').hidden = true; $('dr-show').hidden = false;
    buildPlan(); clearLayers();
    // One scale for the whole piece, so two passes can be compared at a glance: the passes' as they are counted (on the
    // way onto a line the implement is metres off it), or with none everything driven with AutoSteer on.
    const straight = [], counted = new Uint8Array(r.t.length), count = (i, to) => {
      for (; i < r.t.length && r.t[i] <= to; i++) { const v = offOf(i); if (v != null && r.flags[i] & STEER) { straight.push(v / 10); counted[i] = 1; } }
    };
    for (const p of r.passes) count(calc.rowAt(r.t, p.counted * 1000), p.to * 1000);
    if (!straight.length) count(0, end);
    let lo = 0, hi = 0;
    for (const col of [r.roll, r.iroll]) if (col) for (const v of col) if (v != null) { if (v < lo) lo = v; if (v > hi) hi = v; }
    bars = {
      off: straight, counted, rollLo: lo / 100, rollHi: hi / 100,
      turns: calc.stretches(r.t, i => (r.flags[i] & TURN) !== 0), steered: calc.stretches(r.t, i => (r.flags[i] & STEER) !== 0),
    };
    texts();
    const first = r.passes[0];
    if (first) seek(first.from * 1000);
    $('dr-body').scrollTop = 0;
  }
  // The distance the first chart shows (mm): the implement's off its line, else the tractor's. None in a U-turn.
  const offOf = i => run.flags[i] & TURN ? null : (run.implement ? run.ioff : run.off)[i];
  const who = () => run.implement ? tr('Implement') : tr('Tractor');

  // Everything written once for a piece (and again with another language or unit).
  function texts() {
    if (!run) { renderDays(); renderRuns(); return; }
    $('dr-name').textContent = [fieldName(run), dayName(run.day), run.simulator ? tr('Simulator') : ''].filter(Boolean).join(' · ');
    const off = run.implement ? tr('Implement off its line') : tr('Tractor off its line');
    $('dr-h1').textContent = off;
    const cards = run.implement ? [['implement', off], ['tractor', tr('Tractor roll')], ['implement', tr('Implement roll')]]
      : [['tractor', off], ['tractor', tr('Tractor roll')], ['', tr('Speed')]];
    $('dr-cards').replaceChildren(...cards.map(([colour, name], i) => {
      const c = el('div', 'dr-card dr-num'), h = el('div', 'dr-cardhead');
      if (colour) h.append(el('i', 'dr-dash ' + colour));
      h.append(el('span', '', name));
      const v = el('div', 'dr-val'); v.id = 'dr-v' + i;
      c.append(h, v); return c;
    }));
    $('dr-legend').replaceChildren(...(run.implement ? [['tractor', tr('Tractor')], ['implement', tr('Implement')]] : []).map(([colour, name]) => {
      const s = el('span', ''); s.append(el('i', 'dr-dash ' + colour), el('span', '', name)); return s;
    }));
    const heads = [tr('Pass'), tr('Time'), tr('Average off line'), tr('Furthest off line'), isMetric() ? tr('Within 5 cm') : tr('Within 2 in'), tr('Tractor roll')];
    if (run.implement) heads.push(tr('Implement roll'));
    const row = el('tr'); heads.forEach(h => row.append(el('th', '', h))); $('dr-th').replaceChildren(row);
    $('dr-h3').textContent = who();
    const deg = v => v == null ? '—' : signed(v, 1) + '°';
    $('dr-tb').replaceChildren(...run.passes.map(p => {
      const i = run.implement, mean = i ? p.imean : p.mean, far = i ? p.ifurthest : p.furthest, near = i ? p.iwithin5 : p.within5;
      const cells = [calc.passName(p.pass) + (p.lifted ? ' · ' + tr('lifted') : ''), calc.clock(run.start + p.from, true),
        mean == null ? '—' : cm(mean, 1, true), far == null ? '—' : cm(far, 0, true), near == null ? '—' : Math.round(near * 100) + ' %', deg(p.roll)];
      if (i) cells.push(deg(p.iroll));
      const r = el('tr'); cells.forEach(c => r.append(el('td', '', c)));
      press(r, () => { seek(p.from * 1000); });
      return r;
    }));
    $('dr-foot').textContent = (run.passes.length
      ? tr('Counted with AutoSteer on, from {d} after the start of each pass: until then the implement is still coming in behind the tractor. Tap a row to go to it.', { d: fmtUnit(25, 'm', 0) })
      : tr('No pass was driven far enough with AutoSteer on to be counted.'))
      + (run.implement ? ' ' + tr('The plan shows the implement as wide as the tool in use now.') : '');
    $('dr-toldcard').hidden = !run.told.length;
    $('dr-tolds').replaceChildren(...run.told.map(([ms, text]) => {
      const b = el('button', 'dr-row dr-one'); b.append(el('span', 'dr-sub', calc.clock(run.start + ms / 1000, true)), el('span', '', text));
      press(b, () => seek(ms - 3000));
      return b;
    }));
    renderPlaying(); renderWindow();
    shownPass = -2;
  }

  // A signed number with a real minus; metres as cm (or inches).
  const signed = (v, dec) => { const s = Math.abs(v).toFixed(dec); return (Number(s) === 0 ? '' : v < 0 ? '−' : '+') + s; };
  const cm = (m, dec, unit) => signed(toDisplayUnit(m * 100, 'cm'), dec) + (unit ? ' ' + unitLabel('cm') : '');

  function seek(ms) { at = Math.max(0, Math.min(end, ms)); dirty = true; }
  function setPlaying(on) { if (on && at >= end) seek(0); playing = on; renderPlaying(); }
  function renderPlaying() {
    $('dr-pp').textContent = playing ? '❚❚' : '▶';
    $('dr-pp').setAttribute('aria-label', playing ? tr('Pause') : tr('Play'));
    [...$('dr-spd').children].forEach((b, i) => b.classList.toggle('on', SPEEDS[i] === speed));
  }
  function renderWindow() { [...$('dr-win').children].forEach(b => b.classList.toggle('on', b.dataset.w === mode)); dirty = true; }

  // ---- drawing ----
  function clearLayers() { for (const k of Object.keys(layers)) delete layers[k]; }
  // A canvas ready to draw on in the page's own pixels, whatever the UI size and the screen's: { c, w, h, k }.
  function size(cv) {
    const w = cv.clientWidth, h = cv.clientHeight;
    if (!w || !h) return null;
    const zoom = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--ui-zoom')) || 1;
    const k = (window.devicePixelRatio || 1) * zoom, pw = Math.round(w * k), ph = Math.round(h * k);
    if (cv.width !== pw || cv.height !== ph) { cv.width = pw; cv.height = ph; }
    const c = cv.getContext('2d'); c.setTransform(k, 0, 0, k, 0, 0); c.clearRect(0, 0, w, h);
    return { c, w, h, k };
  }
  // A drawing kept until what it was made from (`key`) changes.
  function layer(name, key, s, draw) {
    const l = layers[name];
    const full = key + '|' + s.w + '|' + s.h + '|' + s.k;
    if (l && l.key === full) return l.cv;
    const cv = l ? l.cv : document.createElement('canvas');
    cv.width = Math.round(s.w * s.k); cv.height = Math.round(s.h * s.k);
    const c = cv.getContext('2d'); c.setTransform(s.k, 0, 0, s.k, 0, 0);
    draw(c); layers[name] = { cv, key: full };
    return cv;
  }
  let ink = null;
  function inks() {
    const css = getComputedStyle($('dayreplay')), v = n => css.getPropertyValue(n).trim();
    ink = { text: v('--text'), soft: v('--text-muted'), grid: v('--border'), tractor: v('--dr-tractor'), implement: v('--dr-implement'),
      ground: v('--dr-ground'), worked: v('--dr-worked'), turn: v('--dr-turn'), steer: v('--dr-steer'), panel: v('--panel') };
  }
  const FONT = '500 11px system-ui, sans-serif', BOLD = '700 11px system-ui, sans-serif';

  // ---- the plan ----
  function buildPlan() {
    const r = run, rows = r.t.length; plan = { chunks: [], rings: [] };
    for (const ring of r.boundary || []) {
      const p = new Path2D();
      for (let i = 0; i + 1 < ring.length; i += 2) (i ? p.lineTo : p.moveTo).call(p, ring[i] / 100, ring[i + 1] / 100);
      p.closePath(); plan.rings.push(p);
    }
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (let a = 0; a < rows; a += CHUNK) {
      const b = Math.min(rows - 1, a + CHUNK), c = { a, b, x0: Infinity, y0: Infinity, x1: -Infinity, y1: -Infinity };
      c.tractor = track(r.e, r.n, a, b, c);
      if (r.implement) { c.implement = track(r.ie, r.in, a, b, c); c.worked = track(r.ie, r.in, a, b, c, inWork); }
      plan.chunks.push(c);
      x0 = Math.min(x0, c.x0); y0 = Math.min(y0, c.y0); x1 = Math.max(x1, c.x1); y1 = Math.max(y1, c.y1);
    }
    plan.box = [x0, y0, x1, y1];
  }
  const inWork = i => (run.flags[i] & (WORK_KNOWN | WORK)) === (WORK_KNOWN | WORK);
  function track(es, ns, a, b, box, only) {
    const p = new Path2D(); let pen = false;
    for (let i = a; i <= b; i++) {
      if (es[i] == null || ns[i] == null || (only && !only(i)) || (pen && run.t[i] - run.t[i - 1] > GAP_MS)) { pen = false; if (es[i] == null || (only && !only(i))) continue; }
      const x = es[i] / 100, y = ns[i] / 100;
      if (pen) p.lineTo(x, y); else p.moveTo(x, y);
      pen = true;
      if (x < box.x0) box.x0 = x; if (x > box.x1) box.x1 = x; if (y < box.y0) box.y0 = y; if (y > box.y1) box.y1 = y;
    }
    return p;
  }
  function drawPlan(now) {
    const s = size($('dr-plan')); if (!s) return;
    const { c, w, h } = s;
    let k = scale, [cx, cy] = centre;
    if (!follow) {
      const [x0, y0, x1, y1] = plan.box;
      k = Math.min((w - 40) / Math.max(20, x1 - x0), (h - 150) / Math.max(20, y1 - y0)); cx = (x0 + x1) / 2; cy = (y0 + y1) / 2;
    } else if (now.e != null) { cx = now.e / 100; cy = now.n / 100; }
    centre = [cx, cy];
    c.fillStyle = ink.ground; c.fillRect(0, 0, w, h);
    c.save();
    c.translate(w / 2, h * 0.52); c.scale(k, -k); c.translate(-cx, -cy);
    c.lineJoin = 'round';
    const rx = w / 2 / k + 15, ry = h * 0.52 / k + 15;
    const seen = plan.chunks.filter(p => p.x1 > cx - rx && p.x0 < cx + rx && p.y1 > cy - ry && p.y0 < cy + ry);
    const here = {}; // the piece of each track up to the cursor
    const part = plan.chunks[Math.min(plan.chunks.length - 1, Math.floor(now.i / CHUNK))], box = { x0: 0, y0: 0, x1: 0, y1: 0 };
    here.tractor = track(run.e, run.n, part.a, now.i, box);
    if (run.implement) { here.implement = track(run.ie, run.in, part.a, now.i, box); here.worked = track(run.ie, run.in, part.a, now.i, box, inWork); }
    const done = (name, width, colour) => {
      c.lineWidth = width; c.strokeStyle = colour;
      for (const p of seen) if (p.b <= part.a) c.stroke(p[name]);
      c.stroke(here[name]);
    };
    if (run.implement) done('worked', toolWidthM() || 3, ink.worked);
    c.strokeStyle = ink.soft; c.lineWidth = 2 / k;
    for (const p of plan.rings) c.stroke(p);
    c.globalAlpha = 0.3;
    for (const [name, colour] of [['tractor', ink.tractor], ['implement', ink.implement]]) {
      c.strokeStyle = colour; c.lineWidth = 1.5 / k;
      for (const p of seen) if (p[name] && p.b > part.a) c.stroke(p[name]);
    }
    c.globalAlpha = 1;
    done('tractor', 2 / k, ink.tractor);
    if (run.implement) done('implement', 2 / k, ink.implement);
    drawMachine(c, k, now);
    c.restore();
    // How far a piece of the plan is on the ground.
    const each = toDisplayUnit(1, 'm'), step = calc.niceStep(80 / k * each, 1.2), len = step / each * k;
    c.strokeStyle = ink.text; c.lineWidth = 2; c.beginPath(); c.moveTo(14, h - 20); c.lineTo(14, h - 14); c.lineTo(14 + len, h - 14); c.lineTo(14 + len, h - 20); c.stroke();
    c.fillStyle = ink.text; c.font = BOLD; c.textAlign = 'left'; c.textBaseline = 'bottom'; c.fillText(step + ' ' + unitLabel('m'), 18, h - 18);
  }
  // The implement: where its own GPS had it, as wide as the tool in use now. The tractor: its picture at its size, or a
  // dot when that is too small to see.
  function drawMachine(c, k, now) {
    const v = (config && config.vehicle) || {}, wb = v.wheelbase > 0 ? v.wheelbase : 2.7, tw = v.trackWidth > 0 ? v.trackWidth : 1.8;
    if (now.ie != null) {
      const a = (now.iheading == null ? now.heading : now.iheading) / 10 * Math.PI / 180, x = now.ie / 100, y = now.in / 100, half = (toolWidthM() || 3) / 2;
      c.strokeStyle = ink.implement;
      if (now.e != null) { c.lineWidth = Math.max(0.12, 1.5 / k); c.beginPath(); c.moveTo(x, y); c.lineTo(now.e / 100, now.n / 100); c.stroke(); }
      c.lineWidth = Math.max(0.5, 4 / k);
      c.beginPath(); c.moveTo(x - Math.cos(a) * half, y + Math.sin(a) * half); c.lineTo(x + Math.cos(a) * half, y - Math.sin(a) * half); c.stroke();
    }
    if (now.e == null) return;
    c.save(); c.translate(now.e / 100, now.n / 100); c.rotate(-(now.heading || 0) / 10 * Math.PI / 180);
    if (wb * k < 16) {
      c.beginPath(); c.arc(0, 0, 7 / k, 0, 7); c.fillStyle = ink.tractor; c.fill(); c.lineWidth = 2 / k; c.strokeStyle = '#ffffff'; c.stroke();
    } else if ((v.type || 0) === 0 && tractorImg.complete && tractorImg.naturalWidth) {
      const hh = wb / (SPR_FRONT - SPR_REAR), ww = tw / (2 * SPR_HALFX);
      c.scale(1, -1); c.drawImage(tractorImg, -ww / 2, -(1 - SPR_REAR) * hh, ww, hh);
    } else {
      c.beginPath(); c.moveTo(0, wb + 1); c.lineTo(tw / 2, -0.8); c.lineTo(-tw / 2, -0.8); c.closePath(); c.fillStyle = ink.tractor; c.fill();
    }
    c.restore();
  }

  // ---- the charts ----
  const LEFT = 58, RIGHT = 10, TOP = 18, FOOT = 18;
  // series: [{ colour, value(i) }], scale { lo, hi, step, text(v) }; means: the dashed average of each pass, in the axis's unit.
  function drawChart(id, series, sc, means) {
    const s = size($(id)); if (!s) return;
    const { c, w, h } = s, [t0, t1] = win, x = ms => LEFT + (ms - t0) / Math.max(1, t1 - t0) * (w - LEFT - RIGHT);
    const y = v => TOP + (sc.hi - v) / (sc.hi - sc.lo) * (h - TOP - FOOT);
    const key = [look, t0, t1, sc.lo, sc.hi].join('|');
    c.drawImage(layer(id + 'g', key, s, g => grid(g, w, h, x, y, sc, means)), 0, 0, w, h);
    const lines = layer(id + 's', key, s, g => {
      // Further off than the scale goes, the line leaves the chart.
      g.beginPath(); g.rect(0, TOP - 1, w, h - TOP - FOOT + 2); g.clip();
      g.lineWidth = 2; g.lineJoin = 'round'; g.lineCap = 'round';
      for (const q of series) {
        g.strokeStyle = q.colour; g.beginPath();
        for (const p of calc.trace(run.t, q.value, t0, t1, x)) {
          if (p.length === 2) { g.moveTo(p[0], y(p[1])); g.lineTo(p[0] + 0.01, y(p[1])); }
          for (let i = 0; i < p.length; i += 2) if (i) g.lineTo(p[i], y(p[i + 1])); else g.moveTo(p[0], y(p[1]));
        }
        g.stroke();
      }
    });
    // What is still to come is pale.
    const cur = x(at);
    c.globalAlpha = 0.28; c.drawImage(lines, 0, 0, w, h); c.globalAlpha = 1;
    c.save(); c.beginPath(); c.rect(0, 0, cur, h); c.clip(); c.drawImage(lines, 0, 0, w, h); c.restore();
    c.strokeStyle = ink.text; c.lineWidth = 1; c.beginPath(); c.moveTo(cur, TOP); c.lineTo(cur, h - FOOT); c.stroke();
    const i = calc.rowAt(run.t, at);
    for (const q of series) {
      const v = q.value(i); if (v == null || v < sc.lo || v > sc.hi) continue;
      c.beginPath(); c.arc(cur, y(v), 5, 0, 7); c.fillStyle = q.colour; c.fill(); c.lineWidth = 2; c.strokeStyle = ink.panel; c.stroke();
    }
  }
  function grid(g, w, h, x, y, sc, means) {
    const bottom = h - FOOT, [t0, t1] = win;
    g.font = FONT; g.textBaseline = 'middle';
    // U-turns.
    for (const [a, b] of bars.turns) {
      if (b < t0 || a > t1) continue;
      const xa = Math.max(LEFT, x(a)), xb = Math.min(w - RIGHT, x(b));
      g.fillStyle = ink.turn; g.fillRect(xa, TOP, Math.max(1, xb - xa), bottom - TOP);
      if (means && xb - xa > 46) { g.fillStyle = ink.soft; g.textAlign = 'center'; g.fillText(tr('U-turn'), (xa + xb) / 2, 9); }
    }
    g.textAlign = 'right';
    for (let v = Math.ceil(sc.lo / sc.step) * sc.step; v <= sc.hi + 1e-9; v += sc.step) {
      const n = Math.abs(v) < 1e-9 ? 0 : v;
      g.strokeStyle = n === 0 ? ink.soft : ink.grid; g.lineWidth = 1;
      g.beginPath(); g.moveTo(LEFT, y(n)); g.lineTo(w - RIGHT, y(n)); g.stroke();
      g.fillStyle = ink.soft; g.fillText(sc.text(n), LEFT - 6, y(n));
    }
    // The time of day.
    const span = (t1 - t0) / 1000, step = calc.timeStep(span, w - LEFT - RIGHT, 64), first = run.start + t0 / 1000;
    g.textAlign = 'center';
    for (let s = Math.ceil(first / step) * step; s <= first + span; s += step) {
      const px = x((s - run.start) * 1000);
      if (px < LEFT + 14 || px > w - RIGHT - 20) continue;
      g.fillStyle = ink.soft; g.fillText(calc.clock(s, step < 60), px, h - 8);
    }
    if (!means) return;
    if (!bars.off.length) {
      g.fillStyle = ink.text; g.textAlign = 'center'; g.fillText(tr('No pass of a line was driven here with AutoSteer on.'), (LEFT + w - RIGHT) / 2, y(sc.hi * 0.75)); return;
    }
    // The passes: their names, and their averages dashed.
    for (const p of run.passes) {
      const a = p.from * 1000, b = p.to * 1000; if (b < t0 || a > t1) continue;
      const xa = Math.max(LEFT, x(a)), xb = Math.min(w - RIGHT, x(b)), name = calc.passName(p.pass), mean = means(p);
      const label = name + (mean != null && xb - xa > 190 ? '   ' + tr('average {v}', { v: cm(mean, 1, true) }) : '');
      g.font = BOLD; g.fillStyle = ink.text;
      if (g.measureText(label).width < xb - xa) { g.textAlign = 'center'; g.fillText(label, (xa + xb) / 2, 9); }
      if (mean != null) {
        const my = y(toDisplayUnit(mean * 100, 'cm'));
        g.strokeStyle = ink.text; g.lineWidth = 1.2; g.setLineDash([6, 4]); g.beginPath();
        g.moveTo(Math.max(xa, x(p.counted * 1000)), my); g.lineTo(xb, my); g.stroke(); g.setLineDash([]);
      }
    }
  }
  function drawCharts() {
    const unit = v => toDisplayUnit(v / 10, 'cm'), most = calc.offScale(bars.off.map(v => toDisplayUnit(v, 'cm')));
    const col = run.implement ? run.ioff : run.off, long = win[1] - win[0] > LONG_MS && run.passes.length > 0;
    set('dr-s1', long ? tr('the passes only') : tr('+ right of travel, − left'));
    drawChart('dr-c1', [{ colour: run.implement ? ink.implement : ink.tractor, value: i => run.flags[i] & TURN || col[i] == null || (long && !bars.counted[i]) ? null : unit(col[i]) }],
      { lo: -most, hi: most, step: most / (most === 15 || most === 30 ? 3 : 2), text: v => signed(v, Number.isInteger(most / 2) || most === 15 ? 0 : 1) + ' ' + unitLabel('cm') },
      p => run.implement ? p.imean : p.mean);
    const roll = c => i => c[i] == null ? null : c[i] / 100, sc = calc.rollScale(bars.rollLo, bars.rollHi);
    const both = [{ colour: ink.tractor, value: roll(run.roll) }];
    if (run.implement) both.push({ colour: ink.implement, value: roll(run.iroll) });
    sc.text = v => signed(v, sc.step < 1 ? 1 : 0) + '°';
    drawChart('dr-c2', both, sc, null);
  }

  // ---- the time bar ----
  const timeX = (ms, w) => 8 + ms / Math.max(1, end) * (w - 16);
  function drawTime() {
    const s = size($('dr-time')); if (!s) return;
    const { c, w, h } = s, mid = h / 2;
    c.drawImage(layer('time', look, s, g => {
      g.fillStyle = ink.grid; g.fillRect(8, mid - 3, w - 16, 6);
      g.fillStyle = ink.steer;
      for (const [a, b] of bars.steered) g.fillRect(timeX(a, w), mid - 3, Math.max(1, timeX(b, w) - timeX(a, w)), 6);
      g.fillStyle = ink.text;
      for (const [ms] of run.told) g.fillRect(timeX(ms, w) - 0.75, mid - 11, 1.5, 6);
    }), 0, 0, w, h);
    c.beginPath(); c.arc(timeX(at, w), mid, 8, 0, 7); c.fillStyle = ink.tractor; c.fill(); c.lineWidth = 2; c.strokeStyle = ink.panel; c.stroke();
  }

  // ---- what the cursor is on ----
  const FIXES = { 0: 'No Fix', 1: 'GPS Fix', 2: 'DGPS', 4: 'RTK Fixed', 5: 'RTK Float' };
  const set = (id, text) => { const e = $(id); if (e.textContent !== text) e.textContent = text; e.hidden = !text; };
  function moment() {
    const i = calc.rowAt(run.t, at), wait = i + 1 < run.t.length ? run.t[i + 1] - run.t[i] : 0;
    const f = wait > 0 && wait <= GAP_MS ? (at - run.t[i]) / wait : 0, m = { i };
    for (const k of ['e', 'n', 'ie', 'in']) m[k] = run[k] ? calc.between(run[k], i, f) : null;
    for (const k of ['heading', 'iheading']) m[k] = run[k] ? calc.headingBetween(run[k], i, f) : null;
    return m;
  }
  function renderMoment(m) {
    const i = m.i, r = run, fix = FIXES[r.fix[i]], side = v => v > 0 ? tr('right') : tr('left');
    set('dr-speed', r.speed[i] == null ? '' : fmtUnit(r.speed[i] / 10, 'kmh', 1));
    set('dr-hdg', m.heading == null ? '' : (m.heading / 10).toFixed(1) + '°');
    set('dr-fix', fix ? tr(fix) : ''); $('dr-fix').className = r.fix[i] === 4 ? 'good' : r.fix[i] === 5 ? 'fair' : 'bad';
    set('dr-steer', r.flags[i] & STEER ? tr('AutoSteer on') : tr('AutoSteer off')); $('dr-steer').className = r.flags[i] & STEER ? 'good' : '';
    const away = (mm, dec) => toDisplayUnit(Math.abs(mm) / 10, 'cm').toFixed(dec);
    const off = r.flags[i] & TURN ? null : r.off[i];
    set('dr-xte', off == null || !r.implement ? '' : Number(away(off, 0)) === 0 ? tr('Tractor on its line')
      : tr('Tractor {d} {side}', { d: away(off, 0) + ' ' + unitLabel('cm'), side: side(off) }));
    const moved = r.shift ? r.shift[i] : null;
    set('dr-shift', !moved || Number(away(moved, 0)) === 0 ? '' : tr('Line moved {d} {side}', { d: away(moved, 0) + ' ' + unitLabel('cm'), side: side(moved) }));
    // The cards.
    const o = offOf(i), v0 = $('dr-v0');
    const big = o == null ? '—' : away(o, 0), small = o == null ? (r.flags[i] & TURN ? tr('U-turn') : '') : unitLabel('cm') + (Number(big) === 0 ? '' : ' ' + side(o));
    if (v0.dataset.t !== big + small) { v0.dataset.t = big + small; v0.replaceChildren(el('b', '', big), el('span', '', small)); }
    const deg = col => col && col[i] != null ? signed(col[i] / 100, 1) + '°' : '—';
    const one = (id, text) => { const e = $(id); if (e.textContent !== text) e.replaceChildren(el('b', '', text)); };
    one('dr-v1', deg(r.roll));
    one('dr-v2', r.implement ? deg(r.iroll) : r.speed[i] == null ? '—' : fmtUnit(r.speed[i] / 10, 'kmh', 1));
    set('dr-pass', r.flags[i] & TURN ? tr('U-turn') : r.pass[i] == null ? '' : tr('Pass {n}', { n: calc.passName(r.pass[i]) }));
    set('dr-clock', calc.clock(r.start + at / 1000, true) + ' / ' + calc.clock(r.end, true));
    const s = at / 1000, p = r.passes.findIndex(q => s >= q.from && s < q.to);
    if (p !== shownPass) {
      shownPass = p;
      [...$('dr-tb').children].forEach((row, n) => row.classList.toggle('on', n === p));
    }
    // The last line the screen said, for a while.
    let n = -1;
    while (n + 1 < r.told.length && r.told[n + 1][0] <= at) n++;
    if (n >= 0 && at - r.told[n][0] > Math.max(TOLD_MS, TOLD_MS / 2 * (playing ? speed : 1))) n = -1;
    if (n !== told) { told = n; set('dr-toldnow', n < 0 ? '' : r.told[n][1]); }
  }

  function onFrame(now) {
    if (!open) return;
    const step = Math.min(250, now - lastNow); lastNow = now;
    const why = whyNot();
    if (why) { close(); showToast(tr('The replay was closed.') + ' ' + why, 6000); return; }
    const is = [document.documentElement.dataset.theme, isMetric(), document.documentElement.lang, window.devicePixelRatio, toolWidthM()].join('|');
    if (is !== look) { look = is; inks(); texts(); dirty = true; }
    if (!run) return;
    if (playing) { at = Math.min(end, at + step * speed); dirty = true; if (at >= end) setPlaying(false); }
    if (!dirty) return;
    dirty = false;
    win = calc.windowOf(mode, at, end, run.passes, win);
    const m = moment();
    renderMoment(m); drawPlan(m); drawCharts(); drawTime();
  }

  // ---- the page ----
  // A finger on a chart or the time bar takes the cursor with it.
  function drag(id, to) {
    const cv = $(id); let on = false;
    const move = e => { const r = cv.getBoundingClientRect(); seek(to((e.clientX - r.left) / r.width * cv.clientWidth, cv.clientWidth)); };
    cv.addEventListener('pointerdown', e => { e.preventDefault(); on = true; cv.setPointerCapture(e.pointerId); move(e); });
    cv.addEventListener('pointermove', e => { if (on) move(e); });
    for (const n of ['pointerup', 'pointercancel']) cv.addEventListener(n, () => { on = false; });
  }
  function keys(e) {
    if (!open) return;
    if (e.target && /^(INPUT|TEXTAREA|SELECT)$/.test(e.target.tagName)) return;
    // The map under it is not seen: none of its keys (the simulator's, a hotkey) may work from here.
    e.stopImmediatePropagation();
    if (e.key === 'Escape') { if (run) showList(); else close(); }
    else if (!run) return;
    else if (e.key === ' ') setPlaying(!playing);
    else if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') seek(at + (e.key === 'ArrowLeft' ? -5000 : 5000));
    else return;
    e.preventDefault();
  }
  function followTractor(on) { follow = on; $('dr-whole').classList.toggle('on', !on); dirty = true; }
  function zoom(by) { if (!follow) followTractor(true); scale = Math.max(1, Math.min(80, scale * by)); dirty = true; }
  if (typeof document !== 'undefined' && $('dayreplay')) {
    // Nothing done on it reaches the map's own listeners.
    for (const n of ['pointerdown', 'pointermove', 'pointerup', 'wheel']) $('dayreplay').addEventListener(n, e => e.stopPropagation());
    $('fm-replay').addEventListener('pointerdown', e => { e.stopPropagation(); lnCloseAll(); show(); });
    press($('dr-close1'), close); press($('dr-close2'), close); press($('dr-back'), showList);
    press($('dr-zin'), () => zoom(1.5)); press($('dr-zout'), () => zoom(1 / 1.5));
    press($('dr-whole'), () => followTractor(!follow));
    press($('dr-pp'), () => setPlaying(!playing));
    $('dr-spd').replaceChildren(...SPEEDS.map(n => { const b = el('button', '', n + 'x'); press(b, () => { speed = n; renderPlaying(); }); return b; }));
    for (const b of $('dr-win').children) press(b, () => { mode = b.dataset.w; renderWindow(); });
    const chartMs = (x, w) => win[0] + (x - LEFT) / (w - LEFT - RIGHT) * (win[1] - win[0]);
    drag('dr-c1', (x, w) => Math.max(win[0], Math.min(win[1], chartMs(x, w)))); drag('dr-c2', (x, w) => Math.max(win[0], Math.min(win[1], chartMs(x, w))));
    drag('dr-time', (x, w) => (x - 8) / (w - 16) * end);
    addEventListener('keydown', keys, true);
    if (typeof ResizeObserver !== 'undefined') { const seen = new ResizeObserver(() => { dirty = true; }); for (const id of ['dr-plan', 'dr-c1', 'dr-c2', 'dr-time']) seen.observe($(id)); }
  }
  return { calc, tick: onFrame, get open() { return open; } };
})();
