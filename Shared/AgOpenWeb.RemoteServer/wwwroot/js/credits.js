// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// Credits and Licences (About; fork first): whose work the app is built on, each with its link and its licence, and the
// licences' own texts. The list is read from THIRD-PARTY-NOTICES.txt, which goes with every download and which a check
// on every pull request keeps whole (Tools/third-party-notices.py), so nothing is written down twice. All of it comes
// from the host (/licences/), so it is there with no internet.

const Credits = (() => {
  // The texts, as the host serves them: [the file, its button].
  const TEXTS = [
    ['THIRD-PARTY-NOTICES.txt', () => tr('All the notices')],
    ['LICENSE.md', () => tr("AgOpenWeb's licence")],
    ['dotnet.txt', () => '.NET'],
    ['dotnet-android.txt', () => '.NET for Android'],
    ['skia.txt', () => 'Skia'],
    ['photino.txt', () => 'Photino'],
    ['community-toolkit.txt', () => '.NET Community Toolkit'],
  ];

  // The entries of the notices: a name at the start of a line, its fields two spaces in ("  By:  ..."), a long one going
  // on further in, until the licences' texts ("====" on a line of its own after the first entry).
  function parse(text) {
    const found = [];
    let entry = null, field = null;
    for (const line of text.split('\n')) {
      if (line.startsWith('====') && found.length) break;
      const m = /^ {2}([A-Z]\w+):\s+(.*\S)\s*$/.exec(line);
      if (m && entry) {
        if (!found.includes(entry)) found.push(entry);
        field = m[1];
        entry[field] = entry[field] ? entry[field] + '; ' + m[2] : m[2];
      } else if (line.startsWith('    ') && entry && field) entry[field] += ' ' + line.trim();
      else if (line && line[0] !== ' ' && line[0] !== '-') { entry = { name: line.trim() }; field = null; }
    }
    return found;
  }

  // The licence without where its text is in the file: "MIT (text B)" reads "MIT".
  const licence = e => (e.Licence || '').replace(/ \(text [A-Z]\)/, '');

  return { TEXTS, parse, licence };
})();

if (typeof document !== 'undefined' && document.getElementById('credits')) {
  const $ = id => document.getElementById(id);
  let notices = null;   // the notices' text once read
  let chosen = 0;       // counts what was asked for, so a text that comes late never takes a later choice's place

  // The host's own file, or null when it can't be read (the host gone meanwhile).
  const read = async file => {
    try { const r = await fetch('/licences/' + file, { cache: 'no-store' }); return r.ok ? await r.text() : null; }
    catch { return null; }
  };
  const el = (tag, cls, text) => { const e = document.createElement(tag); e.className = cls; e.textContent = text; return e; };

  // Each entry: its name, a link to where it comes from; who made it and its licence; what it does here. The names and
  // the words of the notices stay as written (translate="no"): they are the makers' and the licences'.
  function row(e) {
    const r = el('div', 'cr-row', '');
    const name = el('button', 'cr-name', e.name);
    name.addEventListener('pointerdown', ev => { ev.stopPropagation(); });
    // A click, not the press: a finger that scrolls the list must not open a page.
    name.addEventListener('click', () => openExternal(e.Link));
    r.append(name, el('div', 'cr-by', e.By + ' · ' + Credits.licence(e)), el('div', 'cr-what', e.What || ''));
    return r;
  }

  async function showList() {
    chosen++;
    $('cr-text').hidden = true; $('cr-list').hidden = false; $('cr-tolist').hidden = true;
    if (notices === null) {
      $('cr-list').replaceChildren(el('div', 'sa-hint', tr('Asking the host…')));
      notices = await read('THIRD-PARTY-NOTICES.txt');
    }
    const all = notices === null ? [] : Credits.parse(notices);
    $('cr-list').replaceChildren(...(all.length ? all.map(row) : [el('div', 'sa-hint', tr('The credits could not be read from the host. Close this page and open it again.'))]));
  }

  async function showText(file) {
    const mine = ++chosen;
    const text = await read(file);
    if (mine !== chosen) return;
    $('cr-text').textContent = text === null ? tr('The text could not be read from the host.') : text;
    $('cr-list').hidden = true; $('cr-text').hidden = false; $('cr-tolist').hidden = false;
    $('cr-text').scrollTop = 0;
  }

  LN_NAV_PANELS.push('credits');
  $('credits').addEventListener('pointerdown', e => e.stopPropagation());
  $('ab-credits').addEventListener('pointerdown', e => {
    e.stopPropagation();
    lnOpen('credits', 'ln-filemenu', () => {
      $('cr-files').replaceChildren(...Credits.TEXTS.map(([file, words]) => {
        const b = el('button', 'cfg-act cr-file', words());
        b.addEventListener('pointerdown', ev => { ev.stopPropagation(); showText(file); });
        return b;
      }));
      showList();
    });
  });
  $('cr-back').addEventListener('pointerdown', e => { e.stopPropagation(); lnOpen('about', 'ln-filemenu', renderAbout); });
  $('cr-tolist').addEventListener('pointerdown', e => { e.stopPropagation(); showList(); });
}
