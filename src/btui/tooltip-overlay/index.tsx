import { useLayoutEffect, useRef, useState } from "react";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { invoke } from "@tauri-apps/api/core";
import { useListen } from "../../hooks/useListen";
import ItemCompareTooltip from "../components/ItemCompareTooltip";
import {
  TOOLTIP_HIDE_EVENT,
  TOOLTIP_SHOW_EVENT,
  type TooltipShowPayload,
} from "../components/OverlayItemTooltip";
import "../shared.css";
import "../components/tooltip.css";

const EDGE_MARGIN = 8;
const ANCHOR_GAP = 6;

// Transparent, click-through window spanning the primary monitor. It renders
// item tooltips emitted by other BTUI windows at screen coordinates, so a
// tooltip can extend past the edge of the small window it was hovered in.
export default function TooltipOverlayWindow() {
  const [request, setRequest] = useState<TooltipShowPayload | null>(null);
  // This window's own screen origin, to map screen coords into client coords.
  const originRef = useRef({ x: 0, y: 0 });
  const contentRef = useRef<HTMLDivElement | null>(null);
  const [position, setPosition] = useState<{
    left: number;
    top: number;
  } | null>(null);

  useListen(TOOLTIP_SHOW_EVENT, (event: any) => {
    const payload = event?.payload as TooltipShowPayload | undefined;
    if (!payload?.item || !payload.anchor) {
      return;
    }
    setRequest(payload);
    setPosition(null);
    const currentWindow = getCurrentWebviewWindow();
    // Every BTUI window is always-on-top; a native SetWindowPos(HWND_TOPMOST)
    // re-orders this one back above them (setAlwaysOnTop no-ops when the flag
    // is already set, so it cannot re-order siblings).
    void invoke("raise_window_topmost");
    void (async () => {
      try {
        const [outerPosition, scaleFactor] = await Promise.all([
          currentWindow.outerPosition(),
          currentWindow.scaleFactor(),
        ]);
        originRef.current = {
          x: outerPosition.x / scaleFactor,
          y: outerPosition.y / scaleFactor,
        };
      } catch (_error) {}
    })();
  });

  useListen(TOOLTIP_HIDE_EVENT, () => {
    setRequest(null);
    setPosition(null);
  });

  // Measure the rendered tooltip, then place it beside the anchor: to the
  // right (or below), flipping to the opposite side when it would run off the
  // screen, and clamped to the monitor bounds. Runs before paint, so the
  // hidden measuring pass never flashes.
  useLayoutEffect(() => {
    if (!request) {
      return;
    }
    const element = contentRef.current;
    if (!element) {
      return;
    }
    const width = element.offsetWidth;
    const height = element.offsetHeight;
    const viewWidth = window.innerWidth;
    const viewHeight = window.innerHeight;
    const anchor = {
      x: request.anchor.x - originRef.current.x,
      y: request.anchor.y - originRef.current.y,
      width: request.anchor.width,
      height: request.anchor.height,
    };

    let left: number;
    let top: number;
    if (request.placement === "bottom") {
      left = anchor.x + anchor.width / 2 - width / 2;
      top = anchor.y + anchor.height + ANCHOR_GAP;
      if (top + height > viewHeight - EDGE_MARGIN) {
        top = anchor.y - height - ANCHOR_GAP;
      }
    } else {
      left = anchor.x + anchor.width + ANCHOR_GAP;
      top = anchor.y + anchor.height / 2 - height / 2;
      if (left + width > viewWidth - EDGE_MARGIN) {
        left = anchor.x - width - ANCHOR_GAP;
      }
    }

    left = Math.max(
      EDGE_MARGIN,
      Math.min(left, viewWidth - width - EDGE_MARGIN),
    );
    top = Math.max(
      EDGE_MARGIN,
      Math.min(top, viewHeight - height - EDGE_MARGIN),
    );
    setPosition({ left, top });
  }, [request]);

  return (
    <div className="ysabeau pointer-events-none fixed inset-0 overflow-hidden">
      {request && (
        <div
          key={request.item.objectId}
          ref={contentRef}
          className="absolute w-max"
          style={{
            left: position?.left ?? 0,
            top: position?.top ?? 0,
            visibility: position ? "visible" : "hidden",
            animation: "pop-in-to 0.12s ease-out",
          }}
        >
          <ItemCompareTooltip
            item={request.item}
            playerLevel={request.playerLevel}
            compareItems={request.compareItems}
            showIcon={request.showIcon}
          />
        </div>
      )}
    </div>
  );
}
