import { listen } from "@tauri-apps/api/event";
import { useEffect, useRef } from "react";
import { isInExecutable } from "../http/http";
export function useListen(key: string, callback: (param: any) => void) {
  // Use a ref to always have the latest callback without triggering re-subscriptions
  const callbackRef = useRef(callback);
  callbackRef.current = callback;

  useEffect(() => {
    if (!isInExecutable()) {
      return;
    }

    let unlisten: (() => void) | null = null;
    let isCancelled = false;

    const setup = async () => {
      try {
        const unlistenFn = await listen(key, (event) => {
          callbackRef.current(event);
        });

        // If cleanup was called while we were awaiting, immediately unlisten
        if (isCancelled) {
          unlistenFn();
        } else {
          unlisten = unlistenFn;
        }
      } catch (e) {
        console.error("[Hooks: listen] Error subscribing to event", e);
      }
    };
    setup();

    return () => {
      isCancelled = true;
      if (unlisten) {
        try {
          unlisten();
        } catch (e) {
          console.error("[Hooks: listen] Error during unlisten", e);
        }
      }
    };
  }, [key]); // Only re-subscribe when key changes, not callback
}
