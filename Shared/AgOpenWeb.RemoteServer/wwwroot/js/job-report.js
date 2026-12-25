// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// The job's report (Fields and Jobs › pick a job › Job Report; fork only). What a job's work was: its ground, work
// time, time with a section on and pace, the way driven, the U-turns, the time moving and how much of it RTK fixed or
// float and with AutoSteer on, AutoSteer going off and why, the NTRIP stream lost, the work switch's changes and short
// drops, and the sprayer's litres (JobReportService, counted while the job is open and kept in its job.json). The page
// asks for it (job.report|field\ttask) and the host answers in the JobReport frame; the job in use is asked again every
// few seconds while the panel is open. Save to the Job's Folder has the host write it as report.txt beside job.json.

// The rows, from the host's report: [label, value] pairs (a value of null leaves the row out).
function jobReportRows(v) {
  const r = v.report || {};
  const num = x => typeof x === 'number' && isFinite(x);
  const pct = (part, whole) => num(part) && whole > 0 ? Math.round(part * 100 / whole) + ' %' : '—';
  const hm = s => num(s) ? fmtHoursMinutes(s) : '—';
  const times = n => n === 1 ? tr('1 time') : tr('{n} times', { n: n || 0 });
  const pace = num(v.workSeconds) && v.workSeconds >= 120 && v.workPaintedSqM > 0
    ? fmtRate(v.workPaintedSqM / 10000 / (v.workSeconds / 3600)) : '—';
  const rows = [
    [tr('Ground worked'), num(r.workedSqM) && r.workedSqM > 0 ? fmtArea(r.workedSqM) : '—'],
    [v.live ? tr('Ground covered now') : tr('Ground covered'), num(v.coveredSqM) ? fmtArea(v.coveredSqM) : null],
    [tr('Work time'), hm(v.workSeconds)],
    [tr('With a section on'), hm(v.sectionsOnSeconds)],
    [tr('Pace'), pace],
  ];
  if (v.counted) {
    rows.push(
      [tr('Driven'), num(r.distanceM) ? fmtUnit(r.distanceM / 1000, 'km', 2) : '—'],
      [tr('U-turns'), String(r.uTurns || 0)],
      [tr('Moving'), hm(r.movingSeconds)],
      [tr('RTK fixed'), pct(r.rtkFixedSeconds, r.movingSeconds)],
      [tr('RTK float'), pct(r.rtkFloatSeconds, r.movingSeconds)],
      [tr('AutoSteer on'), pct(r.autoSteerSeconds, r.movingSeconds)],
      [tr('AutoSteer off'), times(r.autoSteerOffs)],
      [tr('NTRIP lost'), times(r.ntripDrops)],
      [tr('Work switch'), r.workChanges === 1
        ? tr('1 change, {m} lifted under 2 s', { m: r.workShortDrops || 0 })
        : tr('{n} changes, {m} lifted under 2 s', { n: r.workChanges || 0, m: r.workShortDrops || 0 })],
      [tr('Sprayer litres'), r.litres > 0 ? Math.round(r.litres) + ' L' : null],
      [tr('First and last move'), r.firstMovingAt ? jobReportTime(r.firstMovingAt) + ' – ' + jobReportTime(r.lastMovingAt) : null]);
  }
  return rows.filter(x => x[1] !== null);
}
// A time the host sent (ISO, local) as the day and the time.
function jobReportTime(iso) {
  if (!iso) return '—';
  const m = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})/.exec(iso);
  return m ? m[3] + '/' + m[2] + ' ' + m[4] + ':' + m[5] : String(iso);
}

const JobReportPage = (() => {
  const panel = document.getElementById('jobreport');
  let asked = null;  // { field, job }: the report the panel shows
  let view = null;   // the host's last answer for it
  let timer = 0;
  const isOpen = () => panel.classList.contains('open');

  function ask() {
    if (asked && isOpen()) transport.send('job.report|' + asked.field + '\t' + asked.job);
  }
  function row(label, value) {
    const d = document.createElement('div');
    d.className = 'jr-row';
    const k = document.createElement('span'); k.className = 'jr-k'; k.textContent = label;
    const v = document.createElement('span'); v.className = 'jr-v'; v.textContent = value;
    d.append(k, v);
    return d;
  }
  function render() {
    const name = document.getElementById('jr-name'), sub = document.getElementById('jr-sub');
    const rows = document.getElementById('jr-rows'), reasons = document.getElementById('jr-reasons');
    const note = document.getElementById('jr-note');
    name.textContent = asked ? asked.field + ' · ' + asked.job : '';
    rows.replaceChildren(); reasons.replaceChildren();
    if (!view) { sub.textContent = tr('Asking the host…'); note.textContent = ''; return; }
    sub.textContent = [view.workType, tr('started {date}', { date: jobReportTime(view.startedAt) }),
      view.live ? tr('in use now') : ''].filter(Boolean).join(' · ');
    for (const [k, v] of jobReportRows(view)) rows.appendChild(row(k, v));
    const list = (view.report && view.report.offReasons) || [];
    for (const x of list) reasons.appendChild(row(x.reason, '× ' + x.count));
    if (!list.length) reasons.appendChild(row(view.counted ? tr('None') : '—', ''));
    note.textContent = view.counted ? ''
      : tr('This job was saved before the report was kept: only its work time, its time with a section on and its ground are known.');
  }

  LN_NAV_PANELS.push('jobreport');
  panel.addEventListener('pointerdown', e => e.stopPropagation());
  document.getElementById('jr-back').addEventListener('pointerdown', e => { e.stopPropagation(); openFieldsAndJobs(); });
  document.getElementById('fj-report').addEventListener('pointerdown', e => {
    e.stopPropagation();
    if (!fjSelField || !fjSelJob) return;
    asked = { field: fjSelField, job: fjSelJob };
    view = null;
    lnOpen('jobreport', 'ln-fieldops', () => { render(); ask(); });
  });
  document.getElementById('jr-save').addEventListener('pointerdown', e => {
    e.stopPropagation();
    if (asked) transport.send('job.reportSave|' + asked.field + '\t' + asked.job);
  });

  return {
    set(r) {
      if (!asked || r.field !== asked.field || r.job !== asked.job) return; // another screen's
      view = r;
      if (isOpen()) render();
    },
    // Every frame (js/frame.js): the job in use is asked again every 3 s while the panel is open.
    tick(now) {
      if (!isOpen() || !view || !view.live) return;
      if (now - timer < 3000) return;
      timer = now;
      ask();
    },
  };
})();
