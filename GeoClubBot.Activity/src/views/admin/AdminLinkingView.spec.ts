import { beforeEach, describe, expect, it, vi } from 'vitest';
import { flushPromises, mount } from '@vue/test-utils';
import AdminLinkingView from './AdminLinkingView.vue';
import { adminFetchLinkedAccounts, adminFetchLinkRequests, adminUnlinkAccounts } from '../../api';
import { confirm } from '../../composables/useConfirm';
import { openExternalLink } from '../../discord';
import { queryPlugin, testQueryClient } from '../../test/query';

vi.mock('../../api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../../api')>()),
  adminFetchLinkRequests: vi.fn(),
  adminFetchLinkedAccounts: vi.fn(),
  adminUnlinkAccounts: vi.fn(() => Promise.resolve()),
}));
vi.mock('../../composables/useConfirm', () => ({ confirm: vi.fn(() => Promise.resolve(true)) }));
vi.mock('../../discord', () => ({ openExternalLink: vi.fn(() => Promise.resolve()) }));

const ann = {
  discordUserId: '1',
  discordName: 'Ann',
  geoGuessrUserId: 'a1',
  geoGuessrNickname: 'AnnGeo',
  profileUrl: 'https://www.geoguessr.com/user/a1',
};
const gone = {
  discordUserId: '2',
  discordName: null,
  geoGuessrUserId: 'b2',
  geoGuessrNickname: 'Zoe',
  profileUrl: 'https://www.geoguessr.com/user/b2',
};

async function mountView() {
  const wrapper = mount(AdminLinkingView, {
    global: { plugins: [queryPlugin(testQueryClient())] },
  });
  await flushPromises();
  return wrapper;
}

describe('AdminLinkingView', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(adminFetchLinkRequests).mockResolvedValue([]);
    vi.mocked(adminFetchLinkedAccounts).mockResolvedValue([ann, gone]);
  });

  it('shows the names of a request, and ids only where a name is missing', async () => {
    vi.mocked(adminFetchLinkRequests).mockResolvedValue([
      ann,
      { ...gone, geoGuessrNickname: null },
    ]);

    const wrapper = await mountView();

    const named = wrapper.find('[data-testid="link-request-1"]').text();
    expect(named).toContain('Ann');
    expect(named).toContain('AnnGeo');
    expect(named).not.toContain('a1');
    const unnamed = wrapper.find('[data-testid="link-request-2"]').text();
    expect(unnamed).toContain('Discord user 2');
    expect(unnamed).toContain('b2');
  });

  it('opens a profile outside of Discord', async () => {
    const wrapper = await mountView();

    await wrapper.find('[data-testid="linked-1"] a').trigger('click');

    expect(openExternalLink).toHaveBeenCalledWith(ann.profileUrl);
  });

  it('filters linked members by either name', async () => {
    const wrapper = await mountView();
    const filter = wrapper.find('[data-testid="linked-filter"]');

    await filter.setValue('zoe');
    expect(wrapper.find('[data-testid="linked-1"]').exists()).toBe(false);
    expect(wrapper.find('[data-testid="linked-2"]').exists()).toBe(true);

    await filter.setValue(' ANN ');
    expect(wrapper.find('[data-testid="linked-1"]').exists()).toBe(true);
    expect(wrapper.find('[data-testid="linked-2"]').exists()).toBe(false);

    await filter.setValue('nobody');
    expect(wrapper.find('[data-testid="linked-no-match"]').exists()).toBe(true);
  });

  it('unlinks the picked member once confirmed, and reads the list again', async () => {
    const wrapper = await mountView();

    vi.mocked(confirm).mockResolvedValueOnce(false);
    await wrapper.find('[data-testid="linked-1"] [data-testid="unlink"]').trigger('click');
    await flushPromises();
    expect(adminUnlinkAccounts).not.toHaveBeenCalled();

    vi.mocked(adminFetchLinkedAccounts).mockResolvedValue([gone]);
    await wrapper.find('[data-testid="linked-1"] [data-testid="unlink"]').trigger('click');
    await flushPromises();
    expect(adminUnlinkAccounts).toHaveBeenCalledWith('1', 'a1');
    expect(wrapper.find('[data-testid="linked-1"]').exists()).toBe(false);
  });
});
