import {
  isInventoryLayoutMode,
  type InventoryLayoutMode,
} from "../inventory/layouts";
import { DEFAULT_INVENTORY_SETTINGS } from "../inventory/inventorySettings";
import { useWindowSettings } from "./useWindowSettings";

export function useInventoryLayout() {
  const [settings, updateSettings] = useWindowSettings(
    "inventorySettings",
    DEFAULT_INVENTORY_SETTINGS,
  );

  const layoutMode: InventoryLayoutMode = isInventoryLayoutMode(settings.layout)
    ? settings.layout
    : DEFAULT_INVENTORY_SETTINGS.layout;

  const setLayoutMode = (mode: InventoryLayoutMode) =>
    updateSettings({ layout: mode });

  return { layoutMode, setLayoutMode };
}
