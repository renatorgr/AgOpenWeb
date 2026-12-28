// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0
//
// The diagnostics line's numbers kept for the log (fork only; Renato, 28 Dec 2026: how smooth the map is on a
// tablet with Moving Parts on and off, judged from the log afterwards). The line under the status bar shows FPS,
// LINK, CTRL and TICK only while it is open and keeps none of them. Here they are added up over the same stretch as the
// page's report (alerts.js, clientDiagReport, every minute and just before a bug report), go in it as more keys, and
// the host writes one line of it in the app's log ([Perf], WebSocketHub, PerfLogLine), which the day's log keeps.
// Cheap on purpose: a few additions on each host tick (10 Hz) and Status frame (2 Hz), a link probe every 5 s
// (0.2 Hz; the diagnostics line, open, probes at 4 Hz anyway) and nothing at all on a map frame.
// - LINK: the round trip of each probe (diag.ping and its PONG): the link and the page's own wait to read it.
// - CTRL and TICK: the host's numbers as each Status frame brings them (the GPS fix to the PGN sent; the 100 Hz
//   control loop's rate over its last second, the worst gap in it, and whether it stopped).
// - Moving Parts (display.rollingWheels, with Fork Extras › Map drawings): on or off on each host tick, and the share
//   of those ticks the tractor moved and worked (a section on), so stretches with the parts on and off can be compared
//   driving alike. When it is switched the report is sent at once: each stretch has one state only.
const PerfLog = (() => {
  const MOVING_MPS = 0.1; // as the parts that turn (map-draw.js, IMPL_WORK_SPEED)
  const stat = () => ({ n: 0, sum: 0, max: 0 });
  const add = (s, v) => { s.n++; s.sum += v; if (v > s.max) s.max = v; };
  const avgMax = s => (s.sum / s.n).toFixed(1) + ' / ' + s.max.toFixed(1);
  const pct = (k, n) => Math.round(100 * k / n) + ' %';
  let link, ctrl, tickHz, tickLow, tickTarget, tickWorst, tickStalled, ticks, moving, working, parts;
  function reset() {
    link = stat(); ctrl = stat(); tickHz = stat();
    tickLow = Infinity; tickTarget = 0; tickWorst = 0; tickStalled = 0;
    ticks = 0; moving = 0; working = 0; parts = null;
  }
  reset();
  // The Moving Parts state as the map draws it: null before the first Config frame.
  function partsNow() {
    if (!config || !config.display) return null;
    if (!config.display.rollingWheels) return 'off';
    return extraOn(FX.MAP_DRAWINGS) ? 'on' : 'on, Map drawings off';
  }
  function sectionOn(t) {
    const secs = (t && t.sections) || [];
    for (let i = 0; i < secs.length; i++) if (secs[i] >= 1 && secs[i] <= 3) return true;
    return false;
  }
  return {
    // Each host tick (core.js, onHandled), after the tick is the page's `tick`.
    tick() {
      const now = partsNow();
      if (now === null) return;
      if (parts !== null && now !== parts) sendClientDiag(); // the stretch before ends with its own state
      parts = now;
      ticks++;
      const t = tick;
      if (t && t.pose && Math.abs(t.pose.speed) > MOVING_MPS) {
        moving++;
        if (sectionOn(t)) working++;
      }
    },
    // Each Status frame (core.js, onStatusBar).
    status(s) {
      const c = s.gpsToPgnLatencyMs;
      if (c > 0 && c < 60000) add(ctrl, c);
      if (s.controlLoopStalled) tickStalled++;
      else if (s.controlLoopHz > 0 && s.controlLoopTargetHz > 0) {
        add(tickHz, s.controlLoopHz);
        if (s.controlLoopHz < tickLow) tickLow = s.controlLoopHz;
        tickTarget = s.controlLoopTargetHz;
      }
      if (s.controlLoopWorstMs > tickWorst) tickWorst = s.controlLoopWorstMs;
    },
    // Each PONG (core.js, onPong): the round trip in ms.
    pong(rtt) { if (rtt >= 0 && rtt < 60000) add(link, rtt); },
    // Every 5 s: a link probe, so LINK is known with the diagnostics line closed too.
    probe() { try { transport.send('diag.ping|' + performance.now()); } catch (e) { /* not connected: nothing to measure */ } },
    // Into the page's report (alerts.js), then the next stretch starts.
    report(put) {
      if (link.n) put('link', avgMax(link));
      if (ctrl.n) put('ctrl', avgMax(ctrl));
      if (tickHz.n || tickStalled) {
        put('tick', (tickHz.n ? (tickHz.sum / tickHz.n).toFixed(1) + ' / ' + tickLow.toFixed(1) + ' of '
          + tickTarget.toFixed(0) + ' Hz' : 'no rate')
          + (tickWorst > 0 ? ', worst gap ' + tickWorst.toFixed(1) + ' ms' : '')
          + (tickStalled ? ', not ticking in ' + tickStalled + ' Status frames' : ''));
      }
      if (parts !== null) put('parts', parts);
      if (ticks) { put('moving', pct(moving, ticks)); put('working', pct(working, ticks)); }
      reset();
    },
  };
})();
setInterval(PerfLog.probe, 5000);
