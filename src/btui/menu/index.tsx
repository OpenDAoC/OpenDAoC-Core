import {
  type MouseEvent,
  useCallback,
  useEffect,
  useRef,
  useState,
} from "react";
import { invoke } from "@tauri-apps/api/core";
import { readTextFile } from "@tauri-apps/plugin-fs";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { saveWindowState, StateFlags } from "@tauri-apps/plugin-window-state";
import { useSearchParams } from "react-router-dom";

import "./../shared.css";

import { isTauri } from "../../http/http";
import {
  DEFAULT_KEY_BINDINGS,
  normalizeHotkeyBinding,
  normalizeKeyBindings,
  type HotkeyActionId,
  type KeyBindings,
} from "../../hotkeys/hotkeyActions";
import { launcherConfigBaseDir } from "../../storage";
import { WindowType } from "../../util";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import BTUIWindow from "../components/BTUIWindow";

const SIZE = {
  Width: 430,
  Height: 84,
};

type MenuItem = {
  label: string;
  icon: string;
  windowName: string;
  hotkeyAction?: HotkeyActionId;
};

const MENU_ITEMS: MenuItem[] = [
  {
    label: "Inventory",
    icon: "/btui-menu/bags.png",
    windowName: "Inventory",
    hotkeyAction: "inventory",
  },
  {
    label: "Craft",
    icon: "/btui-menu/craft.png",
    windowName: "Craft",
    hotkeyAction: "craft",
  },
  {
    label: "Group",
    icon: "/btui-menu/group.png",
    windowName: "Group",
    hotkeyAction: "group",
  },
  {
    label: "Map",
    icon: "/btui-menu/map.png",
    windowName: "Map",
    hotkeyAction: "map",
  },
  {
    label: "Settings",
    icon: "/btui-menu/settings.png",
    windowName: "InGameSettings",
  },
  {
    label: "Wiki",
    icon: "/btui-menu/wiki.png",
    windowName: "Items",
    hotkeyAction: "itemDatabase",
  },
];

async function readKeyBindings(): Promise<KeyBindings> {
  if (!isTauri) return DEFAULT_KEY_BINDINGS;

  try {
    const contents = await readTextFile("config.json", {
      baseDir: launcherConfigBaseDir(),
    });
    const config = JSON.parse(contents) as { keyBindings?: KeyBindings };
    return normalizeKeyBindings(config.keyBindings);
  } catch (error) {
    console.warn("[BTUIMenu] Failed to read keybindings", error);
    return DEFAULT_KEY_BINDINGS;
  }
}

function BTUIMenu() {
  const [searchParams] = useSearchParams();
  const [keyBindings, setKeyBindings] =
    useState<KeyBindings>(DEFAULT_KEY_BINDINGS);
  const useBTIconVariant = searchParams.get("variant")?.toLowerCase() === "bt";
  const windowType = useBTIconVariant ? WindowType.BTMenu : WindowType.Menu;
  // Armed once the user starts a Shift-drag so that the debounced onMoved
  // handler only persists user-initiated moves, never the initial placement
  // the Rust side gives the window on open.
  const hasUserDraggedRef = useRef(false);
  const persistPositionTimerRef = useRef<number | null>(null);

  const refreshKeyBindings = useCallback(() => {
    void readKeyBindings().then(setKeyBindings);
  }, []);

  const startShiftDrag = async (event: MouseEvent<HTMLDivElement>) => {
    if (!isTauri || event.button !== 0) return;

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

  const hideMenu = (event: MouseEvent<HTMLDivElement>) => {
    event.preventDefault();
    event.stopPropagation();

    if (!isTauri) return;

    void invoke("hide_btui_window", {
      label: getCurrentWebviewWindow().label,
    }).catch((error) => {
      console.warn("[BTUIMenu] Failed to hide menu", error);
    });
  };

  useEffect(() => {
    refreshKeyBindings();
    window.addEventListener("focus", refreshKeyBindings);
    window.addEventListener("force_show", refreshKeyBindings);

    return () => {
      window.removeEventListener("focus", refreshKeyBindings);
      window.removeEventListener("force_show", refreshKeyBindings);
    };
  }, [refreshKeyBindings]);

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
        void saveWindowState(StateFlags.POSITION);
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
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      showDefaultCloseButton={false}
      showDragHandle={false}
      showResizeHandle={false}
      type={windowType}
    >
      <div
        className="relative h-full w-full select-none overflow-hidden text-white"
        aria-label="Blackthorn menu"
        onMouseDownCapture={startShiftDrag}
        onContextMenuCapture={hideMenu}
      >
        <div className="relative flex h-full items-start justify-center gap-[9px] px-[10px] pt-[9px]">
          {MENU_ITEMS.map((item) => {
            const binding = item.hotkeyAction
              ? normalizeHotkeyBinding(keyBindings[item.hotkeyAction] ?? "")
              : "";

            return (
              <button
                key={item.windowName}
                type="button"
                title={item.label}
                aria-label={`${item.label}${binding ? ` (${binding})` : ""}`}
                onClick={() => void openWindow({ WindowName: item.windowName })}
                className="group flex w-[56px] flex-col items-center focus:outline-none"
              >
                <span className="grid h-[50px] w-[50px] place-items-center rounded-full border border-white/10 bg-black/35 shadow-[inset_0_1px_2px_rgba(255,255,255,0.12),0_3px_8px_rgba(0,0,0,0.45)] transition-[filter,transform,background-color,border-color] group-hover:-translate-y-px group-hover:border-[#c9b65f]/65 group-hover:bg-black/55 group-hover:brightness-125 group-focus-visible:border-[#e4d783] group-active:translate-y-0">
                  <img
                    src={
                      useBTIconVariant
                        ? item.icon
                            .replace("/btui-menu/", "/btui-menu/bt/")
                            .replace(/\.png$/, ".webp")
                        : item.icon
                    }
                    alt=""
                    draggable={false}
                    className="h-[34px] w-[34px] object-contain drop-shadow-[0_2px_2px_rgba(0,0,0,0.8)]"
                  />
                </span>
                <span
                  className={`mt-[4px] inline-flex min-h-[16px] max-w-[54px] items-center justify-center truncate rounded-[3px] border px-[5px] text-[9px] font-semibold uppercase leading-none shadow-[inset_0_1px_0_rgba(255,255,255,0.22),0_2px_3px_rgba(0,0,0,0.55)] ${
                    binding
                      ? "border-[#8a8178] bg-[#292725] text-[#eee9df]"
                      : "border-neutral-700/80 bg-black/55 text-neutral-500"
                  }`}
                >
                  {binding || "—"}
                </span>
              </button>
            );
          })}
        </div>
      </div>
    </BTUIWindow>
  );
}

export default BTUIMenu;
