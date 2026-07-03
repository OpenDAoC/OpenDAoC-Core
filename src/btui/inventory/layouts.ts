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
  listHeight: number; // scroll container height (drives scroll vs. fit)
  columns: 1 | 2;
}

export const INVENTORY_LAYOUTS: Record<
  InventoryLayoutMode,
  InventoryLayoutConfig
> = {
  compact: {
    label: "Compact",
    windowWidth: 340,
    windowHeight: 380,
    listHeight: 214,
    columns: 1,
  },
  twoColumn: {
    label: "Two Column",
    windowWidth: 637,
    windowHeight: 756,
    listHeight: 660,
    columns: 2,
  },
  singleColumn: {
    label: "Single Column",
    windowWidth: 340,
    windowHeight: 640,
    listHeight: 520,
    columns: 1,
  },
  tall: {
    label: "Tall",
    windowWidth: 340,
    windowHeight: 1160,
    listHeight: 1040,
    columns: 1,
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
