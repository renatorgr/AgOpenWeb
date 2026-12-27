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
//
// The press is the pointer's own, finger, pen or mouse, answered on its release, not on the click the browser may make
// of it. On the Panasonic FZ-G1 (27 Dec 2026, fork issue #805) none of the three buttons did anything: in Chrome a
// finger or a pen that moves a few millimetres while pressed is taken for dragging the box (pointercancel, and no click
// at all), and a press that was not the "primary" pointer was refused, which in Chromium on Windows is every pen press
// once a pen pointer was kept from an earlier one (a pen's release is sent as hovering), and a finger with a hand
// resting on the screen. So the buttons take no gesture of the browser's (touch-action: none, css/fork-extras.css), a
// long press opens no menu, the first pointer down on a button decides whatever else touches the screen, and a click
// on the button still answers when its release was never seen. Each press not taken says why in AgOpenWeb's log ("[Browser] … page: exit box: …"), and so
// does each answer sent.
const appWindow = window.external && typeof window.external.sendMessage === 'function'
  && typeof window.external.receiveMessage === 'function' ? window.external : null;
const XB_DEAD_MS = 700;
const XB_HELD_MS = 3000; // held longer, a press is a hand resting there or a release the system lost: another pointer may press

if (appWindow) {
  const box = document.getElementById('exitbox');
  const offNote = document.getElementById('xb-off');
  const offText = offNote.textContent;
  const steps = [...box.querySelectorAll('.xb-step')];
  let step = null;     // the step shown, null while the box is not
  let since = 0;       // when it came up
  let pressed = null;  // the button the finger, pen or mouse is on
  let pressedBy = null; // and that pointer
  let pressedAt = 0;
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
    pressedBy = null;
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

  // A line in AgOpenWeb's log, through the page's own link to the host. Never more than one for a press.
  const logLine = what => {
    try { transport.send('diag.page|exit box: ' + what); } catch { /* no link: nothing to tell */ }
  };
  const nameOf = btn => (btn.querySelector('b') || btn).textContent.trim();
  const by = e => ' (' + (e.pointerType || 'pointer') + (e.isPrimary === false ? ', not primary' : '') + ')';

  const answer = (btn, how) => {
    release();
    logLine(nameOf(btn) + ' pressed' + how);
    appWindow.sendMessage(btn.dataset.send);
  };

  box.addEventListener('pointerdown', e => {
    e.stopPropagation();
    // Another finger, the palm or the pen while one is held: the first one decides.
    if (pressed && e.pointerId !== pressedBy && performance.now() - pressedAt < XB_HELD_MS) return;
    release();
    const btn = e.target.closest('.xb-btn');
    if (!btn) return;
    if (e.button > 0) { logLine(nameOf(btn) + ': not the main button' + by(e)); return; }
    if (performance.now() - since < XB_DEAD_MS) { logLine(nameOf(btn) + ': pressed too soon after the box changed' + by(e)); return; }
    pressed = btn;
    pressedBy = e.pointerId;
    pressedAt = performance.now();
    pressed.classList.add('down');
  });
  // Where the pointer is let go, looked at there: a finger's release is sent to where it went down, wherever it is now.
  window.addEventListener('pointerup', e => {
    if (!pressed || e.pointerId !== pressedBy) return;
    const btn = pressed;
    const at = document.elementFromPoint(e.clientX, e.clientY);
    if (at && at.closest('.xb-btn') === btn) { answer(btn, by(e)); return; }
    release();
    logLine(nameOf(btn) + ': let go off the button' + by(e));
  }, true);
  window.addEventListener('pointercancel', e => {
    if (!pressed || e.pointerId !== pressedBy) return;
    logLine(nameOf(pressed) + ': the system took the press' + by(e));
    release();
  }, true);
  // The release never seen (a pen whose lift the system kept): the click on the same button answers.
  box.addEventListener('click', e => {
    e.stopPropagation();
    const btn = e.target.closest('.xb-btn');
    if (btn && btn === pressed) answer(btn, ' (click)');
  });
  box.addEventListener('contextmenu', e => { e.preventDefault(); e.stopPropagation(); });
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
