import { useRef } from "react";
import {
  INVENTORY_RESYNC_EVENT,
  type InventoryResyncEvent,
} from "../services/inventoryRevisions";
import { useListen } from "./useListen";

// Fires when a container has to be refetched: a push was missed, the hub
// reconnected, or the server asked for a full refresh. The handler receives the
// container key, so a surface acts only on the containers it actually shows.
// Debounce and backoff live in the tracker, so handlers can refetch directly.
export function useInventoryResync(
  handler: (container: string, reason: InventoryResyncEvent["reason"]) => void,
): void {
  const handlerRef = useRef(handler);
  handlerRef.current = handler;

  useListen(INVENTORY_RESYNC_EVENT, (event: any) => {
    const payload = event?.payload as InventoryResyncEvent | undefined;
    if (!payload?.container) {
      return;
    }
    handlerRef.current(payload.container, payload.reason);
  });
}
