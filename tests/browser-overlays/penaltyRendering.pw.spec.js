import { expect, test } from '@playwright/test';
import { carRaceControlPenaltyFixture } from '../../tools/browser-review/overlay-assets.js';
import { startReviewServer } from './reviewServerTestHost.js';

test.describe('per-car penalty evidence in overlay routes', () => {
  let server;

  test.beforeAll(async () => {
    server = await startReviewServer();
  });

  test.afterAll(async () => {
    await server?.stop();
  });

  for (const routePrefix of ['/review', '']) {
    const surface = routePrefix ? 'browser review' : 'localhost';
    for (const mode of ['track', 'rings', 'rows']) {
      test(`${surface} ${mode} badge is adjacent to a class-colored marker`, async ({ page }) => {
        const { model } = await server.getJson(`/api/overlay-model/track-map?preview=race&fixture=track-map-${mode}-penalties`);
        const baselineFixture = mode === 'track' ? '' : `&fixture=track-map-${mode}`;
        const baseline = await server.getJson(`/api/overlay-model/track-map?preview=race${baselineFixture}`);
        const markers = model.trackMap.renderModel.markers;
        const marked = markers.filter(marker => marker.penaltyBadge);
        expect(marked).toHaveLength(1);
        const [marker] = marked;
        expect(marker.penaltyBadge.penalty).toEqual(carRaceControlPenaltyFixture);
        expect(marker.fill).toEqual(baseline.model.trackMap.renderModel.markers.find(item => item.carIdx === marker.carIdx).fill);
        expect(marker.penaltyBadge.bounds.x).toBeGreaterThan(marker.x + marker.radius);

        await page.goto(`${server.baseUrl}${routePrefix}/overlays/track-map?preview=race&fixture=track-map-${mode}-penalties`);
        const badge = page.locator('.track-map-penalty-badge');
        await expect(badge).toHaveCount(1);
        await expect(badge).toHaveAttribute('data-car-idx', '42');
        await expect(badge).toHaveAttribute('data-penalty', 'repair');
        await expect(badge.locator('text')).toHaveText('R');
        await expect(page.getByRole('img', { name: /Track map.*Meatball/ })).toBeVisible();

        await page.goto(`${server.baseUrl}${routePrefix}/overlays/track-map?preview=race&fixture=track-map-${mode}-penalties-missing`);
        await expect(page.getByRole('img', { name: 'Track map', exact: true })).toBeVisible();
        await expect(badge).toHaveCount(0);
      });
    }

    for (const overlay of ['standings', 'relative']) {
      test(`${surface} ${overlay} shows a penalty only when opted in and sourced`, async ({ page }) => {
        const modelPath = `/api/overlay-model/${overlay}?preview=race`;
        const disabled = await server.getJson(modelPath);
        expect(disabled.model.columns.some(column => column.dataKey === 'penalty')).toBe(false);

        const { model } = await server.getJson(`${modelPath}&fixture=${overlay}-penalties`);
        const penaltyColumn = model.columns.findIndex(column => column.dataKey === 'penalty');
        expect(penaltyColumn).toBeGreaterThanOrEqual(0);
        expect(model.rows.filter(row => row.penalty).map(row => row.penalty)).toEqual([carRaceControlPenaltyFixture]);
        expect(model.rows.find(row => row.isReference).cells[penaltyColumn]).toBe('Meatball');

        const pagePath = `${server.baseUrl}${routePrefix}/overlays/${overlay}?preview=race`;
        await page.goto(`${pagePath}&fixture=${overlay}-penalties`);
        await expect(page.getByText('Meatball', { exact: true })).toBeVisible();
        await page.goto(`${pagePath}&fixture=${overlay}-penalties-missing`);
        const missing = await server.getJson(`${modelPath}&fixture=${overlay}-penalties-missing`);
        expect(missing.model.columns[penaltyColumn].dataKey).toBe('penalty');
        expect(missing.model.rows.filter(row => row.penalty)).toHaveLength(0);
        await expect(page.getByText('Meatball', { exact: true })).toHaveCount(0);
      });
    }
  }
});
