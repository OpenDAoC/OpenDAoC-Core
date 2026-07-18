import { useCallback, useEffect, useState } from "react";
import { InventoryItem } from "../auctionhouse/types";
import {
  getEquippedGear,
  normalizeEquippedGearResponse,
} from "../api/inventory";
import { eInventorySlot } from "../../util";
import { MessageType } from "../../websockets/MessageType";
import { useListen } from "../../hooks/useListen";
import { useCharacterChange } from "./useCharacterChange";

export const WEAPON_SLOTS: eInventorySlot[] = [
  eInventorySlot.RightHandWeapon,
  eInventorySlot.LeftHandWeapon,
  eInventorySlot.TwoHandWeapon,
  eInventorySlot.DistanceWeapon,
];

// The player's currently equipped weapons, keyed by weapon slot. Fetched once
// when enabled, then kept live via the same PartialInventoryUpdate pushes the
// backpack uses (equip/unequip moves touch the weapon slots too).
export function useEquippedWeapons(enabled: boolean) {
  const [weapons, setWeapons] = useState<Record<number, InventoryItem | null>>(
    {},
  );

  const refetch = useCallback(async () => {
    const response = await getEquippedGear();
    const bySlot: Record<number, InventoryItem | null> = {};
    for (const item of normalizeEquippedGearResponse(response)) {
      if (typeof item.slot === "number" && WEAPON_SLOTS.includes(item.slot)) {
        bySlot[item.slot] = item;
      }
    }
    setWeapons(bySlot);
  }, []);

  useEffect(() => {
    if (enabled) {
      void refetch();
    }
  }, [enabled, refetch]);

  useCharacterChange(() => {
    if (enabled) {
      void refetch();
    }
  });

  useListen("btwebsocketmessage", (wspayload: any) => {
    if (!enabled) {
      return;
    }
    const message = wspayload.payload;
    if (message?.Type !== MessageType.PartialInventoryUpdate) {
      return;
    }
    const data = message.Data;
    if (!Array.isArray(data)) {
      return;
    }
    setWeapons((previous) => {
      let next: Record<number, InventoryItem | null> | null = null;
      for (const slotData of data) {
        const slot = slotData?.slot;
        if (typeof slot !== "number" || !WEAPON_SLOTS.includes(slot)) {
          continue;
        }
        next = next ?? { ...previous };
        next[slot] = slotData.item ?? null;
      }
      return next ?? previous;
    });
  });

  return { weapons, refetchWeapons: refetch };
}
