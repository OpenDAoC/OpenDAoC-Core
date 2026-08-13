import { InventoryItem } from "../auctionhouse/types";
import { getBTStore, setBTStore } from "../hooks/useBTStore";
import { publishBTHandoff, useBTHandoff } from "../hooks/useBTHandoff";
import { eInventorySlot, normalizeRealm } from "../../util";

// Delving in the Inventory window hands the current selection to the Template
// Builder, which lives in a window of its own — so the handoff goes through the
// shared BT store rather than a window-local event.
const ARMED_KEY = "tbInventoryImportArmed";
const DELVE_HANDOFF_KEY = "tbInventoryDelveHandoff";

/** Publish whether the Template Builder currently wants delved items. */
export function setInventoryImportArmed(armed: boolean): void {
  setBTStore((draft) => {
    if (armed) {
      draft[ARMED_KEY] = true;
      return;
    }
    delete draft[ARMED_KEY];
    delete draft[DELVE_HANDOFF_KEY];
  });
}

export function emitInventoryItemsDelved(items: InventoryItem[]): void {
  if (items.length === 0) return;
  if (!getBTStore((state) => state[ARMED_KEY] === true)) return;
  publishBTHandoff(DELVE_HANDOFF_KEY, items);
}

/** Consume selections delved while the builder's import toggle is armed. */
export function useInventoryDelveHandoff(
  onDelved: (items: InventoryItem[]) => void,
): void {
  useBTHandoff<InventoryItem[]>(DELVE_HANDOFF_KEY, (items) =>
    onDelved(items ?? []),
  );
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
