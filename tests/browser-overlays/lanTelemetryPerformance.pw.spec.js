import { readFile } from 'node:fs/promises';
import { expect, test } from '@playwright/test';

test('application LAN diagnostics shows app CPU, VR CPU, and feed timing separately', async ({ page }) => {
  const source = await readFile(new URL(
    '../../src/TmrOverlay.App/Diagnostics/Lan/LanTelemetryPage.cs', import.meta.url), 'utf8');
  const html = source.match(/public const string Html = """\n([\s\S]*?)\n\s*""";/)?.[1];
  expect(html).toBeTruthy();
  const origin = 'http://127.0.0.1:8123';
  await page.route(`${origin}/**`, async route => {
    if (new URL(route.request().url()).pathname === '/') {
      await route.fulfill({ contentType: 'text/html; charset=utf-8', body: html });
      return;
    }
    await route.fulfill({ json: {
      live: { isConnected: true },
      overlayModels: {},
      diagnostics: { performance: {
        process: { cpu: { percentOfOneLogicalProcessor: 42.5, sampleWindowSeconds: 2 } },
        overlayUpdates: [{ id: 'overlay.flags.steamvr.cpu.percent_of_one_processor', last: 3.75 }],
        metrics: [{ id: 'lan_debug.snapshot', p95Milliseconds: 2.25 }]
      } }
    } });
  });

  await page.goto(`${origin}/#fixture-token`);
  const performance = page.locator('#performance');
  await expect(performance).toContainText('42.5% of one logical processor over 2.0 s');
  await expect(performance).toContainText('3.8% of one logical processor (last sample)');
  await expect(performance).toContainText('2.25 ms p95 over recent snapshots');
});
