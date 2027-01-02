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
    ['name', 'Name'], ['type', 'Vehicle type', { 0: 'Tractor', 1: 'Harvester', 2: 'Articulated', 3: 'Self-propelled sprayer' }],
    ['hitchType', 'Coupling type', 'hitch'], ['hitchLength', 'Drawbar pin', 'm'],
    ['threePointHitchLength', 'Rear 3-point hitch', 'm'], ['frontHitchLength', 'Front 3-point hitch', 'm'],
    ['wheelbase', 'Wheelbase', 'm'], ['trackWidth', 'Track width', 'm'], ['antennaPivot', 'Antenna pivot', 'm'],
    ['antennaHeight', 'Antenna height', 'm'], ['antennaOffset', 'Antenna offset', 'm'], ['imuPivot', 'IMU pivot', 'm'],
    ['imuHeight', 'IMU height', 'm'], ['imuOffset', 'IMU offset', 'm'], ['color', 'Colour', 'colour'], ['tankColor', 'Tank colour', 'colour'],
    ['allWheelSteering', 'Steering', { false: 'Front wheels', true: 'All four wheels' }],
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
    ['lockWhileMoving', 'Lock Buttons While Moving'],
    ['directionMarkersVisible', 'Direction Markers'],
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
  if (n <= 0 || type === 3) return tr('Single wheels'); // a self-propelled sprayer has no dual wheels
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

// Asked of a self-propelled sprayer only: another machine has no such thing to show (a combine steers by its rear axle).
const VS_SPRAYER_ONLY = new Set(['tankColor', 'allWheelSteering']);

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
      if (id === 'vehicle' && VS_SPRAYER_ONLY.has(key) && obj.type !== 3) continue;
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

// ---- The picture ------------------------------------------------------------------------------------------------
// The picture is drawn on a canvas with its 2D API, piece by piece. It was an SVG of the whole list made by
// html-to-image (a data address of some 6 MB), which a tablet's web view did not draw (the FZ-G1's WebView2, 28 Dec
// 2026): only the values were saved, and the reason was not said. vsLayout places every piece in CSS pixels, its text
// measured by `measure(font, text)`, so it runs in node with a stand-in; vsPicture draws what it places. Day colours
// whatever the screen's theme, 1500 px wide in four columns, so it reads the same on a phone it is sent to.
const VS_SHOT = {
  width: 1500, padX: 22, padY: 18, columns: 4, gap: 20, scale: 1.5, background: '#ffffff',
  title: { font: '700 20px system-ui, sans-serif', fill: '#1b1f24', line: 26 },
  sub: { font: '500 13px system-ui, sans-serif', fill: '#55606c', line: 18 },
  group: { font: '700 13px system-ui, sans-serif', fill: '#1f7a33', line: 18 },
  label: { font: '500 12px system-ui, sans-serif', fill: '#2c333b' },
  value: { font: '600 12px ui-monospace, monospace', fill: '#1b1f24' },
  rowLine: 16, rowPad: 3, cellPad: 4, cellGap: 10, valueChars: 22, swatch: 11, swatchGap: 4, sectionGap: 12,
  rule: 'rgba(0,0,0,0.08)', swatchEdge: 'rgba(0,0,0,0.35)',
};

// Text in lines no wider than max: broken after a space or a comma, and inside a word only where the word is wider
// than a whole line. A colour setting's swatches come first. Returns [{ swatches, text, w }].
function vsWrap(text, max, measure, font, swatches) {
  const step = VS_SHOT.swatch + VS_SHOT.swatchGap;
  const words = [];
  for (const word of String(text).match(/[^ ,]*[ ,]*/g) || []) {
    if (!word) continue;
    if (measure(font, word.trimEnd()) <= max) { words.push(word); continue; }
    let part = '';
    for (const ch of word) {
      if (part && measure(font, part + ch) > max) { words.push(part); part = ''; }
      part += ch;
    }
    if (part) words.push(part);
  }
  const lines = [];
  let line = { swatches: [], text: '' };
  const width = l => l.swatches.length * step + (l.text ? measure(font, l.text.trimEnd()) : 0);
  const empty = l => !l.swatches.length && !l.text;
  for (const c of swatches || []) {
    if (!empty(line) && (line.swatches.length + 1) * step > max) { lines.push(line); line = { swatches: [], text: '' }; }
    line.swatches.push(c);
  }
  for (const word of words) {
    const next = { swatches: line.swatches, text: line.text + word };
    if (!empty(line) && width(next) > max) { lines.push(line); line = { swatches: [], text: word }; }
    else line = next;
  }
  if (!empty(line) || !lines.length) lines.push(line);
  for (const l of lines) { l.text = l.text.trimEnd(); l.w = width(l); }
  return lines;
}

// The groups in columns, in their order: the tallest column as short as it can be, then the columns as even as they
// can be, and a column left empty (fewer groups than columns) at the right. [[first, end), ...] per column.
function vsColumns(heights, columns) {
  const n = heights.length;
  const sum = [0];
  for (const h of heights) sum.push(sum[sum.length - 1] + h);
  const better = (a, b) => a[0] < b[0] - 1e-9 || (Math.abs(a[0] - b[0]) <= 1e-9 && a[1] < b[1] - 1e-9);
  const best = [], cut = [];
  for (let k = 0; k <= columns; k++) { best.push(new Array(n + 1).fill([Infinity, Infinity])); cut.push(new Array(n + 1).fill(0)); }
  best[0][0] = [0, 0];
  for (let k = 1; k <= columns; k++)
    for (let i = 0; i <= n; i++)
      for (let j = 0; j <= i; j++) {
        const h = sum[i] - sum[j], before = best[k - 1][j];
        const here = [Math.max(before[0], h), before[1] + h * h];
        if (better(here, best[k][i])) { best[k][i] = here; cut[k][i] = j; }
      }
  const out = [];
  for (let k = columns, i = n; k >= 1; k--) { const j = cut[k][i]; out.unshift([j, i]); i = j; }
  return out.filter(([a, b]) => b > a).concat(out.filter(([a, b]) => b <= a).map(() => [n, n]));
}

// Every piece of the picture in CSS pixels: { width, height, ops }, ops drawn in order: 'rect' (the background),
// 'text' (its top, its line's height, font and colour), 'swatch' and 'rule' (a row's line under it).
function vsLayout(groups, head, measure) {
  const S = VS_SHOT;
  const inner = S.width - 2 * S.padX;
  const colW = (inner - (S.columns - 1) * S.gap) / S.columns;
  const cellW = colW - 2 * S.cellPad;
  const valueMax = measure(S.value.font, '0'.repeat(S.valueChars));
  const text = (x, y, h, t, style) => ({ t: 'text', x, y, h, text: t, font: style.font, fill: style.fill });
  // Each group a block of its own, placed from its top left: its heading, then its rows.
  const blocks = groups.filter(g => g.rows.length).map(g => {
    const ops = [];
    let y = 0;
    for (const l of vsWrap(g.title, colW, measure, S.group.font)) { ops.push(text(0, y, S.group.line, l.text, S.group)); y += S.group.line; }
    y += 4;
    for (const r of g.rows) {
      const whole = vsWrap(r.text, Infinity, measure, S.value.font, r.colours)[0].w;
      const vw = Math.min(valueMax, whole);
      const values = vsWrap(r.text, vw, measure, S.value.font, r.colours);
      const labels = vsWrap(r.label, Math.max(40, cellW - S.cellGap - vw), measure, S.label.font);
      const top = y + S.rowPad;
      labels.forEach((l, i) => ops.push(text(S.cellPad, top + i * S.rowLine, S.rowLine, l.text, S.label)));
      values.forEach((l, i) => {
        const ly = top + i * S.rowLine;
        let x = S.cellPad + cellW - l.w;
        for (const c of l.swatches) {
          ops.push({ t: 'swatch', x, y: ly + (S.rowLine - S.swatch) / 2, size: S.swatch, fill: c });
          x += S.swatch + S.swatchGap;
        }
        if (l.text) ops.push(text(x, ly, S.rowLine, l.text, S.value));
      });
      y = top + Math.max(labels.length, values.length) * S.rowLine + S.rowPad;
      ops.push({ t: 'rule', x: 0, y, w: colW });
      y += 1;
    }
    return { ops, h: y };
  });
  const ops = [];
  let y = S.padY;
  ops.push(text(S.padX, y, S.title.line, 'AgOpenWeb – ' + tr('View All Settings'), S.title));
  y += S.title.line + 2;
  const sub = [tr('Vehicle') + ': ' + (head.vehicle || '—'), tr('Tool') + ': ' + (head.tool || '—'),
    head.version ? tr('Version {version}', { version: head.version }) : '', head.when].filter(Boolean).join('   ·   ');
  for (const l of vsWrap(sub, inner, measure, S.sub.font)) { ops.push(text(S.padX, y, S.sub.line, l.text, S.sub)); y += S.sub.line; }
  y += 12;
  let tallest = 0;
  vsColumns(blocks.map(b => b.h + S.sectionGap), S.columns).forEach(([first, end], c) => {
    const x = S.padX + c * (colW + S.gap);
    let cy = 0;
    for (const b of blocks.slice(first, end)) {
      for (const op of b.ops) ops.push(Object.assign({}, op, { x: op.x + x, y: op.y + y + cy }));
      cy += b.h + S.sectionGap;
    }
    tallest = Math.max(tallest, cy - (end > first ? S.sectionGap : 0));
  });
  const height = Math.ceil(y + tallest + S.padY);
  ops.unshift({ t: 'rect', x: 0, y: 0, w: S.width, h: height, fill: S.background });
  return { width: S.width, height, ops };
}

// What went wrong, in a few words for the status line and the app's log.
function vsWhy(err) {
  const why = err && err.message ? String(err.message) : String(err || '');
  return (why || 'no reason given').replace(/\s+/g, ' ').trim().slice(0, 160);
}

// Where to scroll the list so a group's heading is at its top, in the list's own pixels (what scrollTop counts). The
// rects are in screen pixels when the panel is zoomed (UI size, CSS zoom: current Chromium and WebKit), in its own
// pixels in older WebKit; the list's rect against its own height says which. Taken as own pixels, a group was scrolled
// past by the zoom's share of its place: at UI size 130 % a group low in a column went to the bottom of the list.
function vsScrollTo(groupTop, listTop, listRectHeight, listOwnHeight, scrollTop) {
  const k = listOwnHeight > 0 && listRectHeight > 0 ? listRectHeight / listOwnHeight : 1;
  return Math.max(0, Math.round((groupTop - listTop) / k + scrollTop - 4));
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
      const list = vsTree.getBoundingClientRect();
      vsTree.scrollTop = vsScrollTo(sec.getBoundingClientRect().top, list.top, list.height, vsTree.offsetHeight, vsTree.scrollTop);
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

// The picture drawn piece by piece as vsLayout places it, on a canvas 1.5 times its CSS size, then a PNG.
async function vsPicture() {
  const head = vsHead();
  const canvas = document.createElement('canvas');
  const ctx = canvas.getContext('2d');
  if (!ctx) throw new Error('no 2D canvas');
  const measure = (font, t) => { ctx.font = font; return ctx.measureText(t).width; };
  const pic = vsLayout(vsGroups(config), head, measure);
  canvas.width = Math.round(pic.width * VS_SHOT.scale);
  canvas.height = Math.round(pic.height * VS_SHOT.scale);
  ctx.setTransform(VS_SHOT.scale, 0, 0, VS_SHOT.scale, 0, 0);
  ctx.textBaseline = 'middle';
  for (const op of pic.ops) {
    if (op.t === 'rect') { ctx.fillStyle = op.fill; ctx.fillRect(op.x, op.y, op.w, op.h); }
    else if (op.t === 'text') { ctx.font = op.font; ctx.fillStyle = op.fill; ctx.fillText(op.text, op.x, op.y + op.h / 2); }
    else if (op.t === 'swatch') {
      ctx.fillStyle = op.fill; ctx.fillRect(op.x, op.y, op.size, op.size);
      ctx.strokeStyle = VS_SHOT.swatchEdge; ctx.lineWidth = 1 / VS_SHOT.scale;
      ctx.strokeRect(op.x + 0.5 / VS_SHOT.scale, op.y + 0.5 / VS_SHOT.scale, op.size - 1 / VS_SHOT.scale, op.size - 1 / VS_SHOT.scale);
    } else if (op.t === 'rule') { ctx.fillStyle = VS_SHOT.rule; ctx.fillRect(op.x, op.y, op.w, 1); }
  }
  const blob = await new Promise(res => canvas.toBlob(res, 'image/png'));
  if (!blob) throw new Error('the canvas gave no PNG (' + canvas.width + ' x ' + canvas.height + ' px)');
  return { blob, head };
}

let vsBusy = false;
function vsSetBusy(on) {
  vsBusy = on;
  for (const id of ['vs-copyimg', 'vs-saveimg', 'vs-savetxt']) document.getElementById(id).disabled = on;
}
// The line under the buttons, in a box of its own so it stands out from the list: green with a tick when a file is
// saved or the picture copied ('ok'), red when it failed ('bad'), plain while it works.
function vsSay(text, saved, state) {
  vsStatus.textContent = text;
  vsStatus.className = 'vs-status' + (text ? ' vs-' + (state || 'busy') : '');
  vsSaved = saved || null;
  vsDownload.hidden = !vsSaved;
}
// Why a picture failed goes to the app's log too, so a bug report says it (a page note: it changes nothing).
function vsTell(what, err) {
  const why = vsWhy(err);
  try { transport.send('diag.page|View All Settings: ' + what + ': ' + why); } catch (_) { /* no link: not said */ }
  return why;
}

// Saved on the host, in the data folder's AllSettings folder: only the screen in control writes there, as every
// change (an observer is told so).
async function vsSave(name, body) {
  const q = new URLSearchParams({ name, client: myClientId || '' });
  let res, reply = null;
  try {
    res = await fetch('/all-settings/save?' + q, { method: 'POST', body });
    if (res.ok) reply = await res.json();
  } catch (err) {
    vsSay(tr('Could not save {name}: {why}', { name, why: vsTell('could not save ' + name, err) }), null, 'bad');
    return false;
  }
  if (res.status === 403) { vsSay(tr('View only: another screen has control'), null, 'bad'); return false; }
  if (!reply || !reply.file) {
    const why = reply && reply.refusal ? reply.refusal : 'HTTP ' + res.status;
    vsSay(tr('Could not save {name}: {why}', { name, why: vsTell('could not save ' + name, why) }), null, 'bad');
    return false;
  }
  vsSay(tr("Saved as {file} in AgOpenWeb's AllSettings folder", { file: reply.file }), reply.file, 'ok');
  return true;
}

document.getElementById('vs-copyimg').addEventListener('click', async e => {
  e.stopPropagation();
  if (vsBusy || !config) return;
  if (!navigator.clipboard || typeof navigator.clipboard.write !== 'function' || typeof ClipboardItem === 'undefined') {
    vsSay(tr('This screen cannot copy a picture: use Save Image'), null, 'bad');
    return;
  }
  vsSetBusy(true); vsSay(tr('Making the picture…'));
  try {
    // The promise goes in at once, inside the tap: a browser may refuse a write that starts after the picture is made.
    const made = vsPicture().then(p => p.blob);
    await navigator.clipboard.write([new ClipboardItem({ 'image/png': made })]);
    vsSay(tr('Picture copied: paste it (Ctrl+V) in a message'), null, 'ok');
  } catch (err) {
    vsSay(tr('This screen cannot copy a picture ({why}): use Save Image', { why: vsTell('could not copy the picture', err) }), null, 'bad');
  }
  finally { vsSetBusy(false); }
});
document.getElementById('vs-saveimg').addEventListener('click', async e => {
  e.stopPropagation();
  if (vsBusy || !config) return;
  vsSetBusy(true); vsSay(tr('Making the picture…'));
  try {
    let made;
    try { made = await vsPicture(); }
    catch (err) {
      vsSay(tr('Could not make the picture: {why}', { why: vsTell('could not make the picture', err) }), null, 'bad');
      return;
    }
    await vsSave(vsFileName(made.head, 'png'), made.blob);
  } finally { vsSetBusy(false); }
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
