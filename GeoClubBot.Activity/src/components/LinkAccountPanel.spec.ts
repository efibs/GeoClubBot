import { beforeEach, describe, expect, it, vi } from 'vitest';
import { flushPromises, mount } from '@vue/test-utils';
import LinkAccountPanel from './LinkAccountPanel.vue';
import { ApiError, cancelLinkRequest, startLinkRequest } from '../api';
import { confirm } from '../composables/useConfirm';
import { openExternalLink } from '../discord';
import { queryPlugin, testQueryClient } from '../test/query';
import type { MeDto } from '../types';

vi.mock('../api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../api')>();
  return {
    ...actual,
    fetchMe: vi.fn(() => Promise.reject(new Error('no session'))),
    startLinkRequest: vi.fn(),
    cancelLinkRequest: vi.fn(),
  };
});

vi.mock('../composables/useConfirm', () => ({ confirm: vi.fn() }));
vi.mock('../discord', () => ({ openExternalLink: vi.fn(() => Promise.resolve()) }));

const mockedStart = vi.mocked(startLinkRequest);

const unlinkedMe: MeDto = {
  discordUserId: '42',
  isAdmin: false,
  linked: null,
  club: null,
  openLinkRequest: null,
  linkingAdmins: [],
  guides: [],
};

function mountPanel(me: MeDto) {
  const client = testQueryClient(me);
  return mount(LinkAccountPanel, { global: { plugins: [queryPlugin(client)] } });
}

describe('LinkAccountPanel', () => {
  beforeEach(() => {
    mockedStart.mockReset();
  });

  it('shows the start form when there is no open request', () => {
    const wrapper = mountPanel(unlinkedMe);

    expect(wrapper.find('[data-testid="link-profile-input"]').exists()).toBe(true);
    expect(wrapper.find('[data-testid="link-otp"]').exists()).toBe(false);
  });

  it('shows the OTP and cancel action for an open request', () => {
    const wrapper = mountPanel({
      ...unlinkedMe,
      openLinkRequest: { geoGuessrUserId: 'a'.repeat(24), oneTimePassword: 'otp-1234' },
    });

    expect(wrapper.find('[data-testid="link-otp"]').text()).toContain('otp-1234');
    expect(wrapper.find('[data-testid="link-cancel"]').exists()).toBe(true);
    expect(wrapper.find('[data-testid="link-profile-input"]').exists()).toBe(false);
  });

  it('cancels the request only once confirmed', async () => {
    vi.mocked(cancelLinkRequest).mockResolvedValue();
    const wrapper = mountPanel({
      ...unlinkedMe,
      openLinkRequest: { geoGuessrUserId: 'a'.repeat(24), oneTimePassword: 'otp-1234' },
    });

    vi.mocked(confirm).mockResolvedValueOnce(false);
    await wrapper.find('[data-testid="link-cancel"]').trigger('click');
    await flushPromises();
    expect(vi.mocked(confirm).mock.lastCall?.[0]).toMatchObject({
      message: expect.stringContaining(`the GeoGuessr account ${'a'.repeat(24)}?`),
    });
    expect(cancelLinkRequest).not.toHaveBeenCalled();

    vi.mocked(confirm).mockResolvedValueOnce(true);
    await wrapper.find('[data-testid="link-cancel"]').trigger('click');
    await flushPromises();
    expect(cancelLinkRequest).toHaveBeenCalledOnce();
  });

  it('names no one when no admins are configured', () => {
    const wrapper = mountPanel({
      ...unlinkedMe,
      openLinkRequest: { geoGuessrUserId: 'a'.repeat(24), oneTimePassword: 'otp-1234' },
    });

    expect(wrapper.find('[data-testid="link-whom"]').text()).toContain('a club admin.');
    expect(wrapper.find('[data-testid="link-admin"]').exists()).toBe(false);
  });

  it('names the admins to message and opens their GeoGuessr profiles', async () => {
    const wrapper = mountPanel({
      ...unlinkedMe,
      openLinkRequest: { geoGuessrUserId: 'a'.repeat(24), oneTimePassword: 'otp-1234' },
      linkingAdmins: ['Ann', 'Ben', 'Cy'].map((name) => ({
        name,
        profileUrl: `https://www.geoguessr.com/user/${name}`,
      })),
    });

    expect(wrapper.find('[data-testid="link-whom"]').text()).toBe(
      'In GeoGuessr, send it as a direct message to Ann, Ben or Cy.',
    );

    await wrapper.findAll('[data-testid="link-admin"]')[1].trigger('click');
    expect(openExternalLink).toHaveBeenCalledWith('https://www.geoguessr.com/user/Ben');
  });

  it('leaves reading the profile link to the backend', async () => {
    const link = 'geoguessr.com/de/user/62c353a29d0d57e7b9a3383f/?ref=share';
    mockedStart.mockResolvedValue({
      geoGuessrUserId: '62c353a29d0d57e7b9a3383f',
      oneTimePassword: 'otp',
    });
    const wrapper = mountPanel(unlinkedMe);

    await wrapper.find('[data-testid="link-profile-input"]').setValue(`  ${link} `);
    await wrapper.find('form').trigger('submit');
    await flushPromises();

    expect(mockedStart).toHaveBeenCalledWith(link);
  });

  it('shows why the backend refused a link', async () => {
    mockedStart.mockRejectedValue(new ApiError('That is not a link to a GeoGuessr profile.', 400));
    const wrapper = mountPanel(unlinkedMe);

    await wrapper
      .find('[data-testid="link-profile-input"]')
      .setValue('https://example.com/not-a-profile');
    await wrapper.find('form').trigger('submit');
    await flushPromises();

    expect(wrapper.find('[data-testid="link-error"]').text()).toContain(
      'not a link to a GeoGuessr profile',
    );
  });
});
