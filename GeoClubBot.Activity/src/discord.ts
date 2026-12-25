import { DiscordSDK } from '@discord/embedded-app-sdk';
import { isBypass } from './config';
import { exchangeToken, fetchConfig, setAccessToken } from './api';

export interface AuthResult {
  accessToken: string;
}

// Per-step handshake timeouts. `authorize` waits on the member reading Discord's dialog and
// clicking "Authorize", so it gets two minutes; the rest are network round-trips.
const STEP_TIMEOUT_MS = 15_000;
const AUTHORIZE_TIMEOUT_MS = 120_000;

let discordSdk: DiscordSDK | null = null;

/**
 * Opens a page outside the activity. Discord blocks plain links in its iframe, so inside Discord the
 * client is asked to open it; in bypass mode it is an ordinary new tab.
 */
export async function openExternalLink(url: string): Promise<void> {
  if (discordSdk) {
    await discordSdk.commands.openExternalLink({ url });
  } else {
    window.open(url, '_blank', 'noopener');
  }
}

/** Rejects with a descriptive error if the wrapped promise hasn't settled in time. */
function withTimeout<T>(promise: Promise<T>, ms: number, label: string): Promise<T> {
  return Promise.race([
    promise,
    new Promise<T>((_, reject) =>
      setTimeout(() => reject(new Error(`${label} timed out after ${ms / 1000}s.`)), ms),
    ),
  ]);
}

/**
 * Runs the Discord Embedded App SDK handshake and returns the resolved access token:
 * `ready()` → `authorize(identify)` → backend code-for-token exchange → `authenticate()`.
 *
 * Each step is bounded by a timeout and reports progress via {@link onStep} and the console, so a
 * stalled handshake surfaces as a visible error instead of an endless "connecting" state.
 *
 * In bypass mode (local dev / E2E outside Discord) the SDK is skipped entirely and a placeholder
 * token is used; the backend is then exercised through the Vite proxy or mocked by the test.
 */
export async function initializeDiscord(onStep?: (step: string) => void): Promise<AuthResult> {
  if (isBypass) {
    const token = 'dev-bypass-token';
    setAccessToken(token);
    return { accessToken: token };
  }

  // The Discord client id is served by the backend at runtime (from DiscordActivity:ClientId) rather
  // than baked into the bundle, so this image isn't tied to one Discord application.
  onStep?.('Loading configuration…');
  console.info('[activity] fetching runtime config…');
  const { clientId } = await withTimeout(fetchConfig(), STEP_TIMEOUT_MS, 'Loading configuration');
  if (!clientId) {
    throw new Error('The server returned no Discord client id (set DiscordActivity:ClientId).');
  }

  const sdk = new DiscordSDK(clientId);
  discordSdk = sdk;

  onStep?.('Connecting to Discord…');
  console.info('[activity] sdk.ready()…');
  await withTimeout(sdk.ready(), STEP_TIMEOUT_MS, 'Discord handshake (ready)');

  onStep?.('Authorizing…');
  console.info('[activity] authorize()…');
  const { code } = await withTimeout(
    sdk.commands.authorize({
      client_id: clientId,
      response_type: 'code',
      state: '',
      prompt: 'none',
      scope: ['identify'],
    }),
    AUTHORIZE_TIMEOUT_MS,
    'Discord authorization',
  );

  onStep?.('Signing in…');
  console.info('[activity] exchanging code for token…');
  const accessToken = await withTimeout(exchangeToken(code), STEP_TIMEOUT_MS, 'Token exchange');
  setAccessToken(accessToken);

  onStep?.('Finishing up…');
  console.info('[activity] authenticate()…');
  await withTimeout(
    sdk.commands.authenticate({ access_token: accessToken }),
    STEP_TIMEOUT_MS,
    'Discord authentication',
  );

  console.info('[activity] handshake complete');
  return { accessToken };
}
