// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

// The work's pattern along the way the implement went (fork only). The painted area's texture was one tile laid
// straight over the whole field, along the line in use: right on an AB line, wrong on a curve, in a U-turn and round an
// obstacle, where the swaths, the furrows and the rows ran on straight. The host keeps where the implement went and with
// which sections (WorkTrail) and sends it (the WorkTrail frame: all of it to a screen that connects, then what was
// added); here each piece of it is a strip as wide as those sections, with the work's tile laid along it.
//
// The painted area lies under the strips in the tile's mean colour (or the coverage colour, for the colour with the
// pattern), so ground with no strip (painted by hand, a piece erased) and the edges between the strips read as the same
// work. A job from before there was a trail has none: its painted area keeps the straight tile (drawCoverageWorkSk).
//
// The strips are kept as meshes of some hundred points (chunks), made once: only the last one changes, as points are
// added to it, and a short tail from the last point to where the implement is. A chunk off the screen is not drawn. Its
// places are metres from its own first point, so the numbers stay small far from the field's origin. Both sides of a
// strip fade out over about a device pixel, by the vertices' alpha: a mesh is not anti-aliased.
const WorkTrails = (() => {
  const ROWS = 256;           // points across the strip a chunk holds
  const COLS = 4;             // vertices of a row: the left side, faded and solid, and the right one
  const FIELDS = 7;           // of a row kept: easting, northing, heading, way, left, right, kind
  const B_TO_A = 1, WORKS_LEFT = 2, HAS_NOW = 0x80; // the kind's bits (WorkTrailKind) and the frame's own
  const LEAST_PASS_PX = 8;    // device pixels: a pass narrower than this on the screen shows its mean colour alone
  const REMADE_A_FRAME = 40;  // chunks made again in one frame for another zoom's fade alone
  const SOLID = 0xFFFFFFFF, CLEAR = 0x00FFFFFF;

  let generation = null;      // the trail these are pieces of
  let runs = [];              // by the host's number: { left, right, kind, n (points), last, now }
  let open = [];              // the runs still going on
  let chunks = [], filling = null, tail = null;
  let pending = [];           // frames not drawn yet: the map is RENDER_DELAY behind, as the painted cells are
  let paint = null;

  function newChunk(rows) {
    return { src: new Float32Array(rows * FIELDS), n: 0, idx: new Uint16Array(rows * (COLS - 1) * 6), ni: 0, rowOf: new Map(),
      minE: Infinity, minN: Infinity, maxE: -Infinity, maxN: -Infinity, verts: null, tile: '', fade: 0 };
  }
  function dropVerts(c) { if (c && c.verts) { c.verts.delete(); c.verts = null; } }

  function addRow(c, run, p) {
    const k = c.n * FIELDS, s = c.src;
    s[k] = p[0]; s[k + 1] = p[1]; s[k + 2] = p[2]; s[k + 3] = p[3];
    s[k + 4] = run.left; s[k + 5] = run.right; s[k + 6] = run.kind;
    const reach = Math.max(Math.abs(run.left), Math.abs(run.right));
    c.minE = Math.min(c.minE, p[0] - reach); c.maxE = Math.max(c.maxE, p[0] + reach);
    c.minN = Math.min(c.minN, p[1] - reach); c.maxN = Math.max(c.maxN, p[1] + reach);
    c.rowOf.set(run, c.n);
    return c.n++;
  }
  // The strip from place a to place b of a run: joined to the piece before it when that is in the same chunk.
  function addPiece(c, run, a, b) {
    const before = c.rowOf.get(run), ra = before === undefined ? addRow(c, run, a) : before, rb = addRow(c, run, b);
    for (let k = 0; k < COLS - 1; k++) {
      const p = ra * COLS + k, q = rb * COLS + k;
      c.idx[c.ni++] = p; c.idx[c.ni++] = p + 1; c.idx[c.ni++] = q;
      c.idx[c.ni++] = p + 1; c.idx[c.ni++] = q + 1; c.idx[c.ni++] = q;
    }
    dropVerts(c);
  }
  function add(run, a, b) {
    if (!filling || filling.n + 2 > ROWS) { filling = newChunk(ROWS); chunks.push(filling); }
    addPiece(filling, run, a, b);
  }
  function makeTail() {
    dropVerts(tail);
    tail = null;
    const going = open.filter(r => r.last && r.now);
    if (!going.length) return;
    tail = newChunk(going.length * 2);
    for (const r of going) addPiece(tail, r, r.last, r.now);
  }

  function forget() {
    for (const c of chunks) dropVerts(c);
    dropVerts(tail);
    runs = []; open = []; chunks = []; filling = null; tail = null;
  }
  function take(msg) {
    if (msg.startsOver) { forget(); generation = msg.generation; }
    else if (msg.generation !== generation) return; // of a trail this page does not have: its start comes
    for (const part of msg.parts) {
      let r = runs[part.run];
      if (!r) r = runs[part.run] = { left: part.left, right: part.right, kind: part.kind & ~HAS_NOW, n: 0, last: null, now: null };
      for (let k = 0; k < part.count; k++) {
        const i = part.from + k;
        if (i < r.n) continue; // sent before: a point never changes
        const p = part.points.subarray(k * 4, k * 4 + 4);
        if (r.last && i === r.n) add(r, r.last, p);
        r.last = p; r.n = i + 1;
      }
      const at = open.indexOf(r);
      r.now = part.now;
      if (r.now && at < 0) open.push(r);
      else if (!r.now && at >= 0) open.splice(at, 1);
    }
    makeTail();
  }

  // A chunk's mesh for a look: `look.tile` names what the texture's places hang on, `fade` the sides' (m).
  function makeVerts(c, look, fade) {
    const n = c.n, pos = new Float32Array(n * COLS * 2), tex = new Float32Array(n * COLS * 2), col = new Uint32Array(n * COLS);
    const s = c.src, e0 = s[0], n0 = s[1];
    const way0 = Math.floor(s[3] / look.along) * look.along; // whole tiles: the numbers stay small, chunks still join
    let v = 0;
    for (let i = 0; i < n; i++) {
      const k = i * FIELDS, h = s[k + 2], left = s[k + 4], right = s[k + 5], kind = s[k + 6];
      const f = Math.min(fade, (right - left) / 4), sin = Math.sin(h), cos = Math.cos(h);
      const start = look.pass / 2 + look.half + (look.stripes && (kind & B_TO_A) ? look.pass : 0);
      const side = kind & WORKS_LEFT ? -1 : 1; // a plough turned over: its furrows mirrored
      const y = (s[k + 3] - way0) * look.ppm;
      for (let j = 0; j < COLS; j++) {
        const u = j === 0 ? left : j === 1 ? left + f : j === 2 ? right - f : right;
        pos[v * 2] = s[k] - e0 + cos * u; pos[v * 2 + 1] = s[k + 1] - n0 - sin * u;
        tex[v * 2] = (start + side * u) * look.ppm; tex[v * 2 + 1] = y;
        col[v++] = j === 0 || j === 3 ? CLEAR : SOLID;
      }
    }
    dropVerts(c);
    c.verts = CK.MakeVertices(CK.VertexMode.Triangles, pos, tex, col, c.idx.subarray(0, c.ni), true);
    c.tile = look.tile; c.fade = fade;
  }

  // Some of a chunk's box may be on the screen: not all of it past one side, nor behind the camera. In the ground's
  // projection before the division, so a corner behind the camera is judged right too.
  function mayBeSeen(c, M, w, h) {
    let l = 0, r = 0, t = 0, b = 0, near = 0;
    for (let k = 0; k < 4; k++) {
      const e = (k & 1 ? c.maxE : c.minE) - camE, n = (k & 2 ? c.maxN : c.minN) - camN;
      const x = M[0] * e + M[1] * n + M[3], y = M[4] * e + M[5] * n + M[7], d = M[12] * e + M[13] * n + M[15];
      if (x < 0) l++;
      if (x > w * d) r++;
      if (y < 0) t++;
      if (y > h * d) b++;
      if (d <= 0) near++;
    }
    return l < 4 && r < 4 && t < 4 && b < 4 && near < 4;
  }

  return {
    // The WorkTrail frame (js/core.js).
    onFrame(msg) {
      if (msg.startsOver) pending.length = 0;
      pending.push({ t: performance.now(), msg });
    },
    // The field closed: its painted area went, and this with it.
    clear() { pending.length = 0; forget(); generation = null; },
    // The frames the map has come to (once a frame, before the painted area is drawn).
    advance(cutoff) {
      let k = 0;
      while (k < pending.length && pending[k].t <= cutoff) take(pending[k++].msg);
      if (k) pending.splice(0, k);
    },
    get any() { return chunks.length > 0 || !!tail; },
    get size() { return { runs: runs.length, chunks: chunks.length, points: runs.reduce((s, r) => s + (r ? r.n : 0), 0), open: open.length }; },

    // How the strips are drawn for the look of the painted area (coverageWork), and the colour under them.
    look(work) {
      if (!work || !this.any) return null;
      const t = work.tex, ppm = t.canvas.width / t.width;
      const pass = work.way ? t.width / 2 : t.width; // a tile two passes wide: rolled, or a windrow laid to one side
      // A rake that lays its swath to its left: the tile's second pass, the windrow on its left side.
      const half = work.way === 'left' ? pass : 0, stripes = work.way === 'rolled';
      const m = t.mean;
      return { work, ppm, pass, half, stripes, along: WORK_TILE_M, tile: pass + '|' + ppm + '|' + (work.way || ''),
        under: work.mode === 1 ? null : [m[0] / 255, m[1] / 255, m[2] / 255] };
    },

    draw(canvas, look) {
      const px = pxPerM * dpr;
      if (!look || look.pass * px < LEAST_PASS_PX) return;
      const t = look.work.tex;
      if (!t.skImg) t.skImg = CK.MakeImageFromCanvasImageSource(t.canvas);
      if (!t.skImg) return;
      // The sides fade over a device pixel at the zoom, by steps of two so the meshes are kept while it changes a little.
      const fade = Math.max(0.01, 1 / 2 ** Math.floor(Math.log2(px)));
      if (!paint) { paint = new CK.Paint(); paint.setAntiAlias(false); }
      const saves = canvas.getSaveCount();
      let tile = null, col = null, sh = null;
      try {
        tile = t.skImg.makeShaderOptions(CK.TileMode.Repeat, CK.TileMode.Repeat, CK.FilterMode.Linear, CK.MipmapMode.Linear);
        if (look.under) sh = tile;
        else {
          const c = covEdgeRgb;
          col = CK.Shader.MakeColor(CK.Color((c >> 16) & 0xFF, (c >> 8) & 0xFF, c & 0xFF, 1), CK.ColorSpace.SRGB);
          sh = covWorkFx.makeShaderWithChildren([look.work.mode, t.luma, 0.01], [col, tile]); // col is opaque: never cut
        }
        if (!sh) return;
        paint.setShader(sh);
        canvas.save();
        canvas.concat(perspM);
        let toRemake = REMADE_A_FRAME;
        const one = c => {
          if (!mayBeSeen(c, perspM, vw, vh)) return;
          if (!c.verts || c.tile !== look.tile || (c.fade !== fade && toRemake-- > 0)) makeVerts(c, look, fade);
          canvas.save();
          canvas.translate(c.src[0] - camE, c.src[1] - camN);
          canvas.drawVertices(c.verts, CK.BlendMode.Modulate, paint);
          canvas.restore();
        };
        for (const c of chunks) one(c);
        if (tail) one(tail);
      } finally {
        canvas.restoreToCount(saves);
        paint.setShader(null);
        if (sh && sh !== tile) sh.delete();
        if (tile) tile.delete();
        if (col) col.delete();
      }
    },
  };
})();
