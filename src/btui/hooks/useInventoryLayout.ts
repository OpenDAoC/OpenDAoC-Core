import { useState } from "react";
import {
  DEFAULT_INVENTORY_LAYOUT,
  isInventoryLayoutMode,
  type InventoryLayoutMode,
} from "../inventory/layouts";

export const INVENTORY_LAYOUT_KEY = "bt_inventory_layout_mode";

export function useInventoryLayout() {
  const [layoutMode, setLayoutModeState] = useState<InventoryLayoutMode>(() => {
    const rawStored = localStorage.getItem(INVENTORY_LAYOUT_KEY);
    return isInventoryLayoutMode(rawStored)
      ? rawStored
      : DEFAULT_INVENTORY_LAYOUT;
  });

  const setLayoutMode = (mode: InventoryLayoutMode) => {
    localStorage.setItem(INVENTORY_LAYOUT_KEY, mode);
    setLayoutModeState(mode);
  };

  return { layoutMode, setLayoutMode };
}
