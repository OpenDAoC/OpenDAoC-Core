/**
 * Running the launcher for a tool (kiki, the local env manager) instead of a person: no window,
 * and straight into the game once logged in. Off unless the environment asks for it.
 *
 *   BT_LAUNCHER_HEADLESS=1          never show the splash or launcher window (the tray icon stays,
 *                                   so it can still be opened), quit when its game exits, and
 *                                   run beside clients it did not start (other local servers)
 *   BT_LAUNCHER_AUTOPLAY=1          after logging in, Enter the Realm (character select as usual)
 *   BT_LAUNCHER_AUTOPLAY=Name@2     ... straight into character Name of realm 2 (1 Albion,
 *                                   2 Midgard, 3 Hibernia), skipping realm and character select
 *
 * Beside other clients means: only a client for this launcher's server counts as already
 * running, the in-game UI always starts a fresh session, and player position is read from the
 * game this launcher started. Clients started without the launcher never load a launcher
 * session (the bridge only takes one from BTUI_MVP_REGISTRY_PATH), so they are unaffected.
 */
export interface LauncherAutoplay {
  character: string | null;
  realm: number | null;
}

export interface LauncherAutomation {
  headless: boolean;
  autoplay: LauncherAutoplay | null;
  quitWithGame: boolean;
  allowOtherClients: boolean;
}

const truthy = (value: string | undefined): boolean =>
  value !== undefined && /^(1|true|yes|on)$/i.test(value.trim());

export function parseAutoplay(
  value: string | undefined,
): LauncherAutoplay | null {
  const text = value?.trim() ?? "";
  if (!text || /^(0|false|no|off)$/i.test(text)) return null;
  if (truthy(text)) return { character: null, realm: null };
  const match = /^([A-Za-z]{3,24})@([123])$/.exec(text);
  if (!match) return null;
  return { character: match[1], realm: Number(match[2]) };
}

export function readLauncherAutomation(
  env: Record<string, string | undefined> = process.env,
): LauncherAutomation {
  const headless = truthy(env.BT_LAUNCHER_HEADLESS);
  return {
    headless,
    autoplay: parseAutoplay(env.BT_LAUNCHER_AUTOPLAY),
    quitWithGame: headless,
    allowOtherClients: headless,
  };
}
