import { describe, expect, it } from 'vitest';
import { mount } from '@vue/test-utils';
import MyStrikesPanel from './MyStrikesPanel.vue';

const strike = { givenAt: '2026-06-20T12:00:00Z', expiresAt: '2026-12-15T12:00:00Z' };

describe('MyStrikesPanel', () => {
  it('shows the strikes against the limit, their expiry and the excuses', () => {
    const wrapper = mount(MyStrikesPanel, {
      props: {
        own: {
          maxNumStrikes: 2,
          strikes: [strike],
          excuses: [{ from: '2026-07-01T00:00:00Z', to: '2026-07-10T23:59:59.999Z' }],
        },
      },
    });

    expect(wrapper.text()).toContain('1 of 2 strikes');
    expect(wrapper.find('[data-testid="my-strike"]').text()).toContain('expires Dec 15, 2026');
    // The last excused day, whatever the time zone of the viewer.
    expect(wrapper.find('[data-testid="my-excuse"]').text()).toContain(
      'Jul 1, 2026 → Jul 10, 2026',
    );
    expect(wrapper.find('[data-testid="out-of-strikes"]').exists()).toBe(false);
  });

  it('explains what being out of strikes means', () => {
    const wrapper = mount(MyStrikesPanel, {
      props: { own: { maxNumStrikes: 0, strikes: [strike], excuses: [] } },
    });

    expect(wrapper.text()).toContain('1 strike, only 0 allowed');
    expect(wrapper.find('[data-testid="out-of-strikes"]').exists()).toBe(true);
  });

  it('says so when there is nothing', () => {
    const wrapper = mount(MyStrikesPanel, {
      props: { own: { maxNumStrikes: 2, strikes: [], excuses: [] } },
    });

    expect(wrapper.text()).toContain('0 of 2 strikes');
    expect(wrapper.text()).toContain('No current or upcoming excuses.');
  });
});
