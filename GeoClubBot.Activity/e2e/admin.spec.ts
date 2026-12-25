import { expect, test } from '@playwright/test';
import { adminMe, mockAdminArea, mockDashboard, mockMe } from './fixtures';

test('hides the admin tab from regular members and redirects direct navigation', async ({
  page,
}) => {
  await mockMe(page); // non-admin member
  await mockDashboard(page);

  await page.goto('/');
  await expect(page.getByTestId('tab-nav')).toBeVisible();
  await expect(page.getByTestId('tab-admin')).toHaveCount(0);

  // Deep-linking straight into the admin area must bounce back to the overview. (This is UX only —
  // the admin endpoints themselves enforce the permission server-side.)
  await page.goto('/#/admin');
  await expect(page.getByTestId('club-name')).toBeVisible();
  await expect(page.getByTestId('admin-view')).toHaveCount(0);
});

test('shows the admin area with strikes, excuses and linking sections', async ({ page }) => {
  await mockMe(page, adminMe);
  await mockDashboard(page);
  await mockAdminArea(page);

  await page.goto('/');
  await expect(page.getByTestId('tab-admin')).toBeVisible();

  // Strikes is the landing section.
  await page.getByTestId('tab-admin').click();
  await expect(page.getByTestId('admin-view')).toBeVisible();
  await expect(page.getByTestId('admin-strikes-view')).toBeVisible();
  await expect(page.getByTestId('relevant-strikes-panel')).toContainText('Ada');
  await expect(page.getByTestId('all-strikes-panel')).toContainText('expires');
  await expect(page.getByTestId('admin-last-check')).toContainText('Last activity check');

  await page.getByTestId('admin-tab-excuses').click();
  await expect(page.getByTestId('excuses-panel')).toContainText('Ada');

  await page.getByTestId('admin-tab-linking').click();
  await expect(page.getByTestId('link-requests-panel')).toContainText('Ada on Discord');

  // Members section renders the empty club-stats state (404 mocked → empty, not an error).
  await page.getByTestId('admin-tab-members').click();
  await expect(page.getByTestId('club-stats-empty')).toBeVisible();
});

test('adds and revokes a strike with confirmation', async ({ page }) => {
  await mockMe(page, adminMe);
  await mockDashboard(page);
  await mockAdminArea(page);

  const writes: string[] = [];
  await page.route('**/api/v1/activity/admin/strikes', (route) => {
    if (route.request().method() === 'POST') {
      writes.push(`POST ${route.request().url()} ${route.request().postData()}`);
      return route.fulfill({
        status: 201,
        json: { strikeId: '33333333-3333-3333-3333-333333333333' },
      });
    }
    return route.fulfill({
      json: [
        {
          strikeId: '11111111-1111-1111-1111-111111111111',
          nickname: 'Ada',
          timestamp: '2026-06-20T00:00:00Z',
          revoked: false,
          expiresAt: '2026-09-20T00:00:00Z',
        },
      ],
    });
  });
  await page.route('**/api/v1/activity/admin/strikes/*/revoke', (route) => {
    writes.push(`POST ${route.request().url()}`);
    return route.fulfill({
      json: {
        strikeId: '11111111-1111-1111-1111-111111111111',
        nickname: 'Ada',
        timestamp: '2026-06-20T00:00:00Z',
        revoked: true,
        expiresAt: '2026-09-20T00:00:00Z',
      },
    });
  });

  await page.goto('/');
  await page.getByTestId('tab-admin').click();
  await expect(page.getByTestId('all-strikes-panel')).toContainText('Ada');

  // Add a strike — confirmation is an in-app dialog (window.confirm is suppressed in Discord's iframe).
  // The picker shows the nickname but sends the member's user id (#139).
  await page.getByTestId('add-strike-nickname').fill('Ada');
  await page.getByTestId('add-strike-submit').click();
  await page.getByTestId('confirm-accept').click();
  await expect
    .poll(() => writes.find((w) => w.includes('/admin/strikes ')))
    .toContain('"memberUserId":"ada-user-id"');

  // Revoke the listed strike.
  await page.getByTestId('strike-revoke').click();
  await page.getByTestId('confirm-accept').click();
  await expect.poll(() => writes.some((w) => w.includes('/revoke'))).toBe(true);
  await expect(page.getByTestId('success-notice')).toContainText('Revoked the strike of Ada');
});

test('completes a linking request with the OTP', async ({ page }) => {
  await mockMe(page, adminMe);
  await mockDashboard(page);
  await mockAdminArea(page);

  let completeBody: unknown = null;
  await page.route('**/api/v1/activity/admin/link-requests/complete', (route) => {
    completeBody = route.request().postDataJSON();
    return route.fulfill({ json: { geoGuessrUserId: 'a'.repeat(24), nickname: 'Ada' } });
  });

  await page.goto('/');
  await page.getByTestId('tab-admin').click();
  await page.getByTestId('admin-tab-linking').click();
  await expect(page.getByTestId('link-requests-panel')).toContainText('Ada on Discord');

  // Back leaves the form without completing anything.
  await page.getByTestId('link-complete').click();
  await page.getByTestId('complete-back').click();
  await expect(page.getByTestId('complete-otp-input')).toHaveCount(0);
  expect(completeBody).toBeNull();

  await page.getByTestId('link-complete').click();
  await page.getByTestId('complete-otp-input').fill('otp-from-geoguessr');
  await page.getByTestId('complete-confirm').click();

  await expect
    .poll(() => completeBody)
    .toMatchObject({ discordUserId: '77', oneTimePassword: 'otp-from-geoguessr' });
});

test('unlinks a member picked from the filtered list', async ({ page }) => {
  await mockMe(page, adminMe);
  await mockDashboard(page);
  await mockAdminArea(page);

  let unlinkBody: unknown = null;
  await page.route('**/api/v1/activity/admin/links/unlink', (route) => {
    unlinkBody = route.request().postDataJSON();
    return route.fulfill({ status: 204 });
  });

  await page.goto('/');
  await page.getByTestId('tab-admin').click();
  await page.getByTestId('admin-tab-linking').click();
  await expect(page.getByTestId('linked-88')).toContainText('BobGeo');

  await page.getByTestId('linked-filter').fill('cygeo');
  await expect(page.getByTestId('linked-88')).toHaveCount(0);
  await page.getByTestId('linked-99').getByTestId('unlink').click();
  await page.getByTestId('confirm-accept').click();

  await expect
    .poll(() => unlinkBody)
    .toEqual({ discordUserId: '99', geoGuessrUserId: 'c'.repeat(24) });
});

test('looks a member up by the user id the picker resolves, not by the typed name', async ({
  page,
}) => {
  await mockMe(page, adminMe);
  await mockDashboard(page);
  await mockAdminArea(page);

  const requested: string[] = [];
  await page.route('**/api/v1/activity/admin/members/*/*', (route) => {
    requested.push(new URL(route.request().url()).pathname);
    return route.fulfill({ status: 404, json: { title: 'Not found' } });
  });

  await page.goto('/');
  await page.getByTestId('tab-admin').click();
  await page.getByTestId('admin-tab-members').click();

  // A name no member has resolves to nobody: the lookup stays disabled.
  await page.getByTestId('lookup-input').fill('Nobody');
  await expect(page.getByTestId('lookup-member-unresolved')).toBeVisible();
  await expect(page.getByTestId('lookup-submit')).toBeDisabled();

  await page.getByTestId('lookup-input').fill('Ada');
  await page.getByTestId('lookup-submit').click();
  await expect(page.getByTestId('lookup-strikes-panel')).toContainText('Ada');
  expect(requested).toContain('/api/v1/activity/admin/members/ada-user-id/strikes');
});

test('the complete form of a linking request fits on a phone', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 800 });
  await mockMe(page, adminMe);
  await mockDashboard(page);
  await mockAdminArea(page);

  await page.goto('/');
  await page.getByTestId('tab-admin').click();
  await page.getByTestId('admin-tab-linking').click();
  await page.getByTestId('link-complete').click();
  await expect(page.getByTestId('complete-back')).toBeInViewport({ ratio: 1 });
  await page.getByTestId('complete-back').click();
  await expect(page.getByTestId('link-complete')).toBeVisible();
});
