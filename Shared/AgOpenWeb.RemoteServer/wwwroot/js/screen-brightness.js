// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

// Screen & Alerts › Screen Brightness (fork only; ScreenBrightnessService on the host). System leaves the screen to the
// system, as the official app does; Fixed holds one level (AgOpenGPS's + and - buttons); Follows Light sets it by the
// device's light sensor, between the level in the dark and the one in daylight. The settings are the host's
// (config.display.screenBrightness*), so every screen shows the same; what the device has and does now comes in each Status
// frame (statusBar.screenBrightness, null from a host without it). Only a Windows computer with a light sensor follows
// the light; elsewhere the lines under the buttons say why nothing changes.
const SB_MODE = { SYSTEM: 0, FIXED: 1, FOLLOWS: 2 };

for (const b of saPanel.querySelectorAll('.sa-bmode'))
  b.addEventListener('pointerdown', e => { e.stopPropagation(); cfgSend('display.brightnessMode', b.dataset.mode); });
for (const b of saPanel.querySelectorAll('.sa-bpct'))
  b.addEventListener('pointerdown', e => { e.stopPropagation(); cfgSend(b.dataset.key, b.dataset.pct); });

function brightnessMode() {
  const d = config && config.display;
  return d && Number.isFinite(d.screenBrightnessMode) ? d.screenBrightnessMode : SB_MODE.SYSTEM;
}

// The buttons, from the Config frame (populateScreenAlerts).
function populateScreenBrightness() {
  const d = config && config.display;
  if (!d) return;
  const mode = brightnessMode();
  for (const b of saPanel.querySelectorAll('.sa-bmode')) b.classList.toggle('active', +b.dataset.mode === mode);
  const value = {
    'display.brightness': d.screenBrightness,
    'display.brightnessLow': d.screenBrightnessLow,
    'display.brightnessHigh': d.screenBrightnessHigh,
  };
  for (const b of saPanel.querySelectorAll('.sa-bpct')) b.classList.toggle('active', +b.dataset.pct === value[b.dataset.key]);
  showRow('sa-bfixed', mode === SB_MODE.FIXED);
  showRow('sa-bdark', mode === SB_MODE.FOLLOWS);
  showRow('sa-bday', mode === SB_MODE.FOLLOWS);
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

// Why the brightness chosen does nothing on this device, or nothing.
function screenBrightnessWarning(mode, b) {
  if (!b || mode === SB_MODE.SYSTEM) return '';
  if (!b.canSet) return tr("This screen's brightness can't be set from AgOpenWeb on this device.");
  if (mode === SB_MODE.FOLLOWS && !b.sensor) return tr('No light sensor found on this device: the brightness is left as it is.');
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

// Every Status frame (renderStatusBar) and with the buttons.
function renderScreenBrightness(s) {
  const b = s ? s.screenBrightness : null;
  setLine('sa-brightwarn', screenBrightnessWarning(brightnessMode(), b));
  setLine('sa-brightnow', screenBrightnessNow(b));
}
