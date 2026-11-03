import { listen } from "../runtime";
import { useEffect, useRef } from "react";
import { isTauri } from "../http/http";

export function useListen(key: string, callback: (param: any) => void) {
  // Use a ref to always have the latest callback without triggering re-subscriptions
  const callbackRef = useRef(callback);
  callbackRef.current = callback;

  useEffect(() => {
    let unlisten: (() => void) | null = null;
    let isCancelled = false;

    if (isTauri || window.blackthorn) {
      // Tauri mode: use Tauri's event system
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
    } else {
      // Browser mode: use CustomEvent on window
      const handler = (event: Event) => {
        const customEvent = event as CustomEvent;
        // Wrap in similar structure to Tauri events for consistency
        callbackRef.current({ payload: customEvent.detail });
      };

      window.addEventListener(key, handler);
      unlisten = () => window.removeEventListener(key, handler);
    }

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
