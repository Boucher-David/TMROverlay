import { expect, test } from '@playwright/test';
import { pitWallReviewModel } from '../../tools/browser-review/overlay-assets.js';
import { startReviewServer } from './reviewServerTestHost.js';

let server;

test.beforeAll(async () => {
  server = await startReviewServer();
});

test.afterAll(async () => {
  await server?.stop();
});

test('Pit Wall retains a manual pin as the camera moves and clears stale telemetry', async ({ page }) => {
  let model = pitWallReviewModel();
  await page.route('**/api/overlay-model/pit-wall*', route => route.fulfill({ json: { model } }));
  await page.goto(`${server.baseUrl}/review/overlays/pit-wall?preview=race`);
  const car = page.locator('[data-pit-wall-car]');
  const team = page.locator('[data-pit-wall-team]');
  const stop = page.locator('[data-pit-wall-stop]');
  const pin = page.getByLabel('Pin car');

  await expect(car).toHaveText('#46 · Noor Evans');
  await expect(team).toContainText('42.0 L');
  await expect(stop).toContainText('25.0 L');
  await expect(page.locator('[data-pit-wall-rows] tr')).toHaveCount(3);

  await pin.selectOption('5');
  await expect(car).toHaveText('#88 · Eli Ward');
  await expect(stop).toContainText('On pit road');
  await expect(team).toContainText('Local car fuel and requests unavailable');
  await expect(team).not.toContainText('42.0 L');

  model = pitWallReviewModel('spectator');
  model.pitWall.session.elapsedSeconds += 10;
  model.pitWall.timing.find(row => row.carIdx === 5).onPitRoad = false;
  await expect(page.locator('[data-pit-wall-camera]')).toHaveText('Camera #12');
  await expect(page.locator('[data-pit-wall-events]')).toContainText('#88 exited pit road');
  await expect(pin).toHaveValue('5');

  model = pitWallReviewModel('delayed');
  await expect(page.locator('[data-pit-wall-status]')).toHaveText('Timing delayed');
  await expect(page.locator('[data-pit-wall-board]')).toBeHidden();
  await expect(car).toHaveCount(0);
  await expect(page.locator('[data-pit-wall-events]')).toBeEmpty();

  model = pitWallReviewModel('spectator');
  await expect(page.locator('[data-pit-wall-status]')).toHaveText('Timing current');
  await expect(car).toHaveText('#88 · Eli Ward');
  await expect(page.locator('[data-pit-wall-events]')).toContainText('Waiting for an observed change');
});

test('localhost OBS shows all classes at the configured size without controls', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 720 });
  await page.goto(`${server.baseUrl}/overlays/pit-wall?preview=race&view=obs`);

  await expect(page.getByRole('heading', { name: 'Pit Wall' })).toBeVisible();
  await expect(page.locator('[data-pit-wall-rows] tr')).toHaveCount(4);
  await expect(page.locator('[data-pit-wall-rows] [data-pinned]')).toContainText('#46');
  await expect(page.getByLabel('Pin car')).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Pinned class' })).toHaveCount(0);
  const board = await page.locator('[data-pit-wall-board]').boundingBox();
  expect(board.x + board.width).toBeLessThanOrEqual(1280);
  expect(board.y + board.height).toBeLessThanOrEqual(720);
});

test('Pit Wall review distinguishes waiting, delayed, and spectator data', async ({ page }) => {
  const url = `${server.baseUrl}/review/overlays/pit-wall`;
  await page.goto(url);
  await expect(page.locator('[data-pit-wall-status]')).toHaveText('Waiting for iRacing');
  await expect(page.locator('[data-pit-wall-board]')).toBeHidden();

  await page.goto(`${url}?preview=race&fixture=delayed`);
  await expect(page.locator('[data-pit-wall-status]')).toHaveText('Timing delayed');
  await expect(page.locator('[data-pit-wall-rows] tr')).toHaveCount(0);

  await page.goto(`${url}?preview=race&fixture=spectator`);
  await expect(page.locator('[data-pit-wall-status]')).toHaveText('Timing current');
  await expect(page.locator('[data-pit-wall-team]')).toContainText('Local car fuel and requests unavailable');
  await expect(page.locator('[data-pit-wall-rows] tr')).toHaveCount(3);
});

test('tire strategy stays prominent for a verified stop and clears when timing goes stale', async ({ page }) => {
  let model = pitWallReviewModel('tire-decision');
  await page.setViewportSize({ width: 1280, height: 720 });
  await page.route('**/api/overlay-model/pit-wall*', route => route.fulfill({ json: { model } }));
  await page.goto(`${server.baseUrl}/review/overlays/pit-wall?preview=race`);
  const cell = page.locator('[data-pit-wall-tires]');
  await expect(cell).toBeVisible();
  await expect(cell).toHaveAttribute('data-action', 'true');
  await expect(cell).toContainText('Wet stop favored now');
  await expect(cell).toContainText('Live comparison');
  await expect(cell).toContainText('9.0 s estimated gain vs staying out');
  const bounds = await cell.boundingBox();
  const board = await page.locator('[data-pit-wall-board]').boundingBox();
  expect(bounds.y + bounds.height).toBeLessThanOrEqual(board.y);
  expect(bounds.width).toBeGreaterThanOrEqual(board.width - 1);
  expect(board.y + board.height).toBeLessThanOrEqual(720);

  model = pitWallReviewModel('delayed');
  await expect(cell).toBeHidden();
  await expect(cell).not.toContainText('Wet stop favored now');
});

test('composes independent overlay panels, moves and resizes them, and restores a saved workspace', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto(`${server.baseUrl}/overlays/pit-wall?preview=race`);

  await page.getByRole('combobox', { name: 'Layout', exact: true }).selectOption('race-analysis');
  await expect(page.locator('[data-workspace-panel="gap-to-leader"][data-overlay-visible="true"]')).toBeVisible();
  await expect(page.frameLocator('iframe[title="Track Map"]').locator('.track svg')).toBeVisible();
  await expect(page.locator('[data-workspace-panel="fuel-strategy"][data-overlay-visible="true"]')).toBeVisible();

  await page.getByRole('button', { name: 'Edit layout' }).click();
  const panelPicker = page.getByRole('combobox', { name: 'Panel', exact: true });
  for (const title of ['Standings', 'Relative', 'Pit Service', 'Inputs', 'Car Radar', 'Flags']) {
    await expect(panelPicker.getByRole('option', { name: title, exact: true })).toHaveCount(1);
  }
  await expect(panelPicker.getByRole('option', { name: /Twitch|Garage/ })).toHaveCount(0);
  await panelPicker.selectOption('track-rings');
  await page.getByRole('button', { name: 'Add panel' }).click();
  await panelPicker.selectOption('track-rows');
  await page.getByRole('button', { name: 'Add panel' }).click();
  for (const title of ['Rings', 'Rows']) {
    await expect(page.frameLocator(`iframe[title="Track Map · ${title}"]`).getByText('Lead lap', { exact: true })).toBeVisible();
  }

  const rings = page.locator('[data-workspace-panel="track-rings"]');
  const rows = page.locator('[data-workspace-panel="track-rows"]');
  await rows.getByRole('button', { name: 'Move Track Map · Rows', exact: true }).press('ArrowLeft');
  await expect(rows).toHaveCSS('order', '5');
  await expect(rings).toHaveCSS('order', '6');
  const originalWidth = (await rows.boundingBox()).width;
  await rows.getByRole('button', { name: 'Resize Track Map · Rows' }).press('ArrowRight');
  await expect(rows).toHaveCSS('grid-column-start', 'span 5');
  expect((await rows.boundingBox()).width).toBeGreaterThan(originalWidth);
  await page.getByRole('textbox', { name: 'Layout name' }).fill('Race desk');
  await page.getByRole('button', { name: 'Save layout' }).click();

  await page.reload();
  await expect(page.getByRole('combobox', { name: 'Layout', exact: true })).toHaveValue('saved:Race desk');
  await expect(rows).toHaveCSS('grid-column-start', 'span 5');
  await expect(rows).toHaveCSS('order', '5');
  await page.getByRole('button', { name: 'Edit layout' }).click();
  await rings.getByRole('button', { name: 'Remove Track Map · Rings' }).click();
  await expect(rings).toHaveCount(0);

  await page.setViewportSize({ width: 720, height: 900 });
  await expect(rows).toHaveCSS('grid-column-start', '1');
  await expect(rows.locator('iframe')).toBeVisible();
});

test('restores a saved layout with stale panel IDs and invalid dimensions', async ({ page }) => {
  await page.addInitScript(() => {
    const panels = [
      { id: 'removed-panel', columns: 6, rows: 3 },
      { id: 'track-map', columns: -1, rows: 'broken' },
      { id: 'track-map', columns: 12, rows: 6 }
    ];
    localStorage.setItem('tmr.pit-wall.layout.v1', JSON.stringify({
      version: 1, layoutId: 'saved:Race desk', layout: panels,
      profiles: [{ name: 'Race desk', panels }]
    }));
  });
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto(`${server.baseUrl}/overlays/pit-wall?preview=race`);

  await expect(page.getByRole('combobox', { name: 'Layout', exact: true })).toHaveValue('saved:Race desk');
  await expect(page.locator('[data-workspace-panel="removed-panel"]')).toHaveCount(0);
  const map = page.locator('[data-workspace-panel="track-map"]');
  await expect(map).toHaveCount(1);
  await expect(map).toHaveCSS('grid-column-start', 'span 3');
  await expect(page.frameLocator('iframe[title="Track Map"]').locator('.track svg')).toBeVisible();
});

test('fits all weather columns inside the Pit Wall panel after resizing', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.goto(`${server.baseUrl}/overlays/pit-wall?preview=race&layout=race-analysis`);
  const weather = page.frameLocator('iframe[title="Session / Weather"]');
  const clock = weather.locator('.metric').filter({ has: weather.getByText('Clock', { exact: true }) });
  const lastClockCell = clock.locator('.value-segment').last();
  await expect(lastClockCell).toContainText('Total');
  await expect(lastClockCell).toBeInViewport({ ratio: 0.99 });

  await page.getByRole('button', { name: 'Edit layout' }).click();
  const resize = page.getByRole('button', { name: 'Resize Session / Weather' });
  await resize.press('ArrowLeft');
  await resize.press('ArrowLeft');
  await expect(lastClockCell).toBeInViewport({ ratio: 0.99 });

  await page.setViewportSize({ width: 380, height: 900 });
  await page.locator('iframe[title="Session / Weather"]').scrollIntoViewIfNeeded();
  await expect(lastClockCell).toBeInViewport({ ratio: 0.99 });
});

test('captures panel render timing and errors with their Pit Wall model provenance', async ({ page }) => {
  let report;
  await page.addInitScript(() => {
    if (location.pathname.endsWith('/gap-to-leader')) {
      CanvasRenderingContext2D.prototype.clearRect = () => { throw new RangeError('Synthetic renderer error'); };
    }
  });
  await page.route('**/api/overlay-model/pit-wall?*', async route => {
    const response = await route.fetch();
    const payload = await response.json();
    await route.fulfill({ response, json: { ...payload, captureDiagnostics: true, telemetrySequence: 123 } });
  });
  await page.route(url => url.pathname === '/api/pit-wall/diagnostics', async route => {
    report = route.request().postDataJSON();
    await route.fulfill({ json: { ok: true } });
  });
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.goto(`${server.baseUrl}/overlays/pit-wall?preview=race&layout=race-analysis`);
  await expect.poll(() => report?.panels?.find(panel => panel.panelId === 'gap-to-leader')?.lastError).toBe('RangeError');
  const weather = report.panels.find(panel => panel.panelId === 'session-weather');
  expect(report.telemetrySequence).toBe(123);
  expect(report.generatedAtUtc).toBeTruthy();
  expect(report.devicePixelRatio).toBeGreaterThan(0);
  expect(report.modelFetch.count).toBeGreaterThan(0);
  expect(report.workspaceRender.count).toBeGreaterThan(0);
  expect(weather.render.count).toBeGreaterThan(0);
  expect(weather.width).toBeGreaterThan(0);
  expect(weather.contentWidth).toBeGreaterThan(0);
  expect(weather.generatedAtUtc).toBeTruthy();
});

test('collector setup shows current units and capture controls and applies changes', async ({ page }) => {
  let units = 'Metric';
  let rawCapture = false;
  await page.route('**/api/pit-wall/setup', async route => {
    if (route.request().method() === 'POST') {
      const change = route.request().postDataJSON();
      units = change.unitSystem ?? units;
      rawCapture = change.rawCapture ?? rawCapture;
    }
    await route.fulfill({ json: { unitSystem: units, rawCapture, lanSharingAvailable: false } });
  });
  await page.goto(`${server.baseUrl}/overlays/pit-wall?preview=race`);
  await page.getByText('Setup', { exact: true }).click();
  const setup = page.locator('[data-pit-wall-setup]');
  await expect(setup.getByLabel('Units')).toHaveValue('Metric');
  await setup.getByLabel('Units').selectOption('Imperial');
  await expect(setup.getByRole('status')).toHaveText('Saved');
  await setup.getByLabel('Save raw telemetry').check();
  await expect(setup.getByLabel('Save raw telemetry')).toBeChecked();
  await expect(setup.getByLabel('LAN telemetry debugging')).toBeDisabled();
});

test('competitor strategy shows observed laps and visits and retains the selected entry', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.goto(`${server.baseUrl}/overlays/pit-wall?preview=race&fixture=competitors&layout=competitor-strategy`);
  const field = page.getByLabel('Competitor field');
  const timeline = page.getByLabel('Competitor timeline');
  const car = page.getByLabel('Competitor car');
  await expect(page.locator('[data-competitor-status]')).toHaveText('3 / 4 entries reporting');
  await expect(field.getByRole('row').filter({ hasText: 'Noor Evans' })).toContainText('1 complete');
  await expect(timeline).toContainText('65.0 s');
  await expect(timeline).toContainText('36.0 s');
  await expect(timeline).toContainText('Lap · caution');
  await expect(timeline).not.toContainText('refuel');
  await page.getByRole('button', { name: 'Older' }).click();
  await expect(timeline).toContainText('Pit exit · entry unseen');
  await page.getByRole('button', { name: 'Newer' }).click();
  await expect(timeline).toContainText('65.0 s');
  await car.selectOption('32');
  await expect(timeline).toContainText('Timing gap');
  await expect(car).toHaveValue('32');
  await expect(field.getByRole('row').filter({ hasText: 'Luca Romano' })).toContainText('Timing unavailable');
});
