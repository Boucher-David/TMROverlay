import { expect, test } from '@playwright/test';
import { trackMapPitRejoinFixture } from '../../tools/browser-review/overlay-assets.js';
import { startReviewServer } from './reviewServerTestHost.js';

test.describe('track map pit rejoin', () => {
  let server;

  test.beforeAll(async () => { server = await startReviewServer(); });
  test.afterAll(async () => { await server?.stop(); });

  for (const route of ['/review', '']) {
    test(`${route || 'localhost'} draws independently identifiable rejoin evidence`, async ({ page }) => {
      const fixture = 'track-map-track-pit-rejoin';
      const path = '/api/overlay-model/track-map?preview=race&fixture=';
      const { model } = await server.getJson(path + fixture);
      const baseline = await server.getJson(path + fixture + '-missing');
      expect(model.trackMap.renderModel.pitRejoin).toEqual(trackMapPitRejoinFixture);
      expect(model.trackMap.renderModel.markers).toEqual(baseline.model.trackMap.renderModel.markers);
      expect(baseline.model.trackMap.renderModel.pitRejoin).toBeUndefined();

      const url = `${server.baseUrl}${route}/overlays/track-map?preview=race&fixture=${fixture}`;
      await page.goto(url);
      const ghost = page.locator('.track-map-pit-rejoin');
      await expect(ghost).toHaveCount(1);
      await expect(ghost.locator('path')).toHaveCount(4);
      await expect(page.getByRole('img', { name: /estimated pit rejoin relative to current traffic/i })).toBeVisible();
      await page.goto(url + '-missing');
      await expect(page.getByRole('img', { name: 'Track map', exact: true })).toBeVisible();
      await expect(ghost).toHaveCount(0);
    });
  }
});
