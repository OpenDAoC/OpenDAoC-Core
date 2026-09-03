import { invoke } from "../runtime";
import { readTextFile } from "../runtime/fs";

import { isBTUIRuntime, isCefInGame, isTauri } from "../http/http";
import { COMPASS_ENABLED } from "./ezcompass/compassEnabled";
import type { Config } from "../models/config";
import { launcherConfigBaseDir } from "../storage";
import {
  openWindow,
  showWindowIfInGame,
} from "../websockets/handlers/OpenWindowHandler";
import {
  setBTStoreState,
  subscribeBTStore,
  type BTStoreState,
  type BTStoreValue,
} from "./hooks/useBTStore";

export type AutoOpenWindow = {
  /** Stable key for the toggle stored in config.json. */
  id: string;
  label: string;
  /** BTUI window opened once the character is in the world. */
  windowName: string;
  /** Whether the window opens on login until the player says otherwise. */
  defaultEnabled: boolean;
};

const ALL_AUTO_OPEN_WINDOWS: AutoOpenWindow[] = [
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
    defaultEnabled: false,
  },
  {
    id: "negativeeffects",
    label: "Debuffs",
    windowName: "NegativeEffects",
    defaultEnabled: false,
  },
  {
    id: "ezcompass",
    label: "Compass",
    windowName: "EzCompass",
    defaultEnabled: false,
  },
];

/**
 * A window whose feature is shelved is not offered here either: the toggle
 * would promise a window on login that nothing will open. The saved value is
 * left on disk untouched, so it is still there when the feature comes back.
 */
export const AUTO_OPEN_WINDOWS: AutoOpenWindow[] = ALL_AUTO_OPEN_WINDOWS.filter(
  (entry) => entry.id !== "ezcompass" || COMPASS_ENABLED,
);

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
 * Where a live on/off toggle is published so every open surface hears it.
 *
 * The settings window can reach into another window natively only while both
 * are launcher windows. An in-game CEF surface is not one: nothing outside a
 * surface can hide it, so the toggle travels over the shared BTUI store — the
 * same localStorage/BroadcastChannel channel the effect layouts use — and the
 * window that owns the pixels acts on it itself.
 */
export const AUTO_OPEN_STORE_KEY = "btuiAutoOpenVisibility";

const readStoredVisibility = (
  state: Readonly<BTStoreState>,
): AutoOpenOverrides => {
  const stored = state[AUTO_OPEN_STORE_KEY];
  return stored && typeof stored === "object" && !Array.isArray(stored)
    ? normalizeAutoOpenOverrides(stored)
    : {};
};

/**
 * Apply a toggle to the running session for the windows that are meant to be up
 * the whole time you play — the effect windows, which have no close button of
 * their own. For those the toggle is the only way to put the window away, so
 * turning it off hides the window now and turning it back on brings it back
 * rather than waiting for the next login.
 *
 * Windows opened to be used and closed again only get the half of that which
 * adds something: turning the toggle on shows the window now, while turning it
 * off says nothing about a window the player has open in front of them.
 */
export function applyAutoOpenChange(
  entry: AutoOpenWindow,
  enabled: boolean,
): void {
  if (!isBTUIRuntime) return;

  if (!isEffectWindow(entry)) {
    if (enabled) showWindowIfInGame(entry.windowName);
    return;
  }

  setBTStoreState((state) => ({
    [AUTO_OPEN_STORE_KEY]: {
      ...readStoredVisibility(state),
      [entry.id]: enabled,
    } as unknown as BTStoreValue,
  }));

  if (enabled) {
    void openWindow({ WindowName: entry.windowName }, undefined, {
      forceShow: true,
    });
    return;
  }

  // A launcher window can be hidden from outside, and is: the broadcast only
  // reaches surfaces sharing this one's origin, which the legacy overlay path
  // cannot rely on. In game the surface has already hidden itself.
  if (isCefInGame) return;

  // The host lowercases the window name to get the native window label.
  void invoke("hide_btui_window", {
    label: entry.windowName.toLowerCase(),
  }).catch((error) => console.warn("[AutoOpen] Failed to hide window", error));
}

/**
 * Hear the on/off toggle for one window, by its `AUTO_OPEN_WINDOWS` id.
 *
 * Only changes published while the listener is mounted are reported. The value
 * standing in the store when a window opens is not: a window is opened either
 * by the toggle that just turned it on or by the login path, which reads
 * config.json, and neither wants the window closing itself as it comes up.
 */
export function subscribeAutoOpenVisibility(
  id: string,
  onChange: (enabled: boolean) => void,
): () => void {
  return subscribeBTStore((state, previous) => {
    const next = readStoredVisibility(state)[id];
    if (next === undefined || next === readStoredVisibility(previous)[id]) {
      return;
    }
    onChange(next);
  });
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
    // An unreadable config is not the same as an empty preference. Let the
    // login pass keep its retry state instead of marking this session as
    // successfully handled with no windows.
    throw error;
  }
}
