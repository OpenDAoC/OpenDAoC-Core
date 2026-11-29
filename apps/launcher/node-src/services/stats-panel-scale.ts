import { existsSync } from "node:fs";
import path from "node:path";
import {
  CHARACTER_SELECT_START_EXPORT,
  LEGACY_ICONS_START_EXPORT,
  MONSTER_CORPSES_START_EXPORT,
  STATS_PANEL_START_EXPORT,
  WEATHER_COMMANDS_EXPORT,
  WEATHER_START_EXPORT,
} from "../native/stats-panel-patch.ts";
import { CUSTOM_WEATHER_TREE_EFFECTS_ENABLED } from "../../src/models/developer-flags.ts";

// btui_stats_panel.dll carries the launcher runtime patches that need code in
// the game: the resizable Stats panel and the character select patch. It
// ships in the in-game UI runtime and the startup patch loads it into the
// suspended client (node-src/native/stats-panel-patch.ts).
// - Stats panel: the player's setting decides;
//   BT_LAUNCHER_DISABLE_STATS_PANEL_SCALE=1 turns it off.
// - Character select (fitted layout, rested bars): always on;
//   BT_LAUNCHER_DISABLE_CHARACTER_SELECT=1 turns it off.
// - Legacy icons (Shrouded Isles spell and style icons with their borders
//   painted in): the player's setting decides, off by default.
// - Weather/tree effects (heavy rain, snow, storm haze, lightning, thunder
//   and tree movement): only when CUSTOM_WEATHER_TREE_EFFECTS_ENABLED is true;
//   BT_LAUNCHER_DISABLE_WEATHER=1 turns them off as well. Their /weatherfx
//   chat command is for GM accounts only (weatherCommandsAllowed, from the
//   account's privilege level at login).
// - Monster corpses (a monster's body stays on the ground and answers a
//   right-click; the server sends the body): always on;
//   BT_LAUNCHER_DISABLE_MONSTER_CORPSES=1 turns it off.
// The switches are for recovery or comparison with the stock client. The
// Launcher Settings "Mac (Parallels)" section has player switches for the
// remaining runtime patches; the weather setting is retained in config for
// compatibility and becomes visible again when the source switch is enabled.
// BTUI_STATS_PANEL_DEV_DLL points at a locally built DLL instead of the
// runtime's. Changes apply at the next start.
export const STATS_PANEL_DLL = "btui_stats_panel.dll";

export function statsPanelScaleAllowed(
  enabled: boolean | undefined,
  environment: NodeJS.ProcessEnv = process.env,
): boolean {
  return (
    enabled !== false &&
    environment.BT_LAUNCHER_DISABLE_STATS_PANEL_SCALE !== "1"
  );
}

/** Weather is on only when the source switch and runtime switches allow it. */
export function weatherEffectsAllowed(
  environment: NodeJS.ProcessEnv = process.env,
  enabled?: boolean,
): boolean {
  return (
    CUSTOM_WEATHER_TREE_EFFECTS_ENABLED &&
    enabled !== false &&
    environment.BT_LAUNCHER_DISABLE_WEATHER !== "1"
  );
}

export function monsterCorpsesAllowed(
  environment: NodeJS.ProcessEnv = process.env,
  enabled?: boolean,
): boolean {
  return (
    enabled !== false && environment.BT_LAUNCHER_DISABLE_MONSTER_CORPSES !== "1"
  );
}

export function characterSelectPatchAllowed(
  environment: NodeJS.ProcessEnv = process.env,
  enabled?: boolean,
): boolean {
  return (
    enabled !== false &&
    environment.BT_LAUNCHER_DISABLE_CHARACTER_SELECT !== "1"
  );
}

/** The player's settings for the runtime patches in the DLL. */
export interface RuntimePatchSettings {
  statsPanelScaleEnabled?: boolean;
  legacyIconsEnabled?: boolean;
  /** Weather effects; retained for compatibility and source-switch re-enable. */
  weatherEnabled?: boolean;
  /** Character select patch (fitted layout, rested bars); default on. */
  characterSelectEnabled?: boolean;
  /** Monster corpses; default on. */
  monsterCorpsesEnabled?: boolean;
  /** GM account: /weatherfx works in game. */
  weatherCommandsAllowed?: boolean;
}

/** /weatherfx in game: weather on and a GM account. */
export function weatherCommandsAllowed(
  settings: RuntimePatchSettings,
  environment: NodeJS.ProcessEnv = process.env,
): boolean {
  return (
    settings.weatherCommandsAllowed === true &&
    weatherEffectsAllowed(environment, settings.weatherEnabled)
  );
}

/** The DLL's start exports for the runtime patches that are on. */
export function statsPanelStartExports(
  settings: RuntimePatchSettings,
  environment: NodeJS.ProcessEnv = process.env,
): string[] {
  return [
    ...(statsPanelScaleAllowed(settings.statsPanelScaleEnabled, environment)
      ? [STATS_PANEL_START_EXPORT]
      : []),
    ...(characterSelectPatchAllowed(
      environment,
      settings.characterSelectEnabled,
    )
      ? [CHARACTER_SELECT_START_EXPORT]
      : []),
    ...(settings.legacyIconsEnabled === true
      ? [LEGACY_ICONS_START_EXPORT]
      : []),
    ...(weatherEffectsAllowed(environment, settings.weatherEnabled)
      ? [WEATHER_START_EXPORT]
      : []),
    ...(weatherCommandsAllowed(settings, environment)
      ? [WEATHER_COMMANDS_EXPORT]
      : []),
    ...(monsterCorpsesAllowed(environment, settings.monsterCorpsesEnabled)
      ? [MONSTER_CORPSES_START_EXPORT]
      : []),
  ];
}

/** The DLL to load into the game, or undefined when it should not be. */
export function resolveStatsPanelDll(
  settings: RuntimePatchSettings,
  runtimeDirectory: string | undefined,
  environment: NodeJS.ProcessEnv = process.env,
  exists: (file: string) => boolean = existsSync,
): string | undefined {
  if (statsPanelStartExports(settings, environment).length === 0)
    return undefined;
  const override = environment.BTUI_STATS_PANEL_DEV_DLL?.trim();
  const candidate = override
    ? path.resolve(override)
    : runtimeDirectory
      ? path.join(runtimeDirectory, STATS_PANEL_DLL)
      : undefined;
  return candidate && exists(candidate) ? candidate : undefined;
}
