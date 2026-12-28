// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

// The settings that work only with this fork's own board firmware (fork only; AiO_WEB in renatorgr/Boards): any other
// firmware takes no notice of them, and nothing on the page said so (an installer, 28 Dec 2026: "people could be using it
// but not getting it to work").
// Each has an (i) beside its name: a tap opens a line under the name that says what it needs, another tap closes it (a
// title would never show on a tablet). A new setting of this kind gets a text here and a button with `data-ownfw="<key>"`
// beside its name (`ownFwButton` in a panel built by a script).
// And those the steer module takes are locked while the module connected has another firmware or too old a build
// (`steerFirmware` in the Status frame, SteerFirmwareService; another firmware unlocks them by
// saying it takes them, `"aow":["steerSides"]`, Docs/WEB_CLIENT.md): the name `needfw`, the control `needfw-ctl`; what is shown
// in their place, `fw-one`. Not known, or no module heard: nothing is locked. The values are kept as they are.
const OWN_FIRMWARE = {
  // PGN 251 byte 10
  sideBalance: () => tr('Works only with the AiO_WEB firmware (github.com/renatorgr/Boards), 30 Nov 2026 or newer. With any other firmware it does nothing.')
    + steerFirmwareLine(),
  // PGN 252 byte 8, which every firmware reads, is the lower of the two; the other side's extra is PGN 251 byte 11
  minToMove: () => tr('Different values for right and left work only with the AiO_WEB firmware (github.com/renatorgr/Boards), 30 Nov 2026 or newer. Any other firmware uses the lower one for both sides.')
    + steerFirmwareLine(),
  // the positions of an AiO board on the implement, on UDP 9990: another board than the steer module, never locked here
  implementGps: () => tr("Works only with the AiO_WEB firmware (github.com/renatorgr/Boards) on the implement's own AiO board, set to its Implement role."),
};

let steerFirmware = { sides: 0, name: '' }; // sides: 0 not known, 1 takes them, 2 too old a build, 3 another firmware
const ownFwLocked = () => steerFirmware.sides > 1;

// What the board connected has, on a line of its own.
function steerFirmwareLine() {
  const fw = steerFirmware.name;
  switch (steerFirmware.sides) {
    case 1: return fw && '\n' + tr('The board connected can use it: {fw}.', { fw });
    case 2: return '\n' + tr('Locked: the board connected has an older one, {fw}. Update it to use this.', { fw });
    case 3: return '\n' + tr('Locked: the board connected has another firmware, which cannot use it.');
    default: return '';
  }
}

// From each Status frame (renderStatusBar).
function applyOwnFirmware(fw) {
  if (fw.sides === steerFirmware.sides && fw.name === steerFirmware.name) return;
  steerFirmware = fw;
  document.body.classList.toggle('fw-nosides', ownFwLocked());
  for (const el of document.querySelectorAll('.needfw-ctl')) el.inert = ownFwLocked(); // no keyboard either
  for (const note of document.querySelectorAll('.ownfw-note')) note.textContent = OWN_FIRMWARE[note.dataset.about]();
}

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
    note.dataset.about = b.dataset.ownfw;
    note.textContent = OWN_FIRMWARE[b.dataset.ownfw]();
    row.after(note);
  }
  b.setAttribute('aria-expanded', open ? 'false' : 'true');
});
