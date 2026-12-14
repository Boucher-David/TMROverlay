import { readFile } from 'node:fs/promises';
import { expect, test } from '@playwright/test';

test('application LAN diagnostics decodes SDK fields and reports source, ticks, and performance', async ({ page }) => {
  const source = await readFile(new URL(
    '../../src/TmrOverlay.App/Diagnostics/Lan/LanTelemetryPage.cs', import.meta.url), 'utf8');
  const html = source.match(/public const string Html = """\n([\s\S]*?)\n\s*""";/)?.[1];
  expect(html).toBeTruthy();
  const origin = 'http://127.0.0.1:8123';
  const payload = Buffer.alloc(13);
  payload.writeFloatLE(42.5, 0);
  payload.writeInt32LE(3, 4);
  payload.writeInt32LE(-1, 8);
  payload.writeUInt8(1, 12);
  await page.route(`${origin}/**`, async route => {
    const path = new URL(route.request().url()).pathname;
    if (path === '/') {
      await route.fulfill({ contentType: 'text/html; charset=utf-8', body: html });
      return;
    }
    if (path === '/api/windows/flags') {
      expect(route.request().headers().authorization).toBe('Bearer fixture-token');
      const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgqP//HwAEfwJ+n8GAKAAAAABJRU5ErkJggg==', 'base64');
      await route.fulfill({ contentType: 'image/png', body: png });
      return;
    }
    await route.fulfill({ json: {
      raw: {
        captureId: 'capture-fixture',
        frame: { sessionTick: 121, payload: payload.toString('base64') },
        schema: [
          { name: 'FuelLevel', typeName: 'irFloat', count: 1, offset: 0 },
          { name: 'CarIdxPosition', typeName: 'irInt', count: 2, offset: 4 },
          { name: 'IsOnTrack', typeName: 'irBool', count: 1, offset: 12 }
        ]
      },
      live: { isConnected: true, sourceId: 'session-preview-race', latestSample: { sessionTick: 120, fuelUsePerHourKg: 'NaN' } },
      overlayModels: { flags: { model: { title: 'Flags' } } },
      diagnostics: { windows: { captureScreenshotsEnabled: true, overlays: [{
        overlayId: 'flags',
        screenshotPath: 'flags.png',
        screenshotSource: 'screen',
        screenshotCapturedAtUtc: '2026-12-13T15:00:00Z',
        screenshotRepresentsCurrentState: false
      }] }, performance: {
        process: { cpu: { percentOfOneLogicalProcessor: 42.5, sampleWindowSeconds: 2 } },
        overlayUpdates: [{ id: 'overlay.flags.steamvr.cpu.percent_of_one_processor', last: 3.75 }],
        metrics: [{ id: 'lan_debug.snapshot', p95Milliseconds: 2.25 }]
      } }
    } });
  });

  await page.goto(`${origin}/#fixture-token`);
  await expect(page.locator('#status')).toHaveText('Settings preview · synthetic interpreted telemetry · raw tick 121 · interpreted tick 120');
  await expect.poll(async () => JSON.parse(await page.locator('#raw').textContent()).values).toEqual({
    FuelLevel: 42.5,
    CarIdxPosition: [3, -1],
    IsOnTrack: true
  });
  await expect(page.locator('#live')).toContainText('"fuelUsePerHourKg": "NaN"');
  const performance = page.locator('#performance');
  await expect(performance).toContainText('42.5% of one logical processor over 2.0 s');
  await expect(performance).toContainText('3.8% of one logical processor (last sample)');
  await expect(performance).toContainText('2.25 ms p95 over recent snapshots');
  await expect(page.locator('#crop-image')).toBeHidden();
  await page.getByRole('button', { name: 'Load latest crop' }).click();
  await expect(page.locator('#crop-image')).toBeVisible();
  await expect.poll(() => page.locator('#crop-image').evaluate(image => image.naturalWidth)).toBe(1);
  await expect(page.locator('#crop-status')).toHaveText(/Desktop crop.*previous window state/);
});
