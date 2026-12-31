import { expect, test } from '@playwright/test';
import { mockDashboard, mockMe, mockMemberTabs } from './fixtures';

test('switches between the member tabs', async ({ page }) => {
  await mockMe(page);
  await mockDashboard(page);
  await mockMemberTabs(page);
  await page.goto('/');

  // Overview is the landing tab.
  await expect(page.getByTestId('club-name')).toBeVisible();

  await page.getByTestId('tab-missions').click();
  await expect(page.getByTestId('missions-view')).toBeVisible();
  await expect(page.getByTestId('todays-xp-tile')).toContainText('51,230 XP');
  await expect(page.getByTestId('todays-xp-tile')).toContainText('21 / 30');
  await expect(page.getByTestId('daily-claim-hint')).toContainText('one club mission a day');
  const board = page.getByTestId('board-panel');
  await expect(board.getByTestId('tile-grid').locator('.tile')).toHaveCount(4);
  await expect(board.getByTestId('board-viewer-state')).toContainText('Finish your open mission');
  await expect(board.getByTestId('open-claims')).toContainText('You — Win 2 Ranked Duels');

  await page.getByTestId('tab-me').click();
  await expect(page.getByTestId('me-view')).toBeVisible();
  await expect(page.getByTestId('profile-panel')).toContainText('Gold II');
  await expect(page.getByTestId('my-week-panel')).toContainText('missions');
  await expect(page.getByTestId('my-week-panel').locator('.requirement.met')).toHaveCount(1);
  await expect(page.getByTestId('my-activity-panel')).toContainText('4,200 XP');
  await expect(page.getByTestId('my-strikes-panel')).toContainText('1 of 2 strikes');
  await expect(page.getByTestId('my-strikes-panel')).toContainText('Jul 1, 2026 → Jul 10, 2026');
  // The seven days of baseWeekActivity: the streak kept on 5, missions on 2.
  const dayStrip = page.getByTestId('day-strip');
  await expect(dayStrip.locator('.day-cell')).toHaveCount(7);
  await expect(dayStrip.locator('.day-cell.done')).toHaveCount(5);
  await expect(dayStrip.locator('.day-missions', { hasText: '🎯' })).toHaveCount(2);

  await page.getByTestId('tab-overview').click();
  await expect(page.getByTestId('club-name')).toBeVisible();
});

test.describe('on a phone', () => {
  test.use({ viewport: { width: 375, height: 700 }, hasTouch: true });

  test('tapping a mission tile shows its details and a second tap hides them', async ({ page }) => {
    await mockMe(page);
    await mockDashboard(page);
    await mockMemberTabs(page);
    await page.goto('/');
    await page.getByTestId('tab-missions').click();

    const tile = page.getByRole('button', { name: /Claimed by you · help requested/ });
    const details = page.getByTestId('tile-details');
    await tile.tap();
    await expect(details).toContainText('Win 2 Ranked Duels');
    await expect(details).toContainText('0/2');
    await expect(tile).toHaveAttribute('aria-expanded', 'true');

    await tile.tap();
    await expect(details).toHaveCount(0);

    // The same by keyboard.
    await tile.focus();
    await page.keyboard.press('Enter');
    await expect(details).toBeVisible();

    await expect(page.getByTestId('free-missions').locator('.row')).toHaveCount(2);
  });
});

test('the me tab shows the not-linked state for an unlinked viewer', async ({ page }) => {
  await mockMe(page, {
    discordUserId: '42',
    isAdmin: false,
    linked: null,
    club: null,
    openLinkRequest: null,
    linkingAdmins: [],
    guides: [],
  });
  await mockDashboard(page, {
    club: null,
    viewer: null,
    leaderboard: [],
    challenges: [],
    streaks: [],
  });

  await page.goto('/');
  await page.getByTestId('tab-me').click();

  await expect(page.getByTestId('link-account-panel')).toBeVisible();
  await expect(page.getByTestId('profile-panel')).toHaveCount(0);
});

test('overview data survives a tab round-trip without refetching eagerly', async ({ page }) => {
  let dashboardCalls = 0;
  await mockMe(page);
  await page.route('**/api/v1/activity/dashboard**', (route) => {
    dashboardCalls += 1;
    return route.fulfill({
      json: {
        club: { name: 'Globetrotters', level: 12 },
        viewer: null,
        leaderboard: [],
        challenges: [],
        streaks: [],
      },
    });
  });

  await page.goto('/');
  await expect(page.getByTestId('club-name')).toBeVisible();
  const before = dashboardCalls;

  await page.getByTestId('tab-missions').click();
  await expect(page.getByTestId('missions-view')).toBeVisible();
  await page.getByTestId('tab-overview').click();

  // Returning refreshes silently (one background call), it does not refetch with a spinner.
  await expect(page.getByTestId('club-name')).toBeVisible();
  await expect.poll(() => dashboardCalls).toBe(before + 1);
});
