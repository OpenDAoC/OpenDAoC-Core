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
}

export const INVENTORY_LAYOUTS: Record<
  InventoryLayoutMode,
  InventoryLayoutConfig
> = {
  compact: {
    label: "Compact",
    windowWidth: 340,
    windowHeight: 350,
    columns: 1,
  },
  twoColumn: {
    label: "Two Column",
    windowWidth: 620,
    windowHeight: 664,
    columns: 2,
  },
  singleColumn: {
    label: "Single Column",
    windowWidth: 340,
    windowHeight: 664,
    columns: 1,
  },
  tall: {
    label: "Tall",
    windowWidth: 340,
    windowHeight: 1160,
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
