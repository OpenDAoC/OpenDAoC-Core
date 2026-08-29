export type { InventoryLayoutMode } from "../../models/config";
import type { InventoryLayoutMode } from "../../models/config";

export interface InventoryLayoutConfig {
  label: string; // shown in the Layout submenu
  // The window size IS the visible frame size — the OS window, the scaled
  // container, and the inv-frame content div all use these, so the bottom-right
  // resize handle lines up with the frame corner (no extra gap).
  windowWidth: number;
  windowHeight: number;
  columns: 1 | 2;
  // Whether the item list overflows and shows a scrollbar in this layout.
  scrolls: boolean;
  // Fixed pixel width for the item list. When set, the list stays this wide
  // instead of stretching to fill the window; when omitted it fills the frame.
  listWidth?: number;
}

export const INVENTORY_LAYOUTS: Record<
  InventoryLayoutMode,
  InventoryLayoutConfig
> = {
  compact: {
    label: "Compact",
    windowWidth: 316,
    // The scrolling list takes whatever is left over, so this is set by the
    // chrome: the header above it and the selected-item action row below,
    // with the window's bottom edge just under that row.
    windowHeight: 343,
    columns: 1,
    scrolls: true,
    listWidth: 270,
  },
  twoColumn: {
    label: "Two Column",
    // Sized so each column is as wide as the single-column layouts' list: two
    // 282px columns + the 8px inter-column gap + the list's 8px padding and
    // 2px border, then the frame border and the same right-edge slack the
    // other layouts leave for the bag icons.
    windowWidth: 583,
    // Exactly 20 rows per column (26px each) plus the chrome above and below.
    windowHeight: 660,
    columns: 2,
    scrolls: false,
    listWidth: 535,
  },
  singleColumn: {
    label: "Single Column",
    windowWidth: 316,
    windowHeight: 656,
    columns: 1,
    scrolls: true,
    listWidth: 270,
  },
  tall: {
    label: "Tall",
    windowWidth: 316,
    windowHeight: 1178,
    columns: 1,
    scrolls: false,
    listWidth: 270,
  },
};

export const INVENTORY_LAYOUT_ORDER: InventoryLayoutMode[] = [
  "compact",
  "twoColumn",
  "singleColumn",
  "tall",
];

export const DEFAULT_INVENTORY_LAYOUT: InventoryLayoutMode = "twoColumn";

export const isInventoryLayoutMode = (
  value: unknown,
): value is InventoryLayoutMode =>
  typeof value === "string" && value in INVENTORY_LAYOUTS;
