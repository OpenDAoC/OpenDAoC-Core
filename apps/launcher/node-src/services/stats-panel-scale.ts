import { existsSync } from "node:fs";
import path from "node:path";

// The resizable Stats panel is a launcher runtime patch: btui_stats_panel.dll
// ships in the in-game UI runtime and the startup patch loads it into the
// suspended client (node-src/native/stats-panel-patch.ts). The player's setting
// decides; BT_LAUNCHER_DISABLE_STATS_PANEL_SCALE=1 turns it off for recovery or
// for comparison with the stock client; BTUI_STATS_PANEL_DEV_DLL points at a
// locally built DLL instead of the runtime's. Changes apply at the next start.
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

/** The DLL to load into the game, or undefined when it should not be. */
export function resolveStatsPanelDll(
  enabled: boolean | undefined,
  runtimeDirectory: string | undefined,
  environment: NodeJS.ProcessEnv = process.env,
  exists: (file: string) => boolean = existsSync,
): string | undefined {
  if (!statsPanelScaleAllowed(enabled, environment)) return undefined;
  const override = environment.BTUI_STATS_PANEL_DEV_DLL?.trim();
  const candidate = override
    ? path.resolve(override)
    : runtimeDirectory
      ? path.join(runtimeDirectory, STATS_PANEL_DLL)
      : undefined;
  return candidate && exists(candidate) ? candidate : undefined;
}
