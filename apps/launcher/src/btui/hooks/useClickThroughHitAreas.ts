import { useEffect, type RefObject } from "react";
import { getCurrentWebviewWindow, invoke } from "../../runtime";

import { isInExecutable } from "../../http/http";

/** Marks an element as one of the window's hit areas. Everything else in the
 *  window becomes click-through. */
export const HIT_AREA_ATTRIBUTE = "data-bt-hit-area";

/** Marks a scroll box: hit areas inside it only count where it shows them. */
export const HIT_CLIP_ATTRIBUTE = "data-bt-hit-clip";

export interface HitRect {
  left: number;
  top: number;
  right: number;
  bottom: number;
}

/**
 * The visible rectangles of every hit area in `container`.
 *
 * A quest name scrolled out of the list is still laid out where it would be,
 * above or below the list's box. Counted there, it would take clicks meant for
 * the game over a spot the window draws nothing at, so each rectangle is cut
 * to the scroll box it sits in.
 */
export function getHitAreaRects(container: HTMLElement | null): HitRect[] {
  if (!container) return [];
  const rects: HitRect[] = [];
  container
    .querySelectorAll<HTMLElement>(`[${HIT_AREA_ATTRIBUTE}]`)
    .forEach((element) => {
      const rect = element.getBoundingClientRect();
      let left = rect.left;
      let top = rect.top;
      let right = rect.right;
      let bottom = rect.bottom;
      const clip = element.parentElement?.closest(`[${HIT_CLIP_ATTRIBUTE}]`);
      if (clip && container.contains(clip)) {
        const bounds = clip.getBoundingClientRect();
        left = Math.max(left, bounds.left);
        top = Math.max(top, bounds.top);
        right = Math.min(right, bounds.right);
        bottom = Math.min(bottom, bounds.bottom);
      }
      if (right > left && bottom > top)
        rects.push({ left, top, right, bottom });
    });
  return rects;
}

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
      const rects = getHitAreaRects(containerRef.current).map((rect) => ({
        x: rect.left,
        y: rect.top,
        width: rect.right - rect.left,
        height: rect.bottom - rect.top,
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
