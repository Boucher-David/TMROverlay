const pitWallRequestHeaders = {
  'X-TMR-Workspace': 'pit-wall',
  'X-TMR-Client': browserSourceClientId.id
};
const pitWallPanelReports = new Map();
let pitWallServedBatch;
let pitWallLastReportAt = 0;
let pitWallReportPending = false;
let pitWallLongTaskObserver;
let pitWallErrors = 0;
let pitWallLastError = null;
let pitWallFetchTiming = newPitWallTiming();
let pitWallRenderTiming = newPitWallTiming();
let pitWallLongTaskTiming = newPitWallTiming();

function newPitWallTiming() {
  return { count: 0, totalMilliseconds: 0, maximumMilliseconds: 0 };
}

function recordPitWallTiming(timing, milliseconds) {
  if (!Number.isFinite(milliseconds)) return;
  const elapsed = Math.min(60000, Math.max(0, milliseconds));
  timing.count++;
  timing.totalMilliseconds += elapsed;
  timing.maximumMilliseconds = Math.max(timing.maximumMilliseconds, elapsed);
}

function pitWallErrorName(value) {
  return typeof value === 'string' && /^[a-z0-9]{1,48}$/i.test(value) ? value : 'Error';
}

function recordPitWallPanelDiagnostics(panelId, sample) {
  const previous = pitWallPanelReports.get(panelId);
  const report = {
    ...sample,
    render: previous?.render || newPitWallTiming(),
    errorCount: (previous?.errorCount ?? 0) + (sample.error ? 1 : 0),
    lastError: sample.error ? pitWallErrorName(sample.error) : previous?.lastError
  };
  recordPitWallTiming(report.render, sample.renderMilliseconds);
  pitWallPanelReports.set(panelId, report);
}

function updatePitWallDiagnostics(payload, elapsed) {
  pitWallServedBatch = payload.captureDiagnostics ? {
    generatedAtUtc: payload.generatedAtUtc, telemetrySequence: payload.telemetrySequence
  } : null;
  if (!pitWallServedBatch) {
    pitWallLongTaskObserver?.disconnect();
    pitWallLongTaskObserver = null;
    return;
  }

  recordPitWallTiming(pitWallFetchTiming, elapsed);
  if (!pitWallLongTaskObserver && globalThis.PerformanceObserver?.supportedEntryTypes?.includes('longtask')) {
    pitWallLongTaskObserver = new PerformanceObserver(list => {
      for (const entry of list.getEntries()) recordPitWallTiming(pitWallLongTaskTiming, entry.duration);
    });
    pitWallLongTaskObserver.observe({ type: 'longtask' });
  }
}

function reportPitWallBrowserPerformance(workspace, pinnedCarIdx, timingScope, visibleTimingRows) {
  const now = performance.now();
  if (!workspace || !pitWallServedBatch || pitWallReportPending || now - pitWallLastReportAt < 2000) return;
  pitWallLastReportAt = now;
  const panels = workspace.panels().map(({ id, width, height, visible }) => {
    const sample = pitWallPanelReports.get(id);
    return {
      panelId: id, width, height, visible: sample?.visible ?? visible, generatedAtUtc: sample?.generatedAtUtc,
      contentWidth: sample?.contentWidth ?? 0, contentHeight: sample?.contentHeight ?? 0,
      render: sample?.render, errorCount: sample?.errorCount ?? 0, lastError: sample?.lastError
    };
  });
  const report = {
    ...pitWallServedBatch,
    viewportWidth: innerWidth, viewportHeight: innerHeight, devicePixelRatio, pinnedCarIdx, timingScope, visibleTimingRows,
    workspaceRender: pitWallRenderTiming, modelFetch: pitWallFetchTiming,
    longTasks: pitWallLongTaskObserver ? pitWallLongTaskTiming : null,
    errorCount: pitWallErrors, lastError: pitWallLastError, panels
  };
  pitWallPanelReports.clear();
  pitWallRenderTiming = newPitWallTiming();
  pitWallFetchTiming = newPitWallTiming();
  pitWallLongTaskTiming = newPitWallTiming();
  pitWallErrors = 0;
  pitWallLastError = null;
  pitWallReportPending = true;
  fetch(apiPath('/api/pit-wall/diagnostics'), {
    method: 'POST', cache: 'no-store', signal: AbortSignal.timeout(4000),
    headers: { ...pitWallRequestHeaders, 'Content-Type': 'application/json' },
    body: JSON.stringify(report)
  }).catch(() => {}).finally(() => { pitWallReportPending = false; });
}
