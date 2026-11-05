import {
  cloneElement,
  useEffect,
  useRef,
  useState,
  type MouseEvent,
  type ReactElement,
  type ReactNode,
} from "react";
import Tooltip from "rc-tooltip";
import { emit, getCurrentWebviewWindow, invoke } from "../../runtime";
import { isCefInGame, isCompanionWindow } from "../../http/http";
import {
  getCefSurfaceGeometry,
  getGameScreenProjection,
  subscribeCefSurfaceGeometry,
} from "../runtime/cefSurfaceGeometry";
import { publishTooltip } from "./tooltipOverlayChannel";
import { requestCefWindow } from "../runtime/cefWindowRequest";
import { TOOLTIP_OVERLAY_KEY } from "../runtime/cefOverlaySurfaces";
import type { EffectInfo } from "../statuseffects/effectInfo";
import { InventoryItem } from "../auctionhouse";
import ItemCompareTooltip from "./ItemCompareTooltip";
import StatusEffectTooltip from "./StatusEffectTooltip";
import { BT_TOOLTIP_SURFACE_CLASS } from "../design-system";

export type OverlayTooltipPlacement = "right" | "left" | "top" | "bottom";

export const TOOLTIP_SHOW_EVENT = "bt-tooltip-show";
export const TOOLTIP_HIDE_EVENT = "bt-tooltip-hide";

// Screen-space rectangle (logical pixels) of the hovered trigger element.
export interface TooltipAnchor {
  x: number;
  y: number;
  width: number;
  height: number;
}

/** What is being described. Crosses a window boundary as a Tauri event payload,
 *  so every variant has to survive being JSON. */
export type TooltipContent =
  | {
      kind: "item";
      item: InventoryItem;
      compareItems?: InventoryItem[];
      playerLevel: number;
      showIcon?: boolean;
      showUnique?: boolean;
    }
  | { kind: "statusEffect"; info: EffectInfo }
  // A plain hover hint — the same thing `BTTooltip` draws in-window, for
  // windows too small to contain one.
  | { kind: "text"; text: string };

export interface TooltipShowPayload {
  anchor: TooltipAnchor;
  placement: OverlayTooltipPlacement;
  content: TooltipContent;
}

/** Identifies what is being shown, so re-showing the tooltip for something else
 *  remounts it and replays the fade rather than swapping text in place. */
export const tooltipContentKey = (content: TooltipContent) =>
  content.kind === "item"
    ? content.item.objectId
    : content.kind === "text"
      ? content.text
      : content.info.name;

/** The tooltip body itself, drawn the same whether it ends up in the overlay
 *  window or inline in the window that was hovered. */
export function TooltipContentView({
  content,
  extra,
}: {
  content: TooltipContent;
  extra?: ReactNode;
}) {
  if (content.kind === "text") {
    return <div className={BT_TOOLTIP_SURFACE_CLASS}>{content.text}</div>;
  }

  if (content.kind === "statusEffect") {
    return <StatusEffectTooltip info={content.info} />;
  }

  return (
    <ItemCompareTooltip
      item={content.item}
      playerLevel={content.playerLevel}
      compareItems={content.compareItems}
      showIcon={content.showIcon}
      showUnique={content.showUnique}
      extra={extra}
    />
  );
}

// Companion windows are real desktop windows. A full-screen Electron tooltip
// surface above them participates in native cursor hit-testing even when it
// is click-through, which makes Chromium alternate between the overlay's
// cursor and the companion panel's cursor. Keep companion tooltips in their
// own renderer; only the injected CEF host needs a separate surface because
// its BTUI windows are composited inside the game.
let overlayRequested = false;

// The CEF overlay surface is created on demand rather than preloaded with the
// other windows: it is allocated at the size of the game viewport, which only
// the injected bridge knows, and at host start nothing has been injected yet.
function ensureCefOverlaySurface() {
  const opened = requestCefWindow({ key: TOOLTIP_OVERLAY_KEY });
  if (!opened) {
    console.warn(
      "[OverlayTooltip] the installed CEF runtime cannot open the tooltip overlay; tooltips stay inside their window",
    );
  }
  return opened;
}

function ensureOverlayWindow() {
  if (overlayRequested) {
    return;
  }
  overlayRequested = true;

  if (isCefInGame) {
    if (!ensureCefOverlaySurface()) overlayRequested = false;
    return;
  }

  invoke("open_webview_window", {
    dto: { WindowName: "TooltipOverlay" },
  }).catch((error) => {
    console.error("[OverlayTooltip] failed to open overlay window", error);
    overlayRequested = false;
  });
}

// Shared hover generation lets every trigger invalidate the previous tooltip
// immediately when the pointer leaves it.
let hoverSequence = 0;

interface Props {
  content: TooltipContent;
  // Extra tooltip content. ReactNodes cannot cross into the overlay window,
  // so a tooltip carrying extra content falls back to the in-window one.
  extra?: ReactNode;
  placement?: OverlayTooltipPlacement;
  children: ReactElement;
}

export default function OverlayTooltip({
  content,
  extra,
  placement = "right",
  children,
}: Props) {
  // In game, the surface has to have heard from the host where on the screen it
  // is being drawn before a tooltip can be placed against that screen. Until it
  // has, the in-window tooltip is still the better of the two.
  const [hasCefGeometry, setHasCefGeometry] = useState(
    () => isCefInGame && getCefSurfaceGeometry() != null,
  );
  useEffect(() => {
    if (!isCefInGame || hasCefGeometry) return;
    return subscribeCefSurfaceGeometry(() => setHasCefGeometry(true));
  }, [hasCefGeometry]);

  // Companion panels are desktop windows sized to their own frame, so an
  // in-window tooltip can be clipped at its edge. Keeping it in the same
  // renderer avoids a second native surface competing for cursor hit-testing.
  //
  // The launcher's own window is large enough to contain its tooltips and is
  // not part of that stack, so it keeps drawing them in place.
  const useOverlay = extra == null && isCefInGame && hasCefGeometry;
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
    if (isCefInGame) {
      publishTooltip(null);
      return;
    }
    void emit(TOOLTIP_HIDE_EVENT, {});
  };

  const show = async (target: HTMLElement) => {
    const token = ++hoverSequence;
    activeRef.current = true;
    const rect = target.getBoundingClientRect();

    if (isCefInGame) {
      // The overlay draws at the game's own scale, so the trigger's rectangle
      // is projected onto the screen here and nothing scales it again on the
      // other side.
      const projection = getGameScreenProjection();
      if (!projection) {
        return;
      }
      publishTooltip({
        anchor: {
          x: projection.originX + rect.left * projection.scaleX,
          y: projection.originY + rect.top * projection.scaleY,
          width: rect.width * projection.scaleX,
          height: rect.height * projection.scaleY,
        },
        placement,
        content,
      });
      return;
    }

    try {
      const currentWindow = getCurrentWebviewWindow();
      const position = await currentWindow.outerPosition();
      // A hover that ended while the window coordinates were being read must
      // not resurrect a tooltip the pointer has already left.
      if (token !== hoverSequence) {
        return;
      }
      void emit(TOOLTIP_SHOW_EVENT, {
        anchor: {
          // Electron reports BrowserWindow positions in the same logical
          // desktop coordinate space as getBoundingClientRect(). Dividing the
          // outer position by the display scale moves a window on a scaled
          // secondary monitor back toward the primary display.
          x: position.x + rect.left,
          y: position.y + rect.top,
          width: rect.width,
          height: rect.height,
        },
        placement,
        content,
      } satisfies TooltipShowPayload);
    } catch (error) {
      console.error("[OverlayTooltip] failed to emit tooltip", error);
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
    // A companion panel such as the Mini Menu is a native window sized exactly
    // to its icons, so an in-window hint is clipped to a dark box drawn over
    // the very icons it describes. The OS tooltip is drawn outside the window.
    if (isCompanionWindow && content.kind === "text") {
      return cloneElement(children as ReactElement<any>, {
        title: content.text,
      });
    }
    return (
      <Tooltip
        // The tooltip only describes; it must never take the pointer. Otherwise
        // a tooltip placed over neighbouring rows (item database, template
        // builder) keeps itself open and blocks hovering those rows.
        overlayClassName="pop-in pointer-events-none"
        destroyTooltipOnHide={true}
        placement={placement}
        align={{
          overflow: {
            adjustX: true,
            adjustY: true,
            shiftX: true,
            shiftY: true,
          },
        }}
        trigger={["hover"]}
        overlay={
          <div className="custom-scrollbar max-h-[calc(100vh-32px)] overflow-y-auto overscroll-contain">
            <TooltipContentView content={content} extra={extra} />
          </div>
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
