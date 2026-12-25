// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// The record of a plant-protection treatment applied in a job (Fields and Jobs › pick a job › Treatment Record; fork
// only). The operator types the crop, what it is against, the products with their registration and dose, the water
// planned and who applied it; the ground and the spray are what the app measured (the job's map, the sprayer's module)
// unless typed over, and each product's quantity is worked out from its dose as it is typed. The page asks for it
// (treatment.get|field\ttask) and the host answers in the Treatment frame; Save sends it whole (treatment.save), and the
// host keeps it in the job's job.json, writes treatment.txt beside it and the season's table (TreatmentRecordService).

const TREATMENT_MAX_PRODUCTS = 6; // TreatmentRecord.MaxProducts
const treatmentNum = x => typeof x === 'number' && isFinite(x);

// A number as typed, with a point or a comma: null for an empty box, NaN for one that is no number.
function treatmentNumber(text) {
  const t = String(text === null || text === undefined ? '' : text).trim().replace(/\s/g, '').replace(',', '.');
  if (!t) return null;
  return /^\d*\.?\d+$|^\d+\.$/.test(t) ? Number(t) : NaN;
}
// What a record comes to, as the host works it out (TreatmentRecordService.Worked): the ground and spray used (typed,
// else measured), the spray per hectare, each product's quantity (null: not known) and the first day to harvest.
function treatmentWorked(r, measuredHa, measuredLitres) {
  const ha = treatmentNum(r.areaHa) ? r.areaHa : measuredHa, litres = treatmentNum(r.litres) ? r.litres : measuredLitres;
  const quantities = r.products.map(p => {
    if (!treatmentNum(p.dose)) return null;
    const q = /\/hL$/.test(p.doseUnit) ? p.dose * litres / 100 : p.dose * ha;
    return treatmentNum(q) ? q : null;
  });
  const days = r.products.map(p => p.safetyDays).filter(treatmentNum);
  let harvest = null;
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(r.date || '');
  if (m && days.length) harvest = new Date(Date.UTC(+m[1], +m[2] - 1, +m[3] + Math.max(...days))).toISOString().slice(0, 10);
  return { ha, litres, perHa: treatmentNum(ha) && ha > 0 && treatmentNum(litres) ? litres / ha : NaN, quantities, harvest };
}
function treatmentQuantity(q, doseUnit) {
  if (q === null) return '—';
  return (q < 10 ? q.toFixed(2) : q.toFixed(1)) + ' ' + doseUnit.split('/')[0];
}

const TreatmentPage = (() => {
  const $ = id => document.getElementById(id);
  const panel = $('treatment');
  let asked = null;  // { field, job }: the record the panel shows
  let view = null;   // the host's last answer for it
  let typed = false; // something typed and not saved: kept while the panel is closed, never put over by an answer
  let saving = false; // sent to be saved: the host's answer (only when it kept it) takes the place of what was typed
  let units = ['L/ha'];
  const isOpen = () => panel.classList.contains('open');
  const TEXTS = { crop: 'trt-crop', target: 'trt-target', applicator: 'trt-applicator', applicatorLicence: 'trt-licence', equipment: 'trt-equipment', notes: 'trt-notes' };
  const NUMBERS = { areaHa: 'trt-area', litres: 'trt-litres', waterLha: 'trt-water' };

  function field(label, cls, value, opts) {
    const d = document.createElement('div'); d.className = 'of-fld';
    const l = document.createElement('label'); l.textContent = label;
    const i = document.createElement('input');
    i.className = 'of-input ' + cls; i.type = 'text'; i.autocomplete = 'off'; i.maxLength = 80;
    if (opts && opts.number) i.inputMode = 'decimal';
    i.value = value === null || value === undefined ? '' : String(value);
    i.setAttribute('aria-label', label);
    d.append(l, i);
    return d;
  }
  function addProduct(p) {
    const box = document.createElement('div'); box.className = 'trt-product';
    const grid = document.createElement('div'); grid.className = 'trt-grid trt-three';
    const name = field(tr('Product'), 'trt-pname', p.name); name.classList.add('trt-two');
    const unit = document.createElement('div'); unit.className = 'of-fld';
    const ul = document.createElement('label'); ul.textContent = tr('Unit');
    const sel = document.createElement('select'); sel.className = 'of-input trt-punit'; sel.setAttribute('aria-label', tr('Unit'));
    for (const u of units) { const o = document.createElement('option'); o.value = o.textContent = u; sel.appendChild(o); }
    sel.value = units.includes(p.doseUnit) ? p.doseUnit : units[0];
    unit.append(ul, sel);
    grid.append(name, field(tr('Registration number'), 'trt-preg', p.registration),
      field(tr('Dose'), 'trt-pdose', p.dose, { number: true }), unit,
      field(tr('Safety interval (days)'), 'trt-pdays', p.safetyDays, { number: true }));
    const sub = field(tr('Active substance'), 'trt-psub', p.activeSubstance); sub.classList.add('trt-two');
    const used = document.createElement('div'); used.className = 'trt-used';
    const del = document.createElement('button'); del.className = 'fo-btn trt-pdel'; del.textContent = tr('Remove');
    del.addEventListener('pointerdown', e => { e.stopPropagation(); box.remove(); typed = true; saving = false; work(); });
    grid.append(sub, del);
    box.append(grid, used);
    $('trt-products').appendChild(box);
  }
  // The record as it is on the screen, and the names of the boxes that hold no number.
  function read() {
    const bad = [];
    const num = i => {
      const v = treatmentNumber(i.value), wrong = Number.isNaN(v);
      i.classList.toggle('trt-bad', wrong);
      if (wrong) bad.push(i);
      return wrong ? null : v;
    };
    const r = { date: $('trt-date').value || null, products: [] };
    for (const k in TEXTS) r[k] = $(TEXTS[k]).value;
    for (const k in NUMBERS) r[k] = num($(NUMBERS[k]));
    for (const box of $('trt-products').children) {
      const q = c => box.querySelector(c);
      const days = num(q('.trt-pdays'));
      r.products.push({ name: q('.trt-pname').value, registration: q('.trt-preg').value, activeSubstance: q('.trt-psub').value,
        dose: num(q('.trt-pdose')), doseUnit: q('.trt-punit').value, safetyDays: days === null ? null : Math.round(days) });
    }
    return { r, bad };
  }
  // What the record comes to, under the boxes, as it is typed.
  function work() {
    if (!view) return;
    const { r } = read();
    const w = treatmentWorked(r, view.measuredHa, view.measuredLitres);
    [...$('trt-products').children].forEach((box, i) => {
      box.querySelector('.trt-used').textContent = tr('Used: {q}', { q: treatmentQuantity(w.quantities[i], r.products[i].doseUnit) });
    });
    const parts = [];
    if (treatmentNum(w.perHa)) parts.push(tr('{n} L/ha applied', { n: Math.round(w.perHa) }));
    if (w.harvest) parts.push(tr('harvest from {date}', { date: w.harvest }));
    $('trt-worked').textContent = parts.join(' · ') || tr('The empty boxes take what the app measured.');
    $('trt-addproduct').disabled = $('trt-products').children.length >= TREATMENT_MAX_PRODUCTS;
  }
  function fill() {
    const r = view.record || {};
    units = view.doseUnits && view.doseUnits.length ? view.doseUnits : units;
    $('trt-date').value = (r.date || view.startedAt || '').slice(0, 10);
    for (const k in TEXTS) $(TEXTS[k]).value = r[k] || '';
    for (const k in NUMBERS) $(NUMBERS[k]).value = treatmentNum(r[k]) ? String(r[k]) : '';
    $('trt-products').replaceChildren();
    for (const p of r.products || []) addProduct(p);
    if (!$('trt-products').children.length) addProduct({});
    typed = false;
  }
  function render() {
    $('trt-name').textContent = asked ? asked.field + ' · ' + asked.job : '';
    $('trt-save').disabled = $('trt-addproduct').disabled = !view;
    $('trt-remove').disabled = !view || !view.saved;
    if (!view) { $('trt-sub').textContent = tr('Asking the host…'); return; }
    $('trt-sub').textContent = view.saved ? tr('Saved in this job')
      : view.record ? tr('Not saved yet: started from the last record, check every box') : tr('Not saved yet');
    $('trt-area').placeholder = treatmentNum(view.measuredHa) ? tr('{n} measured', { n: view.measuredHa.toFixed(2) }) : tr('not measured');
    $('trt-litres').placeholder = treatmentNum(view.measuredLitres) ? tr('{n} measured', { n: Math.round(view.measuredLitres) }) : tr('not measured');
    work();
  }

  LN_NAV_PANELS.push('treatment');
  panel.addEventListener('pointerdown', e => e.stopPropagation());
  panel.addEventListener('input', () => { typed = true; saving = false; work(); });
  $('trt-back').addEventListener('pointerdown', e => { e.stopPropagation(); openFieldsAndJobs(); });
  $('fj-treatment').addEventListener('pointerdown', e => {
    e.stopPropagation();
    if (!fjSelField || !fjSelJob) return;
    if (!asked || asked.field !== fjSelField || asked.job !== fjSelJob) { asked = { field: fjSelField, job: fjSelJob }; view = null; typed = saving = false; }
    lnOpen('treatment', 'ln-fieldops', () => { render(); transport.send('treatment.get|' + asked.field + '\t' + asked.job); });
  });
  $('trt-addproduct').addEventListener('pointerdown', e => {
    e.stopPropagation();
    if (!view || $('trt-products').children.length >= TREATMENT_MAX_PRODUCTS) return;
    addProduct({}); typed = true; saving = false; work();
  });
  $('trt-save').addEventListener('pointerdown', e => {
    e.stopPropagation();
    if (!asked || !view) return;
    const { r, bad } = read();
    if (bad.length) { showToast(tr('Not saved: a box in red holds no number')); return; }
    if (r.products.some(p => !p.name.trim() && (p.dose !== null || p.registration.trim()))) { showToast(tr('Not saved: a product has no name')); return; }
    saving = true;
    transport.send('treatment.save|' + asked.field + '\t' + asked.job + '\t' + JSON.stringify(r));
  });
  $('trt-remove').addEventListener('pointerdown', e => {
    e.stopPropagation();
    if (!asked || !view || !view.saved) return;
    const at = asked;
    showConfirm(tr('Delete the treatment record?'), tr("It is taken out of the job and of the season's table."), () => {
      saving = true;
      transport.send('treatment.save|' + at.field + '\t' + at.job + '\t');
    });
  });

  return {
    set(v) {
      if (!asked || v.field !== asked.field || v.job !== asked.job) return; // another screen's
      view = v;
      if (!typed || saving) fill();
      saving = false;
      if (isOpen()) render();
    },
  };
})();
