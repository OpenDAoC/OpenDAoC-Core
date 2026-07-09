export type InventoryLayoutMode =
  | "compact"
  | "twoColumn"
  | "singleColumn"
  | "tall";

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
    windowWidth: 356,
    windowHeight: 393,
    columns: 1,
    scrolls: true,
    listWidth: 270,
  },
  twoColumn: {
    label: "Two Column",
    windowWidth: 577,
    windowHeight: 712,
    columns: 2,
    scrolls: false,
    listWidth: 490,
  },
  singleColumn: {
    label: "Single Column",
    windowWidth: 356,
    windowHeight: 704,
    columns: 1,
    scrolls: true,
  },
  tall: {
    label: "Tall",
    windowWidth: 356,
    windowHeight: 1228,
    columns: 1,
    scrolls: false,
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
