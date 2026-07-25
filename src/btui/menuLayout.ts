import { emit as tauriEmit } from "@tauri-apps/api/event";

import { isTauri } from "../http/http";
import type { BtuiMenuOrientation, UiOptions } from "../models/config";
import {
  normalizeMenuItemOverrides,
  type MenuItemOverrides,
} from "./menuItems";

/**
 * Broadcast when the BTUI menu layout changes so the already-open menu window
 * relays out immediately instead of waiting for its next config read.
 */
export const BTUI_MENU_LAYOUT_EVENT = "btuimenulayoutchanged";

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
  items: normalizeMenuItemOverrides(value?.items),
});

export const menuLayoutFromConfig = (
  uiOptions?: Partial<UiOptions>,
): BtuiMenuLayout =>
  normalizeMenuLayout({
    orientation: uiOptions?.btuiMenuOrientation,
    itemGap: uiOptions?.btuiMenuItemGap,
    scale: uiOptions?.btuiMenuScale,
    items: uiOptions?.btuiMenuItems,
  });

export function emitMenuLayout(layout: BtuiMenuLayout): void {
  if (isTauri) {
    void tauriEmit(BTUI_MENU_LAYOUT_EVENT, layout);
  } else {
    window.dispatchEvent(
      new CustomEvent(BTUI_MENU_LAYOUT_EVENT, { detail: layout }),
    );
  }
}
