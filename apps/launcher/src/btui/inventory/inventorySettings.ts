import type { InventoryWindowSettings } from "../../models/config";
import { DEFAULT_INVENTORY_LAYOUT } from "./layouts";

export const DEFAULT_INVENTORY_SETTINGS: Required<InventoryWindowSettings> = {
  showWeaponsTab: false,
  compareTooltips: true,
  layout: DEFAULT_INVENTORY_LAYOUT,
  showActions: "buttonBar",
};
