import { useEffect, useState } from "react";
import { eActiveWeaponSlot } from "../../util";
import { MessageType } from "../../websockets/MessageType";
import { useListen } from "../../hooks/useListen";
import { usePlayerInfo } from "../components/PlayerInfoProvider";

/**
 * The weapon set the player has drawn. Player info seeds it — at login and on
 * every push, which covers reconnects, since nothing is sent while the launcher
 * is disconnected. From there ActiveWeaponSlotUpdated keeps it live: the server
 * raises it for every source of change, this client's own switch request
 * included, so there is one stream to follow rather than two to reconcile.
 *
 * Null until something reports a value, which the callers render as "unknown"
 * rather than guessing at Standard.
 */
export function useActiveWeaponSlot(): eActiveWeaponSlot | null {
  const { playerInfo } = usePlayerInfo();
  const [activeWeaponSlot, setActiveWeaponSlot] =
    useState<eActiveWeaponSlot | null>(null);

  // Player info belongs to one character, so it replaces rather than merges: a
  // payload without the field means "unknown", not "keep what the last
  // character had".
  const seededSlot = playerInfo?.activeWeaponSlot;
  useEffect(() => {
    setActiveWeaponSlot(typeof seededSlot === "number" ? seededSlot : null);
  }, [seededSlot]);

  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload.payload;
    if (message?.Type !== MessageType.ActiveWeaponSlot) {
      return;
    }
    const slot = message.Data?.slot;
    if (typeof slot === "number") {
      setActiveWeaponSlot(slot);
    }
  });

  return activeWeaponSlot;
}
