import {
  useEffect,
  useState,
  useRef,
  type PointerEvent as ReactPointerEvent,
} from "react";
import { invoke } from "@tauri-apps/api/core";
import { LogicalPosition } from "@tauri-apps/api/dpi";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";

const DRAG_THRESHOLD_PX = 2;

export default function FloatingUiPositionEditor() {
  const [saving, setSaving] = useState(false);
  const positionRef = useRef({ x: 0, y: 0 });
  const dragStateRef = useRef<{
    pointerId: number;
    startScreenX: number;
    startScreenY: number;
    startWindowX: number;
    startWindowY: number;
    ready: boolean;
    dragging: boolean;
  } | null>(null);

  useEffect(() => {
    const window = getCurrentWebviewWindow();

    const syncPosition = async () => {
      const [position, scaleFactor] = await Promise.all([
        window.outerPosition(),
        window.scaleFactor(),
      ]);
      positionRef.current = {
        x: position.x / scaleFactor,
        y: position.y / scaleFactor,
      };
    };

    void (async () => {
      try {
        await syncPosition();
      } catch (error) {
        console.error(
          "[FloatingUiPositionEditor] Failed to read initial position",
          error,
        );
      }
    })();

    let unlistenPromise: Promise<(() => void) | undefined> | undefined;
    try {
      unlistenPromise = window.onMoved(() => {
        void syncPosition().catch((error) => {
          console.error(
            "[FloatingUiPositionEditor] Failed to sync moved position",
            error,
          );
        });
      });
    } catch (error) {
      console.error(
        "[FloatingUiPositionEditor] Failed to subscribe to move events",
        error,
      );
    }

    return () => {
      void unlistenPromise?.then((unlisten) => unlisten?.());
    };
  }, []);

  const beginDrag = (event: ReactPointerEvent<HTMLElement>) => {
    if (event.button !== 0 || (event.target as HTMLElement).closest("button")) {
      return;
    }

    const pointerId = event.pointerId;
    dragStateRef.current = {
      pointerId,
      startScreenX: event.screenX,
      startScreenY: event.screenY,
      startWindowX: 0,
      startWindowY: 0,
      ready: false,
      dragging: false,
    };

    try {
      event.currentTarget.setPointerCapture(pointerId);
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
        dragState.ready = true;
      } catch (error) {
        console.error(
          "[FloatingUiPositionEditor] Failed to prepare drag state",
          error,
        );
        dragStateRef.current = null;
      }
    })();
  };

  const save = async () => {
    if (saving) return;
    setSaving(true);
    try {
      const { x, y } = positionRef.current;
      await invoke("save_floating_ui_position", { x, y });
    } catch (error) {
      console.error(
        "[FloatingUiPositionEditor] Failed to save position",
        error,
      );
      setSaving(false);
    }
  };

  return (
    <main className="relative h-screen w-screen select-none overflow-hidden bg-slate-950 text-slate-100">
      <div
        className="absolute inset-0 flex h-[256px] w-[520px] cursor-move items-center justify-center border border-blue-300/70 bg-blue-950/90 shadow-[inset_0_0_0_1px_rgba(96,165,250,0.18),0_0_24px_rgba(30,64,175,0.28)]"
        onPointerDown={(event) => {
          beginDrag(event);
        }}
        onPointerMove={(event) => {
          const dragState = dragStateRef.current;
          if (
            !dragState ||
            dragState.pointerId !== event.pointerId ||
            event.buttons !== 1
          ) {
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
          event.preventDefault();
          const nextX = Math.round(dragState.startWindowX + movedX);
          const nextY = Math.round(dragState.startWindowY + movedY);
          positionRef.current = { x: nextX, y: nextY };
          void getCurrentWebviewWindow()
            .setPosition(new LogicalPosition(nextX, nextY))
            .catch((error) => {
              console.error(
                "[FloatingUiPositionEditor] Failed to update drag position",
                error,
              );
            });
        }}
        onPointerUp={(event) => {
          dragStateRef.current = null;
          try {
            event.currentTarget.releasePointerCapture(event.pointerId);
          } catch {}
        }}
        onPointerCancel={(event) => {
          dragStateRef.current = null;
          try {
            event.currentTarget.releasePointerCapture(event.pointerId);
          } catch {}
        }}
        onLostPointerCapture={() => {
          dragStateRef.current = null;
        }}
      >
        <div className="pointer-events-none absolute inset-3 border border-dashed border-blue-200/20" />
        <div className="relative space-y-0.5 text-center font-semibold leading-none">
          <div className="text-[34px] text-orange-300">123</div>
          <div className="text-[28px] text-emerald-300">+245</div>
          <div className="pt-1 text-[24px] tracking-[0.08em] text-slate-100">
            IMMUNE
          </div>
        </div>
        <button
          type="button"
          disabled={saving}
          onPointerDown={(event) => event.stopPropagation()}
          onClick={(event) => {
            event.stopPropagation();
            void save();
          }}
          className="absolute right-3 top-3 border border-blue-200/40 bg-blue-950/80 px-3 py-1.5 text-[10px] font-bold uppercase tracking-[0.2em] text-blue-50 transition-colors hover:border-blue-100/70 hover:bg-blue-900 hover:text-white disabled:cursor-wait disabled:opacity-50"
        >
          {saving ? "Saving" : "Save"}
        </button>
      </div>
    </main>
  );
}
