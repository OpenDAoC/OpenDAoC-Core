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

const isEquipSlot = (slot: unknown): slot is number =>
  typeof slot === "number" &&
  slot >= eInventorySlot.MinEquipable &&
  slot <= eInventorySlot.MaxEquipable;

// The player's currently equipped gear, keyed by equip slot. Fetched once when
// enabled, then kept live via the same PartialInventoryUpdate pushes the
// backpack uses (equip/unequip moves touch the equip slots too).
export function useEquippedGear(enabled: boolean) {
  const [gear, setGear] = useState<Record<number, InventoryItem | null>>({});

  const refetch = useCallback(async () => {
    const response = await getEquippedGear();
    const bySlot: Record<number, InventoryItem | null> = {};
    for (const item of normalizeEquippedGearResponse(response)) {
      if (isEquipSlot(item.slot)) {
        bySlot[item.slot] = item;
      }
    }
    setGear(bySlot);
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
    setGear((previous) => {
      let next: Record<number, InventoryItem | null> | null = null;
      for (const slotData of data) {
        const slot = slotData?.slot;
        if (!isEquipSlot(slot)) {
          continue;
        }
        next = next ?? { ...previous };
        next[slot] = slotData.item ?? null;
      }
      return next ?? previous;
    });
  });

  return { gear, refetchGear: refetch };
}
