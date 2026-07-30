import { emit as tauriEmit } from "@tauri-apps/api/event";
import { isTauri } from "../../http/http";
import { InventoryItem } from "../auctionhouse/types";
import { eInventorySlot, normalizeRealm } from "../../util";

// Delving in the Inventory window broadcasts the current selection so the
// Template Builder can copy it onto the doll. The Inventory window doesn't
// track whether the builder wants it — the builder ignores the payload while
// its import toggle is off.
export const TB_INVENTORY_DELVE_EVENT = "tb-inventory-items-delved";

export function emitInventoryItemsDelved(items: InventoryItem[]): void {
  if (items.length === 0) return;
  if (isTauri) {
    void tauriEmit(TB_INVENTORY_DELVE_EVENT, items);
  } else {
    window.dispatchEvent(
      new CustomEvent(TB_INVENTORY_DELVE_EVENT, { detail: items }),
    );
  }
}

// Quivers and horse gear sit inside the equipable range but never go on the
// template doll, so they're excluded here rather than at each call site.
export function isEquipableItem(item: InventoryItem): boolean {
  const itemType = item.item_type;
  if (
    itemType == null ||
    itemType < eInventorySlot.MinEquipable ||
    itemType > eInventorySlot.MaxEquipable
  ) {
    return false;
  }
  return (
    itemType < eInventorySlot.FirstQuiver ||
    itemType > eInventorySlot.FourthQuiver
  );
}

// Items are either realm-neutral (0) or locked to one realm. The field name
// varies by endpoint, so all three spellings are accepted.
export function getItemRealm(item: InventoryItem): number {
  return normalizeRealm(
    (item as any).realm ?? (item as any).realmId ?? (item as any).Realm,
  );
}
