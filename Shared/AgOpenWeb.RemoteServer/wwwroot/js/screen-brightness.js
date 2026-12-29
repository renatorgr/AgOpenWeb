// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

// Screen & Alerts › Screen Brightness (#731; ScreenBrightnessService on the host). System leaves the screen to the system,
// as always; Fixed holds one level, set with - and +, 10 % at a time from 10 % to 100 %, as AgOpenGPS's brightness buttons.
// The settings are the host's (config.display.screenBrightness*), so every screen shows the same; what the device can do
// and does now comes in each Status frame (statusBar.screenBrightness, null from a host without it). Only the built-in
// screen of a Windows tablet or laptop can be set; elsewhere the line under the buttons says so.
const SB_MODE = { SYSTEM: 0, FIXED: 1 };
const SB_MIN = 10, SB_MAX = 100;
const SB_ASKED_MS = 3000; // how long a level asked by - or + is shown before its Config frame comes back

let sbAsked = null, sbAskedAt = 0; // the level asked by - or + and not yet in a Config frame

for (const b of saPanel.querySelectorAll('.sa-bmode'))
  b.addEventListener('pointerdown', e => { e.stopPropagation(); cfgSend('display.brightnessMode', b.dataset.mode); });
for (const b of saPanel.querySelectorAll('.sa-bstep'))
  b.addEventListener('pointerdown', e => {
    e.stopPropagation();
    const level = screenBrightnessStep(screenBrightnessLevel(), +b.dataset.step);
    sbAsked = level;
    sbAskedAt = performance.now();
    cfgSend('display.brightness', level);
    populateScreenBrightness();
  });

// The level after one press of - or +: a step of 10, never under 10 % or over 100 %.
function screenBrightnessStep(level, step) {
  return Math.min(SB_MAX, Math.max(SB_MIN, Math.round(level / 10) * 10 + step));
}

function brightnessMode() {
  const d = config && config.display;
  return d && Number.isFinite(d.screenBrightnessMode) ? d.screenBrightnessMode : SB_MODE.SYSTEM;
}

// The level shown: the one just asked by - or +, else the host's.
function screenBrightnessLevel() {
  if (sbAsked != null && performance.now() - sbAskedAt < SB_ASKED_MS) return sbAsked;
  sbAsked = null;
  const d = config && config.display;
  return d && Number.isFinite(d.screenBrightness) ? d.screenBrightness : 80;
}

// The buttons, from the Config frame (populateScreenAlerts) and after a press.
function populateScreenBrightness() {
  const d = config && config.display;
  if (!d) return;
  if (sbAsked === d.screenBrightness) sbAsked = null; // the host has it
  const mode = brightnessMode();
  for (const b of saPanel.querySelectorAll('.sa-bmode')) b.classList.toggle('active', +b.dataset.mode === mode);
  const row = document.getElementById('sa-blevel');
  if (row.hidden === (mode === SB_MODE.FIXED)) row.hidden = mode !== SB_MODE.FIXED;
  const level = screenBrightnessLevel();
  document.getElementById('sa-bpct').textContent = level + '%';
  for (const b of saPanel.querySelectorAll('.sa-bstep'))
    b.disabled = screenBrightnessStep(level, +b.dataset.step) === level;
  renderScreenBrightness(statusBar);
}

function setBrightnessLine(id, text) {
  const el = document.getElementById(id);
  if (el.textContent !== text) el.textContent = text;
  if (el.hidden === !!text) el.hidden = !text;
}

// Why the level set here does nothing on this device, or nothing.
function screenBrightnessWarning(mode, b) {
  if (!b || mode === SB_MODE.SYSTEM) return '';
  if (!b.canSet) return tr("AgOpenWeb can't set this screen's brightness: only the built-in screen of a Windows tablet or laptop. Use the device's own brightness control.");
  if (b.systemAuto === true) return tr("Windows' own automatic brightness is on too: switch it off in Windows (Settings › System › Display).");
  return '';
}

// Every Status frame (renderStatusBar) and with the buttons: the warning, and the screen's brightness now.
function renderScreenBrightness(s) {
  const b = s ? s.screenBrightness : null;
  setBrightnessLine('sa-brightwarn', screenBrightnessWarning(brightnessMode(), b));
  setBrightnessLine('sa-brightnow', b && b.percent != null ? tr('Screen now {n}%', { n: b.percent }) : '');
}
