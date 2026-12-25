import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { flushPromises, mount } from '@vue/test-utils';
import AdminStrikesView from './AdminStrikesView.vue';
import {
  adminAddStrike,
  adminFetchMembers,
  adminFetchRelevantStrikes,
  adminFetchStrikes,
  adminRevokeStrike,
  adminUnrevokeStrike,
} from '../../api';
import { confirm } from '../../composables/useConfirm';
import { clearNotice, useNotice } from '../../composables/useNotice';
import { queryPlugin, testQueryClient } from '../../test/query';

vi.mock('../../api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../../api')>()),
  adminFetchStrikes: vi.fn(),
  adminFetchRelevantStrikes: vi.fn(() => Promise.resolve([])),
  adminFetchMembers: vi.fn(),
  adminAddStrike: vi.fn(),
  adminRevokeStrike: vi.fn(),
  adminUnrevokeStrike: vi.fn(),
}));
vi.mock('../../composables/useConfirm', () => ({ confirm: vi.fn(() => Promise.resolve(false)) }));

function strike(strikeId: string, nickname: string, revoked = false) {
  return {
    strikeId,
    nickname,
    revoked,
    timestamp: '2026-07-04T12:00:00Z',
    expiresAt: '2026-10-04T12:00:00Z',
  };
}

const notice = useNotice();

async function mountView() {
  const wrapper = mount(AdminStrikesView, {
    global: { plugins: [queryPlugin(testQueryClient())] },
  });
  await flushPromises();
  return wrapper;
}

describe('AdminStrikesView', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(adminFetchRelevantStrikes).mockResolvedValue([]);
    vi.mocked(adminFetchMembers).mockResolvedValue([{ userId: 'ada-id', nickname: 'Ada' }]);
    vi.mocked(adminFetchStrikes).mockResolvedValue([
      strike('1', 'Ada'),
      strike('2', 'Bob'),
      strike('3', 'Ada', true),
    ]);
  });
  afterEach(clearNotice);

  it('hides revoked strikes until they are asked for', async () => {
    const wrapper = await mountView();
    expect(wrapper.find('[data-testid="strike-3"]').exists()).toBe(false);
    expect(wrapper.text()).toContain('Show revoked strikes (1)');

    await wrapper.find('[data-testid="strikes-show-hidden"]').setValue(true);
    expect(wrapper.find('[data-testid="strike-3"]').exists()).toBe(true);
  });

  it('filters by member', async () => {
    const wrapper = await mountView();
    await wrapper.find('[data-testid="strikes-filter"]').setValue(' ada');
    expect(wrapper.find('[data-testid="strike-1"]').exists()).toBe(true);
    expect(wrapper.find('[data-testid="strike-2"]').exists()).toBe(false);
  });

  it('says why no strike is listed', async () => {
    vi.mocked(adminFetchStrikes).mockResolvedValue([
      strike('1', 'Ada', true),
      strike('2', 'Ada', true),
      strike('3', 'Bob', true),
    ]);
    const wrapper = await mountView();
    const empty = () => wrapper.find('[data-testid="all-strikes-empty"]').text();
    expect(empty()).toBe('No active strikes. 3 revoked are hidden.');

    const filter = wrapper.find('[data-testid="strikes-filter"]');
    await filter.setValue('bob');
    expect(empty()).toBe('No active strikes match this filter. 1 revoked is hidden.');

    await filter.setValue('nobody');
    expect(empty()).toBe('No strikes match this filter.');
  });

  it('offers no filter while there are no strikes at all', async () => {
    vi.mocked(adminFetchStrikes).mockResolvedValue([]);
    const wrapper = await mountView();
    expect(wrapper.find('[data-testid="all-strikes-empty"]').text()).toBe('No strikes recorded.');
    expect(wrapper.find('[data-testid="strikes-filter"]').exists()).toBe(false);
  });

  it('does not blame the filter once the last strike is gone', async () => {
    vi.mocked(adminFetchStrikes).mockResolvedValueOnce([strike('1', 'Ada')]);
    vi.mocked(adminFetchStrikes).mockResolvedValue([]);
    vi.mocked(adminRevokeStrike).mockResolvedValue(strike('1', 'Ada', true));
    const wrapper = await mountView();
    await wrapper.find('[data-testid="strikes-filter"]').setValue('ada');
    await wrapper.find('[data-testid="strike-revoke"]').trigger('click');
    await flushPromises();
    expect(wrapper.find('[data-testid="all-strikes-empty"]').text()).toBe('No strikes recorded.');
  });

  it('tells what was done and for whom after each change', async () => {
    vi.mocked(adminAddStrike).mockResolvedValue({ strikeId: '4' });
    vi.mocked(adminRevokeStrike).mockResolvedValue(strike('1', 'Ada', true));
    vi.mocked(adminUnrevokeStrike).mockResolvedValue(strike('3', 'Ada'));
    const wrapper = await mountView();

    await wrapper.find('[data-testid="add-strike-nickname"]').setValue('Ada');
    await wrapper.find('[data-testid="add-strike-date"]').setValue('2026-07-05');
    await wrapper.find('form').trigger('submit');
    await flushPromises();
    expect(notice.value?.message).toBe('Added a strike to Ada, dated Jul 5, 2026.');

    await wrapper.find('[data-testid="strike-1"] [data-testid="strike-revoke"]').trigger('click');
    await flushPromises();
    expect(notice.value?.message).toBe('Revoked the strike of Ada from Jul 4, 2026.');

    await wrapper.find('[data-testid="strikes-show-hidden"]').setValue(true);
    await wrapper.find('[data-testid="strike-3"] [data-testid="strike-unrevoke"]').trigger('click');
    await flushPromises();
    expect(notice.value?.message).toBe('Restored the strike of Ada from Jul 4, 2026.');

    // Each of these can be taken back, so none asks first (#657).
    expect(confirm).not.toHaveBeenCalled();
  });

  it('shows only the error when a change fails, not the last success', async () => {
    vi.mocked(adminRevokeStrike)
      .mockResolvedValueOnce(strike('1', 'Ada', true))
      .mockRejectedValueOnce(new Error('offline'));
    const wrapper = await mountView();
    const revoke = wrapper.find('[data-testid="strike-1"] [data-testid="strike-revoke"]');
    await revoke.trigger('click');
    await flushPromises();
    expect(notice.value).not.toBeNull();

    await revoke.trigger('click');
    await flushPromises();
    expect(notice.value).toBeNull();
    expect(wrapper.find('[data-testid="error-banner"]').exists()).toBe(true);
  });
});
