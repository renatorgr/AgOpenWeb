// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// The passes a line would give, on the map while its points are placed, before Finish (fork only; an installer, 30 Dec
// 2026: the only way to know the line picked was right was to finish it, then zoom out and look). At each point the page
// asks the host (track.preview), which makes the line as Finish makes it and sends its passes in the field (the LinePreview
// frame, LinePreviewService). Only the screen that draws shows them, and only for the points of the drawing on it.

const LinePreview = (() => {
  const APART_PX = 7; // passes nearer than this on the screen: one in so many is drawn, or the field is one patch
  // The number of the last points asked about: each ask has its own, and each screen its own thousand of them, as every
  // screen is sent the passes.
  let asked = Math.floor(Math.random() * 1e6) * 1000;
  let first = asked + 1; // the first number of the drawing on the screen
  let shown = null;   // the last frame of this drawing

  const at = p => p.e.toFixed(3) + ',' + p.n.toFixed(3);
  function ask(kind, pts) { transport.send('track.preview|' + (++asked) + '|' + kind + '|' + pts.map(at).join(';')); }

  // One in so many passes, at least the host's own share of them, so those drawn are APART_PX apart.
  function step(preview, scale) {
    const px = preview.passWidth * scale;
    const least = px > 0 ? Math.ceil(APART_PX / px - 1e-6) : 1;
    return Math.max(1, Math.ceil(least / preview.every)) * preview.every;
  }

  return {
    step,
    // The points of a curve so far, or A and B of a straight line: from the second one on they make a line.
    points(pts) {
      if (abFlow !== 'curve' && abFlow !== 'straight') return;
      if (pts.length >= 2) ask(abFlow === 'straight' ? 'straight' : 'points', pts); else this.off();
    },
    // A and B on the fence, and a point on the way round chosen.
    onFence(a, b, via) { ask('fence', [a, b, via]); },
    // The line made, left, or down to one point: nothing more is shown of it, what is on its way neither.
    off() {
      if (asked >= first) transport.send('track.preview|off');
      first = asked + 1;
      shown = null;
    },
    // Until the passes of the last point come, those of the one before stay.
    onFrame(msg) { if (msg.request >= first && msg.request <= asked) shown = msg; },
    // The extra guidelines are of the line in use: under these passes they were a second set of lines.
    get showing() { return !!shown && shown.pieces.length > 0; },
    draw(canvas) {
      if (!this.showing) return;
      const every = step(shown, pxPerM), cmds = [];
      for (const { pass, pts } of shown.pieces) if (pass % every === 0) lineCmds(drawnPts(pts), false, cmds);
      strokeCmdsSk(canvas, cmds, [SKP.linePassShadow, SKP.linePass]);
    },
  };
})();
