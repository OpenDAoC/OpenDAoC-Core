import { useEffect, useMemo } from "react";

import {
  canPersistLauncherConfig,
  persistUiOption,
  readLauncherConfigFile,
} from "../../launcherConfig";
import type { UiOptions } from "../../models/config";
import {
  getBTStoreState,
  setBTStoreState,
  useBTStore,
  type BTStoreState,
  type BTStoreValue,
} from "./useBTStore";

/**
 * A BTUI window's settings, kept in config.json and mirrored through the shared
 * store.
 *
 * localStorage is not a home for these. In game every window is its own CEF
 * surface, and the host runs against a cache directory under a per-launch
 * session id, so whatever a window saved is gone the next time the game starts.
 * config.json outlives the session, and it is the file the launcher already
 * treats as the player's settings.
 *
 * The store is still what carries a change between windows while they are open —
 * the map window and the compass both read the map's name toggles — so a write
 * publishes there first and reaches the file behind it.
 */

/** The `uiOptions` keys that hold one window's settings. */
type WindowSettingsKey =
  | "mapSettings"
  | "inventorySettings"
  | "characterSettings"
  | "questLogSettings"
  | "windowOpacity"
  | "windowAnchors"
  | "movingOpacity";

type SettingsOf<K extends WindowSettingsKey> = NonNullable<UiOptions[K]>;

const readStored = <K extends WindowSettingsKey>(
  state: Readonly<BTStoreState>,
  key: K,
): Partial<SettingsOf<K>> => {
  const stored = state[key];
  return stored && typeof stored === "object" && !Array.isArray(stored)
    ? (stored as Partial<SettingsOf<K>>)
    : {};
};

// Seeding is per key rather than per component: several windows read the same
// block, and the file only needs reading once between them.
const seeded = new Set<string>();

async function seedFromConfig(key: WindowSettingsKey): Promise<void> {
  if (!canPersistLauncherConfig || seeded.has(key)) return;
  seeded.add(key);

  try {
    const config = await readLauncherConfigFile();
    const saved = config.uiOptions?.[key];
    // A change made in the moment the file took to load is the newer of the
    // two, so it is not seeded over.
    if (saved && !getBTStoreState()[key]) {
      setBTStoreState({ [key]: saved as BTStoreValue });
    }
  } catch (error) {
    console.warn("[WindowSettings] Failed to read saved settings", error);
  }
}

/** Applies a change from outside a component. */
export function updateWindowSettings<K extends WindowSettingsKey>(
  key: K,
  patch: Partial<SettingsOf<K>>,
): void {
  const merged = { ...readStored(getBTStoreState(), key), ...patch };
  setBTStoreState({ [key]: merged as BTStoreValue });
  void persistUiOption(key, merged as UiOptions[K]).catch((error) =>
    console.warn("[WindowSettings] Failed to save settings", error),
  );
}

/**
 * One window's settings, with every value filled in.
 *
 * `defaults` is read on each render, so pass a constant rather than an object
 * literal built in the component.
 */
export function useWindowSettings<K extends WindowSettingsKey>(
  key: K,
  defaults: Required<SettingsOf<K>>,
): [Required<SettingsOf<K>>, (patch: Partial<SettingsOf<K>>) => void] {
  const stored = useBTStore((state) => state[key]);

  useEffect(() => {
    void seedFromConfig(key);
  }, [key]);

  const settings = useMemo(
    () =>
      ({
        ...defaults,
        ...(stored && typeof stored === "object" && !Array.isArray(stored)
          ? stored
          : {}),
      }) as Required<SettingsOf<K>>,
    [defaults, stored],
  );

  const update = useMemo(
    () => (patch: Partial<SettingsOf<K>>) => updateWindowSettings(key, patch),
    [key],
  );

  return [settings, update];
}
