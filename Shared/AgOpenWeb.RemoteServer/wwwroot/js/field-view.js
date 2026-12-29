// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// The whole field on the map while a line is drawn on it with taps, and the view from before back when the line is made
// or cancelled (fork only; an installer, 29 Dec 2026: his customers draw from the cab, and the two ends of a line are
// rarely on the screen at the zoom they drive at). AgOpenGPS draws its lines on a picture of the whole field too
// (FormABDraw). js/tracks.js shows it as a drawing starts and puts the view back in endAbFlow, which every end goes through.

const FieldView = (() => {
  const EDGE_PX = 24;       // kept free round the field, so its edge can be tapped
  const LEAST_SHARE = 0.35; // what a side's bars leave of the map, at least: with less they are not kept clear of
  let before = null;        // the view to go back to, while the whole field is shown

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

  // The hint and the drawing's buttons in the middle of the free area too: beside an open Field Builder they lay over it.
  // (--draw-dx, css/map-hud.css.)
  function centreButtons(free) {
    const dx = free ? (free.left + free.right) / 2 - vw / 2 : 0;
    document.documentElement.style.setProperty('--draw-dx', Math.round(dx / uiZoom) + 'px');
  }

  // Shows the whole field; with no boundary there is no whole field to show and the view stays as it is.
  function show() {
    const ring = scene && scene.boundaries && scene.boundaries[0];
    const free = freeArea();
    centreButtons(free);
    if (before || !ring || ring.length < 3) return;
    before = { cameraMode, camE, camN, pxPerM, pitch, mapRotation };
    const v = fit(ring, free, vw, vh);
    cameraMode = 2; pitch = 0; mapRotation = 0;
    pxPerM = v.pxPerM; camE = v.camE; camN = v.camN;
  }

  // The view from before, whatever the map was moved to meanwhile.
  function back() {
    centreButtons(null);
    if (!before) return;
    ({ cameraMode, camE, camN, pxPerM, pitch, mapRotation } = before);
    before = null;
  }

  // While it is shown its zoom is not the operator's: it is not saved (maybeSaveView) and the camera pad stays folded.
  const shown = () => before !== null;

  return { show, back, shown, fit };
})();
