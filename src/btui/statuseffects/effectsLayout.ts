import { useCallback, useEffect, useState } from "react";
import { emit as tauriEmit } from "@tauri-apps/api/event";
import { readTextFile } from "@tauri-apps/plugin-fs";

import { useListen } from "../../hooks/useListen";
import { isTauri } from "../../http/http";
import type {
  Config,
  StatusEffectsOrientation,
  StatusEffectsPolarity,
  UiOptions,
} from "../../models/config";
import { launcherConfigBaseDir } from "../../storage";

export type { StatusEffectsOrientation, StatusEffectsPolarity };

/**
 * Broadcast when either effect window's layout changes so the already-open
 * window relays out immediately instead of waiting for its next config read.
 * The payload carries the polarity, since both windows hear every broadcast.
 */
export const BTUI_EFFECTS_LAYOUT_EVENT = "btuieffectslayoutchanged";

export const DEFAULT_EFFECTS_ORIENTATION: StatusEffectsOrientation =
  "horizontal";

/** The native window label each polarity is opened under — Rust lowercases the
 *  window name — for commands that address a window other than their caller. */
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

export function emitEffectsLayout(
  polarity: StatusEffectsPolarity,
  layout: StatusEffectsLayout,
): void {
  const payload = { polarity, layout };
  if (isTauri) {
    void tauriEmit(BTUI_EFFECTS_LAYOUT_EVENT, payload);
  } else {
    window.dispatchEvent(
      new CustomEvent(BTUI_EFFECTS_LAYOUT_EVENT, { detail: payload }),
    );
  }
}

async function readEffectsLayout(
  polarity: StatusEffectsPolarity,
): Promise<StatusEffectsLayout> {
  if (!isTauri) return normalizeEffectsLayout(undefined);

  try {
    const contents = await readTextFile("config.json", {
      baseDir: launcherConfigBaseDir(),
    });
    const config = JSON.parse(contents) as Partial<Config>;
    return effectsLayoutFromConfig(config.uiOptions, polarity);
  } catch (error) {
    console.warn("[StatusEffects] Failed to read window layout", error);
    return normalizeEffectsLayout(undefined);
  }
}

/** The window's own layout, kept current with the settings window: read from
 *  config.json on the way up and updated in place on every broadcast. */
export function useEffectsLayout(
  polarity: StatusEffectsPolarity,
): StatusEffectsLayout {
  const [layout, setLayout] = useState<StatusEffectsLayout>(() =>
    normalizeEffectsLayout(undefined),
  );

  const refresh = useCallback(() => {
    void readEffectsLayout(polarity).then(setLayout);
  }, [polarity]);

  useEffect(() => {
    refresh();
    window.addEventListener("focus", refresh);
    return () => window.removeEventListener("focus", refresh);
  }, [refresh]);

  useListen(BTUI_EFFECTS_LAYOUT_EVENT, (event: any) => {
    if (event?.payload?.polarity !== polarity) return;
    setLayout(normalizeEffectsLayout(event.payload.layout));
  });

  // Re-showing a hidden window doesn't remount it, so the layout is read again
  // on the way back up rather than trusting that every broadcast was heard.
  useListen("force_show", (event: any) => {
    if (event?.payload?.url !== window.location.pathname) return;
    refresh();
  });

  return layout;
}
