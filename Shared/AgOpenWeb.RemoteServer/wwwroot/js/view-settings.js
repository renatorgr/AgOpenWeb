// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// View All Settings (File / Application Menu; fork only, this page's look and its exports). Every setting of the Config
// frame, read only, by the names the settings pages give them, with their units and their choices in words. The groups
// are columns that scroll down only: laid in columns of a fixed height they ran off to the right, and a tablet had to
// be scrolled both ways (Renato, 26 Dec 2026). A box to search, a button per group to go to it, and AgOpenGPS's two
// ways to share them: the list as a picture (copied, or saved) and as text (saved), each saved file in the data
// folder's AllSettings folder (AllSettingsFiles on the host) and downloaded from there by any screen.

// The settings, group by group in the Config frame's order: [key, the name the settings pages give it, its unit or
// how it is shown]. A unit of UNIT_DEFS (m, cm, kmh) follows the operator's units; any other is written after the
// number. A setting of the frame missing here is still shown, by its key in words (vsWords), so none is ever hidden.
// The names are the pages' own, so the translations they have serve here too.
const VS_GROUPS = [
  ['vehicle', 'Vehicle', [
    ['name', 'Name'], ['type', 'Vehicle type', { 0: 'Tractor', 1: 'Harvester', 2: 'Articulated' }],
    ['hitchType', 'Coupling type', 'hitch'], ['hitchLength', 'Drawbar pin', 'm'],
    ['threePointHitchLength', 'Rear 3-point hitch', 'm'], ['frontHitchLength', 'Front 3-point hitch', 'm'],
    ['wheelbase', 'Wheelbase', 'm'], ['trackWidth', 'Track width', 'm'], ['antennaPivot', 'Antenna pivot', 'm'],
    ['antennaHeight', 'Antenna height', 'm'], ['antennaOffset', 'Antenna offset', 'm'], ['imuPivot', 'IMU pivot', 'm'],
    ['imuHeight', 'IMU height', 'm'], ['imuOffset', 'IMU offset', 'm'], ['color', 'Colour', 'colour'],
    ['dualWheels', 'Wheels', 'wheels'], ['frontTyre', 'Front tyre'], ['rearTyre', 'Rear tyre'],
    ['cabWidth', 'Cab roof width', 'm'], ['cabLength', 'Cab roof length', 'm'],
    ['cabBack', 'Cab roof back edge ahead of the rear axle', 'm'], ['importedPicture', 'Imported picture'],
  ]],
  ['gps', 'GPS', [
    ['isDualGps', 'Dual GPS'], ['dualHeadingOffset', 'Heading offset', '°'], ['dualReverseDistance', 'Reverse dist', 'm'],
    ['autoDualFix', 'Auto dual fix'], ['dualSwitchSpeed', 'Switch speed', 'kmh'], ['minGpsStep', 'Min GPS step', 'm'],
    ['fixToFixDistance', 'Fix-to-fix dist', 'm'], ['headingFusionWeight', 'Heading fusion'],
    ['reverseDetection', 'Reverse detection'], ['rtkLostAlarm', 'RTK lost alarm'],
    ['rtkLostAction', 'Alarm stops AutoSteer', 'onoff'], ['rtkHold', 'Hold the line when RTK is lost'],
  ]],
  ['roll', 'Roll', [['rollZero', 'Roll zero', '°'], ['rollFilter', 'Roll filter'], ['isRollInvert', 'Invert roll']]],
  ['tool', 'Tool', [
    ['type', 'Tool type', { 0: 'Front Fixed', 1: 'Rear Fixed', 2: 'TBT', 3: 'Trailing' }],
    ['hitchType', 'Coupling type', 'hitch'], ['workingPointFromHitch', 'Hitch to working point', 'm'],
    ['trailingHitchLength', 'Trailing hitch', 'm'], ['tankTrailingHitchLength', 'Tank trailing hitch', 'm'],
    ['length', 'Implement length', 'm'], ['lookAheadOn', 'Look ahead on', 's'], ['lookAheadOff', 'Look ahead off', 's'],
    ['turnOffDelay', 'Turn off delay', 's'], ['offset', 'Tool offset', 'm'], ['overlap', 'Overlap / gap', 'm'],
    ['trailingToolToPivotLength', 'Pivot distance', 'm'],
    ['isSectionsNotZones', 'Sections', { true: 'Individual', false: 'Zones' }],
    ['numSections', 'Number of sections'], ['defaultSectionWidth', 'Default section width', 'cm'],
    ['sectionWidths', 'Section widths', 'cm'], ['zones', 'Number of zones'], ['zoneRanges', 'Zone ranges'],
    ['isMultiColoredSections', 'Multi-coloured sections'], ['sectionColors', 'Section colours', 'colour'],
    ['singleCoverageColor', 'Coverage colour', 'colour'], ['isSectionOffWhenOut', 'Off outside boundary'],
    ['isHeadlandSectionControl', 'Off in headland'], ['minCoverage', 'Min coverage', '%'],
    ['slowSpeedCutoff', 'Slow speed cutoff', 'kmh'], ['coverageMargin', 'Coverage margin', 'cm'],
    ['isWorkSwitchEnabled', 'Work switch'],
    ['isWorkSwitchActiveLow', 'Work switch input', { true: 'Active low (closed)', false: 'Active high (open)' }],
    ['isWorkSwitchManualSections', 'Work switch sections', { false: 'Auto sections', true: 'Manual sections' }],
    ['isSteerSwitchEnabled', 'Steer switch'],
    ['isSteerSwitchManualSections', 'Steer switch sections', { false: 'Auto sections', true: 'Manual sections' }],
    ['totalWidth', 'Total width', 'm'], ['picture', 'Picture on the map', 'picture'], ['pictureColor', 'Implement colour', 'colour'],
    ['paintedArea', 'Painted area',
      { 0: 'Texture of the work', 1: "Coverage colour with the work's pattern", 2: 'Plain coverage colour' }],
    ['passesOverLow', 'Passes over low obstacles'], ['trailingMaxAngle', 'Largest angle to the tractor', '°'],
    ['steerTrimInWork', 'Steer angle in work', '°'], ['importedPicture', 'Imported picture'],
  ]],
  ['uturn', 'U-Turn', [
    ['style', 'U-turn style', { 0: 'Sagitta', 1: 'K-turn', 2: 'Keyhole' }],
    ['extension', 'Settling distance / Extension', 'm'], ['smoothing', 'Smoothing'], ['radius', 'U-turn radius', 'm'],
    ['distanceFromBoundary', 'Distance from boundary', 'm'], ['maxTurnLength', 'Max Turn Length', 'm'],
    ['goAroundRadius', 'Go around curve radius', 'm'], ['goAroundMargin', 'Go around safety margin', 'm'],
    ['crossGap', 'Drive across a headland gap up to', 'm'],
    ['entryMode', 'Joining a new line in the headland', { 0: 'Nearest point', 1: 'Ask', 2: 'Start of the pass' }],
    ['entryStraight', 'Straight before the headland line', 'm'],
    ['frontTool', 'U-turn of a front implement', { 0: 'The tractor', 1: 'The front implement' }],
    ['trailedTool', 'U-turn of a trailed implement',
      { 0: 'The tractor', 1: 'Implement: wide exit', 2: 'Implement: whole turn' }],
    ['deadEndWay', 'At a dead end, the way through the headland', { 0: 'Off', 1: 'Ask', 2: 'Drive without asking' }],
    ['teardrop', 'Teardrop U-turn at obstacles'], ['nearCrop', 'U-turns near the crop'],
  ]],
  ['tram', 'Tram', [
    ['passes', 'Tram passes'], ['display', 'Tram lights'], ['line', 'First tram pass'], ['width', 'Tram width', 'm'],
    ['outerInverted', 'Swap outer / inner'], ['highlight', 'Highlight tram passes'],
    ['highlightFirst', 'First highlighted pass'],
  ]],
  ['machine', 'Machine', [
    ['hydraulicLiftEnabled', 'Hydraulic lift'], ['raiseTime', 'Raise time'], ['lookAhead', 'Look ahead'],
    ['lowerTime', 'Lower time'], ['invertRelay', 'Invert relay'], ['user1', 'User 1'], ['user2', 'User 2'],
    ['user3', 'User 3'], ['user4', 'User 4'], ['pinAssignments', 'Pin assignments'],
  ]],
  ['display', 'Display', [
    ['gridVisible', 'Grid'], ['fieldTextureVisible', 'Field texture'], ['fieldTextureMoveable', 'Field texture moves'],
    ['svennArrowVisible', 'Svenn arrow'], ['headlandDistanceVisible', 'Headland distance'],
    ['lineSmoothEnabled', 'Line smoothing'], ['autoDayNight', 'Auto day / night'],
    ['hardwareMessagesEnabled', 'Hardware messages'], ['extraGuidelines', 'Extra guidelines'],
    ['extraGuidelinesCount', 'Extra guidelines count'], ['resolutionLabel', 'Resolution'],
    ['uTurnButtonVisible', 'U-turn button'], ['lateralButtonVisible', 'Lateral button'],
    ['autoSteerSound', 'AutoSteer sound'], ['uTurnSound', 'U-turn sound'], ['hydraulicSound', 'Hydraulic sound'],
    ['sectionsSound', 'Sections sound'], ['keyboardEnabled', 'On-screen keyboard'], ['startFullscreen', 'Start fullscreen'],
    ['elevationLogEnabled', 'Elevation log'], ['resolutionMultiplier', 'Resolution multiplier'], ['isDayMode', 'Day mode'],
    ['uiScale', 'UI size', '%'], ['imageryVisible', 'Satellite imagery'], ['rollingWheels', 'Moving Parts'],
    ['fieldCardOpacity', 'Field Card Background', '%'],
    ['screenBrightnessMode', 'Screen Brightness', { 0: 'System', 1: 'Fixed', 2: 'Follows Light' }],
    ['screenBrightness', 'Screen brightness, fixed', '%'], ['screenBrightnessLow', 'Screen brightness in the dark', '%'],
    ['screenBrightnessHigh', 'Screen brightness in daylight', '%'],
  ]],
  ['autosteer', 'AutoSteer', [
    ['steerResponseHold', 'Steer Response'], ['integralGain', 'Integral', 'p0'],
    ['isStanleyMode', 'Steering mode', { false: 'Pure Pursuit', true: 'Stanley' }],
    ['stanleyAggressiveness', 'Aggressiveness'], ['stanleyOvershootReduction', 'Overshoot Reduction'],
    ['wasOffset', 'WAS Offset'], ['countsPerDegree', 'Counts Per Degree'], ['ackermann', 'Ackermann'],
    ['maxSteerAngle', 'Max Steer Angle', '°'], ['deadzoneHeading', 'Deadzone Heading', '°'],
    ['deadzoneDelay', 'Deadzone on delay', 'counts'], ['speedFactor', 'Look-ahead Speed Factor'],
    ['acquireFactor', 'Acquire Factor'], ['proportionalGain', 'Proportional Gain'], ['maxPwm', 'Max Limit (high PWM)'],
    ['minPwm', 'Minimum To Move'], ['turnSensorEnabled', 'Turn sensor'], ['pressureSensorEnabled', 'Pressure sensor'],
    ['currentSensorEnabled', 'Current sensor'], ['turnSensorCounts', 'Turn sensor counts'],
    ['pressureTripPoint', 'Pressure trip point', '%'], ['currentTripPoint', 'Current trip point', '%'],
    ['danfossEnabled', 'Danfoss valve'], ['invertWas', 'Invert WAS'], ['invertMotor', 'Invert motor'],
    ['invertRelays', 'Invert relays'], ['motorDriver', 'Motor driver', { 0: 'IBT2', 1: 'Cytron' }],
    ['adConverter', 'A/D converter', { 0: 'Differential', 1: 'Single' }], ['imuAxisSwap', 'IMU axis', { 0: 'X', 1: 'Y' }],
    ['externalEnable', 'Steer switch / button', { 0: 'None', 1: 'Switch', 2: 'Button' }],
    ['uTurnCompensation', 'U-Turn Compensation'], ['sideHillCompensation', 'Side-hill Compensation'],
    ['steerInReverse', 'Steer in reverse'], ['manualTurnsEnabled', 'Manual turns'],
    ['manualTurnsSpeed', 'Manual turns speed', 'kmh'], ['minSteerSpeed', 'Min steer speed', 'kmh'],
    ['maxSteerSpeed', 'Max steer speed', 'kmh'], ['lineWidth', 'Line Width', 'px'], ['nudgeDistance', 'Nudge distance', 'cm'],
    ['nextGuidanceTime', 'Next guidance', 's'], ['cmPerPixel', 'cm per pixel'], ['lightbarEnabled', 'Light bar'],
    ['steerBarEnabled', 'Bar', { false: 'Light Bar', true: 'Steer Bar' }], ['guidanceBarOn', 'Guidance bar'],
    ['refNudgeDistance', 'Reference line nudge', 'cm'], ['sideBalance', 'Slow the Faster Side', 'lr'],
    ['sideMinExtra', 'Minimum To Move: one side more'], ['wheelSpeed', 'Wheel speed', '°/s'],
    ['xteFilterMinCm', 'XTE filter minimum deviation', 'cm'], ['xteFilterSeconds', 'XTE filter deviation duration', 's'],
  ]],
];

// A key in words, for a setting this table does not name yet: "antennaHeight" -> "Antenna height", "isDualGps" ->
// "Dual GPS".
const VS_CAPS = new Set(['gps', 'imu', 'rtk', 'was', 'pwm', 'xte', 'ui', 'ab', 'id', 'tbt']);
function vsWords(key) {
  const words = String(key).replace(/^is(?=[A-Z])/, '').replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/([A-Z]+)([A-Z][a-z])/g, '$1 $2').split(/\s+/).filter(Boolean).map(w => w.toLowerCase());
  const s = words.map(w => VS_CAPS.has(w) ? w.toUpperCase() : w).join(' ');
  return s.charAt(0).toUpperCase() + s.slice(1);
}

// A number as it is kept, to the millimetre's worth of decimals and no more ("2.5", not "2.5000000000000004").
function vsNum(n) {
  if (typeof n !== 'number' || !Number.isFinite(n)) return String(n);
  return String(Math.round(n * 1000) / 1000);
}

// The vehicle's wheels in the words of Vehicle › Wheels, which offers what each vehicle type carries.
function vsWheels(v, type) {
  const n = Number(v) | 0;
  if (n <= 0) return tr('Single wheels');
  if (type === 0) return n >= 2 ? tr('Dual front and rear wheels') : tr('Dual rear wheels');
  return type === 1 ? tr('Dual front wheels') : tr('Dual wheels');
}

// The implement's picture by its name in Tool › Type › Picture on the map (IMPLEMENT_PICTURES, js/map-draw.js).
function vsPictureName(v) {
  const id = Number(v) | 0;
  if (id === 0) return tr('Sections only');
  const row = typeof IMPLEMENT_PICTURES !== 'undefined' ? IMPLEMENT_PICTURES.find(p => p.id === id) : null;
  return row ? row.name() : String(v);
}

// One setting's value in words. how: a unit, an object of choices, or 'onoff', 'colour', 'hitch', 'p0', 'lr',
// 'picture', 'wheels' (with the vehicle type). Returns { text, colours } (colours: the #RRGGBB swatches a colour
// setting draws).
function vsValue(v, how, vehicleType) {
  const hex = n => '#' + ((Number(n) >>> 0) & 0xFFFFFF).toString(16).toUpperCase().padStart(6, '0');
  if (how === 'colour') {
    const list = Array.isArray(v) ? v : [v];
    const colours = list.map(hex);
    return { text: colours.join(', '), colours };
  }
  if (how && typeof how === 'object') {
    const name = how[String(v)];
    return { text: name !== undefined ? tr(name) : String(v) };
  }
  if (typeof v === 'boolean' || how === 'onoff') return { text: v ? tr('On') : tr('Off') };
  if (how === 'hitch') {
    const name = typeof HITCH_OPTS !== 'undefined' ? HITCH_OPTS[Number(v) + 1] : undefined;
    return { text: name !== undefined ? name : String(v) };
  }
  if (how === 'wheels') return { text: vsWheels(v, Number(vehicleType) | 0) };
  if (how === 'picture') return { text: vsPictureName(v) };
  if (how === 'p0') return { text: Math.round(Number(v) * 100) + ' %' };
  if (how === 'lr') {
    const r = Math.round(Number(v));
    return { text: r < 0 ? tr('Left') + ' ' + -r : r > 0 ? tr('Right') + ' ' + r : '0' };
  }
  if (typeof v === 'string') return { text: v === '' ? '—' : v };
  const converted = typeof how === 'string' && typeof UNIT_DEFS !== 'undefined' && UNIT_DEFS[how];
  const one = n => typeof n === 'number' ? vsNum(converted ? toDisplayUnit(n, how) : n) : String(n);
  const text = Array.isArray(v) ? (v.length ? v.map(one).join(', ') : '—') : one(v);
  if (!how || text === '—') return { text };
  const unit = converted ? unitLabel(how) : how;
  return { text: unit === '°' ? text + '°' : text + ' ' + unit };
}

// The groups and their rows from a Config frame: [{ id, title, rows: [{ key, label, text, colours }] }]. The
// section widths and colours stop at the number of sections, the zone ranges at the number of zones: the frame
// always carries 64 and 9 of them, which buried the rest.
function vsGroups(cfg) {
  const out = [];
  if (!cfg) return out;
  for (const [id, title, keys] of VS_GROUPS) {
    const obj = cfg[id];
    if (!obj || typeof obj !== 'object') continue;
    const named = new Map(keys.map(k => [k[0], k]));
    const order = keys.map(k => k[0]).filter(k => k in obj).concat(Object.keys(obj).filter(k => !named.has(k)));
    const rows = [];
    for (const key of order) {
      const [, label, how] = named.get(key) || [key, vsWords(key)];
      let v = obj[key];
      if (v === undefined || typeof v === 'function') continue;
      if (id === 'tool' && (key === 'sectionWidths' || key === 'sectionColors') && Array.isArray(v))
        v = v.slice(0, Math.max(1, obj.numSections | 0));
      if (id === 'tool' && key === 'zoneRanges' && Array.isArray(v)) v = v.slice(0, Math.max(1, (obj.zones | 0) + 1));
      if (v !== null && typeof v === 'object' && !Array.isArray(v)) continue; // nothing of the kind in the frame
      const { text, colours } = vsValue(v, how, cfg.vehicle ? cfg.vehicle.type : 0);
      rows.push({ key: id + '.' + key, label: tr(label), text, colours: colours || null });
    }
    out.push({ id, title: tr(title), rows });
  }
  return out;
}

// What the list is of: the profiles in use, the app's version and when, for the panel's top line and both exports.
function vsHead(now) {
  const d = now || new Date();
  const two = n => String(n).padStart(2, '0');
  const when = d.getFullYear() + '-' + two(d.getMonth() + 1) + '-' + two(d.getDate()) + ' ' + two(d.getHours()) + ':' + two(d.getMinutes());
  return {
    vehicle: typeof profiles !== 'undefined' && profiles ? profiles.activeVehicle : '',
    tool: typeof profiles !== 'undefined' && profiles ? profiles.activeTool : '',
    version: typeof appInfo !== 'undefined' && appInfo ? appInfo.version : '',
    when,
  };
}

// The list as text, for the file: a line per setting under each group's name.
function vsText(groups, head) {
  const lines = ['AgOpenWeb – ' + tr('View All Settings')];
  if (head.version) lines.push(tr('Version {version}', { version: head.version }));
  lines.push(tr('Vehicle') + ': ' + (head.vehicle || '—') + '   ' + tr('Tool') + ': ' + (head.tool || '—'));
  lines.push(head.when);
  for (const g of groups) {
    lines.push('', '[' + g.title + ']');
    for (const r of g.rows) lines.push(r.label + ': ' + r.text);
  }
  return lines.join('\r\n') + '\r\n';
}

// A name for the saved files: the profiles in use and the time, as AgOpenGPS's AllSet.PNG but one per save.
function vsFileName(head, ext) {
  const part = s => String(s || '').replace(/[^\p{L}\p{N} _().-]+/gu, '_').trim().slice(0, 40);
  const stamp = head.when.replace(' ', '_').replace(':', '');
  return ['AllSettings', part(head.vehicle), part(head.tool), stamp].filter(Boolean).join('_') + '.' + ext;
}

// ---- The panel --------------------------------------------------------------------------------------------------
const vsTree = document.getElementById('vs-tree');
const vsSearch = document.getElementById('vs-search');
const vsStatus = document.getElementById('vs-status');
const vsDownload = document.getElementById('vs-download');
let vsSaved = null; // the last file saved, for Download

function vsRowEl(r) {
  const row = document.createElement('div'); row.className = 'vs-row'; row.title = r.key;
  const k = document.createElement('span'); k.className = 'vs-k'; k.textContent = r.label;
  const v = document.createElement('span'); v.className = 'vs-v'; v.translate = false;
  if (r.colours) for (const c of r.colours) {
    const sw = document.createElement('span'); sw.className = 'vs-sw'; sw.style.background = c; v.appendChild(sw);
  }
  v.appendChild(document.createTextNode(r.text));
  row.append(k, v);
  return row;
}

// The groups as cards in columns that fill the width and go down; built again for every Config frame while open, the
// place scrolled to and the search kept.
function renderViewSettings() {
  const top = vsTree.scrollTop;
  vsTree.replaceChildren();
  if (!config) { vsTree.textContent = tr('Loading…'); return; }
  const head = vsHead();
  document.getElementById('vs-head').textContent = [
    tr('Vehicle') + ': ' + (head.vehicle || '—'), tr('Tool') + ': ' + (head.tool || '—'),
    head.version ? tr('Version {version}', { version: head.version }) : '',
  ].filter(Boolean).join('   ·   ');
  const q = vsSearch.value.trim().toLowerCase();
  const chips = document.getElementById('vs-chips'); chips.replaceChildren();
  const cols = document.createElement('div'); cols.className = 'vs-cols';
  let shown = 0;
  for (const g of vsGroups(config)) {
    const rows = q ? g.rows.filter(r => (r.label + ' ' + r.text + ' ' + r.key).toLowerCase().includes(q)) : g.rows;
    const chip = document.createElement('button'); chip.className = 'vs-chip'; chip.textContent = g.title;
    chip.disabled = rows.length === 0;
    chips.appendChild(chip);
    if (!rows.length) continue;
    const sec = document.createElement('div'); sec.className = 'vs-section'; sec.dataset.group = g.id;
    const h = document.createElement('div'); h.className = 'vs-group'; h.textContent = g.title; sec.appendChild(h);
    for (const r of rows) sec.appendChild(vsRowEl(r));
    cols.appendChild(sec);
    shown += rows.length;
    chip.addEventListener('click', e => {
      e.stopPropagation();
      vsTree.scrollTop = Math.max(0, sec.getBoundingClientRect().top - vsTree.getBoundingClientRect().top + vsTree.scrollTop - 4);
    });
  }
  if (!shown) {
    const none = document.createElement('div'); none.className = 'vs-none';
    none.textContent = tr('No setting has "{text}" in its name or value', { text: vsSearch.value.trim() });
    vsTree.appendChild(none);
  } else vsTree.appendChild(cols);
  vsTree.scrollTop = top;
}
vsSearch.addEventListener('input', () => { vsTree.scrollTop = 0; renderViewSettings(); });

// The list drawn for the picture: day colours whatever the screen's theme, a fixed width in four columns, so it reads
// the same on a phone it is sent to; off the screen while it is drawn.
function vsShotNode(groups, head) {
  const node = document.createElement('div'); node.className = 'vs-shot';
  const h = document.createElement('div'); h.className = 'vs-shot-title'; h.textContent = 'AgOpenWeb – ' + tr('View All Settings');
  const sub = document.createElement('div'); sub.className = 'vs-shot-sub';
  sub.textContent = [tr('Vehicle') + ': ' + (head.vehicle || '—'), tr('Tool') + ': ' + (head.tool || '—'),
    head.version ? tr('Version {version}', { version: head.version }) : '', head.when].filter(Boolean).join('   ·   ');
  const cols = document.createElement('div'); cols.className = 'vs-cols';
  for (const g of groups) {
    const sec = document.createElement('div'); sec.className = 'vs-section';
    const gt = document.createElement('div'); gt.className = 'vs-group'; gt.textContent = g.title; sec.appendChild(gt);
    for (const r of g.rows) sec.appendChild(vsRowEl(r));
    cols.appendChild(sec);
  }
  node.append(h, sub, cols);
  return node;
}
async function vsPicture() {
  const head = vsHead();
  const node = vsShotNode(vsGroups(config), head);
  document.body.appendChild(node);
  try {
    const canvas = await htmlToImage.toCanvas(node, { pixelRatio: 1.5, skipFonts: true, backgroundColor: '#ffffff',
      style: { position: 'static', left: '0', top: '0' } });
    const blob = await new Promise(res => canvas.toBlob(res, 'image/png'));
    if (!blob) throw new Error('no picture');
    return { blob, head };
  } finally { node.remove(); }
}

let vsBusy = false;
function vsSetBusy(on) {
  vsBusy = on;
  for (const id of ['vs-copyimg', 'vs-saveimg', 'vs-savetxt']) document.getElementById(id).disabled = on;
}
function vsSay(text, saved) {
  vsStatus.textContent = text;
  vsSaved = saved || null;
  vsDownload.hidden = !vsSaved;
}

// Saved on the host, in the data folder's AllSettings folder: only the screen in control writes there, as every
// change (an observer is told so).
async function vsSave(name, body) {
  const q = new URLSearchParams({ name, client: myClientId || '' });
  let res, reply = null;
  try {
    res = await fetch('/all-settings/save?' + q, { method: 'POST', body });
    if (res.ok) reply = await res.json();
  } catch (_) { vsSay(tr('Could not save {name}', { name })); return; }
  if (res.status === 403) { vsSay(tr('View only: another screen has control')); return; }
  if (!reply || !reply.file) { vsSay(tr('Could not save {name}', { name })); return; }
  vsSay(tr("Saved as {file} in AgOpenWeb's AllSettings folder", { file: reply.file }), reply.file);
}

document.getElementById('vs-copyimg').addEventListener('click', async e => {
  e.stopPropagation();
  if (vsBusy || !config) return;
  if (!navigator.clipboard || typeof navigator.clipboard.write !== 'function' || typeof ClipboardItem === 'undefined') {
    vsSay(tr('This screen cannot copy a picture: use Save Image'));
    return;
  }
  vsSetBusy(true); vsSay(tr('Making the picture…'));
  try {
    // The promise goes in at once, inside the tap: a browser may refuse a write that starts after the picture is made.
    const made = vsPicture().then(p => p.blob);
    await navigator.clipboard.write([new ClipboardItem({ 'image/png': made })]);
    vsSay(tr('Picture copied: paste it (Ctrl+V) in a message'));
  } catch (_) { vsSay(tr('This screen cannot copy a picture: use Save Image')); }
  finally { vsSetBusy(false); }
});
document.getElementById('vs-saveimg').addEventListener('click', async e => {
  e.stopPropagation();
  if (vsBusy || !config) return;
  vsSetBusy(true); vsSay(tr('Making the picture…'));
  try {
    const { blob, head } = await vsPicture();
    await vsSave(vsFileName(head, 'png'), blob);
  } catch (_) { vsSay(tr('Could not make the picture')); }
  finally { vsSetBusy(false); }
});
document.getElementById('vs-savetxt').addEventListener('click', async e => {
  e.stopPropagation();
  if (vsBusy || !config) return;
  vsSetBusy(true);
  try {
    const head = vsHead();
    await vsSave(vsFileName(head, 'txt'), new Blob([vsText(vsGroups(config), head)], { type: 'text/plain;charset=utf-8' }));
  } finally { vsSetBusy(false); }
});
// The file saved last, onto the device in the hand: through the system browser, as a web view can't save a file.
vsDownload.addEventListener('click', e => {
  e.stopPropagation();
  if (vsSaved) openExternal(location.origin + '/all-settings/' + encodeURIComponent(vsSaved));
});
