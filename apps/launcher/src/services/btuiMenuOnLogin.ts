/**
 * Tracks the character's "Show BTUI Menu on login" preference for code that
 * runs outside React.
 *
 * The flag lives on the game server and arrives with PlayerInfo, but the two
 * places that auto-open the menu — the login flow and the SignalR client-state
 * handler — are plain services with no access to the PlayerInfo React context.
 * Without this they opened the menu unconditionally, so turning the setting off
 * only stopped the server's own push and the launcher opened it anyway.
 */

/** Undefined until the first PlayerInfo message for this session arrives. */
let enabled: boolean | undefined;
let waiters: Array<(value: boolean) => void> = [];

/** Matches the settings window, which treats a missing flag as enabled. */
const DEFAULT_ENABLED = true;

/** How long the login flow will wait for PlayerInfo before falling back. */
const DEFAULT_WAIT_MS = 5000;

export function setBtuiMenuOnLoginEnabled(value: unknown): void {
  if (typeof value !== "boolean" || value === enabled) return;

  enabled = value;
  const pending = waiters;
  waiters = [];
  for (const resolve of pending) resolve(value);
}

export function getBtuiMenuOnLoginEnabled(): boolean | undefined {
  return enabled;
}

/**
 * Resolves once the preference is known. The login flow fires on a fixed timer
 * that can beat PlayerInfo to the punch, so callers must wait for the real
 * value rather than assume a default and open the menu the user disabled.
 */
export function waitForBtuiMenuOnLoginEnabled(
  timeoutMs = DEFAULT_WAIT_MS,
): Promise<boolean> {
  if (enabled !== undefined) return Promise.resolve(enabled);

  return new Promise((resolve) => {
    let settled = false;
    const settle = (value: boolean) => {
      if (settled) return;
      settled = true;
      resolve(value);
    };

    waiters.push(settle);
    window.setTimeout(() => settle(enabled ?? DEFAULT_ENABLED), timeoutMs);
  });
}
