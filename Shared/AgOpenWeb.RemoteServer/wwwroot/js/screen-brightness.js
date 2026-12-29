// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

// Screen & Alerts › Screen Brightness (fork only; ScreenBrightnessService on the host). System leaves the screen to the
// system, as the official app does; Fixed holds one level (AgOpenGPS's + and - buttons); Follows Light sets it by the
// device's light sensor, between the level in the dark and the one in daylight. The settings are the host's
// (config.display.screenBrightness*); what the device has and does now comes in each Status frame
// (statusBar.screenBrightness, null from a host without it). The block is shown only where it works (Renato, 29 Dec
// 2026): on the screen of the computer AgOpenWeb runs on (a page from localhost, as each head's own web view opens it)
// and only when its brightness can be set; Follows Light only with a light sensor. A second screen (a phone's browser)
// would set the host's screen, not its own, so it doesn't show it. A way saved that the device can't do works as System
// on the host (ScreenBrightnessService), and System is the one lit here.
const SB_MODE = { SYSTEM: 0, FIXED: 1, FOLLOWS: 2 };

for (const b of saPanel.querySelectorAll('.sa-bmode'))
  b.addEventListener('pointerdown', e => { e.stopPropagation(); cfgSend('display.brightnessMode', b.dataset.mode); });
for (const b of saPanel.querySelectorAll('.sa-bpct'))
  b.addEventListener('pointerdown', e => { e.stopPropagation(); cfgSend(b.dataset.key, b.dataset.pct); });

function brightnessMode() {
  const d = config && config.display;
  return d && Number.isFinite(d.screenBrightnessMode) ? d.screenBrightnessMode : SB_MODE.SYSTEM;
}

// This page is on the screen of the computer AgOpenWeb runs on (each head's web view opens localhost).
function screenBrightnessHere() {
  return typeof location !== 'undefined' && ['localhost', '127.0.0.1', '[::1]'].includes(location.hostname);
}

// The way the host goes by: the one saved, or System where the device can't do it (as ScreenBrightnessService).
function screenBrightnessWay(b) {
  const mode = brightnessMode();
  if (!b || !b.canSet) return SB_MODE.SYSTEM;
  return mode === SB_MODE.FOLLOWS && !b.sensor ? SB_MODE.SYSTEM : mode;
}

// The levels lit, from the Config frame (populateScreenAlerts); the rest goes by what the device has (below).
function populateScreenBrightness() {
  const d = config && config.display;
  if (!d) return;
  const value = {
    'display.brightness': d.screenBrightness,
    'display.brightnessLow': d.screenBrightnessLow,
    'display.brightnessHigh': d.screenBrightnessHigh,
  };
  for (const b of saPanel.querySelectorAll('.sa-bpct')) b.classList.toggle('active', +b.dataset.pct === value[b.dataset.key]);
  renderScreenBrightness(typeof statusBar !== 'undefined' && statusBar ? statusBar : null);
}

function showRow(id, on) {
  const el = document.getElementById(id);
  if (el && el.hidden === on) el.hidden = !on;
}

function setLine(id, text) {
  const el = document.getElementById(id);
  if (!el) return;
  if (el.textContent !== text) el.textContent = text;
  if (el.hidden === !!text) el.hidden = !text;
}

// Why the brightness chosen is changed by Windows too, or nothing.
function screenBrightnessWarning(way, b) {
  if (!b || way === SB_MODE.SYSTEM) return '';
  if (b.systemAuto === true) return tr("Windows' own automatic brightness is on too: switch it off in Windows (Settings › System › Display).");
  return '';
}

// The light read now and the screen's brightness, as the host last saw them.
function screenBrightnessNow(b) {
  if (!b) return '';
  const parts = [];
  if (b.lux != null) parts.push(tr('Light {n} lux', { n: b.lux < 10 ? b.lux.toFixed(1) : Math.round(b.lux) }));
  if (b.percent != null) parts.push(tr('Screen {n}%', { n: b.percent }));
  return parts.join(' · ');
}

// Every Status frame (renderStatusBar) and with the buttons: the block where it works, the way lit, its rows and lines.
function renderScreenBrightness(s) {
  const b = s ? s.screenBrightness : null;
  const shown = !!(b && b.canSet) && screenBrightnessHere();
  showRow('sa-bright', shown);
  if (!shown) return;
  const way = screenBrightnessWay(b);
  for (const btn of saPanel.querySelectorAll('.sa-bmode')) {
    const mode = +btn.dataset.mode, can = mode !== SB_MODE.FOLLOWS || b.sensor;
    if (btn.hidden !== !can) btn.hidden = !can;
    btn.classList.toggle('active', mode === way);
  }
  showRow('sa-bfixed', way === SB_MODE.FIXED);
  showRow('sa-bdark', way === SB_MODE.FOLLOWS);
  showRow('sa-bday', way === SB_MODE.FOLLOWS);
  setLine('sa-brightwarn', screenBrightnessWarning(way, b));
  setLine('sa-brightnow', screenBrightnessNow(b));
}
