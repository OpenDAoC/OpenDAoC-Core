import { useEffect, useRef } from "react";
import { httpGet } from "../../http/http";

/** Detect offers even before the lazy Enhance pane has mounted. */
export function useIncomingEnhancementRequests(onIncoming: () => void) {
  const onIncomingRef = useRef(onIncoming);
  onIncomingRef.current = onIncoming;

  useEffect(() => {
    let disposed = false;
    let inFlight = false;
    let knownIds = new Set<string>();

    const poll = async () => {
      if (inFlight) return;
      inFlight = true;
      try {
        const response = await httpGet("enhance/requests");
        if (disposed || !response?.success) return;

        const incoming = (response.pendingRequests ?? []) as {
          requestId: string;
        }[];
        const hasNewOffer = incoming.some(
          (request) => !knownIds.has(request.requestId),
        );
        knownIds = new Set(incoming.map((request) => request.requestId));
        // Only new offers switch tabs; an unanswered offer must not prevent
        // the player from returning to their crafting work.
        if (hasNewOffer) onIncomingRef.current();
      } catch (error) {
        if (!disposed)
          console.error("[Craft] Enhancement request poll failed", error);
      } finally {
        inFlight = false;
      }
    };

    void poll();
    const timer = window.setInterval(() => void poll(), 2000);
    return () => {
      disposed = true;
      window.clearInterval(timer);
    };
  }, []);
}
