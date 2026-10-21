/**
 * Running the launcher for a tool (kiki, the local env manager) instead of a person: no window,
 * and straight into the game once logged in. Off unless the environment asks for it.
 *
 *   BT_LAUNCHER_HEADLESS=1          never show the splash or launcher window (the tray icon stays,
 *                                   so it can still be opened), and quit when its game exits
 *
 * The launcher still drives one game client per machine (in-game UI sessions, player position
 * and patches find "the" running client), so a launch is refused while another client runs,
 * headless or not.
 *   BT_LAUNCHER_AUTOPLAY=1          after logging in, Enter the Realm (character select as usual)
 *   BT_LAUNCHER_AUTOPLAY=Name@2     ... straight into character Name of realm 2 (1 Albion,
 *                                   2 Midgard, 3 Hibernia), skipping realm and character select
 */
export interface LauncherAutoplay {
  character: string | null;
  realm: number | null;
}

export interface LauncherAutomation {
  headless: boolean;
  autoplay: LauncherAutoplay | null;
  quitWithGame: boolean;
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
  };
}
