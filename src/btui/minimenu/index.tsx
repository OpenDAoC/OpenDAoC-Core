import "./../shared.css";
import {
  type MouseEvent,
  type PointerEvent,
  useEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import DAoCCheckbox from "../components/DAoCCheckbox";
import BTUIWindow from "../components/BTUIWindow";
import { WindowType } from "../../util";
import { getCurrentWebviewWindow, invoke } from "../../runtime";
import { LogicalPosition } from "../../runtime/geometry";
import { supportsWindowsOverlayFocus } from "../../platform";
import { FaCog } from "react-icons/fa";
import {
  BTEmptyState,
  BTHeaderBar,
  BTHeaderTitle,
  BTIconButton,
  BTPanel,
  BTTooltip,
} from "../design-system";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import {
  getVisibleMiniMenuItems,
  MINI_MENU_ITEMS,
  MINI_MENU_SETTINGS_EVENT,
  normalizeMiniMenuSettings,
  readMiniMenuSettings,
  writeMiniMenuSettings,
  type MiniMenuItemDefinition,
  type MiniMenuItemId,
  type MiniMenuSettings,
} from "./settings";
import { signalRService } from "../../services/signalRService";
import { hideCurrentBTUIWindow } from "../runtime/windowControl";
import { isCompanionWindow } from "../../http/http";

const SIZE = {
  Width: 320,
  Height: 300,
};

const DRAG_THRESHOLD_PX = 4;
const DRAG_CLICK_SUPPRESSION_MS = 700;

interface CompanionMiniMenuDragState {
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

const scrollAreaClassName =
  "[scrollbar-color:#4b4b4b_rgba(0,0,0,0.45)] [scrollbar-width:thin] [&::-webkit-scrollbar]:w-2 [&::-webkit-scrollbar-thumb]:border [&::-webkit-scrollbar-thumb]:border-[#191b1b] [&::-webkit-scrollbar-thumb]:bg-neutral-600 [&::-webkit-scrollbar-track]:bg-black/45";

function closeMiniMenu() {
  void hideCurrentBTUIWindow();
}

function openMenuItem(item: MiniMenuItemDefinition, hideAfterOpen: boolean) {
  if (item.windowName) {
    void openWindow({ WindowName: item.windowName });
  } else if (item.command) {
    void signalRService.sendChatMessage({
      channel: "Say",
      message: item.command,
    });
  }

  if (hideAfterOpen) {
    closeMiniMenu();
  }
}

function MiniMenu() {
  const companionDragRef = useRef<CompanionMiniMenuDragState | null>(null);
  const companionMoveFrameRef = useRef<number | null>(null);
  const pendingCompanionPositionRef = useRef<{
    x: number;
    y: number;
  } | null>(null);
  const pendingCompanionShiftDragRef = useRef<Promise<boolean> | null>(null);
  const suppressNextClickRef = useRef(false);
  const suppressClearTimeoutRef = useRef<number | null>(null);
  const [settings, setSettings] =
    useState<MiniMenuSettings>(readMiniMenuSettings);
  const [showSettings, setShowSettings] = useState(false);
  const visibleItems = useMemo(
    () => getVisibleMiniMenuItems(settings),
    [settings],
  );
  const hasOddVisibleItemCount = visibleItems.length % 2 === 1;

  useEffect(() => {
    const syncSettings = (event: Event) => {
      if (event instanceof CustomEvent && event.detail) {
        setSettings(normalizeMiniMenuSettings(event.detail));
        return;
      }

      setSettings(readMiniMenuSettings());
    };

    window.addEventListener(MINI_MENU_SETTINGS_EVENT, syncSettings);
    window.addEventListener("storage", syncSettings);

    return () => {
      window.removeEventListener(MINI_MENU_SETTINGS_EVENT, syncSettings);
      window.removeEventListener("storage", syncSettings);
    };
  }, []);

  const updateSettings = (
    updater: (current: MiniMenuSettings) => MiniMenuSettings,
  ) => {
    setSettings((current) => writeMiniMenuSettings(updater(current)));
  };

  const toggleVisibleItem = (id: MiniMenuItemId, checked: boolean) => {
    updateSettings((current) => {
      const visibleItemIds = checked
        ? [...current.visibleItemIds, id]
        : current.visibleItemIds.filter((itemId) => itemId !== id);

      return {
        ...current,
        visibleItemIds,
      };
    });
  };

  const toggleHideWhenOpeningAnother = (checked: boolean) => {
    updateSettings((current) => ({
      ...current,
      hideWhenOpeningAnother: checked,
    }));
  };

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

  const consumeClickAfterDragProbe = async (
    event: MouseEvent<HTMLButtonElement>,
  ): Promise<boolean> => {
    const pendingDrag = pendingCompanionShiftDragRef.current;
    if (pendingDrag) {
      const started = await pendingDrag;
      if (started) {
        event.preventDefault();
        event.stopPropagation();
        clearSuppressedClick();
        return true;
      }
    }

    return consumeSuppressedClick(event);
  };

  const requestCompanionShiftDrag = (): Promise<boolean> => {
    const request = invoke<boolean>("start_shift_drag")
      .then(Boolean)
      .catch((error) => {
        console.warn("[MiniMenu] Failed to start Shift-drag", error);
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

  const preventGenericShiftDrag = (event: MouseEvent<HTMLDivElement>) => {
    if (!isCompanionWindow || event.button !== 0) return;

    // BTUIWindow also listens for Shift+mousedown. Stop that one generic
    // handler so the menu owns one gesture and does not start two native drag
    // trackers from the same press. The real probe waits for movement below.
    if (event.shiftKey) event.stopPropagation();
  };

  const armCompanionDrag = (event: PointerEvent<HTMLDivElement>) => {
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

    // Do not capture or stop the initial pointer event. This is what keeps a
    // normal Mini Menu button click independent from the drag path.
    void (async () => {
      try {
        const currentWindow = getCurrentWebviewWindow();
        const position = await currentWindow.outerPosition();
        const drag = companionDragRef.current;
        if (!drag || drag.pointerId !== pointerId) return;

        drag.startWindowX = position.x;
        drag.startWindowY = position.y;
        drag.ready = true;
      } catch {
        companionDragRef.current = null;
      }
    })();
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

  const moveCompanionDrag = (event: PointerEvent<HTMLDivElement>) => {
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
      if (!drag.nativeDragRequested) {
        drag.nativeDragRequested = true;
        const pointerId = drag.pointerId;
        const shiftWasReported = event.shiftKey;
        const request = requestCompanionShiftDrag();
        void request.then((started) => {
          if (started) return;

          const current = companionDragRef.current;
          if (
            !shiftWasReported ||
            !current ||
            current.pointerId !== pointerId
          ) {
            return;
          }

          // The native probe is authoritative on Windows, but keep the same
          // renderer fallback as Linux when a host cannot answer it.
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

  const clearCompanionDrag = (event: PointerEvent<HTMLDivElement>) => {
    const drag = companionDragRef.current;
    companionDragRef.current = null;
    pendingCompanionPositionRef.current = null;
    if (companionMoveFrameRef.current !== null) {
      window.cancelAnimationFrame(companionMoveFrameRef.current);
      companionMoveFrameRef.current = null;
    }

    if (drag?.dragging) {
      event.preventDefault();
      suppressNextClick();
    }

    try {
      event.currentTarget.releasePointerCapture(event.pointerId);
    } catch {}
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName="bg-transparent"
      type={WindowType.MiniMenu}
      showCornerIcons
    >
      <div
        className="nine-slice-frame relative flex select-none flex-col gap-[8px] text-white ysabeau"
        style={{ width: SIZE.Width, height: SIZE.Height }}
        onMouseDownCapture={preventGenericShiftDrag}
        onPointerDownCapture={armCompanionDrag}
        onPointerMove={moveCompanionDrag}
        onPointerUp={clearCompanionDrag}
        onPointerCancel={clearCompanionDrag}
      >
        <BTHeaderBar
          surface="transparent"
          className={`h-[27px] px-0 pl-1 ${
            isCompanionWindow ? "!border-b-0" : "border-b border-[#4a4540]/70"
          }`}
        >
          <BTHeaderTitle className="text-[14px]">Mini Menu</BTHeaderTitle>
          {/* Settings sits on the right, opposite the title, flush with the
              window edge. It overlaps the window's invisible top-right close
              button (rendered by BTUIWindow at z-10), so it is raised to z-20 to
              stay clickable. */}
          <div className="relative z-20 -mr-[10px] flex h-full items-center">
            <BTIconButton
              type="button"
              selected={showSettings}
              surface={isCompanionWindow ? "ghost" : "flat"}
              onClick={async (event) => {
                if (await consumeClickAfterDragProbe(event)) return;
                setShowSettings((current) => !current);
              }}
              aria-label="Settings"
              title="Mini menu settings"
              aria-expanded={showSettings}
              className="h-[27px] w-[28px] bg-transparent"
            >
              <FaCog className="h-[14px] w-[14px]" aria-hidden="true" />
            </BTIconButton>
          </div>
        </BTHeaderBar>

        <BTPanel
          variant="embedded"
          className="flex min-h-0 flex-1 overflow-hidden p-2"
          aria-label="Blackthorn menu"
        >
          <div
            className={`h-full min-h-0 w-full overflow-y-auto pr-0.5 ${scrollAreaClassName}`}
          >
            {visibleItems.length > 0 ? (
              <div className="grid grid-cols-2 gap-2">
                {visibleItems.map((item, index) => {
                  const isCenteredLastItem =
                    hasOddVisibleItemCount && index === visibleItems.length - 1;

                  return (
                    <BTTooltip key={item.id} tooltip={item.label}>
                      <button
                        type="button"
                        className={`group relative grid h-[35px] w-full min-w-0 place-items-center overflow-hidden border ${
                          isCompanionWindow
                            ? "border-[#252525] hover:border-[#3a3a3a]"
                            : "border-neutral-700/90 hover:border-neutral-500"
                        } bg-black/80 px-2 text-neutral-100 transition-colors before:pointer-events-none before:absolute before:bottom-0 before:left-0 before:top-0 before:w-0 before:bg-[#e2bf81]/70 before:transition-[width] before:content-[''] hover:bg-neutral-900 hover:text-white hover:before:w-[3px] active:translate-y-px ${
                          isCenteredLastItem
                            ? "col-span-2 mx-auto w-[calc(50%_-_4px)]"
                            : ""
                        }`}
                        onClick={async (event) => {
                          if (await consumeClickAfterDragProbe(event)) return;
                          openMenuItem(item, settings.hideWhenOpeningAnother);
                        }}
                      >
                        <span className="relative z-[1] max-w-full truncate text-center text-[16px] leading-none">
                          {item.label}
                        </span>
                      </button>
                    </BTTooltip>
                  );
                })}
              </div>
            ) : (
              <BTEmptyState className="h-full min-h-[74px] text-neutral-400">
                No buttons selected
              </BTEmptyState>
            )}
          </div>
        </BTPanel>

        {showSettings && (
          <div
            className={`absolute inset-x-0 top-[35px] z-20 max-h-[calc(100%_-_35px)] overflow-y-auto border ${
              isCompanionWindow ? "border-[#242424]" : "border-[#4a4540]/80"
            } bg-[#050505] p-3 shadow-[0_12px_24px_rgba(0,0,0,0.72)] ${scrollAreaClassName}`}
            role="dialog"
            aria-label="Mini menu settings"
          >
            <div
              className={`ysabeauBold mb-2 border-b pb-[5px] text-left text-sm leading-none text-btgold ${
                isCompanionWindow ? "border-[#242424]" : "border-neutral-700"
              }`}
            >
              Settings
            </div>
            <div className="grid grid-cols-2 gap-x-4">
              <div>
                <div className="mb-2 text-left text-[11px] uppercase leading-none text-neutral-400">
                  Show
                </div>
                <div className="grid grid-cols-1 gap-y-2">
                  {MINI_MENU_ITEMS.map((item) => (
                    <DAoCCheckbox
                      key={item.id}
                      checked={settings.visibleItemIds.includes(item.id)}
                      onToggled={(checked) =>
                        toggleVisibleItem(item.id, checked)
                      }
                      className="!h-[18px] !w-[18px] flex-none"
                      containerClassName="min-w-0 text-left text-xs leading-4 text-neutral-200 hover:text-white"
                    >
                      <span className="truncate">{item.label}</span>
                    </DAoCCheckbox>
                  ))}
                </div>
              </div>
              <div>
                <div className="mb-2 text-left text-[11px] uppercase leading-none text-neutral-400">
                  Behavior
                </div>
                <div className="grid grid-cols-1 gap-y-2">
                  <DAoCCheckbox
                    checked={settings.hideWhenOpeningAnother}
                    onToggled={toggleHideWhenOpeningAnother}
                    className="!h-[18px] !w-[18px] flex-none"
                    containerClassName="min-w-0 text-left text-xs leading-4 text-neutral-200 hover:text-white"
                  >
                    <span>Hide window when opening another</span>
                  </DAoCCheckbox>
                </div>
              </div>
            </div>
          </div>
        )}
      </div>
    </BTUIWindow>
  );
}

export default MiniMenu;
