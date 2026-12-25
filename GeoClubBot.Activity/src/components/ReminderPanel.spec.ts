import { beforeEach, describe, expect, it, vi } from 'vitest';
import { flushPromises, mount } from '@vue/test-utils';
import ReminderPanel from './ReminderPanel.vue';
import { deleteReminder, fetchReminders } from '../api';
import { confirm } from '../composables/useConfirm';
import { queryPlugin, testQueryClient } from '../test/query';

vi.mock('../api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api')>()),
  fetchReminders: vi.fn(),
  deleteReminder: vi.fn(() => Promise.resolve()),
}));
vi.mock('../composables/useConfirm', () => ({ confirm: vi.fn() }));

const reminder = {
  id: 'r1',
  timeUtc: '17:30',
  localTime: '19:30',
  timeZoneId: 'Europe/Berlin',
  customMessage: 'Play!',
};

describe('ReminderPanel', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(fetchReminders).mockResolvedValue([reminder]);
  });

  it('removes a reminder only once confirmed, naming its time', async () => {
    const wrapper = mount(ReminderPanel, {
      global: { plugins: [queryPlugin(testQueryClient())] },
    });
    await flushPromises();

    vi.mocked(confirm).mockResolvedValueOnce(false);
    await wrapper.find('[data-testid="reminder-remove"]').trigger('click');
    await flushPromises();
    expect(confirm).toHaveBeenCalledWith({
      message:
        "Remove your daily reminder at 19:30 (Europe/Berlin), with its message? This can't be undone.",
      danger: true,
    });
    expect(deleteReminder).not.toHaveBeenCalled();

    vi.mocked(confirm).mockResolvedValueOnce(true);
    await wrapper.find('[data-testid="reminder-remove"]').trigger('click');
    await flushPromises();
    expect(deleteReminder).toHaveBeenCalledWith('r1');
    expect(wrapper.find('[data-testid="reminder-item"]').exists()).toBe(false);
  });
});
