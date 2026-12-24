// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

// The app's own window closing on Windows (fork only): the box with Exit, Switch Off the Computer and Cancel, the count
// once the tractor's power is gone, and App Settings › This Computer. The steps are the window's (WindowExit): it says
// what to show over its message channel, and hears what was pressed. In a browser there is no channel, and in the window
// on macOS and Linux nothing asks, so the box never shows there.
//
// A button is only pressed by a press and a release on it, the press at least XB_DEAD_MS after what is shown changed: a
// second tap of the finger that got here, or one meant for what was under the box, does nothing. Escape is Cancel; every
// other key is kept from the page behind it.
const appWindow = window.external && typeof window.external.sendMessage === 'function'
  && typeof window.external.receiveMessage === 'function' ? window.external : null;
const XB_DEAD_MS = 700;

if (appWindow) {
  const box = document.getElementById('exitbox');
  const offNote = document.getElementById('xb-off');
  const offText = offNote.textContent;
  const steps = [...box.querySelectorAll('.xb-step')];
  let step = null;     // the step shown, null while the box is not
  let since = 0;       // when it came up
  let pressed = null;  // the button the finger is on
  let toSay = false;   // shown, and the window not told yet

  function show(name) {
    if (step === name) return;
    release();
    step = name;
    since = performance.now();
    for (const s of steps) s.classList.toggle('on', s.dataset.step === name);
    if (box.hidden && document.activeElement) document.activeElement.blur(); // no typing into a field behind it
    box.hidden = !name;
  }

  function release() {
    if (pressed) pressed.classList.remove('down');
    pressed = null;
  }

  // Only what is in sight counts as shown: with the window behind the taskbar, the count stands still.
  function said() {
    toSay = !!step;
    if (!toSay || document.visibilityState === 'hidden') return;
    toSay = false;
    appWindow.sendMessage('exit|shown');
  }
  document.addEventListener('visibilitychange', () => { if (toSay) said(); });

  // Why the computer can't be switched off now, in the button's own second line, so no button moves.
  function note(why) {
    offNote.classList.toggle('warn', !!why);
    offNote.textContent = why === 'autosteer' ? tr('Switch AutoSteer off first')
      : why === 'moving' ? tr('Stop the tractor first') : tr(offText);
  }

  appWindow.receiveMessage(m => {
    const [what, arg, more] = String(m).split('|');
    if (what !== 'exit') return;
    if (arg === 'ask') { note(null); show('ask'); said(); }
    else if (arg === 'blocked') { note(more); show('ask'); since = performance.now(); }
    else if (arg === 'confirm') show('sure');
    else if (arg === 'power') {
      if (step !== 'power') Sounds.play(0);
      show('power');
      document.getElementById('xb-left').textContent = tr('{n} s', { n: more });
      said();
    } else if (arg === 'saving') {
      document.getElementById('xb-saving').textContent = more === 'off'
        ? tr('Then this computer switches off.') : tr('The computer stays on.');
      show('saving');
    } else if (arg === 'gone') { toSay = false; show(null); }
  });

  box.addEventListener('pointerdown', e => {
    e.stopPropagation();
    release();
    if (!e.isPrimary || e.button !== 0 || performance.now() - since < XB_DEAD_MS) return;
    pressed = e.target.closest('.xb-btn');
    if (pressed) pressed.classList.add('down');
  });
  box.addEventListener('pointercancel', release);
  // A click comes to the button only when the release was on it too.
  box.addEventListener('click', e => {
    e.stopPropagation();
    const btn = e.target.closest('.xb-btn');
    const ok = btn && btn === pressed;
    release();
    if (ok) appWindow.sendMessage(btn.dataset.send);
  });
  window.addEventListener('keydown', e => {
    if (!step) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    if (e.key === 'Escape' && !e.repeat && (step === 'ask' || step === 'sure')) appWindow.sendMessage('exit|cancel');
  }, true);
}

// App Settings › This Computer › Switch Off When the Power Goes. Kept by the window (PowerGone): only it answers, on a
// Windows computer with a battery, so everywhere else the setting stays hidden. The button shows what the window answers,
// not what was pressed.
if (appWindow) {
  const btn = document.getElementById('as-power-btn');
  appWindow.receiveMessage(m => {
    if (m !== 'poweroff|1' && m !== 'poweroff|0') return;
    document.getElementById('as-power').hidden = false;
    btn.classList.toggle('active', m === 'poweroff|1');
  });
  btn.addEventListener('pointerdown', e => {
    e.stopPropagation();
    appWindow.sendMessage('poweroff|' + (btn.classList.contains('active') ? '0' : '1'));
  });
  appWindow.sendMessage('poweroff|state');
}
