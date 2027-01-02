// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// Machine pictures users made and imported (fork only; Docs/MACHINE_PICTURES.md). A pack is one .zip with a top view
// (picture.png, the front up) and machine.json saying what it is and where its axles or its hitch and working line are,
// in the picture's pixels, and how many pixels make a metre. The host keeps the packs (MachinePictureService) and sends
// their list at the end of the Config frame (config.machinePictures) with the pack each profile chose
// (vehicle.importedPicture, tool.importedPicture, a pack's id or ""). Vehicle › Imported drawing and Tool › Type ›
// Imported drawing list the packs of the kind that fits, import one (POST /machine-pictures/import, the screen in control
// only), save it as its .zip and delete it. The map draws the picture chosen at its own scale where the app's own picture
// would be: a vehicle with its pivot (a tractor's rear axle, a combine's front axle, the middle of an articulated
// tractor) where the drawing's is, an implement with its hitch on the profile's hitch. Drawing only: the guidance, the
// sections, the coverage and the turns keep the profile's measures, and a note says where the drawing's differ. Only
// with Fork Extras › Map drawings on, as the app's own pictures.

const MachinePictures = (() => {
  // MachinePictureKind on the host, in the same order.
  const KIND = { tractor: 0, combine: 1, articulated: 2, front: 3, rear: 4, trailed: 5 };
  const KIND_NAMES = [() => tr('tractor'), () => tr('combine'), () => tr('articulated tractor'),
    () => tr('front implement'), () => tr('rear implement'), () => tr('trailed implement')];
  // The most a pack may be (MachinePictureService.MaxZipBytes): a larger file is not sent.
  const MAX_ZIP_BYTES = 5 * 1048576;
  // A measure of the drawing differs from the profile's when it is more than 10 cm and more than a tenth off (Renato's
  // first decision, 18 Dec 2026): a drawing is never measured to the centimetre.
  const DIFF_M = 0.10, DIFF_SHARE = 0.10;

  let packs = [];
  const status = { vehicle: '', tool: '' };

  function find(id) { return id ? packs.find(p => p.id === id) || null : null; }
  // A self-propelled sprayer (3) is drawn as a tractor's pack is: by its rear axle on the pivot, the front wheels steering.
  function vehicleKind(type) { return (type | 0) === 3 ? 0 : Math.max(0, Math.min(2, type | 0)); }
  // Tool type 0 front fixed, 1 rear fixed, 2 TBT, 3 trailing: a TBT tool's own part trails as a trailing one does (its
  // tank is not drawn).
  function toolKind(type) { return (type | 0) === 0 ? KIND.front : (type | 0) === 1 ? KIND.rear : KIND.trailed; }
  function kindName(kind) { return (KIND_NAMES[kind] || KIND_NAMES[0])(); }
  function differs(drawn, profile) {
    const d = Math.abs(drawn - profile);
    return Number.isFinite(d) && d > DIFF_M && d > DIFF_SHARE * Math.abs(profile);
  }
  function url(pack, ext) { return '/machine-pictures/' + pack.id + ext; }

  // The pack the map draws for the vehicle, or null (none chosen, not in the app, another vehicle type, Map drawings off).
  function vehiclePack(veh) {
    if (!veh || !extraOn(FX.MAP_DRAWINGS)) return null;
    const pack = find(veh.importedPicture);
    return pack && pack.kind === vehicleKind(veh.type) ? pack : null;
  }
  function toolPack(tl) {
    if (!tl || !extraOn(FX.MAP_DRAWINGS)) return null;
    const pack = find(tl.importedPicture);
    return pack && pack.kind === toolKind(tl.type) ? pack : null;
  }

  // The drawing's own measures, metres, from its points (MachinePictureDto: a vehicle's a and b are its rear and front
  // axles, an implement's a its hitch and b.y its working line).
  function drawnWheelbase(pack) { return Math.abs(pack.ay - pack.by) / pack.ppm; }
  function drawnWorkFromHitch(pack) {
    return (pack.kind === KIND.front ? pack.ay - pack.by : pack.by - pack.ay) / pack.ppm;
  }
  // The profile's distance from the hitch to the working line: a fixed tool's Hitch to working point, a trailed one's
  // drawbar pin to its working line (the wheels, then the pivot distance).
  function profileWorkFromHitch(pack, tl) {
    return Math.abs(pack.kind === KIND.trailed
      ? (Number(tl.trailingHitchLength) || 0) + (Number(tl.trailingToolToPivotLength) || 0)
      : Number(tl.workingPointFromHitch) || 0);
  }

  // Where the implement hangs (m behind the rear axle), and how far back the tractor's lower links go to hold it: to its
  // two balls where the pack says them, else to its hitch.
  function hitchBehindAxle(pack, veh) {
    return Math.abs(Number(pack.kind === KIND.trailed ? veh.hitchLength : veh.threePointHitchLength) || 0);
  }
  function linksReach(pack, veh) {
    const l = pack.links;
    return hitchBehindAxle(pack, veh) + (l ? ((l[1] + l[3]) / 2 - linksFrom(pack)[1]) / pack.ppm : 0);
  }
  // A TBT tool hangs on its tank, not on the tractor, so the tractor's lower links never hold it.
  function behindTank(tl) { return (tl.type | 0) === 2; }
  // The point of the picture the balls are measured from: a headstock's own pin, else the hitch.
  function linksFrom(pack) { return pack.headstock ? pack.headstock.slice(4) : [pack.ax, pack.ay]; }
  const SHORTEST_LINKS = 0.35; // m: nearer the axle than this there is no room for links, and the tractor keeps its own
  const LONGEST_LINKS = 1.5;   // m: further than this the drawbar pin was set for another implement

  // What the hint under the list says about the pack chosen: who made it, then what keeps it off the map or where it
  // differs from the profile. Text only, never markup: a pack's name and author are anybody's words.
  function vehicleNotes(veh) {
    const id = veh && veh.importedPicture, pack = find(id), out = [];
    if (!id) return [tr('Import a drawing you made (a .zip with picture.png and machine.json) to show it on the map in place of the app\'s own picture.')];
    if (!pack) return [tr('The drawing chosen is not in this app (its pack was deleted, or the profile came from another computer): the map shows the app\'s own picture. Import its pack again to see it.')];
    out.push(madeBy(pack));
    if (pack.kind !== vehicleKind(veh.type))
      out.push(tr('It is a drawing of a {kind}: for this vehicle type the map shows the app\'s own picture.', { kind: kindName(pack.kind) }));
    else if (differs(drawnWheelbase(pack), Number(veh.wheelbase) || 0))
      out.push(tr('Its wheelbase is {drawn}, the profile\'s {profile}: it is drawn at its own scale.',
        { drawn: fmtUnit(drawnWheelbase(pack), 'm', 2), profile: fmtUnit(Number(veh.wheelbase) || 0, 'm', 2) }));
    return out;
  }
  function toolNotes(tl) {
    const id = tl && tl.importedPicture, pack = find(id), out = [];
    if (!id) return [tr('Import a drawing you made (a .zip with picture.png and machine.json) to show it on the map in place of the app\'s own picture.')];
    if (!pack) return [tr('The drawing chosen is not in this app (its pack was deleted, or the profile came from another computer): the map shows the app\'s own picture. Import its pack again to see it.')];
    out.push(madeBy(pack));
    if (pack.kind !== toolKind(tl.type)) {
      out.push(tr('It is a drawing of a {kind}: for this tool type the map shows the app\'s own picture.', { kind: kindName(pack.kind) }));
      return out;
    }
    const width = Number(tl.totalWidth) || 0;
    if (differs(pack.workWidth, width))
      out.push(tr('Its working width is {drawn}, the profile\'s {profile}: it is drawn at its own scale.',
        { drawn: fmtUnit(pack.workWidth, 'm', 2), profile: fmtUnit(width, 'm', 2) }));
    const veh = config.vehicle;
    if (pack.kind === KIND.trailed && pack.links && !behindTank(tl) && veh && (veh.type | 0) === 0) {
      const links = linksReach(pack, veh);
      if (links > LONGEST_LINKS)
        out.push(tr('The tractor\'s lower links would be {links} long from the rear axle to reach it: check Vehicle › Hitch › Drawbar pin, the distance from the rear axle to this implement\'s hitch.',
          { links: fmtUnit(links, 'm', 2) }));
    }
    const along = drawnWorkFromHitch(pack), set = profileWorkFromHitch(pack, tl);
    if (differs(along, set))
      out.push(tr('Its working line is {drawn} from the hitch, the profile\'s {profile}: the map paints where the profile says.',
        { drawn: fmtUnit(along, 'm', 2), profile: fmtUnit(set, 'm', 2) }));
    return out;
  }
  function madeBy(pack) {
    return tr('{name} by {author}, licence {licence}. Drawing only: guidance, sections and coverage keep the profile\'s measures.',
      { name: pack.name, author: pack.author, licence: pack.licence });
  }

  // ---- The two blocks (Vehicle and Tool › Type) ----
  const blocks = {
    vehicle: { key: 'vehicle.importedPicture', prefix: 'vc-mp', kindOf: () => vehicleKind(config.vehicle.type),
      chosen: () => config.vehicle.importedPicture || '', notes: () => vehicleNotes(config.vehicle) },
    tool: { key: 'tool.importedPicture', prefix: 'tc-mp', kindOf: () => toolKind(config.tool.type),
      chosen: () => config.tool.importedPicture || '', notes: () => toolNotes(config.tool) },
  };
  function el(block, part) { return document.getElementById(block.prefix + part); }

  function render(name) {
    const b = blocks[name];
    if (!config || !config.vehicle || !config.tool || !el(b, 'sel')) return;
    const sel = el(b, 'sel'), chosen = b.chosen(), kind = b.kindOf(), pack = find(chosen);
    // The list is not made again while it is open (it has the focus), as the app's own picture list.
    const listKey = kind + '|' + chosen + '|' + packs.map(p => p.id + ':' + p.kind).join(',');
    if (document.activeElement !== sel && sel.dataset.madeFor !== listKey) {
      const opt = (value, text) => { const o = document.createElement('option'); o.value = value; o.textContent = text; return o; };
      const options = [opt('', tr('The app\'s own picture'))];
      for (const p of packs) if (p.kind === kind || p.id === chosen) options.push(opt(p.id, p.name + ' (' + p.author + ')'));
      if (chosen && !pack) options.push(opt(chosen, tr('Not in this app ({id})', { id: chosen })));
      sel.replaceChildren(...options);
      sel.value = chosen;
      sel.dataset.madeFor = listKey;
    }
    const save = el(b, 'save'), del = el(b, 'delete');
    save.hidden = del.hidden = !pack;
    if (pack) { save.href = url(pack, '.zip'); save.setAttribute('download', ''); }
    const hint = el(b, 'hint');
    const lines = b.notes();
    hint.replaceChildren(...lines.map(t => { const d = document.createElement('div'); d.textContent = t; return d; }));
    el(b, 'status').textContent = status[name];
    el(b, 'status').hidden = !status[name];
  }
  function renderAll() { render('vehicle'); render('tool'); }

  function say(name, text) { status[name] = text || ''; render(name); }

  // The profile in use for a block, and what it is: an import is chosen only for the profile it was started on.
  function profileNow(name) {
    const p = typeof profiles !== 'undefined' && profiles ? profiles : null;
    return (p ? String(name === 'vehicle' ? p.activeVehicle : p.activeTool) : '') + '\n' + blocks[name].kindOf();
  }

  // The file picked is sent as it is, the screen's id with it: the host takes it only from the screen in control.
  async function importFile(name, file) {
    const b = blocks[name];
    if (!file) return;
    const startedOn = profileNow(name);
    if (file.size > MAX_ZIP_BYTES) { say(name, tr('{name} is too large (5 MB at most)', { name: file.name })); return; }
    say(name, tr('Importing {name}…', { name: file.name }));
    let res;
    try {
      res = await fetch('/machine-pictures/import?' + new URLSearchParams({ client: myClientId || '' }), { method: 'POST', body: file });
    } catch (_) { say(name, tr('The picture could not be sent: is the link to the app down?')); return; }
    if (res.status === 403) {
      const why = await res.text().catch(() => '');
      say(name, why === 'switched off' ? tr('Fork Extras › Map drawings is off: switch it on to import a picture.')
        : tr('View only: another screen has control'));
      return;
    }
    if (res.status === 413) { say(name, tr('{name} is too large (5 MB at most)', { name: file.name })); return; }
    if (!res.ok) { say(name, tr('This app does not take machine pictures.')); return; }
    let reply;
    try { reply = await res.json(); } catch (_) { say(name, tr('The app gave no answer that reads.')); return; }
    if (!reply.ok) { say(name, String(reply.message || '')); return; }
    // Imported (or already there): chosen at once where it fits, else said where it goes. Another profile loaded, or
    // another vehicle or tool type chosen, while it was on its way: not chosen for it, only said.
    if (profileNow(name) !== startedOn) {
      say(name, String(reply.message || '') + ' ' + tr('The profile changed while it was imported: choose it in the list.'));
    } else if (reply.kind === b.kindOf()) {
      cfgSend(b.key, reply.id);
      say(name, String(reply.message || ''));
    } else {
      say(name, String(reply.message || '') + ' ' + tr('It is a drawing of a {kind}: choose it where that fits.', { kind: kindName(reply.kind) }));
    }
  }

  function wire(name) {
    const b = blocks[name];
    const sel = el(b, 'sel'), file = el(b, 'file');
    if (!sel) return;
    sel.addEventListener('change', () => { cfgSend(b.key, sel.value); sel.blur(); });
    // Made again on the next frame once the focus goes, when what it is made for changed while it was open.
    sel.addEventListener('blur', () => render(name));
    el(b, 'import').addEventListener('click', () => {
      if (!iHoldControl) { say(name, tr('View only: another screen has control')); return; }
      file.value = '';
      file.click();
    });
    file.addEventListener('change', () => importFile(name, file.files && file.files[0]));
    // Delete asks for a second press within 4 s, for the same pack: the pack is gone from the app (a copy saved, or the
    // file it came from, imports it again). Not armed at first (armed at 0, a press in the page's first 4 s deleted).
    const del = el(b, 'delete');
    let armed = -Infinity, armedFor = null;
    del.addEventListener('click', () => {
      const id = b.chosen();
      if (!iHoldControl) { say(name, tr('View only: another screen has control')); return; }
      if (!find(id)) return;
      if (performance.now() - armed > 4000 || armedFor !== id) {
        const at = armed = performance.now();
        armedFor = id;
        del.textContent = tr('Press again to delete');
        // Only this press's own: another pack armed meanwhile keeps the words until its own 4 s are over.
        setTimeout(() => { if (armed === at) del.textContent = tr('Delete'); }, 4000);
        return;
      }
      armed = -Infinity;
      armedFor = null;
      del.textContent = tr('Delete');
      transport.send('machinePictures.delete|' + id);
      say(name, '');
    });
  }

  // ---- The map ----
  function image(pack) { return implSprite(url(pack, '.png')); }
  // The picture with its point (ax, ay) at the frame's origin, y backwards (the frame flipped), at its own scale.
  // What holds a rear or trailed implement on a tractor, drawn first: it comes out from under the tractor and goes under
  // the implement's picture. The tractor's picture has short links of its own that end where that picture does, so an
  // imported implement stood apart from them. Its lower links to the two balls the pack gives, or a rear one's to its
  // hitch; a trailed one that gives none hangs on the drawbar.
  function drawLinks(canvas, tl, veh, pack) {
    const type = veh.type | 0;
    if (type !== 0 || (pack.kind === KIND.trailed && (!pack.links || behindTank(tl)))) {
      if (pack.kind === KIND.trailed && (type === 0 || type === 2)) iTractorDrawbar(canvas, veh);
      return;
    }
    const p = renderPose();
    if (!p || !(linksReach(pack, veh) > SHORTEST_LINKS)) return;
    const hitch = hitchBehindAxle(pack, veh), l = pack.links, [hx, hy] = linksFrom(pack);
    const ball = (x, y) => [(x - hx) / pack.ppm, hitch + (y - hy) / pack.ppm];
    implTractorFrame(canvas, p);
    if (l) iLowerLinksTo(canvas, ball(l[0], l[1]), ball(l[2], l[3]), pack.kind === KIND.trailed ? null : hitch - 0.05);
    else iLowerLinks(canvas, hitch);
    canvas.restore();
  }
  // A trailed implement's headstock (the cross shaft its lower links hold), drawn over it: it stays square to the
  // tractor while the implement turns about the pin, so the links keep their length in a bend. It is a part of the
  // picture of its own (pack.headstock: its box, then where the pin is in it). Behind a tank it stays at the implement's
  // own pin, square to the implement.
  function drawHeadstock(canvas, tl, veh, pack, sk) {
    const [l, t, r, b, hx, hy] = pack.headstock, k = sk.width() / pack.width, s = 1 / pack.ppm;
    if (behindTank(tl)) {
      if (!implTrailFrame(canvas, tl)) return;
    } else {
      const p = renderPose();
      if (!p) return;
      implTractorFrame(canvas, p);
      canvas.translate(0, hitchBehindAxle(pack, veh));
    }
    canvas.drawImageRectOptions(sk, CK.LTRBRect(l * k, t * k, r * k, b * k),
      CK.LTRBRect((l - hx) * s, (t - hy) * s, (r - hx) * s, (b - hy) * s), CK.FilterMode.Linear, CK.MipmapMode.Linear, null);
    canvas.restore();
  }
  function drawAt(canvas, sk, pack, ax, ay) {
    const s = 1 / pack.ppm;
    canvas.drawImageRectOptions(sk, CK.LTRBRect(0, 0, sk.width(), sk.height()),
      CK.LTRBRect(-ax * s, -ay * s, (pack.width - ax) * s, (pack.height - ay) * s),
      CK.FilterMode.Linear, CK.MipmapMode.Linear, null);
  }
  // The vehicle (from vehicleSk): true when the imported picture was drawn, else the app's own is drawn. Still: no
  // wheels that turn or roll, no lights; the GPS antennas over it as over every vehicle picture.
  function drawVehicle(canvas, p) {
    const veh = config && config.vehicle, pack = vehiclePack(veh);
    if (!pack || !p) return false;
    const sk = image(pack);
    if (!sk) return false; // loading: the app's own picture meanwhile
    // The pivot on the drawing: a tractor's rear axle, a combine's front (drive) axle, an articulated tractor's middle.
    const ax = pack.kind === KIND.tractor ? pack.ax : pack.kind === KIND.combine ? pack.bx : (pack.ax + pack.bx) / 2;
    // A sprayer steering with all four wheels: its pivot is that much ahead of the rear axle (up the picture).
    const ay = (pack.kind === KIND.tractor ? pack.ay : pack.kind === KIND.combine ? pack.by : (pack.ay + pack.by) / 2)
      - vehPivotAhead(veh) * pack.ppm;
    const saves = canvas.getSaveCount();
    try {
      beginVehicleFrame(canvas, p);
      canvas.save();
      canvas.scale(1, -1);
      drawAt(canvas, sk, pack, ax, ay);
      canvas.restore();
      gpsAntennasSk(canvas, veh);
      return true;
    } catch (e) {
      console.warn('imported vehicle picture:', e);
      return false;
    } finally { canvas.restoreToCount(saves); }
  }
  // The implement (from implementPictureSk, before the app's own pictures): the strip the sections draw over it, or
  // null when none is drawn. A front or rear implement hangs on the vehicle's front or rear 3-point hitch (Vehicle ›
  // Hitch), a trailed one turns about its drawbar pin with the tool's heading.
  function drawTool(canvas, tl, veh) {
    const pack = toolPack(tl);
    if (!pack || !veh) return null;
    const sk = image(pack);
    if (!sk) return null;
    if (pack.kind === KIND.trailed && !implToolPose()) return null;
    if (pack.kind !== KIND.front) drawLinks(canvas, tl, veh, pack);
    if (pack.kind === KIND.trailed) {
      if (!implTrailFrame(canvas, tl)) return null; // origin at the pin, y backwards
    } else {
      const p = renderPose();
      if (!p) return null;
      implTractorFrame(canvas, p); // origin at the pivot, y backwards
      canvas.translate(0, pack.kind === KIND.front ? -Math.abs(Number(veh.frontHitchLength) || 0)
        : Math.abs(Number(veh.threePointHitchLength) || 0));
    }
    if (pack.headstock) {
      const [l, t, r, b] = pack.headstock, s = 1 / pack.ppm;
      canvas.clipRect(CK.LTRBRect((l - pack.ax) * s, (t - pack.ay) * s, (r - pack.ax) * s, (b - pack.ay) * s), CK.ClipOp.Difference, false);
    }
    drawAt(canvas, sk, pack, pack.ax, pack.ay);
    if (pack.headstock) { canvas.restore(); drawHeadstock(canvas, tl, veh, pack, sk); }
    return { half: 0.05, ahead: 0 };
  }

  for (const name of Object.keys(blocks)) wire(name);

  return {
    KIND,
    onConfig(c) {
      packs = Array.isArray(c && c.machinePictures) ? c.machinePictures : [];
      renderAll();
    },
    render: renderAll,
    find, vehiclePack, toolPack, vehicleNotes, toolNotes, differs, drawVehicle, drawTool,
    get packs() { return packs; },
  };
})();
