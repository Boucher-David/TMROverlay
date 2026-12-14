{{PIT_WALL_CONTRACTS}}
{{PIT_WALL_LAYOUT}}
{{PIT_WALL_SETUP}}
{{PIT_WALL_DIAGNOSTICS}}
{{PIT_WALL_COMPETITORS}}

const pitWallGeometry = geometry.pitWall;
const pitWallQuery = new URLSearchParams(window.location.search);
const pitWallPassive = pitWallQuery.get('view') === 'obs' || browserSourceClientId.kind === 'obs';
let pitWallRequestedPin = /^\d+$/.test(pitWallQuery.get('car') || '') ? Number(pitWallQuery.get('car')) : null;
if (!Number.isSafeInteger(pitWallRequestedPin)) pitWallRequestedPin = null;
let pitWallModel;
let pitWallSessionKey;
let pitWallPin = null;
let pitWallScope = 'class';
let pitWallPrevious;
let pitWallEvents = [];
let pitWallExit = null;

for (const [property, value] of Object.entries({
  padding: pitWallGeometry.outerPadding,
  gap: pitWallGeometry.panelGap,
  panel: pitWallGeometry.panelPadding,
  radius: pitWallGeometry.panelRadius,
  column: pitWallGeometry.minimumPanelWidth
})) {
  overlayEl.style.setProperty(`--pit-wall-${property}`, `${value}px`);
}

contentEl.innerHTML = `
  <main class="pit-wall" data-pit-wall>
    <header class="pit-wall-heading">
      <div><h1>Pit Wall</h1><p data-pit-wall-session></p></div>
      <div class="pit-wall-race" data-pit-wall-race></div>
      <p class="pit-wall-state" data-pit-wall-status role="status">Waiting for iRacing</p>
    <div class="pit-wall-layout-toolbar" data-pit-wall-layout hidden></div>
    ${pitWallPassive ? '' : `<details class="pit-wall-setup" data-pit-wall-setup>
      <summary>Setup</summary>
      <div class="pit-wall-setup-controls">
        <label>Units <select data-setup-units disabled><option>Metric</option><option>Imperial</option></select></label>
        <label><input type="checkbox" data-setup-raw disabled> Save raw telemetry</label>
        <label><input type="checkbox" data-setup-lan disabled> LAN telemetry debugging</label>
      </div>
      <div class="pit-wall-setup-link" data-setup-link hidden>
        <label>Debug link <input type="text" readonly></label>
        <button type="button">Copy link</button>
      </div>
      <span class="pit-wall-layout-message" role="status"></span>
    </details>`}
    </header>
    <p class="pit-wall-empty" data-pit-wall-empty>Timing and pit information will appear when this session is available.</p>
    <section class="pit-wall-decision" data-pit-wall-tires aria-live="polite" hidden>
      <h2>Tire strategy</h2>
      <strong data-pit-wall-tire-decision></strong>
      <p data-pit-wall-tire-evidence></p>
    </section>
    <div class="pit-wall-board" data-pit-wall-board hidden>
      <section class="pit-wall-panel pit-wall-timing" data-workspace-panel="timing">
        <div class="pit-wall-panel-heading">
          <div><h2>Timing</h2><p data-pit-wall-coverage></p></div>
          ${pitWallPassive ? '' : `<div class="pit-wall-controls" aria-label="Timing scope">
            <button type="button" data-scope="class">Pinned class</button>
            <button type="button" data-scope="overall">Overall</button>
            <button type="button" data-scope="near">Nearby in order</button>
          </div>`}
        </div>
        <div class="pit-wall-table-scroll" tabindex="0" aria-label="Race timing">
          <table><thead><tr><th scope="col">Pos</th><th scope="col">Car / driver</th><th scope="col">Class</th><th scope="col">Class gap</th><th scope="col">Last lap</th><th scope="col">Pit</th></tr></thead><tbody data-pit-wall-rows></tbody></table>
        </div>
        <p class="pit-wall-placeholder" data-pit-wall-timing-empty hidden></p>
      </section>
      <section class="pit-wall-panel pit-wall-team" data-workspace-panel="watched-car">
        <div class="pit-wall-panel-heading"><h2>Watched car</h2><span data-pit-wall-camera></span></div>
        ${pitWallPassive ? '' : '<label class="pit-wall-pin">Pin car<select data-pit-wall-pin><option value="">Team car</option></select></label>'}
        <div data-pit-wall-team></div>
      </section>
      <section class="pit-wall-panel pit-wall-stop" data-workspace-panel="pit-summary">
        <h2>Pit service</h2><div data-pit-wall-stop></div>
      </section>
      <section class="pit-wall-panel pit-wall-events" data-workspace-panel="events">
        <h2>Observed events</h2><ol data-pit-wall-events></ol>
      </section>
      <section class="pit-wall-panel pit-wall-competitors" data-workspace-panel="competitor-strategy" hidden>
        <div class="pit-wall-panel-heading">
          <h2>Competitor strategy</h2><span data-competitor-status>Waiting for competitor timing</span>
          <label class="pit-wall-pin">Competitor car<select disabled></select></label>
        </div>
        <div class="pit-wall-competitor-body" data-competitor-body hidden>
          <div class="pit-wall-table-scroll" tabindex="0" aria-label="Competitor field">
            <table><thead><tr><th>Car / driver</th><th>Class</th><th>Pos</th><th>Gap</th><th>Stint observed</th><th>Pit visits</th><th>Status</th></tr></thead>
            <tbody data-competitor-field></tbody></table>
          </div>
          <div class="pit-wall-panel-heading">
            <h3>Entry history</h3><span data-competitor-detail></span>
            <div class="pit-wall-controls">
              <button type="button" data-competitor-newer>Newer</button><span data-competitor-page></span>
              <button type="button" data-competitor-older>Older</button>
            </div>
          </div>
          <div class="pit-wall-table-scroll" tabindex="0" aria-label="Competitor timeline">
            <table><thead><tr><th>Session clock</th><th>Event</th><th>Lap</th><th>Lap / lane time</th><th>Stall time</th><th>Class pos</th><th>Class gap</th></tr></thead>
            <tbody data-competitor-timeline></tbody></table>
          </div>
        </div>
      </section>
    </div>
  </main>`;

const pitWallFind = (name) => contentEl.querySelector(`[data-pit-wall-${name}]`);
const pitWallPinControl = pitWallFind('pin');
const pitWallScopeControls = contentEl.querySelectorAll('[data-scope]');
const pitWallCompetitors = createPitWallCompetitorPanel(contentEl.querySelector('.pit-wall-competitors'));
const pitWallWorkspace = pitWallPassive ? null : createPitWallLayout(
  pitWallFind('layout'), pitWallFind('board'), {{PIT_WALL_PANELS}}, pitWallGeometry, renderPitWall
);
const pitWallSetup = pitWallFind('setup');
if (pitWallSetup) bindPitWallSetup(pitWallSetup);

function updatePitWallWidth() {
  overlayEl.dataset.compact = String(window.innerWidth < pitWallGeometry.minimumPanelWidth * 3);
}
window.addEventListener('resize', updatePitWallWidth);
updatePitWallWidth();

pitWallPinControl?.addEventListener('change', () => {
  pitWallPin = pitWallPinControl.value === '' ? null : Number(pitWallPinControl.value);
  clearPitWallObservations();
  renderPitWall();
});
for (const control of pitWallScopeControls) {
  control.addEventListener('click', () => {
    pitWallScope = control.dataset.scope;
    renderPitWall();
  });
}

TmrBrowserOverlay.register({
  start({ refresh }) {
    async function poll() {
      await refresh();
      setTimeout(poll, page.refreshIntervalMilliseconds || 500);
    }
    poll();
  },
  async beforeRefresh() {
    const started = performance.now();
    const panels = pitWallWorkspace?.panelIds() || [];
    const query = new URLSearchParams();
    if (panels.length) query.set('pitWallPanels', panels.join(','));
    pitWallCompetitors.addQuery(query);
    const response = await fetch(apiPath(`/api/overlay-model/pit-wall?${query}`), {
      cache: 'no-store', signal: AbortSignal.timeout(4000),
      headers: pitWallWorkspace ? pitWallRequestHeaders : undefined
    });
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    const payload = readPitWallBatch(await response.json());
    updatePitWallDiagnostics(payload, performance.now() - started);
    pitWallWorkspace?.updateModels(payload);
    pitWallModel = payload.model?.pitWall;
    postBrowserSourceEvent(pitWallModel ? 'model-render' : 'model-null', payload.model);
  },
  render() {
    const started = performance.now();
    renderPitWall();
    if (pitWallServedBatch) recordPitWallTiming(pitWallRenderTiming, performance.now() - started);
    reportPitWallBrowserPerformance(pitWallWorkspace, pitWallPin ?? pitWallModel?.teamCarIdx, pitWallScope, pitWallFind('rows').rows.length);
  },
  renderOffline(error) {
    pitWallWorkspace?.updateModels(null);
    pitWallModel = null;
    renderPitWall('Connection lost');
    pitWallErrors++;
    pitWallLastError = pitWallErrorName(error?.name);
    reportPitWallBrowserPerformance(pitWallWorkspace, pitWallPin, pitWallScope, 0);
  }
});

function renderPitWall(offlineStatus) {
  const model = pitWallModel;
  const status = offlineStatus || model?.status || 'Waiting for iRacing';
  const statusElement = pitWallFind('status');
  if (statusElement.textContent !== status) statusElement.textContent = status;
  statusElement.dataset.live = String(Boolean(model?.session));
  pitWallFind('board').hidden = !model?.session && !pitWallWorkspace?.isCustom();
  pitWallFind('empty').hidden = Boolean(model?.session);
  renderPitWallTireDecision(model?.session ? model.tireCrossover : null);
  pitWallCompetitors.render(model?.competitorStrategy, model?.timing ?? [], model?.sessionKey);
  if (!model?.session) {
    pitWallFind('session').textContent = '';
    pitWallFind('race').textContent = '';
    pitWallFind('rows').replaceChildren();
    pitWallFind('team').replaceChildren();
    pitWallFind('stop').replaceChildren();
    pitWallFind('events').replaceChildren();
    clearPitWallObservations();
    return;
  }

  if (pitWallSessionKey !== model.sessionKey) {
    pitWallSessionKey = model.sessionKey;
    pitWallPin = pitWallRequestedPin;
    pitWallRequestedPin = null;
    clearPitWallObservations();
  }

  const rows = model.timing ?? [];
  const carId = pitWallPin ?? model.teamCarIdx;
  const car = rows.find(row => row.carIdx === carId);
  const teamFallback = carId != null && carId === model.teamCarIdx;
  const camera = rows.find(row => row.carIdx === model.cameraCarIdx);
  const local = model.localCar?.carIdx === carId ? model.localCar : null;
  const session = model.session;
  const carLabel = car ? pitWallCarLabel(car) : teamFallback ? pitWallCarLabel({ carNumber: model.teamCarNumber }) : null;
  const driver = car?.driverName || (teamFallback ? model.teamDriverName : null);
  if (pitWallPrevious && pitWallPrevious.carId !== carId) clearPitWallObservations();
  recordPitWallObservations(session, carId, car, local);

  pitWallFind('session').textContent = [session.name, session.track].filter(Boolean).join(' · ');
  const limit = Number.isFinite(session.lapsRemaining) ? `${session.lapsRemaining} laps left` :
    Number.isFinite(session.timeRemainingSeconds) ? `${pitWallDuration(Math.ceil(session.timeRemainingSeconds))} left` : null;
  pitWallFind('race').textContent = [session.phase, session.flags !== 'none' ? session.flags : null, limit, session.surface].filter(Boolean).join(' · ');
  const coverageCount = model.rosterCount > 0 ? `${rows.length} / ${model.rosterCount} cars with timing` : `${rows.length} cars with timing`;
  const age = Number.isFinite(model.telemetryAgeSeconds) ? ` · ${model.telemetryAgeSeconds.toFixed(1)} s old` : '';
  pitWallFind('coverage').textContent = coverageCount + age;
  pitWallFind('camera').textContent = camera ? `Camera ${pitWallCarLabel(camera)}` : '';
  updatePitWallPin(rows, model.teamCarIdx);
  updatePitWallTiming(rows, car);

  const observedStint = pitWallExit === null || !Number.isFinite(session.elapsedSeconds) ? '—' : pitWallDuration(session.elapsedSeconds - pitWallExit);
  pitWallFind('team').innerHTML = carLabel ? `
    <p class="pit-wall-car" data-pit-wall-car>${escapeHtml(carLabel)}${driver ? ` · ${escapeHtml(driver)}` : ''}</p>
    ${pitWallFacts([
      ['Class position', car?.classPosition ?? '—'],
      ['Completed laps', car?.completedLaps ?? '—'],
      ['Since observed pit exit', observedStint],
      ['Fuel · local', pitWallFuel(local?.fuelLiters, model.unitSystem)],
      ['Measured burn · local', pitWallFuel(local?.measuredBurnLitersPerLap, model.unitSystem, '/lap')]
    ])}
    ${local ? '' : '<p class="pit-wall-placeholder">Local car fuel and requests unavailable for this view.</p>'}` :
    `<p class="pit-wall-placeholder">${pitWallPin === null ? 'Choose a car with timing to watch.' : 'The pinned car is outside current timing coverage.'}</p>`;

  pitWallFind('stop').innerHTML = `${pitWallFacts([
    ['Observed state', local?.inService ? 'In stall or active service' : car?.onPitRoad === true ? 'On pit road' : '—'],
    ['Fuel requested', pitWallFuel(local?.requestedFuelLiters, model.unitSystem)],
    ['Tyres requested', local?.requestedTires ?? '—'],
    ['Fast repair requested', local?.fastRepairRequested ? 'Yes' : '—'],
    ['Required repair', pitWallDuration(local?.requiredRepairSeconds)],
    ['Optional repair', pitWallDuration(local?.optionalRepairSeconds)]
  ])}`;
  pitWallFind('events').innerHTML = pitWallEvents.length === 0 ? '<li class="pit-wall-placeholder">Waiting for an observed change.</li>' :
    pitWallEvents.map(event => `<li><span>${escapeHtml(pitWallDuration(event.time))}</span>${escapeHtml(event.text)}</li>`).join('');
}

function renderPitWallTireDecision(decision) {
  const cell = pitWallFind('tires');
  cell.hidden = !decision?.status;
  cell.dataset.action = String(decision?.actionRecommended === true);
  const title = pitWallFind('tire-decision');
  const evidence = pitWallFind('tire-evidence');
  const status = decision?.status || '';
  if (title.textContent !== status) title.textContent = status;
  const source = {
    observed_pace: 'Live comparison',
    observed_slowdown: 'Live slick pace',
    historical_projection: 'Historical projection',
    surface_only: 'Surface watch'
  }[decision?.evidence];
  const delta = decision?.wetMinusSlickSeconds ?? decision?.projectedWetMinusSlickSeconds;
  const pace = Number.isFinite(delta) ? `${Math.abs(delta).toFixed(1)} s/lap ${delta >= 0 ? 'slick advantage' : 'wet advantage'}` : null;
  const trend = decision?.surfaceTrend === 'drying' ? 'Surface drying' :
    decision?.surfaceTrend === 'wetting' ? 'Surface getting wetter' : null;
  const result = decision?.actionRecommended ? `${decision.netSecondsSaved.toFixed(1)} s estimated gain vs staying out` :
    decision?.reason === 'waiting_for_comparable_clean_laps' ? 'Waiting for comparable clean laps' : null;
  const text = [source, trend, pace, result].filter(Boolean).join(' · ');
  if (evidence.textContent !== text) evidence.textContent = text;
}
function updatePitWallPin(rows, teamCarIdx) {
  if (!pitWallPinControl) return;
  const choices = [...rows].sort((left, right) => left.carIdx - right.carIdx);
  const missingPin = pitWallPin !== null && !choices.some(row => row.carIdx === pitWallPin);
  const markup = `<option value="">${teamCarIdx != null ? 'Team car' : 'Select car'}</option>` +
    (missingPin ? `<option value="${pitWallPin}">Pinned car unavailable</option>` : '') +
    choices.map(row => `<option value="${row.carIdx}">${escapeHtml([pitWallCarLabel(row), row.driverName].filter(Boolean).join(' · '))}</option>`).join('');
  if (pitWallPinControl.innerHTML !== markup) pitWallPinControl.innerHTML = markup;
  pitWallPinControl.value = pitWallPin ?? '';
}

function updatePitWallTiming(rows, car) {
  for (const control of pitWallScopeControls) {
    control.setAttribute('aria-pressed', String(control.dataset.scope === pitWallScope));
  }
  const sorted = [...rows].sort((left, right) => (left.overallPosition ?? Infinity) - (right.overallPosition ?? Infinity) || left.carIdx - right.carIdx);
  const position = car?.overallPosition;
  const scoped = pitWallPassive || pitWallScope === 'overall' || !car ? sorted : pitWallScope === 'class'
    ? sorted.filter(row => car.carClass != null && row.carClass === car.carClass)
    : sorted.filter(row => position != null && row.overallPosition != null && Math.abs(row.overallPosition - position) <= 3);
  const limit = pitWallGeometry.timingRows;
  const pinOffset = scoped.findIndex(row => row.carIdx === car?.carIdx);
  const offset = pinOffset >= limit ? Math.max(0, pinOffset - limit + 2) : 0;
  const visible = scoped.slice(offset, offset + limit);
  pitWallFind('timing-empty').hidden = visible.length > 0;
  pitWallFind('timing-empty').textContent = scoped.length === 0 ? 'Timing unavailable for this scope.' : '';
  pitWallFind('rows').innerHTML = visible.map(row => `
    <tr${row.carIdx === car?.carIdx ? ' data-pinned="true"' : ''}>
      <td>${escapeHtml(row.overallPosition ?? '—')}</td>
      <td><strong>${escapeHtml(pitWallCarLabel(row))}</strong> ${escapeHtml(row.driverName ?? '')}</td>
      <td>${escapeHtml([row.className, row.classPosition != null ? `P${row.classPosition}` : null].filter(Boolean).join(' ') || '—')}</td>
      <td>${escapeHtml(pitWallClassGap(row))}</td>
      <td>${escapeHtml(pitWallLapTime(row.lastLapSeconds))}</td>
      <td>${row.onPitRoad === true ? 'Pit lane' : '—'}</td>
    </tr>`).join('');
}

function recordPitWallObservations(session, carId, car, local) {
  const time = session.elapsedSeconds;
  const current = { carId, time, flags: session.flags, onPitRoad: car?.onPitRoad, inService: local?.inService, driver: car?.driverName };
  const previous = pitWallPrevious;
  pitWallPrevious = current;
  if (!previous || !Number.isFinite(previous.time) || !Number.isFinite(time)) return;
  if (time < previous.time) {
    clearPitWallObservations();
    pitWallPrevious = current;
    return;
  }
  const add = text => pitWallEvents.unshift({ time, text });
  if (current.flags && previous.flags && current.flags !== previous.flags) add(`Session flags · ${current.flags}`);
  if (carId != null && previous.carId === carId && car) {
    const label = pitWallCarLabel(car);
    if (previous.onPitRoad === false && current.onPitRoad === true) add(`${label} entered pit road`);
    if (previous.onPitRoad === true && current.onPitRoad === false) {
      add(`${label} exited pit road`);
      pitWallExit = time;
    }
    if (previous.inService === false && current.inService === true) add(`${label} in stall or active service`);
    if (previous.driver && current.driver && previous.driver !== current.driver) add(`${label} driver label changed to ${current.driver}`);
  }
  pitWallEvents.length = Math.min(pitWallEvents.length, pitWallGeometry.recentEvents);
}

function clearPitWallObservations() {
  pitWallPrevious = null;
  pitWallEvents = [];
  pitWallExit = null;
}

function pitWallCarLabel(row) {
  if (row.carNumber) return `#${String(row.carNumber).replace(/^#/, '')}`;
  return row.carIdx == null ? 'Team car' : `Car ${row.carIdx}`;
}

function pitWallFacts(items) {
  return `<dl class="pit-wall-facts">${items.map(([name, value]) => `<dt>${escapeHtml(name)}</dt><dd>${escapeHtml(value)}</dd>`).join('')}</dl>`;
}

function pitWallFuel(liters, unitSystem, suffix = '') {
  if (!Number.isFinite(liters)) return '—';
  const imperial = unitSystem === 'Imperial';
  return `${(imperial ? liters / 3.785411784 : liters).toFixed(suffix ? 2 : 1)} ${imperial ? 'gal' : 'L'}${suffix}`;
}

function pitWallDuration(seconds) {
  if (!Number.isFinite(seconds) || seconds < 0) return '—';
  const whole = Math.floor(seconds);
  const hours = Math.floor(whole / 3600);
  const minutes = Math.floor((whole % 3600) / 60);
  const tail = String(whole % 60).padStart(2, '0');
  return hours ? `${hours}:${String(minutes).padStart(2, '0')}:${tail}` : `${minutes}:${tail}`;
}

function pitWallLapTime(seconds) {
  if (!Number.isFinite(seconds)) return '—';
  const tenths = Math.round(seconds * 10);
  return `${Math.floor(tenths / 600)}:${((tenths % 600) / 10).toFixed(1).padStart(4, '0')}`;
}

function pitWallClassGap(row) {
  if (Number.isFinite(row.classGapLaps) && row.classGapLaps > 0) return `+${row.classGapLaps}L`;
  return Number.isFinite(row.classGapSeconds) ? `+${row.classGapSeconds.toFixed(1)} s` : '—';
}
