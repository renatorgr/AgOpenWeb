// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

// The (i) beside a setting that works only with this fork's own board firmware (fork only; AiO_WEB in renatorgr/Boards):
// any other firmware takes no notice of it, and nothing on the page said so (an installer, 28 Dec 2026: "people could be
// using it but not getting it to work"). A tap opens a line under the setting's name that says what it needs, another tap
// closes it: a title would never show on a tablet. A new setting of this kind gets a text here and a button with
// `data-ownfw="<key>"` beside its name (`ownFwButton` in a panel built by a script).
const OWN_FIRMWARE = {
  // PGN 251 byte 10
  sideBalance: () => tr('Works only with the AiO_WEB firmware (github.com/renatorgr/Boards), 30 Nov 2026 or newer. With any other firmware it does nothing: leave it at 0.'),
  // PGN 252 byte 8, which every firmware reads, is the lower of the two; the other side's extra is PGN 251 byte 11
  minToMove: () => tr('Different values for right and left work only with the AiO_WEB firmware (github.com/renatorgr/Boards), 30 Nov 2026 or newer. With any other firmware both sides use the lower one: set both the same.'),
  // the positions of an AiO board on the implement, on UDP 9990
  implementGps: () => tr("Works only with the AiO_WEB firmware (github.com/renatorgr/Boards) on the implement's own AiO board, set to its Implement role."),
};

function ownFwButton(key) {
  return '<button type="button" class="ownfw" data-ownfw="' + key + '" aria-expanded="false" aria-label="' + esc(tr('Which firmware it needs')) + '"></button>';
}

document.addEventListener('click', e => {
  const b = e.target.closest && e.target.closest('[data-ownfw]');
  if (!b) return;
  e.preventDefault(); // beside a tick box, in its label: the tap is not the box's
  const row = b.closest('.as-caphdr, .nio-bcrow, label');
  const open = row.nextElementSibling && row.nextElementSibling.classList.contains('ownfw-note');
  if (open) row.nextElementSibling.remove();
  else {
    const note = document.createElement('div');
    note.className = 'ownfw-note';
    note.textContent = OWN_FIRMWARE[b.dataset.ownfw]();
    row.after(note);
  }
  b.setAttribute('aria-expanded', open ? 'false' : 'true');
});
