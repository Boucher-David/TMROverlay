function bindPitWallSetup(details) {
  const units = details.querySelector('[data-setup-units]');
  const rawCapture = details.querySelector('[data-setup-raw]');
  const lanSharing = details.querySelector('[data-setup-lan]');
  const urlRow = details.querySelector('[data-setup-link]');
  const url = urlRow.querySelector('input');
  const copy = urlRow.querySelector('button');
  const status = details.querySelector('[role="status"]');
  const controls = [units, rawCapture, lanSharing];
  let pending = false;
  let current;

  async function update(change) {
    if (pending) return;
    pending = true;
    controls.forEach(control => { control.disabled = true; });
    status.textContent = change ? 'Saving…' : 'Loading…';
    try {
      const options = { cache: 'no-store', headers: { 'X-TMR-Workspace': 'pit-wall' } };
      if (change) {
        options.method = 'POST';
        options.headers['Content-Type'] = 'application/json';
        options.body = JSON.stringify(change);
      }
      const response = await fetch('/api/pit-wall/setup', options);
      const state = await response.json();
      if (!('unitSystem' in state)) throw new Error(state.error || 'Setup unavailable');
      current = state;
      status.textContent = state.error || (change ? 'Saved' : '');
    } catch {
      status.textContent = 'Windows collector setup unavailable.';
    } finally {
      pending = false;
      if (current) {
        units.disabled = false;
        units.value = current.unitSystem;
        rawCapture.disabled = typeof current.rawCapture !== 'boolean';
        rawCapture.checked = current.rawCapture === true;
        lanSharing.disabled = !current.lanSharingAvailable;
        lanSharing.checked = Boolean(current.lanUrl);
        url.value = current.lanUrl || '';
        urlRow.hidden = !current.lanUrl;
      }
    }
  }

  details.addEventListener('toggle', () => { if (details.open) update(); });
  units.addEventListener('change', () => update({ unitSystem: units.value }));
  rawCapture.addEventListener('change', () => update({ rawCapture: rawCapture.checked }));
  lanSharing.addEventListener('change', () => update({ lanSharing: lanSharing.checked }));
  copy.addEventListener('click', async () => {
    try {
      await navigator.clipboard.writeText(url.value);
      status.textContent = 'Link copied';
    } catch {
      url.select();
      status.textContent = 'Select and copy the link.';
    }
  });
}
