import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { nextTick } from 'vue';
import { mount } from '@vue/test-utils';
import SuccessNotice from '../components/SuccessNotice.vue';
import { clearNotice, noticeDurationMs, showNotice } from './useNotice';

describe('success notice', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });
  afterEach(() => {
    clearNotice();
    vi.useRealTimers();
  });

  it('is announced from a live region that is there before the notice', async () => {
    const wrapper = mount(SuccessNotice);
    expect(wrapper.attributes('role')).toBe('status');
    expect(wrapper.text()).toBe('');

    showNotice('Added a strike to Ada.');
    await nextTick();

    expect(wrapper.text()).toContain('Added a strike to Ada.');
  });

  it('disappears by itself, a newer notice having its full time', async () => {
    const wrapper = mount(SuccessNotice);
    showNotice('First');
    vi.advanceTimersByTime(noticeDurationMs - 1);
    showNotice('Second');
    vi.advanceTimersByTime(noticeDurationMs - 1);
    await nextTick();
    expect(wrapper.text()).toContain('Second');

    vi.advanceTimersByTime(1);
    await nextTick();
    expect(wrapper.text()).toBe('');
  });

  it('puts the same text in again as a new element, so that it is announced again', async () => {
    const wrapper = mount(SuccessNotice);
    showNotice('Same');
    await nextTick();
    const first = wrapper.find('p').element;
    showNotice('Same');
    await nextTick();
    expect(wrapper.find('p').element).not.toBe(first);
  });
});
