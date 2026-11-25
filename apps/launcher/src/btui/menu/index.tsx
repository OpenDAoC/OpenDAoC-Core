import { type MouseEvent, useState } from "react";
import { getCurrentWebviewWindow, invoke } from "../../runtime";
import { flushWindowGeometry } from "../windowState";
import { useSearchParams } from "react-router-dom";

import "./../shared.css";

import { isCefInGame, isTauri } from "../../http/http";
import { useListen } from "../../hooks/useListen";
import { WindowType } from "../../util";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import BTUIWindow from "../components/BTUIWindow";
import { useMenuLayout } from "../menuLayout";
import {
  activateMenuItem,
  getEnabledMenuItems,
  getMenuItemIcon,
  CRAFT_ITEM_ID,
  GROUP_ITEM_ID,
} from "../menuItems";
import { usePlayerRealm } from "../components/PlayerInfoProvider";
import { useCraftOrderBadges } from "../hooks/useCraftOrderBadges";
import { useGroupPendingBadge } from "../hooks/useGroupPendingBadge";
import { hideCurrentBTUIWindow } from "../runtime/windowControl";
import OverlayTooltip from "../components/OverlayTooltip";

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
  const playerRealm = usePlayerRealm();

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
  // keeps the transparent window from covering game pixels it draws nothing
  // into.
  const barSize = {
    Width: Math.round(baseSize.Width * renderedScale),
    Height: Math.round(baseSize.Height * renderedScale),
  };

  const startShiftDrag = async (event: MouseEvent<HTMLDivElement>) => {
    if (event.button !== 0 || (!isTauri && !isCefInGame)) return;

    // CEF's bridge is a drag request rather than a Shift-aware command, so
    // gate it here while keeping ordinary menu clicks available.
    if (isCefInGame && !event.shiftKey) return;

    // Keep this mousedown away from BTUIWindow's own Shift-drag handler. Both
    // would ask Windows to start a drag on the same click, and the second
    // WM_NCLBUTTONDOWN re-enters the modal move loop the first one opened, so
    // the window ends up not moving at all.
    event.stopPropagation();
    event.nativeEvent.stopImmediatePropagation();

    // BTUI overlays deliberately leave keyboard focus with DAoC. Companion
    // mode therefore uses the native command, which checks Windows' physical
    // Shift key state; CEF uses its existing host drag bridge directly.
    try {
      if (isCefInGame) {
        await getCurrentWebviewWindow().startDragging();
      } else {
        await invoke("start_shift_drag");
      }
    } catch (error) {
      console.warn("[BTUIMenu] Failed to start Shift-drag", error);
    }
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
      containerClassName={`w-[${barSize.Width}px] h-[${barSize.Height}px]`}
      showDefaultCloseButton={false}
      showDragHandle={false}
      showResizeHandle={false}
      sizedByLayout
      type={windowType}
    >
      <div
        className="relative h-full w-full select-none overflow-hidden text-white"
        aria-label="Blackthorn menu"
        onContextMenuCapture={openContextMenu}
        onClick={() => isContextMenuOpen && setIsContextMenuOpen(false)}
      >
        <div
          data-btui-shift-drag-surface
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
          onMouseDownCapture={startShiftDrag}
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
                  onClick={() => void activateMenuItem(item)}
                  className="group flex w-[50px] flex-col items-center focus:outline-none"
                >
                  <span className="relative grid h-[50px] w-[50px] place-items-center rounded-full border border-white/10 bg-black/35 shadow-[inset_0_1px_2px_rgba(255,255,255,0.12),0_3px_8px_rgba(0,0,0,0.45)] transition-[filter,transform,background-color,border-color] group-hover:-translate-y-px group-hover:border-[#c9b65f]/65 group-hover:bg-black/55 group-hover:brightness-125 group-focus-visible:border-[#e4d783] group-active:translate-y-0">
                    <img
                      src={getMenuItemIcon(item, playerRealm, useBTIconVariant)}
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
                    <span className="mt-[4px] inline-flex min-h-[16px] max-w-[50px] items-center justify-center truncate rounded-[3px] border border-neutral-700/80 bg-black/55 px-[5px] text-[9px] font-semibold uppercase leading-none text-neutral-500 shadow-[inset_0_1px_0_rgba(255,255,255,0.22),0_2px_3px_rgba(0,0,0,0.55)]">
                      {item.id === "keepReforge"
                        ? "Reforge"
                        : (item.shortLabel ?? item.label)}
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
                onMouseDown={(event) => {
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
