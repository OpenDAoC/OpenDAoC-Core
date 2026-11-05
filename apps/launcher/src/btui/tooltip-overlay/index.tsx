import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { getCurrentWebviewWindow } from "../../runtime";
import { isCefInGame } from "../../http/http";
import { useListen } from "../../hooks/useListen";
import { subscribeTooltip } from "../components/tooltipOverlayChannel";
import {
  TOOLTIP_HIDE_EVENT,
  TOOLTIP_SHOW_EVENT,
  TooltipContentView,
  tooltipContentKey,
  type TooltipShowPayload,
} from "../components/OverlayTooltip";
import "../shared.css";
import "../components/tooltip.css";
import { useNativeChatItemTooltip } from "./useNativeChatItemTooltip";
import { useCompanionKeybindToggle } from "./useCompanionKeybindToggle";

const EDGE_MARGIN = 8;
const ANCHOR_GAP = 6;

// Transparent, click-through surface spanning the screen. It renders item
// tooltips emitted by other BTUI windows at screen coordinates, so a tooltip
// can extend past the edge of the small window it was hovered in.
//
// In the Electron launcher this is a native window over the primary monitor. In
// game it is a CEF surface the bridge pins to the game viewport, draws above
// every other window, and never hit-tests, so the mouse passes through it. Its
// CSS pixels are the game's pixels there, which is why nothing here converts
// between the two.
export default function TooltipOverlayWindow() {
  const [request, setRequest] = useState<TooltipShowPayload | null>(null);
  useNativeChatItemTooltip(setRequest);
  useCompanionKeybindToggle();
  // This window's own screen origin, to map screen coords into client coords.
  const originRef = useRef({ x: 0, y: 0 });
  const [originVersion, setOriginVersion] = useState(0);
  const contentRef = useRef<HTMLDivElement | null>(null);
  const [position, setPosition] = useState<{
    left: number;
    top: number;
  } | null>(null);

  // This surface spans a whole display, so its own origin is what turns the
  // screen-space anchor sent by the hovered window into a client position. It is
  // read once on mount and refreshed alongside each tooltip, in case the overlay
  // was rehomed onto another display in between.
  //
  // Nothing here touches z-order. The host raises this window above the
  // companion panels whenever one of them is raised; doing it on hover instead
  // restacked a window under the cursor and made hit testing oscillate.
  const readOrigin = async () => {
    try {
      const currentWindow = getCurrentWebviewWindow();
      const outerPosition = await currentWindow.outerPosition();
      const next = {
        // Electron's BrowserWindow position is already in the logical desktop
        // coordinate space used by the overlay's CSS pixels. Applying the
        // display scale here makes the overlay origin wrong on any monitor
        // whose scale is not 100%.
        x: outerPosition.x,
        y: outerPosition.y,
      };
      const current = originRef.current;
      if (next.x === current.x && next.y === current.y) {
        return;
      }
      originRef.current = next;
      // The read resolves after the tooltip has already been placed, so a moved
      // overlay has to ask for the placement to be redone against the new origin.
      setOriginVersion((version) => version + 1);
    } catch (_error) {}
  };

  useEffect(() => {
    if (isCefInGame) return;
    void readOrigin();
  }, []);

  useListen(TOOLTIP_SHOW_EVENT, (event: any) => {
    const payload = event?.payload as TooltipShowPayload | undefined;
    if (!payload?.content || !payload.anchor) {
      return;
    }
    setRequest(payload);
    setPosition(null);
    void readOrigin();
  });

  useListen(TOOLTIP_HIDE_EVENT, () => {
    setRequest(null);
    setPosition(null);
  });

  // Whether the surface is currently composited.
  //
  // It stays visible for as long as it exists, drawing nothing between
  // tooltips. Hiding an idle overlay looks like the cheaper thing to do and is
  // not: hiding a CEF surface suspends its compositor, so the tooltip painted
  // on the way back is liable to be dropped, and every window treats becoming
  // visible as a reason to refetch the player — which turned a hover into an
  // HTTP request. An always-visible transparent surface costs one composited
  // quad and no texture upload, because an unchanged page publishes no frames.
  //
  // Nothing here hides it, but the launcher and the host both sweep surfaces
  // away at times an overlay has no part in — leaving character select, and the
  // start of a new injection. The surface is created once, by the first window
  // that wants a tooltip, and nothing asks for it again on the way back into
  // the world, so it has to notice and put itself back.
  const cefVisibleRef = useRef(true);
  useEffect(() => {
    if (!isCefInGame) return;
    const onVisibilityChanged = (event: Event) => {
      cefVisibleRef.current = Boolean(
        (event as CustomEvent<{ visible?: boolean }>).detail?.visible,
      );
    };
    window.addEventListener(
      "btui-window-visibility-changed",
      onVisibilityChanged,
    );
    return () =>
      window.removeEventListener(
        "btui-window-visibility-changed",
        onVisibilityChanged,
      );
  }, []);

  // In game the tooltip arrives over a BroadcastChannel instead: CEF surfaces
  // are separate browsers with no shared event bus, and the surface is already
  // where it needs to be, so there is no origin to look up and no z-order to
  // reassert.
  useEffect(() => {
    if (!isCefInGame) return;
    return subscribeTooltip((payload) => {
      setPosition(null);
      const next = payload?.content && payload.anchor ? payload : null;
      if (next && !cefVisibleRef.current) {
        cefVisibleRef.current = true;
        window.btuiHost?.setVisible(true);
      }
      setRequest(next);
    });
  }, []);

  // Measure the rendered tooltip, then place it beside the anchor on the
  // requested side, flipping to the opposite side when it would run off the
  // screen and clamped to the screen bounds. Runs before paint, so the hidden
  // measuring pass never flashes.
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

    // Vertical placements centre horizontally on the anchor and vice versa, so
    // the tooltip reads as belonging to what was hovered. The flip is a plain
    // "does the far edge fit"; nothing tries the perpendicular side, because a
    // tooltip that jumped from above to beside a slot would be harder to
    // follow than one that slid along the edge, which the clamp below does.
    const vertical =
      request.placement === "top" || request.placement === "bottom";
    let left = vertical
      ? anchor.x + anchor.width / 2 - width / 2
      : request.placement === "left"
        ? anchor.x - width - ANCHOR_GAP
        : anchor.x + anchor.width + ANCHOR_GAP;
    let top = vertical
      ? request.placement === "top"
        ? anchor.y - height - ANCHOR_GAP
        : anchor.y + anchor.height + ANCHOR_GAP
      : anchor.y + anchor.height / 2 - height / 2;

    if (
      request.placement === "bottom" &&
      top + height > viewHeight - EDGE_MARGIN
    ) {
      top = anchor.y - height - ANCHOR_GAP;
    } else if (request.placement === "top" && top < EDGE_MARGIN) {
      top = anchor.y + anchor.height + ANCHOR_GAP;
    } else if (
      request.placement === "right" &&
      left + width > viewWidth - EDGE_MARGIN
    ) {
      left = anchor.x - width - ANCHOR_GAP;
    } else if (request.placement === "left" && left < EDGE_MARGIN) {
      left = anchor.x + anchor.width + ANCHOR_GAP;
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
  }, [request, originVersion]);

  return (
    <div className="ysabeau pointer-events-none fixed inset-0 overflow-hidden">
      {request && (
        <div
          key={tooltipContentKey(request.content)}
          ref={contentRef}
          className="absolute w-max"
          style={{
            left: position?.left ?? 0,
            top: position?.top ?? 0,
            visibility: position ? "visible" : "hidden",
            animation: "pop-in-to 0.12s ease-out",
          }}
        >
          <TooltipContentView content={request.content} />
        </div>
      )}
    </div>
  );
}
