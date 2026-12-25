import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { flushPromises, mount } from '@vue/test-utils';
import AdminExcusesView from './AdminExcusesView.vue';
import {
  adminAddExcuse,
  adminFetchExcuses,
  adminFetchMembers,
  adminRemoveExcuse,
  adminUpdateExcuse,
} from '../../api';
import { confirm } from '../../composables/useConfirm';
import { clearNotice, useNotice } from '../../composables/useNotice';
import { queryPlugin, testQueryClient } from '../../test/query';

vi.mock('../../api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../../api')>()),
  adminFetchExcuses: vi.fn(),
  adminFetchMembers: vi.fn(),
  adminAddExcuse: vi.fn(),
  adminUpdateExcuse: vi.fn(),
  adminRemoveExcuse: vi.fn(),
}));
vi.mock('../../composables/useConfirm', () => ({ confirm: vi.fn(() => Promise.resolve(true)) }));

const past = {
  excuseId: 'past',
  nickname: 'Ada',
  from: '2020-07-01T12:00:00Z',
  to: '2020-07-10T12:00:00Z',
};
const current = { ...past, excuseId: 'current', nickname: 'Bob', to: '2099-07-10T12:00:00Z' };
const upcoming = { ...current, excuseId: 'upcoming', from: '2099-07-01T12:00:00Z' };

const notice = useNotice();

async function mountView() {
  const wrapper = mount(AdminExcusesView, {
    global: { plugins: [queryPlugin(testQueryClient())] },
  });
  await flushPromises();
  return wrapper;
}

describe('AdminExcusesView', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(adminFetchMembers).mockResolvedValue([{ userId: 'ada-id', nickname: 'Ada' }]);
    vi.mocked(adminFetchExcuses).mockResolvedValue([past, current, upcoming]);
  });
  afterEach(() => {
    clearNotice();
    vi.useRealTimers();
    vi.unstubAllEnvs();
  });

  it.each([
    ['Pacific/Auckland', -13 * 60],
    ['America/Los_Angeles', 8 * 60],
  ])('shows and edits an excuse by its UTC days in %s', async (timeZone, offset) => {
    vi.stubEnv('TZ', timeZone);
    expect(new Date('2098-12-31T00:00:00Z').getTimezoneOffset()).toBe(offset);
    // As the API sends it: both ends of whole UTC days.
    const excuse = {
      ...current,
      from: '2098-12-30T00:00:00+00:00',
      to: '2098-12-31T23:59:59.999999+00:00',
    };
    vi.mocked(adminFetchExcuses).mockResolvedValue([excuse]);
    vi.mocked(adminUpdateExcuse).mockResolvedValue(excuse);
    const wrapper = await mountView();
    const row = wrapper.find('[data-testid="excuse-current"]');
    expect(row.text()).toContain('Dec 30, 2098 → Dec 31, 2098');

    // Saving an unchanged form changes nothing.
    await row.find('[data-testid="excuse-edit"]').trigger('click');
    await wrapper.find('form').trigger('submit');
    await flushPromises();
    expect(adminUpdateExcuse).toHaveBeenCalledWith('current', '2098-12-30', '2098-12-31');

    await wrapper.find('[data-testid="excuse-remove"]').trigger('click');
    await flushPromises();
    expect(confirm).toHaveBeenCalledWith(
      expect.objectContaining({
        message: expect.stringContaining('(Dec 30, 2098 → Dec 31, 2098)') as string,
      }),
    );
  });

  it('does not call an excuse past during its last day', async () => {
    vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-12-31T15:00:00Z') });
    vi.mocked(adminAddExcuse).mockResolvedValue({ excuseId: 'new' });
    const wrapper = await mountView();
    await wrapper.find('[data-testid="excuse-nickname"]').setValue('Ada');
    await wrapper.find('[data-testid="excuse-from"]').setValue('2026-12-31');
    await wrapper.find('[data-testid="excuse-to"]').setValue('2026-12-31');
    await wrapper.find('form').trigger('submit');
    await flushPromises();

    expect(notice.value?.message).toBe('Added an excuse for Ada: Dec 31, 2026 → Dec 31, 2026.');
  });

  it('hides only past excuses until they are asked for', async () => {
    const wrapper = await mountView();
    expect(wrapper.find('[data-testid="excuse-past"]').exists()).toBe(false);
    expect(wrapper.find('[data-testid="excuse-current"]').exists()).toBe(true);
    expect(wrapper.find('[data-testid="excuse-upcoming"]').exists()).toBe(true);

    await wrapper.find('[data-testid="excuses-show-hidden"]').setValue(true);
    expect(wrapper.find('[data-testid="excuse-past"]').exists()).toBe(true);
  });

  it('filters by member and says what is hidden when nothing is left', async () => {
    const wrapper = await mountView();
    await wrapper.find('[data-testid="excuses-filter"]').setValue('ada');

    expect(wrapper.find('[data-testid="excuses-empty"]').text()).toBe(
      'No current or upcoming excuses match this filter. 1 past is hidden.',
    );
  });

  it('tells what was done and for whom after each change', async () => {
    vi.mocked(adminAddExcuse).mockResolvedValue({ excuseId: 'new' });
    vi.mocked(adminUpdateExcuse).mockResolvedValue(current);
    vi.mocked(adminRemoveExcuse).mockResolvedValue();
    const wrapper = await mountView();
    const submit = async (from: string, to: string) => {
      await wrapper.find('[data-testid="excuse-from"]').setValue(from);
      await wrapper.find('[data-testid="excuse-to"]').setValue(to);
      await wrapper.find('form').trigger('submit');
      await flushPromises();
    };

    await wrapper.find('[data-testid="excuse-nickname"]').setValue('Ada');
    await submit('2020-08-01', '2020-08-05');
    expect(adminAddExcuse).toHaveBeenCalledWith('ada-id', '2020-08-01', '2020-08-05');
    expect(notice.value?.message).toBe(
      'Added an excuse for Ada: Aug 1, 2020 → Aug 5, 2020. Past excuses are hidden in the list.',
    );

    await wrapper
      .find('[data-testid="excuse-current"] [data-testid="excuse-edit"]')
      .trigger('click');
    await submit('2099-08-01', '2099-08-05');
    expect(notice.value?.message).toBe('Changed the excuse of Bob to Aug 1, 2099 → Aug 5, 2099.');

    vi.mocked(confirm).mockResolvedValueOnce(false);
    await wrapper
      .find('[data-testid="excuse-current"] [data-testid="excuse-remove"]')
      .trigger('click');
    await flushPromises();
    expect(confirm).toHaveBeenCalledWith({
      message: "Remove the excuse of Bob (Jul 1, 2020 → Jul 10, 2099)? This can't be undone.",
      danger: true,
    });
    expect(adminRemoveExcuse).not.toHaveBeenCalled();

    await wrapper
      .find('[data-testid="excuse-current"] [data-testid="excuse-remove"]')
      .trigger('click');
    await flushPromises();
    expect(notice.value?.message).toBe('Removed the excuse of Bob (Jul 1, 2020 → Jul 10, 2099).');
  });
});
