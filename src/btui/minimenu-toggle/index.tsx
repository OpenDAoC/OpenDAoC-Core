import "../shared.css";
import { useRef, useState } from "react";
import { invoke } from "../../runtime";
import { getCurrentWebviewWindow } from "../../runtime";
import { LogicalPosition } from "../../runtime/geometry";
import { saveWindowGeometry, StateFlags } from "../windowState";
import { WindowType } from "../../util";
import { isTauri } from "../../http/http";
import { signalRService } from "../../services/signalRService";
import { BTWindowShell, BTTooltip } from "../design-system";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";

const SIZE = {
  Width: 72,
  Height: 72,
};

const B_LOGO_SRC = "/client/btui/b-logo.webp?v=discord-gradient";
const B_LOGO_GLOW_SRC = "/client/btui/b-logo-glow.webp";

const DRAG_THRESHOLD_PX = 4;
const DRAG_CLICK_SUPPRESSION_MS = 700;

interface DragState {
  pointerId: number;
  startScreenX: number;
  startScreenY: number;
  startWindowX: number;
  startWindowY: number;
  scaleFactor: number;
  ready: boolean;
  dragging: boolean;
}

function MiniMenuToggle() {
  const dragStateRef = useRef<DragState | null>(null);
  const suppressNextClickRef = useRef(false);
  const suppressClearTimeoutRef = useRef<number | null>(null);
  const [showContextMenu, setShowContextMenu] = useState(false);

  const openMiniMenu = () => {
    setShowContextMenu(false);
    void openWindow({ WindowName: "MiniMenu" }, undefined, {
      forceShow: true,
    });
  };

  const hideToggle = () => {
    setShowContextMenu(false);

    void (async () => {
      const notifyPlayer = signalRService
        .notifyMiniMenuToggleHidden()
        .catch((error) => {
          console.warn("[MiniMenuToggle] failed to send hide reminder", error);
        });

      try {
        if (isTauri) {
          const currentWindow = getCurrentWebviewWindow();
          await invoke("hide_btui_window", {
            label: currentWindow.label,
          });
        }
      } catch {}

      await notifyPlayer;
    })();
  };

  const clearClickSuppressionSoon = () => {
    if (suppressClearTimeoutRef.current != null) {
      window.clearTimeout(suppressClearTimeoutRef.current);
    }

    suppressClearTimeoutRef.current = window.setTimeout(() => {
      suppressNextClickRef.current = false;
      suppressClearTimeoutRef.current = null;
    }, DRAG_CLICK_SUPPRESSION_MS);
  };

  return (
    <BTWindowShell
      background="none"
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName="w-[72px] h-[72px]"
      contentClassName="relative grid h-full w-full place-items-center p-0"
      shellClassName="h-full w-full overflow-hidden"
      showDefaultCloseButton={false}
      showResizeHandle={false}
      type={WindowType.MiniMenuToggle}
    >
      <BTTooltip tooltip="/btm toggles this button. Click to open the mini menu. Drag to move. Right-click to hide.">
        <button
          type="button"
          className="group relative z-20 grid h-full w-full cursor-grab place-items-center border-0 bg-transparent p-0 focus:outline-none active:cursor-grabbing active:[&>img]:translate-y-px active:[&>img]:scale-[0.97]"
          onPointerDown={(event) => {
            if (!isTauri || event.button !== 0) {
              return;
            }

            const pointerId = event.pointerId;
            dragStateRef.current = {
              pointerId: event.pointerId,
              startScreenX: event.screenX,
              startScreenY: event.screenY,
              startWindowX: 0,
              startWindowY: 0,
              scaleFactor: 1,
              ready: false,
              dragging: false,
            };

            try {
              event.currentTarget.setPointerCapture(event.pointerId);
            } catch {}

            void (async () => {
              try {
                const window = getCurrentWebviewWindow();
                const [position, scaleFactor] = await Promise.all([
                  window.outerPosition(),
                  window.scaleFactor(),
                ]);
                const dragState = dragStateRef.current;
                if (!dragState || dragState.pointerId !== pointerId) {
                  return;
                }

                dragState.startWindowX = position.x / scaleFactor;
                dragState.startWindowY = position.y / scaleFactor;
                dragState.scaleFactor = scaleFactor;
                dragState.ready = true;
              } catch {
                dragStateRef.current = null;
              }
            })();
          }}
          onPointerMove={(event) => {
            const dragState = dragStateRef.current;
            if (!dragState || event.buttons !== 1) {
              return;
            }

            const movedX = event.screenX - dragState.startScreenX;
            const movedY = event.screenY - dragState.startScreenY;
            if (
              !dragState.dragging &&
              Math.hypot(movedX, movedY) < DRAG_THRESHOLD_PX
            ) {
              return;
            }

            if (!dragState.ready) {
              return;
            }

            dragState.dragging = true;
            suppressNextClickRef.current = true;
            event.preventDefault();

            const nextX = Math.round(dragState.startWindowX + movedX);
            const nextY = Math.round(dragState.startWindowY + movedY);
            void getCurrentWebviewWindow().setPosition(
              new LogicalPosition(nextX, nextY),
            );
          }}
          onPointerUp={(event) => {
            const wasDragging = Boolean(dragStateRef.current?.dragging);
            dragStateRef.current = null;

            if (wasDragging) {
              suppressNextClickRef.current = true;
              clearClickSuppressionSoon();
            }

            try {
              event.currentTarget.releasePointerCapture(event.pointerId);
            } catch {}
          }}
          onPointerCancel={() => {
            dragStateRef.current = null;
          }}
          onContextMenu={(event) => {
            event.preventDefault();
            event.stopPropagation();
            dragStateRef.current = null;
            setShowContextMenu(true);
          }}
          onClick={(event) => {
            if (suppressNextClickRef.current || event.shiftKey) {
              event.preventDefault();
              event.stopPropagation();
              suppressNextClickRef.current = false;
              return;
            }

            if (showContextMenu) {
              event.preventDefault();
              event.stopPropagation();
              setShowContextMenu(false);
              return;
            }

            openMiniMenu();
          }}
          aria-label="Open mini menu"
        >
          <img
            className="relative z-[1] h-[64px] w-[58px] object-contain drop-shadow-[0_2px_3px_rgba(0,0,0,0.95)] transition duration-150 group-hover:opacity-0 group-focus-visible:opacity-0"
            src={B_LOGO_SRC}
            alt=""
            draggable={false}
          />
          <img
            className="pointer-events-none absolute inset-0 z-[2] m-auto h-[64px] w-[58px] object-contain opacity-0 drop-shadow-[0_2px_3px_rgba(0,0,0,0.95)] transition duration-150 group-hover:opacity-100 group-focus-visible:opacity-100"
            src={B_LOGO_GLOW_SRC}
            alt=""
            draggable={false}
          />
        </button>
      </BTTooltip>
      {showContextMenu && (
        <div
          className="absolute left-[8px] top-[18px] z-30 w-[56px] overflow-hidden border border-[#514a42] bg-[#090807]/95 shadow-[0_8px_14px_rgba(0,0,0,0.78)]"
          onContextMenu={(event) => {
            event.preventDefault();
            event.stopPropagation();
          }}
          onPointerDown={(event) => {
            event.stopPropagation();
          }}
        >
          <button
            type="button"
            className="block h-[34px] w-full border-0 bg-transparent px-[5px] text-center text-neutral-100 outline-none hover:bg-[#1b1712] focus-visible:bg-[#1b1712]"
            onClick={(event) => {
              event.preventDefault();
              event.stopPropagation();
              hideToggle();
            }}
          >
            <span className="block text-[13px] font-semibold leading-[34px]">
              Hide
            </span>
          </button>
        </div>
      )}
    </BTWindowShell>
  );
}

export default MiniMenuToggle;
