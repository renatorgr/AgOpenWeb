// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// The whole field on the map while a line is drawn on it with taps, and the view from before back when the line is made
// or cancelled (fork only; an installer, 29 Dec 2026: his customers draw from the cab, and the two ends of a line are
// rarely on the screen at the zoom they drive at). AgOpenGPS draws its lines on a picture of the whole field too
// (FormABDraw). js/tracks.js shows it as a drawing starts and puts the view back in endAbFlow, which every end goes through.
// With the tractor standing still and nothing working, the bars at the bottom make room for the field meanwhile.

const FieldView = (() => {
  const EDGE_PX = 24;       // kept free round the field, so its edge can be tapped
  const LEAST_SHARE = 0.25; // what a side's bars leave of the map, at least: with less they are not kept clear of
  const WORKING_KMH = 2;    // walking pace: faster, the tractor is driving (as js/move-lock.js)
  let before = null;        // the view to go back to, while the whole field is shown
  let fitted = null;        // the view that shows it, as set here: the operator may have moved the map since

  // The part of the map no bar lies on: { left, top, right, bottom } in the map's own pixels.
  function freeArea() {
    const rect = id => {
      const el = document.getElementById(id);
      const r = el && !el.hidden ? zoomRect(el) : null;
      return r && r.width > 0 && r.height > 0 ? r : null;
    };
    const most = (ids, side, start) => ids.reduce((v, id) => { const r = rect(id); return r ? Math.max(v, r[side]) : v; }, start);
    const least = (ids, side, start) => ids.reduce((v, id) => { const r = rect(id); return r ? Math.min(v, r[side]) : v; }, start);
    // The Field Builder stays open while a line is drawn from it, wherever the operator moved it.
    const fb = rect('fieldbuilder'), fbLeft = fb && (fb.left + fb.right) / 2 - mapL < vw / 2;
    let left = most(fbLeft ? ['leftnav', 'fieldbuilder'] : ['leftnav'], 'right', mapL) - mapL;
    let right = least(fb && !fbLeft ? ['rightnav', 'fieldbuilder'] : ['rightnav'], 'left', mapL + vw) - mapL;
    let top = most(['statusbar', 'maptap-hint', 'draw-toolbar'], 'bottom', 0);
    let bottom = least(['bottomstack'], 'top', vh);
    if (right - left < LEAST_SHARE * vw) { left = 0; right = vw; }
    if (bottom - top < LEAST_SHARE * vh) { top = 0; bottom = vh; }
    return { left, top, right, bottom };
  }

  // The view that puts the ring's box in the middle of the free area, north up and seen from straight above.
  function fit(ring, free, w, h) {
    let minE = Infinity, maxE = -Infinity, minN = Infinity, maxN = -Infinity;
    for (const p of ring) {
      minE = Math.min(minE, p.e); maxE = Math.max(maxE, p.e);
      minN = Math.min(minN, p.n); maxN = Math.max(maxN, p.n);
    }
    const wide = Math.max(1, maxE - minE), tall = Math.max(1, maxN - minN);
    const px = Math.min(Math.max(1, free.right - free.left - 2 * EDGE_PX) / wide,
                        Math.max(1, free.bottom - free.top - 2 * EDGE_PX) / tall);
    const scale = Math.min(200, Math.max(0.2, px)); // the zoom buttons' own limits
    return {
      pxPerM: scale,
      camE: (minE + maxE) / 2 - ((free.left + free.right) / 2 - w / 2) / scale,
      camN: (minN + maxN) / 2 + ((free.top + free.bottom) / 2 - h / 2) / scale,
    };
  }

  // The hint and the buttons of a line being made in the middle of the free area too, and no wider than it (--draw-dx,
  // --draw-w, css/map-hud.css): beside an open Field Builder they lay over it, and at UI Size 150 % Cancel ran off the screen.
  function placeButtons(free = freeArea()) {
    const root = document.documentElement.style;
    root.setProperty('--draw-dx', Math.round(((free.left + free.right) / 2 - vw / 2) / uiZoom) + 'px');
    root.setProperty('--draw-w', Math.floor((free.right - free.left) / uiZoom - 16) + 'px');
    underHint();
  }
  function buttonsBack() {
    document.documentElement.style.setProperty('--draw-dx', '0px');
    document.documentElement.style.setProperty('--draw-w', '');
  }
  // The buttons under the hint however many lines it takes, in any language (--hint-h).
  const hint = document.getElementById('maptap-hint');
  function underHint() {
    const h = zoomRect(hint).height;
    if (h > 0) document.documentElement.style.setProperty('--hint-h', Math.ceil(h / uiZoom) + 'px');
  }
  if (typeof ResizeObserver === 'function') new ResizeObserver(underHint).observe(hint); // its words change as the line is made

  // The bars at the bottom (sections, sprayer, simulator, the bottom buttons) leave the screen while the points are
  // tapped, so the field is drawn larger and a finger is nearer the place it means (the same installer). Never while the
  // tractor drives, AutoSteer is on or a section is on: every button is on the screen then. With no Tick yet nothing is
  // known, and they stay.
  function working() {
    const t = lastTick;
    if (!t || !(Math.abs(t.speed) * 3.6 <= WORKING_KMH) || (t.op && t.op.autoSteer)) return true;
    return ((tick && tick.sections) || []).some(c => c >= 1 && c <= 4); // on, turning off or turning on (SECTION_COLORS)
  }
  const bars = on => document.body.classList.toggle('field-view-room', !on); // css/fork-extras.css
  const barsOff = () => document.body.classList.contains('field-view-room');

  const outline = () => {
    const ring = scene && scene.boundaries && scene.boundaries[0];
    return ring && ring.length >= 3 ? ring : null;
  };
  function wholeField(ring) {
    fitted = fit(ring, freeArea(), vw, vh);
    cameraMode = 2; pitch = 0; mapRotation = 0;
    pxPerM = fitted.pxPerM; camE = fitted.camE; camN = fitted.camN;
  }

  // Shows the whole field; with no boundary there is no whole field to show and the view stays as it is.
  function show() {
    const ring = outline();
    placeButtons();
    if (before || !ring) return;
    before = { cameraMode, camE, camN, pxPerM, pitch, mapRotation };
    if (!working()) bars(false);
    wholeField(ring); // the free part asked again: the drawing's buttons, in their place now, are its top
  }

  // Every Tick (js/core.js): the bars come back the moment the tractor drives, AutoSteer goes on or a section does, and
  // stay until the line is made. The field goes in what they leave, unless the operator has moved the map since.
  function watch() {
    if (!before || !barsOff() || !working()) return;
    bars(true);
    const ring = outline();
    if (ring && fitted && pxPerM === fitted.pxPerM && camE === fitted.camE && camN === fitted.camN && !pitch && !mapRotation)
      wholeField(ring);
  }

  // The view from before, whatever the map was moved to meanwhile.
  function back() {
    buttonsBack();
    if (!before) return;
    bars(true);
    ({ cameraMode, camE, camN, pxPerM, pitch, mapRotation } = before);
    before = fitted = null;
  }

  // While it is shown its zoom is not the operator's: it is not saved (maybeSaveView) and the camera pad stays folded.
  const shown = () => before !== null;

  return { show, watch, back, shown, fit, placeButtons };
})();
