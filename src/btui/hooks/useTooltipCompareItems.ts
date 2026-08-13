import { useCallback } from "react";
import { InventoryItem } from "../auctionhouse/types";
import { eInventorySlot, eObjectType } from "../../util";
import { useEquippedGear } from "./useEquippedGear";

// The equip slot(s) a hovered item would occupy, for the tooltip comparison.
// An item's destination is its item_type; rings and bracers come in left/right
// pairs where both equipped pieces are candidates for replacement. A left-hand
// weapon can be wielded in either hand so it compares against both, while a
// right-hand weapon only fits the right hand and a shield only the left.
export const getEquipCompareSlots = (item: InventoryItem): eInventorySlot[] => {
  const itemType = item.item_type;
  if (
    itemType == null ||
    itemType < eInventorySlot.MinEquipable ||
    itemType > eInventorySlot.MaxEquipable
  ) {
    return [];
  }
  switch (itemType) {
    case eInventorySlot.LeftBracer:
    case eInventorySlot.RightBracer:
      return [eInventorySlot.LeftBracer, eInventorySlot.RightBracer];
    case eInventorySlot.LeftRing:
    case eInventorySlot.RightRing:
      return [eInventorySlot.LeftRing, eInventorySlot.RightRing];
    case eInventorySlot.LeftHandWeapon:
      return item.object_type === eObjectType.Shield
        ? [eInventorySlot.LeftHandWeapon]
        : [eInventorySlot.LeftHandWeapon, eInventorySlot.RightHandWeapon];
    default:
      return [itemType];
  }
};

// Resolve the equipped item(s) a hovered item would replace. Returns [] while
// disabled, so callers can pass the getter straight through to a tooltip.
export function useTooltipCompareItems(enabled: boolean) {
  const { gear } = useEquippedGear(enabled);

  return useCallback(
    (item: InventoryItem): InventoryItem[] => {
      if (!enabled) {
        return [];
      }
      return getEquipCompareSlots(item).flatMap((slot) => {
        const equipped = gear[slot];
        return equipped && equipped.objectId !== item.objectId
          ? [equipped]
          : [];
      });
    },
    [enabled, gear],
  );
}
