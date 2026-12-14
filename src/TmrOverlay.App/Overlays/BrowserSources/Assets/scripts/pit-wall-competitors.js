function createPitWallCompetitorPanel(panel) {
  const picker = panel.querySelector('select');
  const status = panel.querySelector('[data-competitor-status]');
  const body = panel.querySelector('[data-competitor-body]');
  const field = panel.querySelector('[data-competitor-field]');
  const timeline = panel.querySelector('[data-competitor-timeline]');
  const detail = panel.querySelector('[data-competitor-detail]');
  const older = panel.querySelector('[data-competitor-older]');
  const newer = panel.querySelector('[data-competitor-newer]');
  const pageLabel = panel.querySelector('[data-competitor-page]');
  let selected = null;
  let pageIndex = 0;
  let sessionKey = null;
  let epoch = null;

  function loading() {
    replaceMarkup(timeline, '');
    detail.textContent = 'Loading entry history';
    newer.disabled = older.disabled = true;
  }

  picker.addEventListener('change', () => {
    selected = Number(picker.value);
    pageIndex = 0;
    loading();
  });
  older.addEventListener('click', () => { pageIndex++; loading(); });
  newer.addEventListener('click', () => { pageIndex--; loading(); });

  return {
    addQuery(query) {
      if (!panel.hidden && selected !== null) {
        query.set('competitorCar', selected);
        query.set('competitorPage', pageIndex);
      }
    },
    render(model, timing, key) {
      if (panel.hidden) return;
      if (!model?.field?.length) {
        picker.disabled = true;
        replaceMarkup(picker, '');
        body.hidden = true;
        status.textContent = 'Waiting for competitor timing';
        return;
      }
      if (sessionKey !== key || epoch !== model.epoch) {
        sessionKey = key;
        epoch = model.epoch;
        selected = model.timeline?.carIdx ?? null;
        pageIndex = 0;
      }

      const timingByCar = new Map(timing.map(row => [row.carIdx, row]));
      const entries = model.field.map(entry => ({ ...entry, timing: timingByCar.get(entry.carIdx) }))
        .sort((a, b) => (a.timing?.overallPosition ?? Infinity) - (b.timing?.overallPosition ?? Infinity) || a.carIdx - b.carIdx);
      if (selected === null || !entries.some(entry => entry.carIdx === selected)) selected = model.timeline?.carIdx ?? entries[0].carIdx;
      const options = entries.map(entry => `<option value="${entry.carIdx}">${escapeHtml(entryLabel(entry))}</option>`).join('');
      replaceMarkup(picker, options);
      picker.value = String(selected);
      picker.disabled = false;
      body.hidden = false;
      status.textContent = `${entries.filter(row => row.current).length} / ${entries.length} entries reporting`;
      replaceMarkup(field, entries.map(entry => `<tr${selected === entry.carIdx ? ' data-pinned="true"' : ''}>
        <td>${escapeHtml(entryLabel(entry))}</td>
        <td>${escapeHtml(entry.timing?.className || '—')}</td>
        <td>${entry.timing?.classPosition ? `P${entry.timing.classPosition}` : '—'}</td>
        <td>${entry.timing ? escapeHtml(pitWallClassGap(entry.timing)) : '—'}</td>
        <td>${entry.stintSeconds == null ? 'Start unknown' : pitWallDuration(entry.stintSeconds)} · ${entry.observedStintLaps} laps</td>
        <td>${entry.completeVisits} complete</td>
        <td>${entryStatus(entry)}</td>
      </tr>`).join(''));

      const history = model.timeline;
      if (!history || history.carIdx !== selected || history.page !== Math.min(pageIndex, history.pages - 1)) {
        loading();
        return;
      }
      const chosen = entries.find(entry => entry.carIdx === selected);
      const details = [chosen.observedEntries === 1 ? '1 pit entry observed' : `${chosen.observedEntries} pit entries observed`];
      if (chosen.coverageGaps) details.push(`${chosen.coverageGaps} timing gaps`);
      if (history.observedGreenSeconds > 0) details.push(`${pitWallDuration(history.observedGreenSeconds)} green`);
      if (history.observedCautionSeconds > 0) details.push(`${pitWallDuration(history.observedCautionSeconds)} under caution`);
      if (history.pitSeenSinceSeconds != null) details.push(`Pit road since ${pitWallDuration(history.pitSeenSinceSeconds)}`);
      detail.textContent = details.join(' · ');
      pageLabel.textContent = `${history.page + 1} / ${history.pages}`;
      older.disabled = history.page + 1 >= history.pages;
      newer.disabled = history.page <= 0;
      pageIndex = history.page;
      replaceMarkup(timeline, history.events.map(eventRow).join('') || '<tr><td colspan="7">Waiting for an observed lap or pit visit</td></tr>');
    }
  };

  function entryLabel(entry) {
    const car = entry.timing;
    return car ? [pitWallCarLabel(car), car.driverName].filter(Boolean).join(' · ') : `Entry ${entry.carIdx}`;
  }

  function entryStatus(entry) {
    if (entry.checkered) return 'Checkered';
    if (!entry.current) return 'Timing unavailable';
    if (entry.trackSurface === 1) return 'In stall';
    if (entry.onPitRoad) return 'Pit road';
    return entry.trackSurface === 0 ? 'Off track' : 'On track';
  }

  function eventRow(event) {
    const labels = { lap: event.caution ? 'Lap · caution' : 'Lap', 'pit-visit': 'Pit visit',
      'pit-through': 'Pit passage', 'pit-exit-only': 'Pit exit · entry unseen', 'pit-interrupted': 'Pit visit · exit unseen',
      'coverage-gap': 'Timing gap', 'coverage-resumed': 'Timing resumed', checkered: 'Checkered' };
    const timing = event.lapSeconds != null ? pitWallLapTime(event.lapSeconds)
      : event.laneSeconds != null ? `${event.laneSeconds.toFixed(1)} s` : '—';
    return `<tr><td>${pitWallDuration(event.sessionSeconds)}</td><td>${escapeHtml(labels[event.kind] || 'Observation')}</td>
      <td>${event.lap > 0 ? event.lap : '—'}</td><td>${timing}</td>
      <td>${event.stallSeconds != null ? `${event.stallSeconds.toFixed(1)} s` : '—'}</td>
      <td>${event.classPosition > 0 ? `P${event.classPosition}` : '—'}</td><td>${escapeHtml(pitWallClassGap(event))}</td></tr>`;
  }

  function replaceMarkup(element, markup) {
    if (element._competitorMarkup === markup) return;
    element.innerHTML = markup;
    element._competitorMarkup = markup;
  }
}
