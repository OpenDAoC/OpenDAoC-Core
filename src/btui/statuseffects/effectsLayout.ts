import { useEffect } from "react";

import {
  canPersistLauncherConfig,
  readLauncherConfigFile,
} from "../../launcherConfig";
import type {
  StatusEffectsOrientation,
  StatusEffectsPolarity,
  UiOptions,
} from "../../models/config";
import {
  getBTStoreState,
  setBTStoreState,
  useBTStore,
  type BTStoreValue,
} from "../hooks/useBTStore";

export type { StatusEffectsOrientation, StatusEffectsPolarity };

/**
 * Where both windows' layouts live while the game is running.
 *
 * The settings window and the two effect windows are three separate surfaces,
 * and in CEF none of them can reach config.json — only the launcher process
 * can. The shared BTUI store is the channel that does span them (localStorage
 * plus a BroadcastChannel, the same one the floating UI settings use), so it,
 * not the file, is what these windows read and write as they run.
 */
export const EFFECTS_STORE_KEY = "statusEffectWindows";

export const DEFAULT_EFFECTS_ORIENTATION: StatusEffectsOrientation =
  "horizontal";

/** The key each polarity's window is known by outside itself: its CEF surface
 *  key, its legacy overlay label, and its `AUTO_OPEN_WINDOWS` id are all this
 *  same lowercased window name. */
export const EFFECTS_WINDOW_LABEL: Record<StatusEffectsPolarity, string> = {
  positive: "positiveeffects",
  negative: "negativeeffects",
};

/** A bar across the top of the screen: sixteen icons wide, three rows deep.
 *  The native side stacks the two windows on these same numbers, so a change
 *  here belongs with `EFFECTS_WINDOW_*` in commands.rs. */
export const DEFAULT_EFFECTS_MAX_COLUMNS = 16;
export const DEFAULT_EFFECTS_MAX_ROWS = 3;
export const MIN_EFFECTS_EXTENT = 1;
export const MAX_EFFECTS_EXTENT = 20;

export const DEFAULT_EFFECTS_SCALE = 1;
export const MIN_EFFECTS_SCALE = 0.5;
export const MAX_EFFECTS_SCALE = 2;
export const EFFECTS_SCALE_STEP = 0.05;

export type StatusEffectsLayout = {
  orientation: StatusEffectsOrientation;
  maxColumns: number;
  maxRows: number;
  scale: number;
  /** Draw the window's full extent, so it can be placed before it has any
   *  effects in it to aim by. A placement aid, not a look. */
  showBounds: boolean;
};

const normalizeOrientation = (value: unknown): StatusEffectsOrientation =>
  value === "vertical" ? "vertical" : "horizontal";

const normalizeExtent = (value: unknown, fallback: number): number => {
  const extent = Math.round(Number(value));
  if (!Number.isFinite(extent)) return fallback;
  return Math.min(MAX_EFFECTS_EXTENT, Math.max(MIN_EFFECTS_EXTENT, extent));
};

export const normalizeEffectsScale = (value: unknown): number => {
  // Kept at two decimals so the slider steps land on exact percentages.
  const scale = Math.round(Number(value) * 100) / 100;
  if (!Number.isFinite(scale)) return DEFAULT_EFFECTS_SCALE;
  return Math.min(MAX_EFFECTS_SCALE, Math.max(MIN_EFFECTS_SCALE, scale));
};

export const normalizeEffectsLayout = (
  value: Partial<StatusEffectsLayout> | undefined,
): StatusEffectsLayout => ({
  orientation: normalizeOrientation(value?.orientation),
  maxColumns: normalizeExtent(value?.maxColumns, DEFAULT_EFFECTS_MAX_COLUMNS),
  maxRows: normalizeExtent(value?.maxRows, DEFAULT_EFFECTS_MAX_ROWS),
  scale: normalizeEffectsScale(value?.scale),
  showBounds: Boolean(value?.showBounds),
});

export const effectsLayoutFromConfig = (
  uiOptions: Partial<UiOptions> | undefined,
  polarity: StatusEffectsPolarity,
): StatusEffectsLayout =>
  normalizeEffectsLayout(uiOptions?.statusEffectWindows?.[polarity]);

type StoredEffectsLayouts = Partial<
  Record<StatusEffectsPolarity, Partial<StatusEffectsLayout>>
>;

const readStoredLayouts = (state: {
  [key: string]: BTStoreValue;
}): StoredEffectsLayouts => {
  const stored = state[EFFECTS_STORE_KEY];
  return stored && typeof stored === "object" && !Array.isArray(stored)
    ? (stored as StoredEffectsLayouts)
    : {};
};

/** Publishes one window's layout to every surface that is showing it. */
export function emitEffectsLayout(
  polarity: StatusEffectsPolarity,
  layout: StatusEffectsLayout,
): void {
  setBTStoreState((state) => ({
    [EFFECTS_STORE_KEY]: {
      ...readStoredLayouts(state),
      [polarity]: layout,
    } as unknown as BTStoreValue,
  }));
}

/**
 * Carries a layout saved before these windows moved off config.json into the
 * store, so an existing setup is not silently reset to the defaults. Only the
 * launcher can read the file at all, and only the first read seeds: after that
 * the store is the newer of the two and the file is just its last backup.
 */
async function seedEffectsLayoutFromConfig(
  polarity: StatusEffectsPolarity,
): Promise<void> {
  if (
    !canPersistLauncherConfig ||
    readStoredLayouts(getBTStoreState())[polarity]
  ) {
    return;
  }

  try {
    const config = await readLauncherConfigFile();
    if (
      !config.uiOptions?.statusEffectWindows?.[polarity] ||
      readStoredLayouts(getBTStoreState())[polarity]
    ) {
      return;
    }

    emitEffectsLayout(
      polarity,
      effectsLayoutFromConfig(config.uiOptions, polarity),
    );
  } catch (error) {
    console.warn("[StatusEffects] Failed to read saved window layout", error);
  }
}

/** One window's layout, kept current with the settings window as it changes. */
export function useEffectsLayout(
  polarity: StatusEffectsPolarity,
): StatusEffectsLayout {
  const stored = useBTStore((state) => readStoredLayouts(state)[polarity]);

  useEffect(() => {
    void seedEffectsLayoutFromConfig(polarity);
  }, [polarity]);

  return normalizeEffectsLayout(stored);
}
