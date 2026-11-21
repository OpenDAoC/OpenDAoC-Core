import { useLayoutEffect, type RefObject } from "react";

import { isCefInGame } from "../../http/http";
import { HIT_AREA_ATTRIBUTE } from "./useClickThroughHitAreas";

/**
 * In-game half of click-through for windows the bridge hit-tests by edge mask
 * (see native/btui-ingame/include/btui/edge_hit_mask.h; today only the
 * /questsview tracker).
 *
 * The bridge lets a click land on such a window only where the frame's last
 * column marks the row and its last row marks the column. This paints those
 * marks for every `[data-bt-hit-area]` element, in a canvas laid over the whole
 * page at device resolution so its edges are the frame's edges. The marks are
 * alpha 10 of 255: above the bridge's threshold of 8, too faint to see.
 *
 * It also marks the frame's top-left and bottom-right pixels. The bridge crops
 * a window to the opaque pixels it finds in a frame, and only looks again when
 * the frame changes size. A tracker reloaded (or reopened at login) at the size
 * it already had paints its first frame before the quests arrive and before
 * the corner grip image has decoded - a header and nothing else - and the crop
 * taken from that frame then cut every later frame down to the header. With
 * both corners always marked, the crop is the whole frame, whatever is drawn.
 */
const MARK_STYLE = "rgba(0, 0, 0, 0.04)";
const POLL_MS = 100;

export function useEdgeHitMask(containerRef: RefObject<HTMLElement | null>) {
  // A layout effect, so the canvas and its corner marks are in the very first
  // frame the bridge measures rather than arriving one paint later.
  useLayoutEffect(() => {
    if (!isCefInGame) return;

    const canvas = document.createElement("canvas");
    canvas.setAttribute("aria-hidden", "true");
    Object.assign(canvas.style, {
      position: "fixed",
      left: "0",
      top: "0",
      width: "100vw",
      height: "100vh",
      pointerEvents: "none",
      zIndex: "2147483647",
    });
    document.body.appendChild(canvas);
    const context = canvas.getContext("2d");
    let lastSignature = "";

    const paint = () => {
      if (!context) return;
      const ratio = window.devicePixelRatio || 1;
      const width = Math.max(1, Math.round(window.innerWidth * ratio));
      const height = Math.max(1, Math.round(window.innerHeight * ratio));
      const container = containerRef.current;
      const rects = container
        ? Array.from(
            container.querySelectorAll<HTMLElement>(`[${HIT_AREA_ATTRIBUTE}]`),
          )
            .map((element) => element.getBoundingClientRect())
            .filter((rect) => rect.width > 0 && rect.height > 0)
        : [];

      const spans = rects.map((rect) => [
        Math.max(0, Math.floor(rect.left * ratio)),
        Math.min(width - 1, Math.ceil(rect.right * ratio)),
        Math.max(0, Math.floor(rect.top * ratio)),
        Math.min(height - 1, Math.ceil(rect.bottom * ratio)),
      ]);
      const signature = `${width}x${height}:${spans.join(";")}`;
      if (signature === lastSignature) return;
      lastSignature = signature;

      if (canvas.width !== width) canvas.width = width;
      if (canvas.height !== height) canvas.height = height;
      context.clearRect(0, 0, width, height);
      context.fillStyle = MARK_STYLE;
      context.fillRect(0, 0, 1, 1);
      context.fillRect(width - 1, height - 1, 1, 1);
      for (const [left, right, top, bottom] of spans) {
        context.fillRect(width - 1, top, 1, bottom - top);
        context.fillRect(left, height - 1, right - left, 1);
      }
    };

    paint();
    const interval = window.setInterval(paint, POLL_MS);
    // The first frame at a new surface size is the one the bridge measures, so
    // repaint before it rather than up to a poll later, when the old bitmap
    // has been stretched over the new size and its corner marks blurred away.
    window.addEventListener("resize", paint);
    return () => {
      window.clearInterval(interval);
      window.removeEventListener("resize", paint);
      canvas.remove();
    };
  }, [containerRef]);
}
