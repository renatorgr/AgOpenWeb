// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// Buttons locked while the tractor moves or steers (fork only; Renato, 29 Dec 2026: the buttons that must not be pressed
// while the tractor drives or works, locked against touches by mistake). Most of the page acts on pointerdown, so a bump
// of the hand on the glass is a press. Two levels, marked in index.html:
//   data-mv="stop"   only standing still (2 km/h or less) with AutoSteer off: what changes the set-up or the field, or
//                    deletes (a field closed, another profile, the steer wizard, a line or a boundary deleted, ...);
//   data-mv="steer"  not with AutoSteer on: what changes the line or the turn AutoSteer follows (another line, contour,
//                    a new AB line, the headland), all of it normal while driving by hand, as a line is recorded;
//   data-mv="free"   never locked, inside a marked element (a dialog's Cancel).
// The nearest mark wins, so a "stop" may sit inside a "steer" (Delete in the Tracks dialog) and a "free" inside either.
// A panel's header (back, close) and its tabs are never locked (.ln-hdr, .cfg-tabs, .fb-tabs, .dlg-buttons). data-mv-onlyon: only
// turning the toggle on is locked; while it shows on (class on or active) it can always be turned off (Free Drive).
// 2 km/h is the official's walking pace (the card drawer in js/card-pane.js, the hotkeys that open a screen, #1246).
// Everything that stops or corrects the machine (AutoSteer, the sections, the U-turn, the nudges) has no mark.
// A locked control is greyed (css/fork-extras.css, by the body's mv-moving / mv-steering classes) and a press on it does
// nothing but say why: the listeners below are on the window's capture, before any handler of the page. The hotkeys
// (runHotkey) and a tap on the tractor (vehicleTap) ask the same levels. Screen & Alerts › Lock Buttons While Moving
// (display.lockWhileMoving, on by definition) switches all of it off. The page only, as the official's own rules while
// moving: nothing is refused by the host.

const MoveLock = (() => {
  const WALKING_KMH = 2;
  const HINT_MS = 1500;                              // one hint at most in this time: a bumpy field presses again and again
  const FREE_CLASSES = ['ln-hdr', 'cfg-tabs', 'fb-tabs', 'dlg-buttons'];
  const CLASS_LEVELS = { 'flg-del': 'stop' };        // controls the page makes itself (a flag's delete in the Flags list)
  // The hotkeys by their action (the rest stop or correct the machine): the three that open a screen are refused by
  // map-input.js too, by speed only before (#1246's lastTick had no AutoSteer); the next line is AutoSteer's line.
  const HOTKEY_LEVELS = { CycleLines: 'steer', FieldMenu: 'stop', VehicleSettings: 'stop', SteerWizard: 'stop' };
  let hintAt = -Infinity, shown = '';

  const enabled = () => !(typeof config !== 'undefined' && config && config.display && config.display.lockWhileMoving === false);
  // Moving and steering now, from the last Tick (lastTick.speed in m/s, + backwards too; op as the Tick says).
  function now() {
    const t = typeof lastTick !== 'undefined' ? lastTick : null;
    if (!enabled() || !t) return { moving: false, steering: false };
    return { moving: Math.abs(t.speed || 0) * 3.6 > WALKING_KMH, steering: !!(t.op && t.op.autoSteer) };
  }
  // The level of the control an event landed on: the nearest mark up its parents, or null.
  function levelOf(el) {
    for (let n = el; n && n.getAttribute; n = n.parentElement) {
      const cl = n.classList;
      if (cl && FREE_CLASSES.some(c => cl.contains(c))) return null;
      let mv = n.getAttribute('data-mv');
      if (!mv && cl) for (const c in CLASS_LEVELS) if (cl.contains(c)) { mv = CLASS_LEVELS[c]; break; }
      if (!mv) continue;
      if (mv === 'free') return null;
      if (n.hasAttribute('data-mv-onlyon') && cl && (cl.contains('on') || cl.contains('active'))) return null;
      return mv === 'stop' || mv === 'steer' ? mv : null;
    }
    return null;
  }
  // Why a control of this level is locked now, in the operator's words, or '' when it is not.
  function why(level, s = now()) {
    if (level === 'steer') return s.steering ? tr('Take AutoSteer off to use this') : '';
    if (level !== 'stop') return '';
    if (s.moving && s.steering) return tr('Stop, and take AutoSteer off, to use this');
    if (s.steering) return tr('Take AutoSteer off to use this');
    return s.moving ? tr('Stop to use this') : '';
  }
  function tell(text) {
    const t = performance.now();
    if (text === shown && t - hintAt < HINT_MS) return;
    hintAt = t; shown = text;
    // The toast, over the panels and the dialogs (the map's tap hint is under them, and says Esc cancels a drawing).
    if (typeof showToast === 'function') showToast(text, 2500);
  }
  // A press on a locked control goes no further: no handler of the page hears it, nothing is focused or opened. A box's
  // value changed when it is locked (typed before, left after) is not sent either: 'change' and 'input' stop here too.
  function refuse(e) {
    const text = why(levelOf(e.target));
    if (!text) return;
    e.stopImmediatePropagation();
    if (e.cancelable) e.preventDefault();
    if (e.type === 'pointerdown') tell(text);
  }
  for (const type of ['pointerdown', 'pointerup', 'mousedown', 'mouseup', 'click', 'dblclick', 'contextmenu',
    'change', 'input'])
    addEventListener(type, refuse, true);
  // A box focused anyway (a pen Chromium does not take for the primary pointer focuses on its own way, the Tab key) lets
  // go of the focus at once, as the on-screen keyboard's keys give it back (js/osk.js).
  addEventListener('focusin', e => {
    const el = e.target, text = el && el.blur ? why(levelOf(el)) : '';
    if (!text) return;
    el.blur();
    tell(text);
  }, true);
  // The greying follows the Tick, from js/frame.js at 4 Hz (enough to see: a press is judged on its own, by the Tick of
  // that moment). As the lock comes on, a box being typed in that it locks lets go of the focus: no more keys reach it
  // and the on-screen keyboard closes; what was typed is not sent ('change' is refused above).
  let lastClass = '';
  function refresh() {
    const s = now(), c = (s.moving ? 'm' : '') + (s.steering ? 's' : '');
    if (c === lastClass || typeof document === 'undefined' || !document.body) return;
    lastClass = c;
    document.body.classList.toggle('mv-moving', s.moving);
    document.body.classList.toggle('mv-steering', s.steering);
    const el = document.activeElement;
    if (el && el !== document.body && typeof el.blur === 'function' && why(levelOf(el), s)) el.blur();
  }
  return {
    WALKING_KMH, HOTKEY_LEVELS, levelOf, why, now, refresh, refuse,
    // For the page's own doors that are not a press on a marked control: says why and answers true when locked.
    refuses(level) { const text = why(level); if (text) tell(text); return !!text; },
    refusesHotkey(action) { return !!HOTKEY_LEVELS[action] && this.refuses(HOTKEY_LEVELS[action]); },
  };
})();
