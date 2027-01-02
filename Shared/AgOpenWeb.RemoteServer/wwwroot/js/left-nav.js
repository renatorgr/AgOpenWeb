// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// The left nav and its menu panels (open, close, chain).

// ---- left nav — config/settings panels via the config bridge ----
// Vertical button bar; each button toggles a non-modal panel (only one open at a
// time). Panels READ from the config frame (or existing frames, e.g. units =
// Status.isMetric) and WRITE via `config.set|key:value` (needs control; the host applies it
// to ConfigurationStore). Grows one entry per sub-phase.
// Navigation: top-level buttons open a panel; sub-panels (vehicle/tool config) are
// reached from the hub and carry a Back button. One panel open at a time.
const LN_NAV_PANELS = ['screenalerts', 'tools', 'rollcorr', 'tractorturn', 'fieldtools', 'fieldbuilder', 'offsetfix', 'importtracks', 'recpath', 'boundarymenu', 'boundaryplayer', 'kmlboundary', 'vehtoolhub', 'vehiclecfg', 'toolcfg', 'autosteercfg', 'networkio', 'ntripsettings', 'rollturn', 'systemdata', 'ntripprofiles', 'ntripeditor', 'smartwas', 'linetune', 'fieldops', 'fieldsandjobs', 'newfield', 'fromexisting', 'isoimport', 'kmlimport', 'resumejob', 'agsettings', 'agupload', 'agdownload', 'filemenu', 'appsettings', 'language', 'viewsettings', 'logviewer', 'hotkeys', 'help', 'about', 'bugreport'];
// Watch-the-tractor panels opt OUT of the light-dismiss scrim — the map must stay
// interactive (pan/zoom to follow the tractor while capturing). They close only via
// the header (Back / ✕).
// The bug report panel too: leave it open while driving and press the button the
// moment a problem shows, since the dump holds only the last 60 s of GPS data.
// boundarymenu: the map stays live beside it, to pick an obstacle's row by tapping it.
// rollturn, tractorturn: the map stays live while the implement or the tractor is turned round for its roll zero (fork only).
const NO_SCRIM = new Set(['smartwas', 'linetune', 'recpath', 'boundaryplayer', 'boundarymenu', 'fieldbuilder', 'bugreport', 'ntripsettings', 'ntripprofiles', 'ntripeditor', 'rollturn', 'tractorturn']);
const lnScrim = document.getElementById('ln-scrim');
// The panels whose settings belong to the vehicle and implement profiles.
const PROFILE_PANELS = ['vehiclecfg', 'toolcfg', 'autosteercfg'];
function lnCloseAll() {
  if (mapTap && mapTap.bmTool) endMapTap(); // the boundary menu's circle taps end with it
  lnStopLineTune();
  if (typeof AogImport !== 'undefined') AogImport.closing(); // its list, and a .zip's files, go with the panel (fork only)
  if (PROFILE_PANELS.some(id => document.getElementById(id).classList.contains('open'))) {
    // A box still being typed in sends its value when it loses focus, after this tap: blur it
    // first so the value is in before the save (as Save Profile does).
    const a = document.activeElement;
    if (a instanceof HTMLInputElement || a instanceof HTMLTextAreaElement) a.blur();
    if (cfgEditedSinceOpen) saveProfile();
  }
  cfgEditedSinceOpen = false;
  for (const id of LN_NAV_PANELS) document.getElementById(id).classList.remove('open');
  lnScrim.classList.remove('open');
  document.getElementById('ln-screenalerts').classList.remove('active');
  document.getElementById('ln-vehicle').classList.remove('active');
  document.getElementById('ln-autosteer').classList.remove('active');
  document.getElementById('ln-network').classList.remove('active');
  document.getElementById('ln-fieldops').classList.remove('active');
  document.getElementById('ln-filemenu').classList.remove('active');
  document.getElementById('ln-tools').classList.remove('active');
  document.getElementById('ln-fieldtools').classList.remove('active');
}
// Tune on Line moves the line and steers with the values it tries while it runs (Waiting, Measuring): its panel
// going (its ✕ or Back, another menu opened) stops the run, so nothing changes the steering with its status and
// its Stop out of sight. Only the screen in control sends it (another's would be dropped). Fork only (Sourcery on
// the review copy of official #805). Sent whatever the last Status frame said: a run started just before the
// panel closed is not in it yet, and the host's stop changes nothing outside a run (a value found still waits
// for its answer; Sourcery on fork #642).
function lnStopLineTune() {
  if (!document.getElementById('linetune').classList.contains('open')) return;
  if (iHoldControl) transport.send('linetune.stop');
}
// Panels that show fields, jobs, tracks or profiles from disk. The host reads those lists when
// they change, not in its loop (#604); opening one asks it to read them again, which also shows
// a folder copied in by hand. (The Import folder's pickers ask with import.scan, #603.)
const LIST_PANELS = new Set(['fieldops', 'fieldsandjobs', 'newfield', 'fromexisting', 'resumejob',
  'agupload', 'agdownload', 'importtracks', 'ntripprofiles', 'ntripeditor', 'vehtoolhub']);
function lnOpen(panelId, navBtnId, onOpen) {
  // A panel of a part the installer locked is not opened (fork only, js/installer-lock.js; the host refuses its commands too).
  if (typeof installerLockRefuses === 'function' && installerLockRefuses(panelId)) return;
  // Opening a menu leaves an AB line being drawn on the map, like Esc (#399).
  if (abFlow === 'straight' || abFlow === 'curve') abCancel();
  lnCloseAll();
  document.getElementById(panelId).classList.add('open');
  if (!NO_SCRIM.has(panelId)) lnScrim.classList.add('open'); // transparent light-dismiss
  if (navBtnId) document.getElementById(navBtnId).classList.add('active');
  if (LIST_PANELS.has(panelId)) transport.send('lists.refresh');
  if (onOpen) onOpen();
}
// Outside tap on the scrim closes the chain and is CONSUMED (stopPropagation keeps the
// map from panning / the background from actuating).
lnScrim.addEventListener('pointerdown', e => { e.stopPropagation(); lnCloseAll(); });
for (const id of LN_NAV_PANELS) document.getElementById(id).addEventListener('pointerdown', e => e.stopPropagation());
document.getElementById('ln-screenalerts').addEventListener('pointerdown', e => {
  e.stopPropagation();
  if (document.getElementById('screenalerts').classList.contains('open')) lnCloseAll();
  else lnOpen('screenalerts', 'ln-screenalerts', populateScreenAlerts);
});
document.getElementById('ln-vehicle').addEventListener('pointerdown', e => {
  e.stopPropagation();
  const anyOpen = ['vehtoolhub', 'vehiclecfg', 'toolcfg'].some(id => document.getElementById(id).classList.contains('open'));
  if (anyOpen) lnCloseAll(); else lnOpen('vehtoolhub', 'ln-vehicle', refreshHub);
});
document.getElementById('ln-autosteer').addEventListener('pointerdown', e => {
  e.stopPropagation();
  if (document.getElementById('autosteercfg').classList.contains('open')) lnCloseAll();
  else lnOpen('autosteercfg', 'ln-autosteer', () => {
    // Always open collapsed (left pane only).
    asPanel.classList.remove('expanded');
    document.getElementById('as-expand').textContent = tr('▶ Full');
    populateAutoSteer(true);
  });
});
document.getElementById('ln-network').addEventListener('pointerdown', e => {
  e.stopPropagation();
  if (document.getElementById('networkio').classList.contains('open')) lnCloseAll();
  else lnOpen('networkio', 'ln-network', renderNetworkIo);
});
document.getElementById('ln-fieldops').addEventListener('pointerdown', e => {
  e.stopPropagation();
  const anyOpen = ['fieldops', 'fieldsandjobs', 'newfield'].some(id => document.getElementById(id).classList.contains('open'));
  if (anyOpen) lnCloseAll(); else lnOpen('fieldops', 'ln-fieldops', renderFieldOps);
});
document.getElementById('ln-tools').addEventListener('pointerdown', e => {
  e.stopPropagation();
  if (document.getElementById('tools').classList.contains('open')) lnCloseAll();
  else lnOpen('tools', 'ln-tools', renderToolsPanel);
});
// Tools fly-out items. Steer Wizard + Log Viewer reuse existing flows; Roll
// Correction is an inert placeholder (no command yet). The three chart buttons toggle their floating chart cards.
document.getElementById('tl-wizard').addEventListener('pointerdown', e => {
  e.stopPropagation(); lnCloseAll();
  if (typeof openSteerWizard === 'function') openSteerWizard();
});
// Log Viewer is a shortcut to the App Log Viewer (the File menu owns the same panel);
// track which parent opened it so Back returns to the right place.
let logViewerParent = 'filemenu';
document.getElementById('tl-logviewer').addEventListener('pointerdown', e => {
  e.stopPropagation(); logViewerParent = 'tools'; lnOpen('logviewer', 'ln-tools', renderLogViewer);
});
document.getElementById('lv-back').addEventListener('pointerdown', e => {
  e.stopPropagation();
  if (logViewerParent === 'tools') lnOpen('tools', 'ln-tools', renderToolsPanel);
  else lnOpen('filemenu', 'ln-filemenu');
});
// Roll Correction → the wizard's roll-cal piece as a standalone chain panel.
document.getElementById('tl-rollcorr').addEventListener('pointerdown', e => {
  e.stopPropagation(); lnOpen('rollcorr', 'ln-tools', renderRollCorr);
});
document.getElementById('rc-back').addEventListener('pointerdown', e => {
  e.stopPropagation(); lnOpen('tools', 'ln-tools', renderToolsPanel);
});
document.getElementById('rc-invert').addEventListener('pointerdown', e => {
  e.stopPropagation(); cfgSend('roll.isRollInvert', cfgGet('roll.isRollInvert') ? '0' : '1');
});
// Zero Roll, Vehicle › Roll's Zero Now and the steer wizard's: asked first, with both zeros, on a click. At a touch, a
// finger that scrolled the panel or slipped took the roll of that moment as level, at any speed, and nothing said so (the
// implement's own button did, in a slope test, 26 Dec 2026). Fork only: the host refuses it with the tractor moving.
// `send` is the steer wizard's own command.
function askRollZero(e, send) {
  e.stopPropagation();
  if (rollZeroOff()) return;
  const was = Number(cfgGet('roll.rollZero')) || 0, now = tick && Number.isFinite(tick.roll) ? tick.roll : 0;
  rollZeroAsk = send || (() => transport.send('roll.zeroCalibrate'));
  showConfirm(tr('Zero the tractor\'s roll?'),
    tr('Only with the tractor standing still on level ground: the roll it reads now becomes level. The zero goes from {was}° to about {v}°.',
      { was: was.toFixed(2), v: (was + now).toFixed(1) }), rollZeroAsk);
}
// The roll zeros are off while the tractor moves, and say why: Zero Roll, Zero Now, the steer wizard's and the implement's
// (js/network.js). A touch by mistake on the way still had its question to cancel (a tester, 27 Dec 2026). Moving is as the
// host has it, which still refuses the command: a fix at RollTurnZero.MaxSpeedKmh or more in the last
// TractorRollTurnZeroService.LevelRollWindowMs. A question open as the tractor drives off closes by itself.
const ROLL_STILL_KMH = 0.5, ROLL_STILL_MS = 1000;
let rollMovedAt = -Infinity, rollZeroAsk = null, rollZeroDrawnOff = false;
function rollZeroSample(t) { if (!(Math.abs(t.speed) * 3.6 < ROLL_STILL_KMH)) rollMovedAt = t.t; }   // from every Tick
function rollZeroOff() { return performance.now() - rollMovedAt < ROLL_STILL_MS; }
function rollZeroButton(b, words) {
  const off = rollZeroOff(), text = off ? tr('Stop to zero the roll') : words;
  b.disabled = off;
  if (b.textContent !== text) b.textContent = text;
}
function renderRollZeros() {
  const off = rollZeroOff();
  if (off !== rollZeroDrawnOff) {
    rollZeroDrawnOff = off;
    rollZeroButton(document.getElementById('rc-zero'), tr('Zero Roll'));
    rollZeroButton(document.getElementById('vc-rollzero'), tr('Zero Now'));
  }
  if (off && rollZeroAsk && _confirmCb === rollZeroAsk) {
    closeDialog();
    showToast(tr('The tractor is moving: the roll zero is not changed'));
  }
}
document.getElementById('rc-zero').addEventListener('click', e => askRollZero(e));
for (const b of document.querySelectorAll('.tl-chartbtn'))
  b.addEventListener('pointerdown', e => { e.stopPropagation(); toggleChart(b.dataset.chart); });
for (const b of document.querySelectorAll('.chart-x'))
  b.addEventListener('pointerdown', e => { e.stopPropagation(); setChartOpen(b.dataset.chart, false); });
// Field Tools fly-out.
document.getElementById('ln-fieldtools').addEventListener('pointerdown', e => {
  e.stopPropagation();
  const anyOpen = ['fieldtools', 'offsetfix'].some(id => document.getElementById(id).classList.contains('open'));
  if (anyOpen) lnCloseAll(); else lnOpen('fieldtools', 'ln-fieldtools');
});
// Field Tools work on the open field; without one, say so instead of asking (#305).
function requireField() {
  if (scene && scene.hasField) return true;
  showToast(tr('Open a field first'));
  return false;
}
document.getElementById('ft-deleteapplied').addEventListener('pointerdown', e => {
  e.stopPropagation();
  if (!requireField()) return;
  showConfirm(tr('Delete Applied Area'),
    tr('Delete all applied area coverage? This cannot be undone.'),
    () => transport.send('field.deleteApplied'));
});
document.getElementById('ft-offsetfix').addEventListener('pointerdown', e => {
  e.stopPropagation(); lnOpen('offsetfix', 'ln-fieldtools', renderOffsetFix);
});
document.getElementById('of-back').addEventListener('pointerdown', e => {
  e.stopPropagation(); lnOpen('fieldtools', 'ln-fieldtools');
});
document.getElementById('ft-importtracks').addEventListener('pointerdown', e => {
  e.stopPropagation(); lnOpen('importtracks', 'ln-fieldtools', renderImportTracks);
});
document.getElementById('it-back').addEventListener('pointerdown', e => {
  e.stopPropagation(); lnOpen('fieldtools', 'ln-fieldtools');
});
// Recorded Path.
document.getElementById('ft-recpath').addEventListener('pointerdown', e => {
  e.stopPropagation(); lnOpen('recpath', 'ln-fieldtools', renderRecPath);
});
document.getElementById('rp-back').addEventListener('pointerdown', e => {
  e.stopPropagation(); lnOpen('fieldtools', 'ln-fieldtools');
});
document.getElementById('rp-tab-rec').addEventListener('pointerdown', e => { e.stopPropagation(); recPathTab = 0; renderRecPath(); });
document.getElementById('rp-tab-play').addEventListener('pointerdown', e => { e.stopPropagation(); recPathTab = 1; renderRecPath(); });
document.getElementById('rp-start').addEventListener('pointerdown', e => { e.stopPropagation(); transport.send('recpath.start'); });
document.getElementById('rp-stop').addEventListener('pointerdown', e => { e.stopPropagation(); transport.send('recpath.stop'); });
document.getElementById('rp-save').addEventListener('pointerdown', e => {
  e.stopPropagation(); transport.send('recpath.save|' + document.getElementById('rp-name').value);
});
document.getElementById('rp-playbtn').addEventListener('pointerdown', e => { e.stopPropagation(); rnSend('recpath.play'); });
document.getElementById('rp-resume').addEventListener('pointerdown', e => { e.stopPropagation(); transport.send('recpath.cycleResume'); });
document.getElementById('rp-reverse').addEventListener('pointerdown', e => { e.stopPropagation(); transport.send('recpath.reverse'); });
// Boundary recording menu.
document.getElementById('ft-boundary').addEventListener('pointerdown', e => {
  e.stopPropagation(); if (!requireField()) return; transport.send('boundary.refresh'); lnOpen('boundarymenu', 'ln-fieldtools', renderBoundaryMenu);
});
document.getElementById('bm-back').addEventListener('pointerdown', e => { e.stopPropagation(); lnOpen('fieldtools', 'ln-fieldtools'); });
