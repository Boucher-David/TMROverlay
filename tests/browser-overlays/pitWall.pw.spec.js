import { expect, test } from '@playwright/test';
import { pitWallReviewModel } from './browserOverlayAssets.js';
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
  await expect(page.getByRole('status')).toHaveText('Timing delayed');
  await expect(page.locator('[data-pit-wall-board]')).toBeHidden();
  await expect(car).toHaveCount(0);
  await expect(page.locator('[data-pit-wall-events]')).toBeEmpty();

  model = pitWallReviewModel('spectator');
  await expect(page.getByRole('status')).toHaveText('Timing current');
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
  await expect(page.getByRole('status')).toHaveText('Waiting for iRacing');
  await expect(page.locator('[data-pit-wall-board]')).toBeHidden();

  await page.goto(`${url}?preview=race&fixture=delayed`);
  await expect(page.getByRole('status')).toHaveText('Timing delayed');
  await expect(page.locator('[data-pit-wall-rows] tr')).toHaveCount(0);

  await page.goto(`${url}?preview=race&fixture=spectator`);
  await expect(page.getByRole('status')).toHaveText('Timing current');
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
