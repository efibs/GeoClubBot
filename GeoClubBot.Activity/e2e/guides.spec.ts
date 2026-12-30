import { expect, test } from '@playwright/test';
import { memberMe, mockDashboard, mockMe } from './fixtures';

const readerMe = { ...memberMe, guides: [{ key: 'example', name: 'Example guide' }] };

test('a reader opens a guide, which fills the page', async ({ page }) => {
  await mockMe(page, readerMe);
  await mockDashboard(page);
  await page.route('**/api/v1/activity/guides/example/session', (route) =>
    route.fulfill({ json: { path: '/guides/example/s/ticket/' } }),
  );
  await page.route('**/api/v1/activity/guides/example/s/ticket/', (route) =>
    route.fulfill({ contentType: 'text/html', body: '<h1>Chapter one</h1>' }),
  );
  await page.goto('/');
  await page.getByTestId('tab-guide-example').click();

  const frame = page.getByTestId('guide-frame');
  await expect(frame.contentFrame().getByRole('heading')).toHaveText('Chapter one');
  const box = await frame.boundingBox();
  const { width, height } = page.viewportSize()!;
  expect(box!.width).toBeGreaterThan(width - 40);
  expect(box!.height).toBeGreaterThan(height - 110);
});

test('a guide that is down says so', async ({ page }) => {
  await mockMe(page, readerMe);
  await mockDashboard(page);
  await page.route('**/api/v1/activity/guides/example/session', (route) =>
    route.fulfill({ status: 503, json: { detail: 'Example guide is not available right now.' } }),
  );
  await page.goto('/');
  await page.getByTestId('tab-guide-example').click();

  await expect(page.getByTestId('guide-error')).toContainText('not available right now');
});

test('without access there is no tab, and the address leads to the overview', async ({ page }) => {
  await mockMe(page);
  await mockDashboard(page);
  await page.goto('/#/guides/example');

  await expect(page.getByTestId('club-name')).toBeVisible();
  await expect(page.locator('[data-testid^="tab-guide-"]')).toHaveCount(0);
});

test('on a phone every tab can be reached from a guide', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 700 });
  await mockMe(page, {
    ...readerMe,
    isAdmin: true,
    guides: [{ key: 'example', name: 'A Longer Example Guide' }],
  });
  await mockDashboard(page);
  await page.route('**/api/v1/activity/guides/example/session', (route) =>
    route.fulfill({ status: 503, json: { detail: 'Down.' } }),
  );
  await page.goto('/');
  await page.getByTestId('tab-guide-example').click();

  // The bar itself scrolls: it does not stick out of the page.
  const bar = await page.getByTestId('tab-nav').boundingBox();
  expect(bar!.x + bar!.width).toBeLessThanOrEqual(375);

  const admin = page.getByTestId('tab-admin');
  await admin.scrollIntoViewIfNeeded();
  // Not 1: a tab's width depends on the font, and a fraction of a pixel may be scrolled off.
  await expect(admin).toBeInViewport({ ratio: 0.99 });
});
