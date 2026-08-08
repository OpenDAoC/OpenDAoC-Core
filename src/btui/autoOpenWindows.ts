import { invoke } from "../runtime";
import { readTextFile } from "../runtime/fs";

import { isTauri } from "../http/http";
import type { Config } from "../models/config";
import { launcherConfigBaseDir } from "../storage";
import { openWindow } from "../websockets/handlers/OpenWindowHandler";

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
    defaultEnabled: true,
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
  {
    id: "ezcompass",
    label: "Compass",
    windowName: "EzCompass",
    defaultEnabled: false,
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

const isEffectWindow = (entry: AutoOpenWindow) =>
  EFFECT_AUTO_OPEN_WINDOWS.some((effect) => effect.id === entry.id);

/**
 * Apply a toggle to the running session for the windows that are meant to be up
 * the whole time you play — the effect windows, which have no close button of
 * their own. For those the toggle is the only way to put the window away, so
 * turning it off hides the window now and turning it back on brings it back
 * rather than waiting for the next login. Windows opened to be used and closed
 * again are left alone: their toggle only says what happens at login.
 */
export function applyAutoOpenChange(
  entry: AutoOpenWindow,
  enabled: boolean,
): void {
  if (!isTauri || !isEffectWindow(entry)) return;

  if (enabled) {
    void openWindow({ WindowName: entry.windowName }, undefined, {
      forceShow: true,
    });
    return;
  }

  // Rust lowercases the window name to get the native window label.
  void invoke("hide_btui_window", {
    label: entry.windowName.toLowerCase(),
  }).catch((error) => console.warn("[AutoOpen] Failed to hide window", error));
}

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
