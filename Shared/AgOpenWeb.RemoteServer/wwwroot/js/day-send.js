// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// The day's work sent to the shared folder (fork only): its box on the Fork Extras page. The host (DaySendService) packs
// the day's files in zips and puts them in the shared folder's Work records folder, by a press here or each time a field
// is closed; it sends its state in the DaySend frame. The shared folder is the hand tests' (js/hand-tests.js): Find
// Drive Folder looks for it in this computer's cloud drives, as the Hand Tests window's button does.

const DaySend = (() => {
  const $ = id => document.getElementById(id);
  let state = null;

  function render() {
    const s = state || {};
    const folder = s.folder || '';
    $('ds-folder').textContent = folder ? folder + ' › ' + (s.sub || 'Work records') : tr('none (find it, or set it in Hand Tests)');
    $('ds-folder').classList.toggle('ds-none', !folder);
    const auto = $('ds-auto');
    auto.textContent = s.auto ? tr('On') : tr('Off');
    auto.classList.toggle('on', !!s.auto);
    $('ds-find').hidden = !!folder;
    const now = $('ds-now');
    now.disabled = !folder || !!s.busy;
    now.textContent = s.busy ? tr('Sending…') : tr('Send Today\'s Work Now');
    $('ds-daylogs').hidden = typeof extraOn !== 'function' || extraOn(FX.DAY_LOGS);
    $('ds-status').textContent = s.status || '';
    $('ds-status').classList.toggle('ds-bad', /^Not sent|^No shared folder/.test(s.status || ''));
    $('ds-status').classList.toggle('send-ok', /^Sent /.test(s.status || '')); // a send that went: the green box
    const last = s.last;
    $('ds-last').textContent = last
      ? tr('Last sent {at}: {day}, {files}', { at: last.at, day: last.day, files: (last.names || []).join(', ') })
      : '';
  }

  function set(v) { state = v; render(); }

  function on(id, f) {
    $(id).addEventListener('pointerdown', e => { e.stopPropagation(); if (!$(id).disabled) f(); });
    $(id).addEventListener('click', e => { if (e.detail === 0 && !$(id).disabled) f(); }); // Enter on the button
  }
  on('ds-auto', () => transport.send('daysend.auto|' + (state && state.auto ? '0' : '1')));
  on('ds-now', () => transport.send('daysend.now'));
  on('ds-find', () => transport.send('handtest.findFolder'));
  render();

  return { set, render };
})();
