import { beforeEach, describe, expect, it, vi } from 'vitest';
import { mount } from '@vue/test-utils';
import ErrorScreen from './ErrorScreen.vue';
import { restartDashboard } from '../restart';

vi.mock('../restart', () => ({ restartDashboard: vi.fn() }));

describe('ErrorScreen', () => {
  beforeEach(() => vi.mocked(restartDashboard).mockClear());

  it('shows the message and does nothing by itself', () => {
    const wrapper = mount(ErrorScreen, { props: { message: 'It broke.' } });

    expect(wrapper.text()).toContain('It broke.');
    expect(wrapper.get('[data-testid="try-again"]').text()).toBe('Try again');
    expect(restartDashboard).not.toHaveBeenCalled();
  });

  it('restarts once, however often the button is clicked', async () => {
    const wrapper = mount(ErrorScreen, { props: { message: 'It broke.' } });
    const button = wrapper.get('[data-testid="try-again"]');

    // Two clicks before Vue has re-rendered the button as disabled, and one after.
    const first = button.trigger('click');
    const second = button.trigger('click');
    await Promise.all([first, second]);
    await button.trigger('click');

    expect(restartDashboard).toHaveBeenCalledTimes(1);
    expect(button.attributes('disabled')).toBeDefined();
  });
});
