import { expect, test } from '@playwright/test';
import { startReviewServer } from './reviewServerTestHost.js';

test.describe('Track Map Rings and Rows browser renderer', () => {
  let server;

  test.beforeAll(async () => {
    server = await startReviewServer();
  });

  test.afterAll(async () => {
    await server?.stop();
  });

  for (const [mode, route] of [['rings', '/review/overlays/track-map'], ['rows', '/overlays/track-map']]) {
    test(`${mode} shows the same lap groups and places markers on its axis`, async ({ page }) => {
      const query = `?preview=race&fixture=track-map-${mode}`;
      const { model } = await server.getJson(`/api/overlay-model/track-map${query}`);
      const { lapGroups, renderModel } = model.trackMap;
      expect(renderModel.mapKind).toBe(mode);
      expect(lapGroups.cars.map(({ carIdx, lapsDown }) => [carIdx, lapsDown])).toEqual([[24, 0], [27, 0], [38, 0], [42, 0], [91, 1]]);
      expect(renderModel.markers.map(marker => marker.carIdx)).toEqual([42, 27, 24, 91]);

      await page.setViewportSize({ width: 360, height: 360 });
      await page.goto(`${server.baseUrl}${route}${query}`);
      const svg = page.locator('.track svg');
      await expect(svg).toHaveAttribute('viewBox', '0 0 360 360');
      await expect(svg.getByText(/Class leader/)).toHaveCount(0);
      for (const marker of renderModel.markers) {
        await expect(svg.locator('g').filter({ hasText: new RegExp('^' + marker.label + '$') }).locator('circle'))
          .toHaveAttribute('r', String(marker.radius));
      }
      await expect(svg.getByText('Lead lap')).toBeVisible();
      await expect(svg.getByText('1 lap down')).toBeVisible();
      await expect(svg.getByText('Pit road · 2 cars')).toBeVisible();
      await expect(svg.getByText('2+ laps down · 3 cars')).toBeVisible();
      await expect(svg.getByText('+1', { exact: true })).toBeVisible();
      await expect(svg.getByText('S/F', { exact: true })).toHaveCount(2);
      await expect(svg.locator('circle')).toHaveCount(4);

      const markerPositions = await svg.locator('circle').evaluateAll(circles => circles.map(circle => [
        Number(circle.getAttribute('cx')), Number(circle.getAttribute('cy'))
      ]));
      for (const [index, marker] of renderModel.markers.entries()) {
        expect(markerPositions[index][0]).toBeCloseTo(marker.x, 1);
        expect(markerPositions[index][1]).toBeCloseTo(marker.y, 1);
      }
      if (mode === 'rings') {
        await expect(svg.locator('path[d*=" A"]')).toHaveCount(2);
        expect(renderModel.primitives.filter(item => item.kind === 'arc').map(item => item.rect.width)).toEqual([234, 174]);
      } else {
        await expect(svg.locator('path[d*=" A"]')).toHaveCount(0);
        expect(markerPositions.map(([, y]) => y)).toEqual([128, 128, 128, 198]);
        const horizontalRows = renderModel.primitives.filter(item => item.kind === 'line' && item.points[0].y === item.points[1].y);
        expect(horizontalRows.map(item => item.points.map(point => point.x))).toEqual([[109, 325], [109, 325]]);
      }
    });
  }

  test('shows confirmed pit membership while waiting for the class leader and clears a hidden model', async ({ page }) => {
    await page.goto(`${server.baseUrl}/overlays/track-map?preview=race&fixture=track-map-rings-waiting`);
    const svg = page.locator('.track svg');
    await expect(svg.getByText('Waiting for lap groups')).toBeVisible();
    await expect(svg.getByText('Pit road · 2 cars')).toBeVisible();
    await expect(svg.locator('circle')).toHaveCount(0);
    await expect(svg.locator('path[d*=" A"]')).toHaveCount(0);

    await page.route('**/api/overlay-model/track-map?*', route => route.fulfill({
      json: { model: { overlayId: 'track-map', status: 'waiting for fresh telemetry', shouldRender: false } }
    }));
    await expect(svg).toHaveCount(0);
    await expect(page.locator('.overlay')).toHaveCSS('opacity', '0');
  });

  test('keeps the Rows groups and labels inside the compact OBS canvas', async ({ page }) => {
    await page.setViewportSize({ width: 360, height: 360 });
    await page.goto(`${server.baseUrl}/overlays/track-map?preview=race&fixture=track-map-rows`);
    await page.addStyleTag({ content: '.overlay { transform: scale(0.6); transform-origin: top left; }' });
    const svg = page.locator('.track svg');
    await expect(svg.locator('circle')).toHaveCount(4);
    await expect(svg.getByText('Pit road · 2 cars')).toBeVisible();
    const fit = await svg.evaluate((element) => {
      const bounds = element.getBoundingClientRect();
      const labels = Array.from(element.querySelectorAll('text')).map(label => label.getBoundingClientRect());
      return {
        width: bounds.width,
        allLabelsFit: labels.every(label =>
          label.left >= bounds.left && label.right <= bounds.right && label.top >= bounds.top && label.bottom <= bounds.bottom)
      };
    });
    expect(fit.width).toBeCloseTo(216, 0);
    expect(fit.allLabelsFit).toBe(true);
  });

  test('application settings persist the selected layout and preserve Track-specific controls', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 720 });
    const settingsPage = `${server.baseUrl}/review/app?tab=track-map`;
    await page.goto(settingsPage);
    const mapType = page.locator('[data-evidence-key="track-map.general.map-type"]');
    const fill = page.locator('[data-evidence-key="track-map.general.map-fill"]');
    await expect(mapType.getByRole('button', { name: 'Track', exact: true })).toHaveAttribute('aria-pressed', 'true');
    await expect(fill).toBeVisible();

    for (const option of ['Rings', 'Rows']) {
      const saved = page.waitForResponse(response => response.url().endsWith('/api/review/settings') && response.request().method() === 'POST');
      await mapType.getByRole('button', { name: option, exact: true }).click();
      expect((await saved).ok()).toBe(true);
      await page.reload();
      await expect(mapType.getByRole('button', { name: option, exact: true })).toHaveAttribute('aria-pressed', 'true');
      await expect(fill).toHaveCount(0);
      const { model } = await server.getJson('/api/overlay-model/track-map?preview=race');
      expect(model.trackMap.renderModel.mapKind).toBe(option.toLowerCase());
    }

    const reset = page.waitForResponse(response => response.url().endsWith('/api/review/settings') && response.request().method() === 'POST');
    await mapType.getByRole('button', { name: 'Track', exact: true }).click();
    expect((await reset).ok()).toBe(true);
    await expect(fill).toBeVisible();
    const generated = await server.getJson('/api/overlay-model/track-map?preview=race');
    const fallback = await server.getJson('/api/overlay-model/track-map?preview=race&trackMap=fallback');
    expect(generated.model.trackMap.renderModel.mapKind).toBe('generated');
    expect(fallback.model.trackMap.renderModel.mapKind).toBe('circle');
  });
});
