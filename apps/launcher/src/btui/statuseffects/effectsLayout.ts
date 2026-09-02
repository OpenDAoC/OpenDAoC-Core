import { useEffect } from "react";

import {
  canPersistLauncherConfig,
  readLauncherConfigFile,
} from "../../launcherConfig";
import type {
  StatusEffectsFillX,
  StatusEffectsFillY,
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

export type {
  StatusEffectsFillX,
  StatusEffectsFillY,
  StatusEffectsOrientation,
  StatusEffectsPolarity,
};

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

/** The way the icons have always filled: from the top left corner, across and
 *  then down. */
export const DEFAULT_EFFECTS_FILL_X: StatusEffectsFillX = "leftToRight";
export const DEFAULT_EFFECTS_FILL_Y: StatusEffectsFillY = "topToBottom";

/** The key each polarity's window is known by outside itself: its CEF surface
 *  key, its legacy overlay label, and its `AUTO_OPEN_WINDOWS` id are all this
 *  same lowercased window name. */
export const EFFECTS_WINDOW_LABEL: Record<StatusEffectsPolarity, string> = {
  positive: "positiveeffects",
  negative: "negativeeffects",
};

/** A bar across the top of the screen: sixteen icons wide, three rows deep.
 *  The host sizes the two surfaces for this layout, so a change here belongs
 *  with the status-effect dimensions in `electron/compat-commands.ts`. */
export const DEFAULT_EFFECTS_MAX_COLUMNS = 16;
export const DEFAULT_EFFECTS_MAX_ROWS = 3;
export const MIN_EFFECTS_EXTENT = 1;
export const MAX_EFFECTS_EXTENT = 16;

export const DEFAULT_EFFECTS_SCALE = 1;
export const MIN_EFFECTS_SCALE = 0.5;
export const MAX_EFFECTS_SCALE = 2;
export const EFFECTS_SCALE_STEP = 0.05;

export type StatusEffectsLayout = {
  orientation: StatusEffectsOrientation;
  maxColumns: number;
  maxRows: number;
  scale: number;
  /** The corner the icons grow from, one axis each. */
  fillX: StatusEffectsFillX;
  fillY: StatusEffectsFillY;
  /** Draw the window's full extent, so it can be placed before it has any
   *  effects in it to aim by. A placement aid, not a look. */
  showBounds: boolean;
};

const normalizeOrientation = (value: unknown): StatusEffectsOrientation =>
  value === "vertical" ? "vertical" : "horizontal";

const normalizeFillX = (value: unknown): StatusEffectsFillX =>
  value === "rightToLeft" ? "rightToLeft" : DEFAULT_EFFECTS_FILL_X;

const normalizeFillY = (value: unknown): StatusEffectsFillY =>
  value === "bottomToTop" ? "bottomToTop" : DEFAULT_EFFECTS_FILL_Y;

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
  fillX: normalizeFillX(value?.fillX),
  fillY: normalizeFillY(value?.fillY),
  showBounds: Boolean(value?.showBounds),
});

/** The grid a window is drawn as: the whole window in game, and only the cells
 *  the icons reach in the legacy overlay. */
export type StatusEffectsExtent = { columns: number; rows: number };

/**
 * The cell the icon at `index` belongs in, as 1-based grid lines.
 *
 * Worked out here rather than left to the grid's own flow, which only ever
 * fills from the top left: these windows fill from whichever corner the player
 * chose. A reversed axis is mirrored within `extent` — the grid actually drawn
 * — so the icons hug that side of the window rather than of a window that is
 * not there.
 */
export const effectCell = (
  layout: StatusEffectsLayout,
  extent: StatusEffectsExtent,
  index: number,
): { column: number; row: number } => {
  const vertical = layout.orientation === "vertical";
  const column = vertical
    ? Math.floor(index / layout.maxRows)
    : index % layout.maxColumns;
  const row = vertical
    ? index % layout.maxRows
    : Math.floor(index / layout.maxColumns);

  return {
    column:
      layout.fillX === "rightToLeft" ? extent.columns - column : column + 1,
    row: layout.fillY === "bottomToTop" ? extent.rows - row : row + 1,
  };
};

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
