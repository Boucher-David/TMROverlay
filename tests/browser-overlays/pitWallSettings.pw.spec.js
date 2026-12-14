import { expect, test } from '@playwright/test';
import { startReviewServer } from './reviewServerTestHost.js';

test('application Pit Wall settings opens and copies the workspace address', async ({ page, context }) => {
  const server = await startReviewServer();
  try {
    await context.grantPermissions(['clipboard-read', 'clipboard-write']);
    await page.goto(`${server.baseUrl}/review/app`);
    await page.getByRole('link', { name: 'Pit Wall', exact: true }).click();
    await expect(page).toHaveURL(/tab=pit-wall/);
    const workspace = `${server.baseUrl}/overlays/pit-wall`;
    await expect(page.locator('[data-evidence-key="pit-wall.browser-source.url"]')).toHaveText(workspace);
    await expect(page.getByText('OBS size 1280 x 720')).toBeVisible();
    await page.getByRole('button', { name: 'Copy URL', exact: true }).click();
    await expect.poll(() => page.evaluate(() => navigator.clipboard.readText())).toBe(workspace);
    const popupEvent = context.waitForEvent('page');
    await page.getByRole('button', { name: 'Open', exact: true }).click();
    const popup = await popupEvent;
    await expect(popup).toHaveURL(workspace);
    await expect(popup.getByRole('heading', { name: 'Pit Wall', exact: true })).toBeVisible();
    await expect(page.getByRole('link', { name: 'Support', exact: true })).toBeInViewport();
  } finally {
    await server.stop();
  }
});
