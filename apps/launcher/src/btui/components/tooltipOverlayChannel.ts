import type { TooltipShowPayload } from "./OverlayTooltip";

/**
 * Carries a tooltip from the window it was hovered in to the overlay surface
 * that draws it.
 *
 * In the Electron launcher this is the host's own cross-window event bus. CEF
 * surfaces have no such bus - each is its own browser, and `emit` degrades to a
 * DOM event that never leaves the page - but they are all the same origin, so a
 * BroadcastChannel reaches them, and reaches them fast enough for hover.
 *
 * A null message means "nothing is hovered any more".
 */
const CHANNEL_NAME = "btui:tooltip-overlay:v1";

let channel: BroadcastChannel | null = null;

function ensureChannel(): BroadcastChannel | null {
  if (channel) return channel;
  if (typeof BroadcastChannel === "undefined") return null;
  try {
    channel = new BroadcastChannel(CHANNEL_NAME);
  } catch {
    // Nothing else can be done here: without the channel a tooltip simply
    // falls back to the in-window one.
  }
  return channel;
}

export function publishTooltip(payload: TooltipShowPayload | null): void {
  ensureChannel()?.postMessage(payload);
}

export function subscribeTooltip(
  handler: (payload: TooltipShowPayload | null) => void,
): () => void {
  const target = ensureChannel();
  if (!target) return () => {};
  const listener = (event: MessageEvent<TooltipShowPayload | null>) => {
    handler(event.data ?? null);
  };
  target.addEventListener("message", listener);
  return () => target.removeEventListener("message", listener);
}
