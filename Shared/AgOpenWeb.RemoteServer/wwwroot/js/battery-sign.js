// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

// The battery of the device AgOpenWeb runs on, in the status bar (fork only): how full it is and in per cent, a bolt
// while the charger is there, all of it red while it is not (a plug shaken loose in the cab shows before the tablet goes
// off). Another device's browser shows the same battery, not its own. Hidden with no battery (statusBar.battery null).
const BATTERY_FILL_PX = 23; // the fill's width when full (index.html, #sb-battfill)

function renderBatterySign(s) {
  const sign = document.getElementById('sb-batt'), b = s.battery;
  if (sign.hidden === !!b) sign.hidden = !b;
  if (!b) return;
  const text = b.percent + '%', pct = document.getElementById('sb-battpct');
  if (pct.textContent !== text) {
    pct.textContent = text;
    document.getElementById('sb-battfill').setAttribute('width', (BATTERY_FILL_PX * b.percent / 100).toFixed(1));
  }
  sign.classList.toggle('nocharger', !b.onCharger);
}
