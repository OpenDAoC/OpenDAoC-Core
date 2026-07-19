import {
  cloneElement,
  useEffect,
  useRef,
  type MouseEvent,
  type ReactElement,
  type ReactNode,
} from "react";
import Tooltip from "rc-tooltip";
import { emit } from "@tauri-apps/api/event";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { invoke } from "@tauri-apps/api/core";
import { isInExecutable } from "../../http/http";
import { InventoryItem } from "../auctionhouse";
import ItemCompareTooltip from "./ItemCompareTooltip";

export type OverlayTooltipPlacement = "right" | "bottom";

export const TOOLTIP_SHOW_EVENT = "bt-tooltip-show";
export const TOOLTIP_HIDE_EVENT = "bt-tooltip-hide";

// Screen-space rectangle (logical pixels) of the hovered trigger element.
export interface TooltipAnchor {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface TooltipShowPayload {
  anchor: TooltipAnchor;
  placement: OverlayTooltipPlacement;
  item: InventoryItem;
  compareItems?: InventoryItem[];
  playerLevel: number;
  showIcon?: boolean;
}

// BTUI windows are native windows sized exactly to their frame, so an
// in-window tooltip clips at the window edge. In the executable, item tooltips
// are instead sent to the TooltipOverlay window — a transparent, click-through
// overlay spanning the monitor — which renders them at screen coordinates,
// free to extend past the source window. Created lazily on first use.
let overlayRequested = false;
function ensureOverlayWindow() {
  if (overlayRequested) {
    return;
  }
  overlayRequested = true;
  invoke("open_webview_window", {
    dto: { WindowName: "TooltipOverlay" },
  }).catch((error) => {
    console.error("[OverlayItemTooltip] failed to open overlay window", error);
    overlayRequested = false;
  });
}

// Monotonic hover token shared by every trigger in this webview: any newer
// enter/leave invalidates the async coordinate lookup of an older hover, so a
// stale show can never resurrect a tooltip that was already hidden.
let hoverSequence = 0;

interface Props {
  item: InventoryItem;
  playerLevel: number;
  compareItems?: InventoryItem[];
  // Extra tooltip content. ReactNodes cannot cross into the overlay window,
  // so items carrying extra content fall back to the in-window tooltip.
  extra?: ReactNode;
  placement?: OverlayTooltipPlacement;
  showIcon?: boolean;
  children: ReactElement;
}

export default function OverlayItemTooltip({
  item,
  playerLevel,
  compareItems,
  extra,
  placement = "right",
  showIcon = true,
  children,
}: Props) {
  const useOverlay = isInExecutable() && extra == null;
  const activeRef = useRef(false);

  useEffect(() => {
    if (useOverlay) {
      ensureOverlayWindow();
    }
  }, [useOverlay]);

  const hide = () => {
    if (!activeRef.current) {
      return;
    }
    activeRef.current = false;
    hoverSequence++;
    void emit(TOOLTIP_HIDE_EVENT, {});
  };

  const show = async (target: HTMLElement) => {
    const token = ++hoverSequence;
    activeRef.current = true;
    const rect = target.getBoundingClientRect();
    try {
      const currentWindow = getCurrentWebviewWindow();
      const [position, scaleFactor] = await Promise.all([
        currentWindow.outerPosition(),
        currentWindow.scaleFactor(),
      ]);
      if (token !== hoverSequence) {
        return;
      }
      const payload: TooltipShowPayload = {
        anchor: {
          x: position.x / scaleFactor + rect.left,
          y: position.y / scaleFactor + rect.top,
          width: rect.width,
          height: rect.height,
        },
        placement,
        item,
        compareItems,
        playerLevel,
        showIcon,
      };
      void emit(TOOLTIP_SHOW_EVENT, payload);
    } catch (error) {
      console.error("[OverlayItemTooltip] failed to emit tooltip", error);
    }
  };

  // Hide when this window is hidden mid-hover (mouseleave never fires when the
  // native window disappears under the cursor) and when the trigger unmounts.
  useEffect(() => {
    if (!useOverlay) {
      return;
    }
    const onVisibilityChange = () => {
      if (document.hidden) {
        hide();
      }
    };
    document.addEventListener("visibilitychange", onVisibilityChange);
    return () => {
      document.removeEventListener("visibilitychange", onVisibilityChange);
      hide();
    };
  }, [useOverlay]);

  if (!useOverlay) {
    return (
      <Tooltip
        overlayClassName="pop-in"
        destroyTooltipOnHide={true}
        placement={placement}
        trigger={["hover"]}
        overlay={
          <ItemCompareTooltip
            item={item}
            playerLevel={playerLevel}
            compareItems={compareItems}
            extra={extra}
            showIcon={showIcon}
          />
        }
      >
        {children}
      </Tooltip>
    );
  }

  const childProps = children.props as {
    onMouseEnter?: (event: MouseEvent<HTMLElement>) => void;
    onMouseLeave?: (event: MouseEvent<HTMLElement>) => void;
  };

  return cloneElement(children as ReactElement<any>, {
    onMouseEnter: (event: MouseEvent<HTMLElement>) => {
      childProps.onMouseEnter?.(event);
      void show(event.currentTarget);
    },
    onMouseLeave: (event: MouseEvent<HTMLElement>) => {
      childProps.onMouseLeave?.(event);
      hide();
    },
  });
}
