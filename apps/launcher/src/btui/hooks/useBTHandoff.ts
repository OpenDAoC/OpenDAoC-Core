import { useEffect, useRef } from "react";

import {
  type BTStoreValue,
  deleteBTStoreState,
  setBTStore,
  useBTStore,
} from "./useBTStore";

/**
 * One-shot messages between BTUI windows.
 *
 * A BTUI screen runs in its own window in the launcher and in its own browser
 * in game, and the shared BT store is the only channel every host broadcasts
 * across those boundaries. A handoff is therefore a store key the sender writes
 * and the receiver consumes exactly once and deletes.
 */
interface BTHandoff<Payload> {
  id: number;
  payload: Payload;
}

let lastPublishedId = 0;

export function publishBTHandoff<Payload>(key: string, payload: Payload): void {
  // Two writes inside the same millisecond must still read as two handoffs.
  lastPublishedId = Math.max(Date.now(), lastPublishedId + 1);
  setBTStore((draft) => {
    draft[key] = {
      id: lastPublishedId,
      payload,
    } as unknown as BTStoreValue;
  });
}

export function useBTHandoff<Payload>(
  key: string,
  onHandoff: (payload: Payload) => void,
): void {
  const handoff = useBTStore((state) => state[key]) as unknown as
    | BTHandoff<Payload>
    | undefined;
  const callbackRef = useRef(onHandoff);
  callbackRef.current = onHandoff;
  const handledIdRef = useRef(0);

  useEffect(() => {
    if (!handoff || handoff.id <= handledIdRef.current) return;
    handledIdRef.current = handoff.id;
    // Clear it so a window opened later doesn't replay a stale handoff.
    deleteBTStoreState(key);
    callbackRef.current(handoff.payload);
  }, [handoff, key]);
}
