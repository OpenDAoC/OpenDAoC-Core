import {
  type MouseEvent,
  useCallback,
  useEffect,
  useRef,
  useState,
} from "react";
import { invoke } from "../../runtime";
import { readTextFile } from "../../runtime/fs";
import { getCurrentWebviewWindow } from "../../runtime";
import { saveWindowGeometry, StateFlags } from "../windowState";
import { useSearchParams } from "react-router-dom";

import "./../shared.css";

import { isTauri } from "../../http/http";
import {
  DEFAULT_KEY_BINDINGS,
  normalizeHotkeyBinding,
  normalizeKeyBindings,
  type KeyBindings,
} from "../../hotkeys/hotkeyActions";
import { useListen } from "../../hooks/useListen";
import type { Config } from "../../models/config";
import { launcherConfigBaseDir } from "../../storage";
import { WindowType } from "../../util";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import BTUIWindow from "../components/BTUIWindow";
import {
  BTUI_MENU_LAYOUT_EVENT,
  menuLayoutFromConfig,
  normalizeMenuLayout,
  type BtuiMenuLayout,
} from "../menuLayout";
import {
  activateMenuItem,
  getEnabledMenuItems,
  CRAFT_ITEM_ID,
} from "../menuItems";
import { useCraftOrderBadges } from "../hooks/useCraftOrderBadges";
import { hideCurrentBTUIWindow } from "../runtime/windowControl";

// One menu entry: the icon circle, the gap under it and the keybind chip.
const ITEM_BLOCK = 50 + 4 + 16;
const ITEM_WIDTH = 56;
const EDGE_PADDING = 9;
const ROW_EDGE_PADDING = 10;
// The short side of the bar, whichever way it is turned.
const MENU_THICKNESS = 84;
// The BT artwork is intentionally a compact HUD strip. Keep the configurable
// menu scale meaningful while rendering this variant 35% smaller than the
// standard launcher menu.
const BT_MENU_SCALE = 0.65;

const CONTEXT_MENU_WIDTH = 148;
const CONTEXT_MENU_ITEM_HEIGHT = 31;
// 1px top + bottom border, which the window has to make room for as well.
const CONTEXT_MENU_BORDER = 2;

type MenuSettings = {
  keyBindings: KeyBindings;
  layout: BtuiMenuLayout;
};

const DEFAULT_MENU_SETTINGS: MenuSettings = {
  keyBindings: DEFAULT_KEY_BINDINGS,
  layout: menuLayoutFromConfig(),
};

async function readMenuSettings(): Promise<MenuSettings> {
  if (!isTauri) return DEFAULT_MENU_SETTINGS;

  try {
    const contents = await readTextFile("config.json", {
      baseDir: launcherConfigBaseDir(),
    });
    const config = JSON.parse(contents) as Partial<Config>;
    return {
      keyBindings: normalizeKeyBindings(config.keyBindings),
      layout: menuLayoutFromConfig(config.uiOptions),
    };
  } catch (error) {
    console.warn("[BTUIMenu] Failed to read menu settings", error);
    return DEFAULT_MENU_SETTINGS;
  }
}

function BTUIMenu() {
  const [searchParams] = useSearchParams();
  const [settings, setSettings] = useState<MenuSettings>(DEFAULT_MENU_SETTINGS);
  const useBTIconVariant = searchParams.get("variant")?.toLowerCase() === "bt";
  const windowType = useBTIconVariant ? WindowType.BTMenu : WindowType.Menu;
  // Armed once the user starts a Shift-drag so that the debounced onMoved
  // handler only persists user-initiated moves, never the initial placement
  // the Rust side gives the window on open.
  const hasUserDraggedRef = useRef(false);
  const persistPositionTimerRef = useRef<number | null>(null);
  const { keyBindings } = settings;
  const { itemGap, scale } = settings.layout;
  const renderedScale = scale * (useBTIconVariant ? BT_MENU_SCALE : 1);
  // The query param wins so the layout can be previewed outside the launcher.
  const orientationOverride = searchParams.get("orientation");
  const isVertical =
    (orientationOverride ?? settings.layout.orientation) === "vertical";

  const [isContextMenuOpen, setIsContextMenuOpen] = useState(false);

  const menuItems = getEnabledMenuItems(settings.layout.items);
  // Craft order bids are reviewed in the craft window's template builder tab, so
  // the badge only means anything — and the poll only runs — while that button
  // is on the bar.
  const showsCraft = menuItems.some((item) => item.id === CRAFT_ITEM_ID);
  const { hasBidsToReview, hasOrdersToCraft } = useCraftOrderBadges(showsCraft);
  // Turning every item off still leaves a bar to right-click, so the long side
  // never shrinks below the short one.
  const itemsExtent = (itemSize: number) =>
    Math.max(
      MENU_THICKNESS,
      menuItems.length * itemSize + Math.max(0, menuItems.length - 1) * itemGap,
    );

  // The bar is laid out at its natural size and then scaled with a CSS
  // transform, so every icon, chip and gap inside it grows or shrinks together.
  const baseSize = isVertical
    ? {
        Width: MENU_THICKNESS,
        Height: EDGE_PADDING * 2 + itemsExtent(ITEM_BLOCK),
      }
    : {
        Width: ROW_EDGE_PADDING * 2 + itemsExtent(ITEM_WIDTH),
        Height: MENU_THICKNESS,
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

  const refreshSettings = useCallback(() => {
    void readMenuSettings().then(setSettings);
  }, []);

  // The settings window writes config.json and then broadcasts, so the open
  // menu re-lays out without needing to be reopened.
  useListen(BTUI_MENU_LAYOUT_EVENT, (event: any) => {
    setSettings((current) => ({
      ...current,
      layout: normalizeMenuLayout(event?.payload),
    }));
  });

  const startShiftDrag = async (event: MouseEvent<HTMLDivElement>) => {
    if (!isTauri || event.button !== 0) return;

    // Keep this mousedown away from BTUIWindow's own Shift-drag handler. Both
    // would ask Windows to start a drag on the same click, and the second
    // WM_NCLBUTTONDOWN re-enters the modal move loop the first one opened, so
    // the window ends up not moving at all.
    event.stopPropagation();
    event.nativeEvent.stopImmediatePropagation();

    // BTUI overlays deliberately leave keyboard focus with DAoC, so React's
    // event.shiftKey is not reliable. The native command checks Windows'
    // physical Shift key state and starts a drag only when it is held.
    try {
      const started = await invoke<boolean>("start_shift_drag");
      if (started) {
        hasUserDraggedRef.current = true;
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

  useEffect(() => {
    refreshSettings();
    window.addEventListener("focus", refreshSettings);
    window.addEventListener("force_show", refreshSettings);

    return () => {
      window.removeEventListener("focus", refreshSettings);
      window.removeEventListener("force_show", refreshSettings);
    };
  }, [refreshSettings]);

  useEffect(() => {
    if (!isTauri) return;

    // The menu is moved with a native Shift-drag, so it never triggers the
    // resize/scale flow that persists geometry for other windows. Debounce on
    // onMoved and hand the position to the window-state plugin once a user drag
    // settles; the plugin restores it (keyed by window label) on the next open.
    const unlistenPromise = getCurrentWebviewWindow().onMoved(() => {
      if (!hasUserDraggedRef.current) return;

      if (persistPositionTimerRef.current !== null) {
        window.clearTimeout(persistPositionTimerRef.current);
      }
      persistPositionTimerRef.current = window.setTimeout(() => {
        persistPositionTimerRef.current = null;
        // Debouncing on onMoved is not enough on its own: pausing mid-drag for
        // 250ms with the button still held would fire this into the live modal
        // move loop. saveWindowGeometry waits that loop out.
        void saveWindowGeometry(StateFlags.POSITION);
      }, 250);
    });

    return () => {
      if (persistPositionTimerRef.current !== null) {
        window.clearTimeout(persistPositionTimerRef.current);
        persistPositionTimerRef.current = null;
      }
      void unlistenPromise.then((unlisten) => unlisten());
    };
  }, []);

  return (
    <BTUIWindow
      width={barSize.Width}
      height={barSize.Height}
      containerClassName={`w-[${barSize.Width}px] h-[${barSize.Height}px]`}
      showDefaultCloseButton={false}
      showDragHandle={false}
      showResizeHandle={false}
      type={windowType}
    >
      <div
        className="relative h-full w-full select-none overflow-hidden text-white"
        aria-label="Blackthorn menu"
        onContextMenuCapture={openContextMenu}
        onClick={() => isContextMenuOpen && setIsContextMenuOpen(false)}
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
          onMouseDownCapture={startShiftDrag}
        >
          {menuItems.map((item) => {
            const binding = item.hotkeyAction
              ? normalizeHotkeyBinding(keyBindings[item.hotkeyAction] ?? "")
              : "";
            const isCraft = item.id === CRAFT_ITEM_ID;
            const showReviewBadge = isCraft && hasBidsToReview;
            const showActiveBadge = isCraft && hasOrdersToCraft;
            const badgeLabels = [
              showReviewBadge ? "bids to review" : null,
              showActiveBadge ? "orders to craft" : null,
            ].filter(Boolean);

            return (
              <button
                key={item.id}
                type="button"
                title={item.label}
                aria-label={`${item.label}${binding ? ` (${binding})` : ""}${
                  badgeLabels.length ? ` — ${badgeLabels.join(", ")}` : ""
                }`}
                onClick={() => void activateMenuItem(item)}
                className="group flex w-[56px] flex-col items-center focus:outline-none"
              >
                <span className="relative grid h-[50px] w-[50px] place-items-center rounded-full border border-white/10 bg-black/35 shadow-[inset_0_1px_2px_rgba(255,255,255,0.12),0_3px_8px_rgba(0,0,0,0.45)] transition-[filter,transform,background-color,border-color] group-hover:-translate-y-px group-hover:border-[#c9b65f]/65 group-hover:bg-black/55 group-hover:brightness-125 group-focus-visible:border-[#e4d783] group-active:translate-y-0">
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
                <span
                  className={`mt-[4px] inline-flex min-h-[16px] max-w-[54px] items-center justify-center truncate rounded-[3px] border px-[5px] text-[9px] font-semibold uppercase leading-none shadow-[inset_0_1px_0_rgba(255,255,255,0.22),0_2px_3px_rgba(0,0,0,0.55)] ${
                    binding
                      ? "border-[#8a8178] bg-[#292725] text-[#eee9df]"
                      : "border-neutral-700/80 bg-black/55 text-neutral-500"
                  }`}
                >
                  {binding ||
                    (item.id === "keepReforge" ? "Reforge" : item.label)}
                </span>
              </button>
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
