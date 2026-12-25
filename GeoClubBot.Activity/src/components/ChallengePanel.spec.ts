import { beforeEach, describe, expect, it, vi } from 'vitest';
import { flushPromises, mount } from '@vue/test-utils';
import ChallengePanel from './ChallengePanel.vue';
import { openExternalLink } from '../discord';

vi.mock('../discord', () => ({ openExternalLink: vi.fn() }));

const easyUrl = 'https://www.geoguessr.com/challenge/easy';
const hardUrl = 'https://www.geoguessr.com/challenge/hard';

function mountPlayable() {
  return mount(ChallengePanel, {
    props: {
      challenges: [
        { difficulty: 'Easy', playUrl: easyUrl, players: [] },
        { difficulty: 'Hard', playUrl: hardUrl, players: [] },
      ],
      viewerNickname: null,
    },
  });
}

beforeEach(() => {
  vi.mocked(openExternalLink).mockReset().mockResolvedValue(undefined);
});

describe('ChallengePanel', () => {
  it('shows the empty state with no active challenges', () => {
    const wrapper = mount(ChallengePanel, { props: { challenges: [], viewerNickname: null } });

    expect(wrapper.find('[data-testid="challenge-empty"]').exists()).toBe(true);
  });

  it('renders each difficulty with its players and highlights the viewer', () => {
    const challenges = [
      {
        difficulty: 'Easy',
        playUrl: null,
        players: [{ rank: 1, nickname: 'Alice', totalScore: '5000 points', totalDistance: '10km' }],
      },
    ];

    const wrapper = mount(ChallengePanel, { props: { challenges, viewerNickname: 'Alice' } });

    expect(wrapper.text()).toContain('Easy');
    expect(wrapper.text()).toContain('Alice');
    expect(wrapper.text()).toContain('5000 points');
    expect(wrapper.find('.is-viewer').exists()).toBe(true);
    // Nothing to open, so no button.
    expect(wrapper.find('[data-testid="challenge-play"]').exists()).toBe(false);
  });

  it('opens the challenge of the difficulty whose Play button is clicked', async () => {
    const wrapper = mountPlayable();
    const buttons = wrapper.findAll('[data-testid="challenge-play"]');

    expect(buttons.map((b) => b.attributes('href'))).toEqual([easyUrl, hardUrl]);
    expect(buttons[1].text()).toBe('Play');
    expect(buttons[1].attributes('aria-label')).toBe('Play the Hard challenge');

    await buttons[1].trigger('click');
    await flushPromises();

    expect(openExternalLink).toHaveBeenCalledExactlyOnceWith(hardUrl);
    expect(wrapper.find('[data-testid="challenge-play-failed"]').exists()).toBe(false);
  });

  it('shows the link when it cannot be opened', async () => {
    vi.mocked(openExternalLink).mockRejectedValue(new Error('not supported'));
    const wrapper = mountPlayable();

    await wrapper.findAll('[data-testid="challenge-play"]')[0].trigger('click');
    await flushPromises();

    const notes = wrapper.findAll('[data-testid="challenge-play-failed"]');
    expect(notes).toHaveLength(1);
    expect(notes[0].text()).toContain(easyUrl);
  });
});
