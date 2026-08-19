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
import {
  isCefInGame,
  isCompanionWindow,
  isInExecutable,
} from "../../http/http";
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
      extra={extra}
    />
  );
}

// BTUI windows are sized exactly to their frame, so an in-window tooltip clips
// at the window edge. Both native hosts instead draw tooltips in an overlay
// spanning the whole screen — a transparent, click-through Electron window, or
// a CEF surface the bridge pins to the game viewport and never hit-tests — so a
// tooltip is free to extend past the window it was hovered in. Created lazily
// on first use.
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

// Monotonic hover token shared by every trigger in this webview: any newer
// enter/leave invalidates the async coordinate lookup of an older hover, so a
// stale show can never resurrect a tooltip that was already hidden.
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

  // The Electron companion tooltip is a full-screen click-through window. On
  // hover it is raised above the interactive window, which makes Chromium's
  // mouse hit testing flicker around small transparent surfaces such as the
  // Mini Menu. Plain text hints do not need that extra window: use the native
  // title tooltip for them in companion mode. Rich item/effect tooltips still
  // use the overlay because they cannot fit inside their source window.
  const useNativeCompanionTitle = isCompanionWindow && content.kind === "text";
  const useOverlay =
    !useNativeCompanionTitle &&
    (isInExecutable() || (isCefInGame && hasCefGeometry)) &&
    extra == null;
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
        content,
      };
      void emit(TOOLTIP_SHOW_EVENT, payload);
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

  if (useNativeCompanionTitle) {
    return cloneElement(children as ReactElement<any>, {
      title: content.kind === "text" ? content.text : undefined,
    });
  }

  if (!useOverlay) {
    return (
      <Tooltip
        overlayClassName="pop-in"
        destroyTooltipOnHide={true}
        placement={placement}
        trigger={["hover"]}
        overlay={<TooltipContentView content={content} extra={extra} />}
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
