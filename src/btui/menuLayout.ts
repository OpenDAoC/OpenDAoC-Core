import { useEffect } from "react";

import {
  canPersistLauncherConfig,
  readLauncherConfigFile,
} from "../launcherConfig";
import type { BtuiMenuOrientation, UiOptions } from "../models/config";
import {
  normalizeMenuItemOverrides,
  type MenuItemOverrides,
} from "./menuItems";
import {
  getBTStoreState,
  setBTStoreState,
  useBTStore,
  type BTStoreValue,
} from "./hooks/useBTStore";

/**
 * Where the menu's layout lives while the game is running.
 *
 * The settings window and the menu are separate surfaces, and in game both are
 * CEF browsers of their own, so an event raised in one never reaches the other.
 * The shared BTUI store is the channel that does span them — the same one the
 * effect windows' layouts use — so it, not the file, is what these windows read
 * and write as they run. config.json is what the store is seeded from and what
 * the settings window saves back to.
 */
export const MENU_LAYOUT_STORE_KEY = "btuiMenuLayout";

export const DEFAULT_MENU_ITEM_GAP = 9;
export const MIN_MENU_ITEM_GAP = 0;
export const MAX_MENU_ITEM_GAP = 40;

export const DEFAULT_MENU_SCALE = 1;
export const MIN_MENU_SCALE = 0.25;
export const MAX_MENU_SCALE = 2;
export const MENU_SCALE_STEP = 0.05;

export type BtuiMenuLayout = {
  orientation: BtuiMenuOrientation;
  itemGap: number;
  scale: number;
  /** Drop the name chips under the icons, leaving the icons alone. */
  hideLabels: boolean;
  items: MenuItemOverrides;
};

export const normalizeMenuOrientation = (
  value: unknown,
): BtuiMenuOrientation => (value === "vertical" ? "vertical" : "horizontal");

export const normalizeMenuItemGap = (value: unknown): number => {
  const gap = Math.round(Number(value));
  if (!Number.isFinite(gap)) return DEFAULT_MENU_ITEM_GAP;
  return Math.min(MAX_MENU_ITEM_GAP, Math.max(MIN_MENU_ITEM_GAP, gap));
};

export const normalizeMenuScale = (value: unknown): number => {
  // Kept at two decimals so the slider steps land on exact percentages.
  const scale = Math.round(Number(value) * 100) / 100;
  if (!Number.isFinite(scale)) return DEFAULT_MENU_SCALE;
  return Math.min(MAX_MENU_SCALE, Math.max(MIN_MENU_SCALE, scale));
};

export const normalizeMenuLayout = (
  value: Partial<BtuiMenuLayout> | undefined,
): BtuiMenuLayout => ({
  orientation: normalizeMenuOrientation(value?.orientation),
  itemGap: normalizeMenuItemGap(value?.itemGap),
  scale: normalizeMenuScale(value?.scale),
  hideLabels: Boolean(value?.hideLabels),
  items: normalizeMenuItemOverrides(value?.items),
});

export const menuLayoutFromConfig = (
  uiOptions?: Partial<UiOptions>,
): BtuiMenuLayout =>
  normalizeMenuLayout({
    orientation: uiOptions?.btuiMenuOrientation,
    itemGap: uiOptions?.btuiMenuItemGap,
    scale: uiOptions?.btuiMenuScale,
    hideLabels: uiOptions?.btuiMenuHideLabels,
    items: uiOptions?.btuiMenuItems,
  });

/** Publishes the layout to every surface showing the menu. */
export function emitMenuLayout(layout: BtuiMenuLayout): void {
  setBTStoreState({
    [MENU_LAYOUT_STORE_KEY]: layout as unknown as BTStoreValue,
  });
}

/**
 * Carries the layout saved in config.json into the store so a player's existing
 * menu comes back as they left it. Only the first read seeds: after that the
 * store is the newer of the two and the file is its last backup.
 */
async function seedMenuLayoutFromConfig(): Promise<void> {
  if (!canPersistLauncherConfig || getBTStoreState()[MENU_LAYOUT_STORE_KEY]) {
    return;
  }

  try {
    const config = await readLauncherConfigFile();
    if (getBTStoreState()[MENU_LAYOUT_STORE_KEY]) return;
    emitMenuLayout(menuLayoutFromConfig(config.uiOptions));
  } catch (error) {
    console.warn("[BTUIMenu] Failed to read the saved menu layout", error);
  }
}

/** The menu's layout, kept current with the settings window as it changes. */
export function useMenuLayout(): BtuiMenuLayout {
  const stored = useBTStore((state) => state[MENU_LAYOUT_STORE_KEY]);

  useEffect(() => {
    void seedMenuLayoutFromConfig();
  }, []);

  return normalizeMenuLayout(stored as Partial<BtuiMenuLayout> | undefined);
}
