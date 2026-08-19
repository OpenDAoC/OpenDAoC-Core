import { type MouseEvent, type PointerEvent, useRef, useState } from "react";
import { getCurrentWebviewWindow, invoke } from "../../runtime";
import { LogicalPosition } from "../../runtime/geometry";
import { flushWindowGeometry } from "../windowState";
import { useSearchParams } from "react-router-dom";

import "./../shared.css";

import { isCompanionWindow } from "../../http/http";
import { useListen } from "../../hooks/useListen";
import { WindowType } from "../../util";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import BTUIWindow from "../components/BTUIWindow";
import { useMenuLayout } from "../menuLayout";
import {
  activateMenuItem,
  getEnabledMenuItems,
  CRAFT_ITEM_ID,
  GROUP_ITEM_ID,
} from "../menuItems";
import { useCraftOrderBadges } from "../hooks/useCraftOrderBadges";
import { useGroupPendingBadge } from "../hooks/useGroupPendingBadge";
import { hideCurrentBTUIWindow } from "../runtime/windowControl";
import OverlayTooltip from "../components/OverlayTooltip";
import { supportsWindowsOverlayFocus } from "../../platform";

// One menu entry: the icon circle, then the gap under it and the name chip,
// which come out again when the labels are hidden. The entry is exactly as wide
// as its icon — padding around it would be spacing the player cannot take back,
// so a gap of 0 has the icons touching.
const ICON_BLOCK = 50;
const LABEL_BLOCK = 4 + 16;
const EDGE_PADDING = 9;
const ROW_EDGE_PADDING = 10;
// The short side of the bar, whichever way it is turned.
const MENU_THICKNESS = 84;
// The BT artwork is intentionally a compact HUD strip. Keep the configurable
// menu scale meaningful while rendering this variant 35% smaller than the
// standard launcher menu.
const BT_MENU_SCALE = 0.65;
// How big the bar actually is at 100%. The measurements above are its
// proportions rather than its size: in game it was drawn into a surface half as
// big again as the layout, and the old fit-to-surface scaling stretched it to
// fill that, so this is the size players know the menu at.
const MENU_BASE_SCALE = 1.4;

const CONTEXT_MENU_WIDTH = 148;
const CONTEXT_MENU_ITEM_HEIGHT = 31;
// 1px top + bottom border, which the window has to make room for as well.
const CONTEXT_MENU_BORDER = 2;
const DRAG_THRESHOLD_PX = 4;
const DRAG_CLICK_SUPPRESSION_MS = 700;

interface CompanionMenuDragState {
  pointerId: number;
  startScreenX: number;
  startScreenY: number;
  startWindowX: number;
  startWindowY: number;
  ready: boolean;
  dragging: boolean;
  nativeDragRequested: boolean;
  nativeDragFailed: boolean;
}

function BTUIMenu() {
  const [searchParams] = useSearchParams();
  const layout = useMenuLayout();
  const useBTIconVariant = searchParams.get("variant")?.toLowerCase() === "bt";
  const windowType = useBTIconVariant ? WindowType.BTMenu : WindowType.Menu;
  const { itemGap, scale, hideLabels } = layout;
  const renderedScale =
    scale * MENU_BASE_SCALE * (useBTIconVariant ? BT_MENU_SCALE : 1);
  // The query param wins so the layout can be previewed outside the launcher.
  const orientationOverride = searchParams.get("orientation");
  const isVertical = (orientationOverride ?? layout.orientation) === "vertical";

  const [isContextMenuOpen, setIsContextMenuOpen] = useState(false);
  const companionDragRef = useRef<CompanionMenuDragState | null>(null);
  const companionMoveFrameRef = useRef<number | null>(null);
  const pendingCompanionPositionRef = useRef<{
    x: number;
    y: number;
  } | null>(null);
  const pendingCompanionShiftDragRef = useRef<Promise<boolean> | null>(null);
  const suppressNextClickRef = useRef(false);
  const suppressClearTimeoutRef = useRef<number | null>(null);

  const suppressNextClick = () => {
    suppressNextClickRef.current = true;
    if (suppressClearTimeoutRef.current !== null) {
      window.clearTimeout(suppressClearTimeoutRef.current);
    }
    suppressClearTimeoutRef.current = window.setTimeout(() => {
      suppressNextClickRef.current = false;
      suppressClearTimeoutRef.current = null;
    }, DRAG_CLICK_SUPPRESSION_MS);
  };

  const menuItems = getEnabledMenuItems(layout.items);
  // Craft order bids are reviewed in the craft window's template builder tab, so
  // the badge only means anything — and the poll only runs — while that button
  // is on the bar.
  const showsCraft = menuItems.some((item) => item.id === CRAFT_ITEM_ID);
  const { hasBidsToReview, hasOrdersToCraft } = useCraftOrderBadges(showsCraft);
  // Join requests are answered in the group window's Pending tab, so the same
  // rule applies: no button, no badge.
  const showsGroup = menuItems.some((item) => item.id === GROUP_ITEM_ID);
  const hasPendingGroupRequests = useGroupPendingBadge(showsGroup);
  // Turning every item off still leaves a bar to right-click, so the long side
  // never shrinks below the short one.
  const itemsExtent = (itemSize: number) =>
    Math.max(
      MENU_THICKNESS,
      menuItems.length * itemSize + Math.max(0, menuItems.length - 1) * itemGap,
    );

  // Hiding the labels takes the chip and the gap above it out of every item, so
  // a column loses that much per item and a row gets shorter by it. A column's
  // width is set by the icons, which the labels never exceed, so it stays put.
  const itemBlock = hideLabels ? ICON_BLOCK : ICON_BLOCK + LABEL_BLOCK;
  const rowThickness = hideLabels
    ? MENU_THICKNESS - LABEL_BLOCK
    : MENU_THICKNESS;

  // The bar is laid out at its natural size and then scaled with a CSS
  // transform, so every icon, chip and gap inside it grows or shrinks together.
  const baseSize = isVertical
    ? {
        Width: MENU_THICKNESS,
        Height: EDGE_PADDING * 2 + itemsExtent(itemBlock),
      }
    : {
        Width: ROW_EDGE_PADDING * 2 + itemsExtent(ICON_BLOCK),
        Height: rowThickness,
      };

  // The menu is a native window sized exactly to its content, so orientation,
  // spacing and scale all have to swap the window frame too — BTUIWindow does
  // that for us whenever these props change. Sizing off the item count also
  // keeps the native companion surface limited to the menu it draws.
  const barSize = {
    Width: Math.round(baseSize.Width * renderedScale),
    Height: Math.round(baseSize.Height * renderedScale),
  };

  const clearSuppressedClick = () => {
    suppressNextClickRef.current = false;
    if (suppressClearTimeoutRef.current !== null) {
      window.clearTimeout(suppressClearTimeoutRef.current);
      suppressClearTimeoutRef.current = null;
    }
  };

  const consumeSuppressedClick = (event: MouseEvent<HTMLButtonElement>) => {
    if (!suppressNextClickRef.current) return false;

    event.preventDefault();
    event.stopPropagation();
    clearSuppressedClick();
    return true;
  };

  const requestCompanionShiftDrag = (): Promise<boolean> => {
    const request = invoke<boolean>("start_shift_drag")
      .then(Boolean)
      .catch((error) => {
        console.warn("[BTUIMenu] Failed to start Shift-drag", error);
        return false;
      });

    pendingCompanionShiftDragRef.current = request;
    void request.then((started) => {
      if (started) suppressNextClick();
      if (pendingCompanionShiftDragRef.current === request) {
        pendingCompanionShiftDragRef.current = null;
      }
    });
    return request;
  };

  const startShiftDrag = (event: MouseEvent<HTMLDivElement>) => {
    if (!isCompanionWindow || event.button !== 0) return;

    // Keep BTUIWindow's generic Shift handler from starting a second drag. The
    // actual native probe is deliberately deferred until pointer movement so a
    // normal button press is never routed through the drag IPC path.
    if (event.shiftKey) {
      event.stopPropagation();
    }
  };

  const scheduleCompanionPosition = (x: number, y: number) => {
    pendingCompanionPositionRef.current = { x, y };
    if (companionMoveFrameRef.current !== null) return;

    companionMoveFrameRef.current = window.requestAnimationFrame(() => {
      companionMoveFrameRef.current = null;
      const next = pendingCompanionPositionRef.current;
      pendingCompanionPositionRef.current = null;
      if (!next) return;

      void getCurrentWebviewWindow().setPosition(
        new LogicalPosition(next.x, next.y),
      );
    });
  };

  const clearCompanionDrag = (event?: PointerEvent<HTMLDivElement>) => {
    const drag = companionDragRef.current;
    companionDragRef.current = null;
    pendingCompanionPositionRef.current = null;
    if (companionMoveFrameRef.current !== null) {
      window.cancelAnimationFrame(companionMoveFrameRef.current);
      companionMoveFrameRef.current = null;
    }

    if (drag?.dragging) {
      event?.preventDefault();
      suppressNextClick();
    }

    if (event) {
      try {
        event.currentTarget.releasePointerCapture(event.pointerId);
      } catch {}
    }
  };

  const startCompanionPointerDrag = (event: PointerEvent<HTMLDivElement>) => {
    // Arm every left press. Windows may need to read the physical Shift key
    // after movement because this renderer can be unfocused; Linux uses the
    // same state as a renderer-side fallback. Do not capture or stop the
    // initial pointer event so native button clicks retain their normal path.
    if (!isCompanionWindow || event.button !== 0) return;

    const pointerId = event.pointerId;
    companionDragRef.current = {
      pointerId,
      startScreenX: event.screenX,
      startScreenY: event.screenY,
      startWindowX: 0,
      startWindowY: 0,
      ready: false,
      dragging: false,
      nativeDragRequested: false,
      nativeDragFailed: false,
    };

    void (async () => {
      try {
        const currentWindow = getCurrentWebviewWindow();
        const position = await currentWindow.outerPosition();
        const drag = companionDragRef.current;
        if (!drag || drag.pointerId !== pointerId) return;

        // Electron reports BrowserWindow positions and Chromium pointer
        // screen coordinates in the same logical desktop pixels. Dividing the
        // native position by the monitor scale factor moves the origin on
        // high-DPI displays and makes the drag appear stuck or jumpy.
        drag.startWindowX = position.x;
        drag.startWindowY = position.y;
        drag.ready = true;
      } catch {
        companionDragRef.current = null;
      }
    })();
  };

  const moveCompanionPointerDrag = (event: PointerEvent<HTMLDivElement>) => {
    const drag = companionDragRef.current;
    if (!drag || drag.pointerId !== event.pointerId || event.buttons !== 1) {
      return;
    }

    const movedX = event.screenX - drag.startScreenX;
    const movedY = event.screenY - drag.startScreenY;
    if (!drag.dragging && Math.hypot(movedX, movedY) < DRAG_THRESHOLD_PX) {
      return;
    }

    if (supportsWindowsOverlayFocus() && !drag.nativeDragFailed) {
      // Electron's native tracker checks the physical Shift key. Starting it
      // only after movement leaves ordinary clicks completely untouched, while
      // still working when the game owns keyboard focus and Chromium reports a
      // stale modifier on the original mousedown.
      if (!drag.nativeDragRequested) {
        drag.nativeDragRequested = true;
        const pointerId = drag.pointerId;
        const shiftWasReported = event.shiftKey;
        const request = requestCompanionShiftDrag();
        void request.then((started) => {
          if (started) return;

          // Keep a renderer fallback for hosts where the native command is
          // unavailable or the physical-key probe is temporarily inconclusive.
          // It is only allowed when this pointer event reported Shift, so a
          // failed probe can never turn an ordinary click into a drag.
          const current = companionDragRef.current;
          if (!shiftWasReported || !current || current.pointerId !== pointerId)
            return;

          current.nativeDragFailed = true;
          if (!current.ready) return;
          current.dragging = true;
          suppressNextClick();
          scheduleCompanionPosition(
            Math.round(current.startWindowX + movedX),
            Math.round(current.startWindowY + movedY),
          );
        });
      }
      return;
    }

    // If the native tracker is unavailable, use the renderer pointer stream as
    // a fallback. The modifier is checked at movement time rather than on
    // pointer-down because the game may own keyboard focus.
    if (!event.shiftKey || !drag.ready) return;

    drag.dragging = true;
    suppressNextClick();
    event.preventDefault();
    event.stopPropagation();
    try {
      event.currentTarget.setPointerCapture(event.pointerId);
    } catch {}
    scheduleCompanionPosition(
      Math.round(drag.startWindowX + movedX),
      Math.round(drag.startWindowY + movedY),
    );
  };

  // Captured so BTUIWindow's own right-click menu never opens on top of ours.
  const openContextMenu = (event: MouseEvent<HTMLDivElement>) => {
    event.preventDefault();
    event.stopPropagation();
    setIsContextMenuOpen(true);
  };

  const hideMenu = () => {
    setIsContextMenuOpen(false);

    void hideCurrentBTUIWindow().then((hidden) => {
      if (!hidden) {
        console.warn("[BTUIMenu] Failed to hide menu");
      }
    });
  };

  const contextMenuItems = [
    {
      label: "Settings",
      onClick: () => {
        setIsContextMenuOpen(false);
        void openWindow({ WindowName: "InGameSettings" });
      },
    },
    { label: "Hide menu", onClick: hideMenu },
    { label: "Close", onClick: () => setIsContextMenuOpen(false) },
  ];

  // The popup has to fit inside the bar's own window: this is a native window
  // with overflow hidden, and growing it on demand does not reliably take
  // effect on the live overlay, so anything drawn outside these bounds is
  // silently clipped away. It therefore overlays the icons rather than
  // extending past them, and the rows shrink if that is what it takes to fit —
  // the horizontal bar is only 84px tall.
  const contextMenuWidth = Math.min(CONTEXT_MENU_WIDTH, barSize.Width);
  const contextMenuItemHeight = Math.min(
    CONTEXT_MENU_ITEM_HEIGHT,
    Math.floor(
      (barSize.Height - CONTEXT_MENU_BORDER) / contextMenuItems.length,
    ),
  );
  const contextMenuHeight =
    contextMenuItems.length * contextMenuItemHeight + CONTEXT_MENU_BORDER;
  // A scaled-down menu leaves short rows, so the labels have to come down with
  // them or they would spill out of the row they belong to.
  const contextMenuFontSize = Math.max(
    6,
    Math.min(12, contextMenuItemHeight - 6),
  );

  // The menu bar is the one BTUI window that is always open, so it owns the
  // flush that persists every window's geometry. Leaving the world (logout,
  // character select, quit to desktop) is a moment no drag can be in progress,
  // which is what makes it safe — see flushWindowGeometry. Shutdown is covered
  // on the Rust side by the ExitRequested handler.
  useListen("clientstateupdate", (event: any) => {
    if (event?.payload?.payload === 4) return;
    void flushWindowGeometry();
  });

  return (
    <BTUIWindow
      width={barSize.Width}
      height={barSize.Height}
      containerClassName={`w-[${barSize.Width}px] h-[${barSize.Height}px] bg-transparent`}
      showDefaultCloseButton={false}
      showDragHandle={false}
      showResizeHandle={false}
      sizedByLayout
      type={windowType}
    >
      <div
        className="pointer-events-auto relative h-full w-full select-none overflow-hidden text-white"
        aria-label="Blackthorn menu"
        onContextMenuCapture={openContextMenu}
        onClick={() => isContextMenuOpen && setIsContextMenuOpen(false)}
        onMouseDownCapture={startShiftDrag}
        onPointerDownCapture={startCompanionPointerDrag}
        onPointerMove={moveCompanionPointerDrag}
        onPointerUp={clearCompanionDrag}
        onPointerCancel={clearCompanionDrag}
      >
        <div
          className={`relative flex ${
            isVertical
              ? "flex-col items-center justify-start px-[9px] py-[9px]"
              : "items-start justify-center px-[10px] pt-[9px]"
          }`}
          style={{
            height: `${baseSize.Height}px`,
            width: `${baseSize.Width}px`,
            gap: `${itemGap}px`,
            transform: `scale(${renderedScale})`,
            transformOrigin: "top left",
          }}
        >
          {menuItems.map((item) => {
            const isCraft = item.id === CRAFT_ITEM_ID;
            const isGroup = item.id === GROUP_ITEM_ID;
            const showReviewBadge =
              (isCraft && hasBidsToReview) ||
              (isGroup && hasPendingGroupRequests);
            const showActiveBadge = isCraft && hasOrdersToCraft;
            const badgeLabels = [
              isCraft && hasBidsToReview ? "bids to review" : null,
              isGroup && hasPendingGroupRequests ? "join requests" : null,
              showActiveBadge ? "orders to craft" : null,
            ].filter(Boolean);

            return (
              // The bar is a native window sized exactly to the icons, and
              // anything drawn outside those bounds is clipped away, so its
              // tooltips go to the screen overlay rather than in-window.
              <OverlayTooltip
                key={item.id}
                content={{ kind: "text", text: item.label }}
                placement={isVertical ? "right" : "top"}
              >
                <button
                  type="button"
                  aria-label={`${item.label}${
                    badgeLabels.length ? ` — ${badgeLabels.join(", ")}` : ""
                  }`}
                  onClick={async (event) => {
                    const pendingDrag = pendingCompanionShiftDragRef.current;
                    if (pendingDrag) {
                      const started = await pendingDrag;
                      if (started) {
                        event.preventDefault();
                        event.stopPropagation();
                        clearSuppressedClick();
                        return;
                      }
                    }

                    if (consumeSuppressedClick(event)) return;
                    await activateMenuItem(item);
                  }}
                  className="group flex w-[50px] flex-col items-center focus:outline-none"
                >
                  <span
                    className={`relative grid h-[50px] w-[50px] place-items-center rounded-full border border-white/10 bg-black/35 shadow-[inset_0_1px_2px_rgba(255,255,255,0.12),0_3px_8px_rgba(0,0,0,0.45)] group-focus-visible:border-[#e4d783] group-active:translate-y-0 ${
                      isCompanionWindow
                        ? "transition-[background-color,border-color] group-hover:border-[#c9b65f]/65 group-hover:bg-black/55"
                        : "transition-[filter,transform,background-color,border-color] group-hover:-translate-y-px group-hover:border-[#c9b65f]/65 group-hover:bg-black/55 group-hover:brightness-125"
                    }`}
                  >
                    <img
                      src={useBTIconVariant ? item.btIcon : item.icon}
                      alt=""
                      draggable={false}
                      className="h-[34px] w-[34px] object-contain drop-shadow-[0_2px_2px_rgba(0,0,0,0.8)]"
                    />
                    {showReviewBadge && (
                      <span className="btui-badge-dot btui-badge-dot-review absolute right-[2px] top-[2px]" />
                    )}
                    {showActiveBadge && (
                      <span className="btui-badge-dot btui-badge-dot-active absolute left-[2px] top-[2px]" />
                    )}
                  </span>
                  {!hideLabels && (
                    <span className="mt-[4px] inline-flex min-h-[16px] max-w-[50px] items-center justify-center truncate rounded-[3px] border border-neutral-700/80 bg-black/55 px-[5px] text-[9px] font-semibold uppercase leading-none text-neutral-300 shadow-[inset_0_1px_0_rgba(255,255,255,0.22),0_2px_3px_rgba(0,0,0,0.55)]">
                      {item.id === "keepReforge" ? "Reforge" : item.label}
                    </span>
                  )}
                </button>
              </OverlayTooltip>
            );
          })}
        </div>

        {isContextMenuOpen && (
          <div
            className="absolute left-0 top-0 z-30 overflow-hidden text-left text-sm text-neutral-100"
            style={{
              width: `${contextMenuWidth}px`,
              height: `${contextMenuHeight}px`,
              background: "rgba(10,10,10,0.96)",
              border: "1px solid rgba(76,72,68,0.72)",
              boxShadow: "0 8px 18px rgba(0,0,0,0.7)",
            }}
            onContextMenu={(event) => event.preventDefault()}
          >
            {contextMenuItems.map((item) => (
              <button
                key={item.label}
                type="button"
                className="block w-full truncate whitespace-nowrap border-b border-neutral-800/80 px-2 text-left text-neutral-100 transition-colors last:border-b-0 hover:bg-[#4a4540]/20 hover:text-white"
                style={{
                  height: `${contextMenuItemHeight}px`,
                  fontSize: `${contextMenuFontSize}px`,
                }}
                onClick={(event) => {
                  event.preventDefault();
                  event.stopPropagation();
                  item.onClick();
                }}
              >
                {item.label}
              </button>
            ))}
          </div>
        )}
      </div>
    </BTUIWindow>
  );
}

export default BTUIMenu;
