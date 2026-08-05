import { readTextFile } from "@tauri-apps/plugin-fs";

import { isTauri } from "../http/http";
import type { Config } from "../models/config";
import { launcherConfigBaseDir } from "../storage";

export type AutoOpenWindow = {
  /** Stable key for the toggle stored in config.json. */
  id: string;
  label: string;
  /** BTUI window opened once the character is in the world. */
  windowName: string;
  /** Whether the window opens on login until the player says otherwise. */
  defaultEnabled: boolean;
};

export const AUTO_OPEN_WINDOWS: AutoOpenWindow[] = [
  {
    id: "inventory",
    label: "Inventory",
    windowName: "Inventory",
    defaultEnabled: false,
  },
  {
    id: "map",
    label: "Map",
    windowName: "Map",
    defaultEnabled: false,
  },
  {
    id: "positiveeffects",
    label: "Buffs",
    windowName: "PositiveEffects",
    defaultEnabled: true,
  },
  {
    id: "negativeeffects",
    label: "Debuffs",
    windowName: "NegativeEffects",
    defaultEnabled: true,
  },
];

/** The effect windows, which the Effect Windows settings tab offers alongside
 *  the Interface tab's full list so they can be found from either place. */
export const EFFECT_AUTO_OPEN_WINDOWS = AUTO_OPEN_WINDOWS.filter((entry) =>
  ["positiveeffects", "negativeeffects"].includes(entry.id),
);

/** Per-window on/off overrides; anything absent falls back to `defaultEnabled`. */
export type AutoOpenOverrides = Record<string, boolean>;

export const normalizeAutoOpenOverrides = (
  value: unknown,
): AutoOpenOverrides => {
  if (!value || typeof value !== "object") return {};

  const overrides: AutoOpenOverrides = {};
  for (const entry of AUTO_OPEN_WINDOWS) {
    const enabled = (value as Record<string, unknown>)[entry.id];
    if (typeof enabled === "boolean") {
      overrides[entry.id] = enabled;
    }
  }
  return overrides;
};

export const isAutoOpenEnabled = (
  entry: AutoOpenWindow,
  overrides: AutoOpenOverrides,
): boolean => overrides[entry.id] ?? entry.defaultEnabled;

/**
 * Windows to open for this login, read straight from config.json.
 *
 * The auto-open path lives in the SignalR client-state handler, which is a
 * plain service with no access to the settings window's React state, so the
 * preference is re-read at login rather than cached.
 */
export async function readAutoOpenWindows(): Promise<AutoOpenWindow[]> {
  if (!isTauri) return [];

  try {
    const contents = await readTextFile("config.json", {
      baseDir: launcherConfigBaseDir(),
    });
    const config = JSON.parse(contents) as Partial<Config>;
    const overrides = normalizeAutoOpenOverrides(
      config.uiOptions?.btuiAutoOpenWindows,
    );
    return AUTO_OPEN_WINDOWS.filter((entry) =>
      isAutoOpenEnabled(entry, overrides),
    );
  } catch (error) {
    console.warn("[AutoOpen] Failed to read auto-open windows", error);
    return [];
  }
}
