import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { flushPromises, mount } from '@vue/test-utils';
import AdminLinkingView from './AdminLinkingView.vue';
import {
  adminCancelLinkRequest,
  adminCompleteLinkRequest,
  adminFetchLinkedAccounts,
  adminFetchLinkRequests,
  adminUnlinkAccounts,
} from '../../api';
import { confirm } from '../../composables/useConfirm';
import { clearNotice, useNotice } from '../../composables/useNotice';
import { openExternalLink } from '../../discord';
import { queryPlugin, testQueryClient } from '../../test/query';

vi.mock('../../api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../../api')>()),
  adminFetchLinkRequests: vi.fn(),
  adminFetchLinkedAccounts: vi.fn(),
  adminUnlinkAccounts: vi.fn(() => Promise.resolve()),
  adminCancelLinkRequest: vi.fn(() => Promise.resolve()),
  adminCompleteLinkRequest: vi.fn(),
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

const notice = useNotice();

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
  afterEach(clearNotice);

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
    expect(vi.mocked(confirm).mock.lastCall?.[0]).toMatchObject({
      message: expect.stringMatching(/^Unlink Ann from the GeoGuessr account AnnGeo\?.*undone/),
    });

    vi.mocked(adminFetchLinkedAccounts).mockResolvedValue([gone]);
    await wrapper.find('[data-testid="linked-1"] [data-testid="unlink"]').trigger('click');
    await flushPromises();
    expect(adminUnlinkAccounts).toHaveBeenCalledWith('1', 'a1');
    expect(wrapper.find('[data-testid="linked-1"]').exists()).toBe(false);
    expect(notice.value?.message).toBe('Unlinked Ann from the GeoGuessr account AnnGeo.');
  });

  it('leaves the complete form with Back, completing nothing and forgetting the password', async () => {
    vi.mocked(adminFetchLinkRequests).mockResolvedValue([ann]);
    const wrapper = await mountView();
    await wrapper.find('[data-testid="link-complete"]').trigger('click');
    await wrapper.find('[data-testid="complete-otp-input"]').setValue('secret');

    await wrapper.find('[data-testid="complete-back"]').trigger('click');

    expect(wrapper.find('[data-testid="complete-otp-input"]').exists()).toBe(false);
    expect(adminCompleteLinkRequest).not.toHaveBeenCalled();
    await wrapper.find('[data-testid="link-complete"]').trigger('click');
    const input = wrapper.find('[data-testid="complete-otp-input"]').element as HTMLInputElement;
    expect(input.value).toBe('');
  });

  it('tells who was linked and whose request was cancelled', async () => {
    vi.mocked(adminFetchLinkRequests).mockResolvedValue([ann]);
    vi.mocked(adminCompleteLinkRequest).mockResolvedValue({
      geoGuessrUserId: 'a1',
      nickname: 'AnnGeo',
    });
    const wrapper = await mountView();
    await wrapper.find('[data-testid="link-complete"]').trigger('click');
    await wrapper.find('[data-testid="complete-otp-input"]').setValue('secret');
    await wrapper.find('[data-testid="complete-confirm"]').trigger('click');
    await flushPromises();
    expect(notice.value?.message).toBe('Linked Ann to the GeoGuessr account AnnGeo.');

    await wrapper.find('[data-testid="link-request-cancel"]').trigger('click');
    await flushPromises();
    expect(vi.mocked(confirm).mock.lastCall?.[0]).toMatchObject({
      message: expect.stringMatching(
        /^End the request of Ann to link the GeoGuessr account AnnGeo\?.*undone/,
      ),
    });
    expect(adminCancelLinkRequest).toHaveBeenCalledWith('1', 'a1');
    expect(notice.value?.message).toBe('Cancelled the linking request of Ann.');
  });
});
