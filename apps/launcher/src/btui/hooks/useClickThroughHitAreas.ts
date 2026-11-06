import { useEffect, type RefObject } from "react";
import { getCurrentWebviewWindow, invoke } from "../../runtime";

import { isInExecutable } from "../../http/http";

/** Marks an element as one of the window's hit areas. Everything else in the
 *  window becomes click-through. */
export const HIT_AREA_ATTRIBUTE = "data-bt-hit-area";

/** Matches the questlog's own click-through poll. Fast enough that the window
 *  is already taking the mouse by the time a cursor moving onto an icon has
 *  stopped there. */
const POLL_MS = 50;

/**
 * Let the game have every click that doesn't land on something this window
 * actually draws.
 *
 * Windows cannot hit-test a composited transparent window per pixel, so the
 * areas are handed to the native side and it answers for the cursor's current
 * position, toggling the whole window's click-through as the cursor crosses in
 * and out of them.
 *
 * Areas are measured from the live DOM on every poll rather than cached, which
 * is what keeps a hidden window (its content is display:none, so every
 * rectangle collapses to nothing) from swallowing clicks over the game.
 */
export function useClickThroughHitAreas(
  containerRef: RefObject<HTMLElement | null>,
) {
  useEffect(() => {
    // Packaged windows sit behind the launcher route with the BTUI URL
    // (and its btuiHost) encoded in `redirect`, so look there too.
    const search = new URLSearchParams(window.location.search);
    const isCompanionWindow =
      search.get("btuiHost") === "companion" ||
      (search.get("redirect") ?? "").includes("btuiHost=companion");
    if (!isInExecutable() || isCompanionWindow) return;

    const publishHitAreas = () => {
      const container = containerRef.current;
      const elements = container
        ? container.querySelectorAll<HTMLElement>(`[${HIT_AREA_ATTRIBUTE}]`)
        : [];

      const rects = Array.from(elements)
        .map((element) => element.getBoundingClientRect())
        .filter((rect) => rect.width > 0 && rect.height > 0)
        .map((rect) => ({
          x: rect.left,
          y: rect.top,
          width: rect.width,
          height: rect.height,
        }));

      invoke("set_current_window_clickthrough_hit_areas", { rects }).catch(
        () => {},
      );
    };

    publishHitAreas();
    const interval = window.setInterval(publishHitAreas, POLL_MS);

    return () => {
      window.clearInterval(interval);
      // Leave the window as any other overlay: whoever owns it next decides.
      getCurrentWebviewWindow()
        .setIgnoreCursorEvents(false)
        .catch(() => {});
    };
  }, [containerRef]);
}
