import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import GuideView from './GuideView.vue';
import { openGuide } from '../api';
import { openExternalLink } from '../discord';
import { queryPlugin, testQueryClient } from '../test/query';

vi.mock('../api', () => ({
  fetchMe: vi.fn(),
  openGuide: vi.fn(),
  toErrorMessage: (error: Error) => error.message,
}));
vi.mock('../discord', () => ({ openExternalLink: vi.fn() }));

let wrapper: VueWrapper;

async function mountGuide(): Promise<void> {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [{ path: '/guides/:key', component: GuideView }],
  });
  await router.push('/guides/example');
  const client = testQueryClient({
    discordUserId: '42',
    isAdmin: false,
    linked: null,
    club: null,
    openLinkRequest: null,
    linkingAdmins: [],
    guides: [{ key: 'example', name: 'Example guide' }],
  });
  wrapper = mount(GuideView, {
    attachTo: document.body,
    global: { plugins: [queryPlugin(client), router] },
  });
  await flushPromises();
}

const frame = () => wrapper.find<HTMLIFrameElement>('[data-testid="guide-frame"]');

async function send(data: unknown, from: { source?: Window | null; origin?: string } = {}) {
  window.dispatchEvent(
    new MessageEvent('message', {
      data,
      source: frame().element.contentWindow,
      origin: window.location.origin,
      ...from,
    }),
  );
  await flushPromises();
}

describe('GuideView', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(openGuide).mockResolvedValue('about:blank?first');
  });

  afterEach(() => wrapper.unmount());

  it('shows the page of the guide in the address', async () => {
    await mountGuide();

    expect(openGuide).toHaveBeenCalledWith('example');
    expect(frame().attributes()).toMatchObject({
      src: 'about:blank?first',
      title: 'Example guide',
    });
  });

  it('says why a guide cannot be opened and tries again', async () => {
    vi.mocked(openGuide).mockRejectedValueOnce(new Error('Example guide is not available.'));
    await mountGuide();

    expect(wrapper.find('[data-testid="guide-error"]').text()).toContain('is not available');

    await wrapper.find('[data-testid="guide-retry"]').trigger('click');
    await flushPromises();
    expect(frame().exists()).toBe(true);
  });

  it('opens links of the guide outside the activity', async () => {
    await mountGuide();
    await send({ type: 'guide:open-link', url: 'https://example.org/a' });

    expect(openExternalLink).toHaveBeenCalledExactlyOnceWith('https://example.org/a');
  });

  it('ignores other messages, other senders and unsafe links', async () => {
    await mountGuide();
    const link = { type: 'guide:open-link', url: 'https://example.org/a' };
    await send(link, { source: window });
    await send(link, { origin: 'https://elsewhere.example' });
    await send({ type: 'guide:open-link', url: 'javascript:alert(1)' });
    await send({ type: 'guide:open-link' });
    await send(null);

    expect(openExternalLink).not.toHaveBeenCalled();
  });

  it('opens an expired guide again', async () => {
    await mountGuide();
    vi.mocked(openGuide).mockResolvedValue('about:blank?second');
    await send({ type: 'guide:expired' });

    expect(frame().attributes('src')).toBe('about:blank?second');
  });
});
