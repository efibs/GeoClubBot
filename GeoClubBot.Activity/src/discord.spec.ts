import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { initializeDiscord } from './discord';
import { exchangeToken, setAccessToken } from './api';

const sdk = vi.hoisted(() => ({
  ready: vi.fn(),
  commands: { authorize: vi.fn(), authenticate: vi.fn() },
}));

vi.mock('@discord/embedded-app-sdk', () => ({
  DiscordSDK: vi.fn(function () {
    return sdk;
  }),
}));
vi.mock('./config', () => ({ isBypass: false }));
vi.mock('./api', () => ({
  fetchConfig: vi.fn(() => Promise.resolve({ clientId: '1' })),
  exchangeToken: vi.fn(() => Promise.resolve('token')),
  setAccessToken: vi.fn(),
}));

function after<T>(ms: number, value: T): Promise<T> {
  return new Promise((resolve) => setTimeout(() => resolve(value), ms));
}

describe('initializeDiscord', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.clearAllMocks();
    vi.spyOn(console, 'info').mockImplementation(() => {});
    sdk.ready.mockResolvedValue(undefined);
    sdk.commands.authorize.mockResolvedValue({ code: 'code' });
    sdk.commands.authenticate.mockResolvedValue({});
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('waits almost two minutes for the member to authorize', async () => {
    sdk.commands.authorize.mockImplementation(() => after(119_000, { code: 'code' }));

    const result = initializeDiscord();
    await vi.advanceTimersByTimeAsync(119_000);

    await expect(result).resolves.toEqual({ accessToken: 'token' });
  });

  it('gives up after two minutes and ignores an answer that comes later', async () => {
    sdk.commands.authorize.mockImplementation(() => after(130_000, { code: 'late' }));

    const result = expect(initializeDiscord()).rejects.toThrow(
      'Discord authorization timed out after 120s.',
    );
    await vi.advanceTimersByTimeAsync(120_000);
    await result;
    await vi.advanceTimersByTimeAsync(10_000);

    expect(exchangeToken).not.toHaveBeenCalled();
    expect(setAccessToken).not.toHaveBeenCalled();
  });

  it('still gives the other steps 15 seconds', async () => {
    sdk.ready.mockImplementation(() => new Promise(() => {}));

    const result = expect(initializeDiscord()).rejects.toThrow(
      'Discord handshake (ready) timed out after 15s.',
    );
    await vi.advanceTimersByTimeAsync(15_000);

    await result;
  });
});
