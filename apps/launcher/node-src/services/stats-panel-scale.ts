import { existsSync } from "node:fs";
import path from "node:path";
import {
  CHARACTER_SELECT_START_EXPORT,
  STATS_PANEL_START_EXPORT,
} from "../native/stats-panel-patch.ts";

// btui_stats_panel.dll carries the launcher runtime patches that need code in
// the game: the resizable Stats panel and the character select patch. It
// ships in the in-game UI runtime and the startup patch loads it into the
// suspended client (node-src/native/stats-panel-patch.ts).
// - Stats panel: the player's setting decides;
//   BT_LAUNCHER_DISABLE_STATS_PANEL_SCALE=1 turns it off.
// - Character select (fitted layout, rested bars): always on;
//   BT_LAUNCHER_DISABLE_CHARACTER_SELECT=1 turns it off.
// The switches are for recovery or comparison with the stock client.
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

export function characterSelectPatchAllowed(
  environment: NodeJS.ProcessEnv = process.env,
): boolean {
  return environment.BT_LAUNCHER_DISABLE_CHARACTER_SELECT !== "1";
}

/** The DLL's start exports for the runtime patches that are on. */
export function statsPanelStartExports(
  statsPanelEnabled: boolean | undefined,
  environment: NodeJS.ProcessEnv = process.env,
): string[] {
  return [
    ...(statsPanelScaleAllowed(statsPanelEnabled, environment)
      ? [STATS_PANEL_START_EXPORT]
      : []),
    ...(characterSelectPatchAllowed(environment) ? [CHARACTER_SELECT_START_EXPORT] : []),
  ];
}

/** The DLL to load into the game, or undefined when it should not be. */
export function resolveStatsPanelDll(
  enabled: boolean | undefined,
  runtimeDirectory: string | undefined,
  environment: NodeJS.ProcessEnv = process.env,
  exists: (file: string) => boolean = existsSync,
): string | undefined {
  if (statsPanelStartExports(enabled, environment).length === 0)
    return undefined;
  const override = environment.BTUI_STATS_PANEL_DEV_DLL?.trim();
  const candidate = override
    ? path.resolve(override)
    : runtimeDirectory
      ? path.join(runtimeDirectory, STATS_PANEL_DLL)
      : undefined;
  return candidate && exists(candidate) ? candidate : undefined;
}
