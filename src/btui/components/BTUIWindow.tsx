import { getCurrentWebviewWindow } from "../../runtime";
import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import { useClientStore } from "../../store/clientStore";
import { useListen } from "../../hooks/useListen";
import { isCefInGame, isInExecutable, isTauri } from "../../http/http";
import { invoke, listen } from "../../runtime";
import { MessageType } from "../../websockets/MessageType";
import { info, warn } from "../../runtime/log";
import { saveWindowGeometry, StateFlags } from "../windowState";

import * as fs from "../../runtime/fs";
import { WindowType } from "../../util";
import DAoCButton from "./DAoCButton";
import { LogicalSize } from "../../runtime/geometry";
import { Config } from "../../models/config";
import { useNavigate } from "react-router-dom";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { useBTUIInputFocus } from "../hooks/useBTUIInputFocus";
import { useWindowSettings } from "../hooks/useWindowSettings";
import { CONFIG } from "../../config";
import { supportsWindowsOverlayFocus } from "../../platform";
import { launcherDataBaseDir } from "../../storage";
import {
  hideCurrentBTUIWindow,
  setCurrentBTUIWindowAnchor,
  WINDOW_ANCHOR_LABELS,
  WINDOW_CORNER_ANCHORS,
} from "../runtime/windowControl";
import type { WindowAnchor } from "../../models/config";

// Size of the move / close / resize corner hit areas
const CORNER_HIT_AREA_SIZE = 25;

// Minimum and maximum scale factors for resizing
const MIN_SCALE = 0.5;
const MAX_SCALE = 1.5;
const MIN_OPACITY = 0.1;
const MAX_OPACITY = 1;
const WINDOW_SCALE_STORAGE_PREFIX = "btuiWindowScale";
const WINDOW_RESIZE_DELTA_STORAGE_PREFIX = "btuiWindowResizeDelta";
const DEFAULT_WEB_WINDOW_SCALE = 1.2;
const WEB_WINDOW_HORIZONTAL_MARGIN = 48;
const WEB_WINDOW_VERTICAL_MARGIN = 136;
const USE_NATIVE_WEBVIEW_CONTEXT_MENU = false;
//import.meta.env.DEV || CONFIG.ENVIRONMENT === "local";

const clampWindowScale = (scale: number) =>
  Math.max(MIN_SCALE, Math.min(MAX_SCALE, scale));

const getMaxWebWindowScale = (
  width?: number,
  height?: number,
  sizedByLayout = false,
) => {
  if (isTauri || !width || !height) {
    return MAX_SCALE;
  }

  // The in-game bridge resizes the CEF viewport itself. Scale the fixed BTUI
  // layout to that exact viewport, otherwise dense windows such as BTMap keep
  // rendering at their base size and are simply clipped by the smaller native
  // surface.
  if (isCefInGame) {
    // Unless the surface is the layout's own shape, in which case there is
    // nothing to fit into and the viewport read here is the size the window is
    // on its way out of: a menu turned from a row into a column would measure
    // its new height against the old row's viewport, shrink to the minimum
    // scale to "fit", and stay there.
    if (sizedByLayout) return 1;

    return clampWindowScale(
      Math.min(window.innerWidth / width, window.innerHeight / height),
    );
  }

  const availableWidth = Math.max(
    width * MIN_SCALE,
    window.innerWidth - WEB_WINDOW_HORIZONTAL_MARGIN,
  );
  const availableHeight = Math.max(
    height * MIN_SCALE,
    window.innerHeight - WEB_WINDOW_VERTICAL_MARGIN,
  );

  return clampWindowScale(
    Math.min(MAX_SCALE, availableWidth / width, availableHeight / height),
  );
};

const getWindowScaleStorageKey = (type: WindowType) =>
  `${WINDOW_SCALE_STORAGE_PREFIX}:${WindowType[type]}`;

const getWindowResizeDeltaStorageKey = (type: WindowType) =>
  `${WINDOW_RESIZE_DELTA_STORAGE_PREFIX}:${WindowType[type]}`;

const clampWindowOpacity = (opacity: number) =>
  Math.max(MIN_OPACITY, Math.min(MAX_OPACITY, opacity));

/** Opacity and the anchored corner are saved per window in config.json, so they
 *  read back the same in the launcher and in game — an in-game surface's own
 *  storage is thrown away with its session. */
const EMPTY_WINDOW_OPACITY: Record<string, number> = {};

const EMPTY_WINDOW_ANCHORS: Record<string, WindowAnchor> = {};

const getWindowSettingsKey = (type: WindowType) => WindowType[type];

const readWindowScaleFromQuery = () => {
  try {
    const rawQueryValue = new URLSearchParams(window.location.search).get(
      "windowScale",
    );
    if (rawQueryValue == null) {
      return null;
    }

    const queryValue = Number(rawQueryValue);
    if (!Number.isFinite(queryValue)) {
      return null;
    }

    return clampWindowScale(queryValue);
  } catch (_error) {
    return null;
  }
};

const readStoredWindowScale = (type: WindowType) => {
  if (!isTauri) {
    return null;
  }

  try {
    const storedValue = localStorage.getItem(getWindowScaleStorageKey(type));
    if (!storedValue) {
      return null;
    }

    const parsedValue = Number(storedValue);
    if (!Number.isFinite(parsedValue)) {
      return null;
    }

    return clampWindowScale(parsedValue);
  } catch (_error) {
    return null;
  }
};

const readWindowResizeDeltaFromQuery = () => {
  try {
    const rawQueryValue = new URLSearchParams(window.location.search).get(
      "windowResizeDelta",
    );
    if (rawQueryValue == null) {
      return null;
    }

    const queryValue = Number(rawQueryValue);
    if (!Number.isFinite(queryValue)) {
      return null;
    }

    return queryValue;
  } catch (_error) {
    return null;
  }
};

const readStoredWindowResizeDelta = (type: WindowType) => {
  if (isCefInGame) {
    return null;
  }

  try {
    const storedValue = localStorage.getItem(
      getWindowResizeDeltaStorageKey(type),
    );
    if (!storedValue) {
      return null;
    }

    const parsedValue = Number(storedValue);
    if (!Number.isFinite(parsedValue)) {
      return null;
    }

    return parsedValue;
  } catch (_error) {
    return null;
  }
};

const resolveInitialWindowScale = (
  type: WindowType,
  width?: number,
  height?: number,
  sizedByLayout = false,
) => {
  const initialScale =
    readWindowScaleFromQuery() ??
    readStoredWindowScale(type) ??
    (isTauri || isCefInGame ? 1 : DEFAULT_WEB_WINDOW_SCALE);

  return Math.min(
    initialScale,
    getMaxWebWindowScale(width, height, sizedByLayout),
  );
};

interface BTUIWindowUniformDeltaResizeConfig {
  mode: "uniform-delta";
  defaultDelta?: number;
  minDelta: number;
  maxDelta?: number;
}

type BTUIWindowResizeConfig =
  | { mode?: "scale" }
  | BTUIWindowUniformDeltaResizeConfig;

interface BTUIWindowLayoutContextValue {
  baseHeight?: number;
  baseWidth?: number;
  logicalHeight?: number;
  logicalWidth?: number;
  resizeMode: "scale" | "uniform-delta";
  setUniformResizeDelta: (delta: number) => void | Promise<void>;
  uniformResizeDelta: number;
  windowScale: number;
}

const BTUIWindowLayoutContext = createContext<BTUIWindowLayoutContextValue>({
  resizeMode: "scale",
  setUniformResizeDelta: () => {},
  uniformResizeDelta: 0,
  windowScale: 1,
});

export const useBTUIWindowLayout = () => useContext(BTUIWindowLayoutContext);

const getMaxUniformResizeDelta = (width?: number, height?: number) => {
  // Tauri and CEF own dedicated native surfaces which grow with the layout.
  // Their current web viewport is the window itself, not the available game
  // viewport, so using it as a clamp would immediately force the map down to
  // its minimum size.
  if (isTauri || isCefInGame || !width || !height) {
    return Number.POSITIVE_INFINITY;
  }

  return Math.min(
    window.innerWidth - WEB_WINDOW_HORIZONTAL_MARGIN - width,
    window.innerHeight - WEB_WINDOW_VERTICAL_MARGIN - height,
  );
};

const clampUniformResizeDelta = (
  delta: number,
  config: BTUIWindowUniformDeltaResizeConfig,
  width?: number,
  height?: number,
) => {
  const maxByViewport = getMaxUniformResizeDelta(width, height);
  const maxDelta =
    config.maxDelta == null
      ? maxByViewport
      : Math.min(config.maxDelta, maxByViewport);

  return Math.max(config.minDelta, Math.min(maxDelta, delta));
};

const resolveInitialWindowResizeDelta = (
  type: WindowType,
  config: BTUIWindowUniformDeltaResizeConfig,
  width?: number,
  height?: number,
) =>
  clampUniformResizeDelta(
    readWindowResizeDeltaFromQuery() ??
      readStoredWindowResizeDelta(type) ??
      config.defaultDelta ??
      0,
    config,
    width,
    height,
  );

const persistWindowScale = (type: WindowType, scale: number) => {
  if (!isTauri) {
    return;
  }

  try {
    localStorage.setItem(
      getWindowScaleStorageKey(type),
      String(clampWindowScale(scale)),
    );
  } catch (_error) {}
};

const persistWindowResizeDelta = (type: WindowType, delta: number) => {
  try {
    localStorage.setItem(getWindowResizeDeltaStorageKey(type), String(delta));
  } catch (_error) {}
};

interface Props {
  parentSizes?: number;
  authStatus?: AuthStatus;
  containerClassName: string;
  type: WindowType;
  children: any;
  style?: any;
  onWebsocketMessage?: (message: any) => void;
  onBeforeClose?: () => void | Promise<void>;
  width?: number;
  height?: number;
  resizeConfig?: BTUIWindowResizeConfig;
  /** The native surface is sized from `width`/`height` alone — the window has
   *  no dimensions of its own to preserve or fit into. */
  sizedByLayout?: boolean;
  stickyInputFocus?: boolean;
  alwaysShowContent?: boolean;
  showDragHandle?: boolean;
  showDefaultCloseButton?: boolean;
  showResizeHandle?: boolean;
  showCornerIcons?: boolean;
}

interface ActiveWindowState {
  payload: {
    btui: boolean;
    daoc: boolean;
  };
}

export default function BTUIWindow({
  parentSizes,
  authStatus,
  width,
  height,
  resizeConfig,
  sizedByLayout = false,
  style,
  containerClassName,
  type,
  children,
  onBeforeClose,
  stickyInputFocus = true,
  alwaysShowContent = false,
  showDragHandle = true,
  showDefaultCloseButton = true,
  showResizeHandle = true,
  showCornerIcons = false,
}: Props) {
  //const isBTWindowActive = useClientStore((state) => state.isWindowActive);    const [isBTUIWindowActive, setIsBTUIWindowActive] = useState<boolean>(false);
  const [isBTUIWindowActive, setIsBTUIWindowActive] = useState<boolean>(false);
  const [isGameWindowActive, setIsGameWindowActive] = useState<boolean>(true);
  const [config] = useState<Config>();
  const [isClosed, setIsClosed] = useState<boolean>(false);
  const [isIngame, setIsIngame] = useState<boolean>(true);
  // const [number, setNumber] = useState<number>(0);
  const navigate = useNavigate();
  const windowsOverlayFocus = supportsWindowsOverlayFocus();

  const [showSettings, setShowSettings] = useState<boolean>(false);
  const resizeMode = resizeConfig?.mode ?? "scale";
  const isUniformDeltaResize = resizeMode === "uniform-delta";
  const uniformResizeDefaultDeltaProp =
    resizeConfig?.mode === "uniform-delta"
      ? (resizeConfig.defaultDelta ?? 0)
      : 0;
  const uniformResizeMinDelta =
    resizeConfig?.mode === "uniform-delta" ? resizeConfig.minDelta : 0;
  const uniformResizeMaxDelta =
    resizeConfig?.mode === "uniform-delta" ? resizeConfig.maxDelta : undefined;
  const uniformDeltaResizeConfig =
    useMemo<BTUIWindowUniformDeltaResizeConfig | null>(() => {
      if (!isUniformDeltaResize) {
        return null;
      }

      return {
        mode: "uniform-delta",
        defaultDelta: uniformResizeDefaultDeltaProp,
        minDelta: uniformResizeMinDelta,
        maxDelta: uniformResizeMaxDelta,
      };
    }, [
      isUniformDeltaResize,
      uniformResizeDefaultDeltaProp,
      uniformResizeMinDelta,
      uniformResizeMaxDelta,
    ]);

  // Resize state for drag-to-resize functionality
  const [isResizing, setIsResizing] = useState(false);
  const resizeStartRef = useRef<{
    delta: number;
    scale: number;
    x: number;
    y: number;
  } | null>(null);
  const lastWindowScale = useRef<number>(1);
  const webMaxWindowScale = getMaxWebWindowScale(width, height, sizedByLayout);
  const defaultUniformResizeDelta =
    uniformDeltaResizeConfig == null
      ? 0
      : clampUniformResizeDelta(
          uniformDeltaResizeConfig.defaultDelta ?? 0,
          uniformDeltaResizeConfig,
          width,
          height,
        );
  const [windowScale, setWindowScale] = useState<number>(() =>
    resolveInitialWindowScale(type, width, height, sizedByLayout),
  );
  const [windowResizeDelta, setWindowResizeDelta] = useState<number>(() =>
    uniformDeltaResizeConfig == null
      ? 0
      : resolveInitialWindowResizeDelta(
          type,
          uniformDeltaResizeConfig,
          width,
          height,
        ),
  );
  const [savedWindowOpacity, updateWindowOpacity] = useWindowSettings(
    "windowOpacity",
    EMPTY_WINDOW_OPACITY,
  );
  const windowOpacity = clampWindowOpacity(
    savedWindowOpacity[getWindowSettingsKey(type)] ?? 1,
  );
  const [savedWindowAnchors, updateWindowAnchors] = useWindowSettings(
    "windowAnchors",
    EMPTY_WINDOW_ANCHORS,
  );
  const windowAnchor: WindowAnchor =
    savedWindowAnchors[getWindowSettingsKey(type)] ?? "none";
  const containerRef = useRef<HTMLDivElement>(null);
  const hasSentInitialCefSizeRef = useRef(false);
  const windowScaleRef = useRef(windowScale);
  const windowResizeDeltaRef = useRef(windowResizeDelta);
  // RAF throttle refs for smooth resize
  const rafRef = useRef<number | null>(null);
  const pendingResizeValueRef = useRef<number | null>(null);
  const logicalWidth =
    isUniformDeltaResize && width != null ? width + windowResizeDelta : width;
  const logicalHeight =
    isUniformDeltaResize && height != null
      ? height + windowResizeDelta
      : height;
  // The drag/close hit areas live inside the scaled <main>, but the resize
  // handle sits on the unscaled outer container, so it has to apply the scale
  // itself to stay the same on-screen size as them.
  const resizeHandleSize =
    CORNER_HIT_AREA_SIZE * (isUniformDeltaResize ? 1 : windowScale);

  // Declared ahead of the resize effect so the corner is already published when
  // a window that mounts with a saved anchor sends its first size: the bridge
  // measures the gap it is to keep against the position the window loaded at.
  useEffect(() => {
    setCurrentBTUIWindowAnchor(windowAnchor);
  }, [windowAnchor]);

  useEffect(() => {
    if (!isCefInGame || logicalWidth == null || logicalHeight == null) return;
    // Scale-mode CEF surfaces already own their persisted native dimensions.
    // Do not reset them to the React layout's base size when the route mounts.
    // Subsequent base-size changes (for example toggling Map's quest panel)
    // still need to update the native surface.
    // A layout-sized surface has none: its size is the layout's, so it is sent
    // on the first render too, and a layout changed while the game was closed
    // is not left in a surface cut to the old one.
    if (
      !isUniformDeltaResize &&
      !sizedByLayout &&
      !hasSentInitialCefSizeRef.current
    ) {
      hasSentInitialCefSizeRef.current = true;
      return;
    }
    const setWindowSize = window.btuiHost?.setWindowSize;
    if (typeof setWindowSize !== "function") return;
    setWindowSize(
      Math.max(1, Math.floor(logicalWidth)),
      Math.max(1, Math.floor(logicalHeight)),
    );
  }, [isUniformDeltaResize, logicalHeight, logicalWidth, sizedByLayout]);

  useEffect(() => {
    if (isUniformDeltaResize) {
      return;
    }

    const nextScale = resolveInitialWindowScale(
      type,
      width,
      height,
      sizedByLayout,
    );
    setWindowScale(nextScale);
    windowScaleRef.current = nextScale;
    lastWindowScale.current = nextScale;
    persistWindowScale(type, nextScale);
  }, [height, isUniformDeltaResize, sizedByLayout, type, width]);

  useEffect(() => {
    if (!uniformDeltaResizeConfig) {
      return;
    }

    setWindowResizeDelta((currentDelta) => {
      const nextDelta = clampUniformResizeDelta(
        currentDelta,
        uniformDeltaResizeConfig,
        width,
        height,
      );
      windowResizeDeltaRef.current = nextDelta;
      persistWindowResizeDelta(type, nextDelta);
      return nextDelta;
    });
  }, [height, type, uniformDeltaResizeConfig, width]);

  useEffect(() => {
    if (isTauri) {
      return;
    }

    const syncSizeToViewport = () => {
      if (uniformDeltaResizeConfig) {
        setWindowResizeDelta((currentDelta) => {
          const nextDelta = clampUniformResizeDelta(
            currentDelta,
            uniformDeltaResizeConfig,
            width,
            height,
          );
          windowResizeDeltaRef.current = nextDelta;
          return nextDelta;
        });
        return;
      }

      const nextMaxScale = getMaxWebWindowScale(width, height, sizedByLayout);
      setWindowScale((currentScale) => {
        const nextScale = isCefInGame
          ? nextMaxScale
          : Math.min(currentScale, nextMaxScale);
        windowScaleRef.current = nextScale;
        lastWindowScale.current = nextScale;
        return nextScale;
      });
    };

    window.addEventListener("resize", syncSizeToViewport);
    syncSizeToViewport();

    return () => {
      window.removeEventListener("resize", syncSizeToViewport);
    };
  }, [height, sizedByLayout, uniformDeltaResizeConfig, width]);

  useEffect(() => {
    if (isTauri && authStatus === AuthStatus.InValid) {
      const redirectTarget = `${window.location.pathname}${window.location.search}`;
      navigate(`/?redirect=${encodeURIComponent(redirectTarget)}`);
    }
  }, [authStatus, navigate]);

  useEffect(() => {
    /*
        getCurrentWebviewWindow().onMoved(({ payload: position }) => {
            console.log('Window moved', position);
        });*/
    if (isInExecutable()) {
      /*
            try {
                fs.readTextFile(`data/window_${WindowType[type]}`, { baseDir: BaseDirectory.Resource }).then((data) => {
                    const pos = JSON.parse(data);
                    console.log(`[BTUIWindow] Read file :)`, pos);
                    getCurrentWebviewWindow().setPosition(new LogicalPosition(pos.x, pos.y));
                }).catch((e) => {
                    console.error(e);
                });
            }
            catch (e) {

            }*/

      try {
        getCurrentWebviewWindow().onCloseRequested(async (_event: any) => {
          _event.preventDefault();
          await onBeforeClose?.();
          const pos = await getCurrentWebviewWindow().outerPosition();
          const scaleFactor = await (
            await getCurrentWebviewWindow()
          ).scaleFactor();
          pos.x = pos.x / scaleFactor;
          pos.y = pos.y / scaleFactor;
          const windowSettings = {
            ...pos,
            windowResizeDelta: windowResizeDeltaRef.current,
            windowScale: windowScaleRef.current,
          };
          try {
            await fs.writeTextFile(
              `data/window_${WindowType[type]}`,
              JSON.stringify(windowSettings),
              { baseDir: launcherDataBaseDir() },
            );
          } catch (ex) {}
        });
      } catch (e) {}
    }
  }, []);

  /*
  useEffect(() => {
    let unlisten: any = null;
    if (isInExecutable()) {
      const subscribeEvent = async () => {
        unlisten = listen("websocketmessage", async (message: any) => {
          if (message.payload.Type == MessageType.ClientState) {
            //close the window when client state changes
            // Lets not do this lol
            getCurrentWebviewWindow().destroy();
            //window.location.reload();
          }
          if (onWebsocketMessage) {
            onWebsocketMessage(message);
          }
          const nn = [...messages, message];
          if (nn.length > 50) {
            nn.shift();
          }
          setMessages(nn);
        });
      };
      subscribeEvent();
    }
    return () => {
      if (unlisten) {
        unlisten.then((f: any) => f());
      }
    };
  }, []);*/

  const handleClientStateUpdate = (wspayload: any) => {
    //console.log("handleClientStateUpdate", wspayload);
    const { payload } = wspayload.payload;
    //console.log("handleClientStateUpdate payload is", payload);
    setIsIngame(payload === 4);
  };

  const handleIsGameActive = (state: ActiveWindowState) => {
    setIsGameWindowActive(state.payload.daoc);
    setIsBTUIWindowActive(state.payload.btui);
  };

  useListen("clientstateupdate", handleClientStateUpdate);

  useListen("activeWindow", handleIsGameActive);

  useEffect(() => {
    if (!isTauri) {
      return;
    }

    let cancelled = false;

    const syncActiveWindowState = async () => {
      try {
        const [daocActive, btuiActive] = await Promise.all([
          invoke<boolean>("get_daoc_active"),
          invoke<boolean>("get_btui_active"),
        ]);
        if (cancelled) {
          return;
        }

        setIsGameWindowActive(daocActive);
        setIsBTUIWindowActive(btuiActive);
      } catch (_error) {}
    };

    void syncActiveWindowState();
    const intervalId = window.setInterval(() => {
      void syncActiveWindowState();
    }, 250);

    return () => {
      cancelled = true;
      window.clearInterval(intervalId);
    };
  }, []);

  useEffect(() => {
    if (isTauri) {
      const unlisten = listen(
        "update-scale",
        async (event: { payload?: { scale?: number } }) => {
          if (event.payload && typeof event.payload.scale === "number") {
            const nextScale = clampWindowScale(event.payload.scale);
            // Resize the OS window BEFORE updating React scale state so that
            // the CSS transform and the OS window frame change atomically.
            // Without this, the CSS transform fires first (next render) while
            // setSize is still an async IPC call, producing a frame where the
            // content is larger/smaller than the window frame.
            if (isInExecutable() && width && height) {
              await getCurrentWebviewWindow().setSize(
                new LogicalSize(
                  Math.floor(width * nextScale),
                  Math.floor(height * nextScale),
                ),
              );
            }
            changeScale(event.payload.scale);
          }
        },
      );
      return () => {
        unlisten.then((f) => f());
      };
    }
  }, []);

  useListen("force_show", (payload: any) => {
    console.debug("[BTUIWindow] FORCE SHOW", payload);
    console.debug("[BTUIWindow] document.title", document.title);
    console.debug("[BTUIWindow] path", window.location.pathname);

    if (payload.payload.url === window.location.pathname) {
      // Only update React state here. Rust already called unminimize() to
      // show the window and will call set_foreground(game) after — the
      // WinEvent hook also returns focus to the game the moment it sees the
      // BTUI window activated without input-mode being set.
      // Do NOT call show()/setAlwaysOnTop()/set_game_focused here: those
      // Win32 calls from the frontend happen AFTER Rust has already given
      // keyboard focus back to the game, which would re-steal it.
      setIsClosed(false);
      setIsBTUIWindowActive(true);
      // Reset isIngame to true: if the game is requesting this window to be
      // shown, we are obviously in-game. This fixes the case where the launcher
      // was left open for a long time (receiving non-4 clientstateupdate events
      // that set isIngame=false) and then the game started — without this reset
      // the window content would remain hidden even though the OS window is
      // visible, because the visibility condition requires isIngame to be true.
      setIsIngame(true);
    }
  });

  const [initialised, setInitialised] = useState(false);
  // Guard so we only call apply_btui_noactivate once per window lifetime.
  // WS_EX_NOACTIVATE is applied after the first successful show() so that
  // WebView2's compositor has already initialised before we suppress future
  // OS activations.  Subsequent show/hide cycles keep the style as-is.
  const noactivateAppliedRef = useRef(false);

  useEffect(() => {}, [config]);

  useEffect(() => {
    async function dstuff() {
      try {
        const effectDetails = {
          type: WindowType[type],
          width,
          height,
          windowScale,
          initialised,
          isExecutable: isInExecutable(),
          windowsOverlayFocus,
        };
        console.info("[BTUIWindow] sizing/show effect start", effectDetails);
        if (isTauri) {
          void info(
            `[BTUIWindow] sizing/show effect start ${JSON.stringify(effectDetails)}`,
          );
        }
        const container = document.getElementById("mainBTUI");
        if (!container) {
          console.error(`autosize: Container not loaded yet?`);
          return;
        }
        let textScale = window.devicePixelRatio / lastWindowScale.current;
        const scaleFactor = await (
          await getCurrentWebviewWindow()
        ).scaleFactor();

        textScale = textScale / scaleFactor;
        //  textScale = windowScale / textScale;

        /*
                    Round 1:
                        Scale 1
                        devicePixelRatio: 1.1
                    Round 2:
                        Scale 0.5   



                    get the real via:
                        textScale = textScale 
                */

        const newScale = isUniformDeltaResize ? 1 : windowScale; // 0.5;

        // width = 500 base

        //last scale was 0.5, so now we're at 250, but the new scale is 200
        //so we need width = 1000

        //windowWidth / lastScale = (250 / 0.5) = 500

        /*
                var offsetWidth = 0 + (width * textScale);
                var offsetHeight = 0 + container.clientHeight * textScale;
                offsetWidth *= newScale;
                offsetHeight *= newScale;
                console.log(`[BTUIWindow] ${windowScale} (was ${lastWindowScale.current}) autoresize: eChanging window size to " + offsetWidth + " (" + width + ")`, {
                    clientWidth: container.clientWidth,
                    realOffsetWidth: container.offsetWidth,
                    offsetWidth,
                    offsetHeight, textScale,
                    screen: window.screen,
                    windowScale,
                    devicePixelRatio: window.devicePixelRatio,
                    scaleFactor


                })*/

        // Set window size based on scale (using CSS transform, not zoom)
        // Use Math.floor to avoid sub-pixel issues that can cause scrollbars
        if (logicalWidth && logicalHeight) {
          const scaledWidth = Math.floor(logicalWidth * newScale);
          const scaledHeight = Math.floor(logicalHeight * newScale);
          // Await the resize so the window is the correct size before we show
          // it. On first open the OS window is created at the default 1000×657
          // size; we must resize it THEN show it to avoid a visible size flash.
          await getCurrentWebviewWindow().setSize(
            new LogicalSize(scaledWidth, scaledHeight),
          );
          console.info("[BTUIWindow] setSize complete", {
            type: WindowType[type],
            scaledWidth,
            scaledHeight,
          });
          if (isTauri) {
            void info(
              `[BTUIWindow] setSize complete ${JSON.stringify({
                type: WindowType[type],
                scaledWidth,
                scaledHeight,
              })}`,
            );
          }
          // Only show() on first open — skipping it during resize avoids an
          // extra round-trip IPC call on every drag frame.
          if (!initialised) {
            await getCurrentWebviewWindow().show();
            setIsClosed(false);
            setIsBTUIWindowActive(true);
            setIsIngame(true);
            console.info("[BTUIWindow] initial show complete", {
              type: WindowType[type],
            });
            if (isTauri) {
              void info(
                `[BTUIWindow] initial show complete ${JSON.stringify({
                  type: WindowType[type],
                })}`,
              );
            }
          }
          // Mark content as visible (removes opacity-0 placeholder class).
          setInitialised(true);
          // Apply WS_EX_NOACTIVATE now that WebView2 has rendered at least once.
          // After this, every click on the overlay reaches the webview normally
          // but never steals keyboard focus or audio priority from the game.
          if (windowsOverlayFocus && !noactivateAppliedRef.current) {
            noactivateAppliedRef.current = true;
            invoke("apply_btui_noactivate")
              .then(() => {
                console.info("[BTUIWindow] noactivate applied", {
                  type: WindowType[type],
                });
                void info(
                  `[BTUIWindow] noactivate applied ${JSON.stringify({
                    type: WindowType[type],
                  })}`,
                );
              })
              .catch((error) => {
                console.warn("[BTUIWindow] noactivate failed", {
                  type: WindowType[type],
                  error,
                });
                void warn(
                  `[BTUIWindow] noactivate failed ${JSON.stringify({
                    type: WindowType[type],
                    error: String(error),
                  })}`,
                );
              });
          }
        }
      } catch (e) {
        console.error(`[BTUIWindow] Could not resize window`, e);
      }
      //  getCurrentWebviewWindow().setSize(new LogicalSize(offsetWidth, offsetHeight));
      lastWindowScale.current = windowScale;
    }
    if (isInExecutable()) {
      dstuff();
    } else {
      setInitialised(true);
    }
  }, [
    height,
    initialised,
    isResizing,
    isUniformDeltaResize,
    logicalHeight,
    logicalWidth,
    parentSizes,
    type,
    width,
    windowResizeDelta,
    windowScale,
    windowsOverlayFocus,
  ]);

  //This is handled with hiding a window
  useEffect(() => {
    try {
      if (isInExecutable() && windowsOverlayFocus) {
        if (type === WindowType.FloatingUi) {
          if (!isGameWindowActive || isClosed || !isIngame) {
            getCurrentWebviewWindow().hide();
          } else {
            getCurrentWebviewWindow().setIgnoreCursorEvents(true);
          }
          return;
        }

        if (
          (!isGameWindowActive && !isBTUIWindowActive) ||
          isClosed ||
          !isIngame
        ) {
          //getCurrentWebviewWindow().minimize()
          getCurrentWebviewWindow().setIgnoreCursorEvents(true);
        } else {
          getCurrentWebviewWindow().setIgnoreCursorEvents(false);
        }
      }
    } catch (e) {}
  }, [
    isGameWindowActive,
    isBTUIWindowActive,
    isClosed,
    isIngame,
    windowsOverlayFocus,
  ]);

  const [contextMenu, setContextMenu] = useState<{
    x: number;
    y: number;
  } | null>(null);

  const onContextMenu = (e: React.MouseEvent) => {
    if (USE_NATIVE_WEBVIEW_CONTEXT_MENU) {
      return;
    }

    e.preventDefault();
    setContextMenu({ x: e.clientX, y: e.clientY });
  };

  // Keep ref in sync with state
  useEffect(() => {
    windowScaleRef.current = windowScale;
  }, [windowScale]);

  useEffect(() => {
    windowResizeDeltaRef.current = windowResizeDelta;
  }, [windowResizeDelta]);

  useEffect(() => {
    persistWindowScale(type, windowScale);
  }, [type, windowScale]);

  useEffect(() => {
    if (!isUniformDeltaResize) {
      return;
    }

    persistWindowResizeDelta(type, windowResizeDelta);
  }, [isUniformDeltaResize, type, windowResizeDelta]);

  const persistWindowGeometry = useCallback(
    async (
      nextScale = windowScaleRef.current,
      nextResizeDelta = windowResizeDeltaRef.current,
    ) => {
      if (!isInExecutable()) {
        return;
      }

      const pos = await getCurrentWebviewWindow().outerPosition();
      const windowSettings = {
        ...pos,
        windowResizeDelta: nextResizeDelta,
        windowScale: nextScale,
      };
      await fs.writeTextFile(
        `data/window_${WindowType[type]}`,
        JSON.stringify(windowSettings),
        {
          baseDir: launcherDataBaseDir(),
        },
      );
    },
    [type],
  );

  const changeScale = useCallback(
    async (scale: number) => {
      const nextScale = Math.min(
        clampWindowScale(scale),
        getMaxWebWindowScale(width, height, sizedByLayout),
      );
      setWindowScale(nextScale);
      windowScaleRef.current = nextScale;
      persistWindowScale(type, nextScale);
      await persistWindowGeometry(nextScale);
    },
    [height, persistWindowGeometry, sizedByLayout, type, width],
  );

  const changeUniformResizeDelta = useCallback(
    async (delta: number) => {
      if (!uniformDeltaResizeConfig) {
        return;
      }

      const nextDelta = clampUniformResizeDelta(
        delta,
        uniformDeltaResizeConfig,
        width,
        height,
      );
      setWindowResizeDelta(nextDelta);
      windowResizeDeltaRef.current = nextDelta;
      persistWindowResizeDelta(type, nextDelta);
      await persistWindowGeometry(undefined, nextDelta);
    },
    [height, persistWindowGeometry, type, uniformDeltaResizeConfig, width],
  );

  const changeOpacity = (opacity: number) => {
    updateWindowOpacity({
      [getWindowSettingsKey(type)]: clampWindowOpacity(opacity),
    });
  };

  const changeAnchor = (anchor: WindowAnchor) => {
    updateWindowAnchors({ [getWindowSettingsKey(type)]: anchor });
  };

  const anchorButtonClass = (anchor: WindowAnchor) =>
    `h-[24px] border px-1 text-[10px] transition-colors ${
      windowAnchor === anchor
        ? "border-btgold/60 bg-[#4a4540]/40 text-white"
        : "border-neutral-700/70 text-neutral-300 hover:bg-[#4a4540]/20 hover:text-white"
    }`;

  // Resize handlers using refs for stable references
  const handleResizeMove = useCallback(
    (e: MouseEvent) => {
      if (!resizeStartRef.current || !width) return;

      const deltaX = e.clientX - resizeStartRef.current.x;
      const deltaY = e.clientY - resizeStartRef.current.y;

      // Use the larger of the two deltas to maintain aspect ratio
      const delta = Math.abs(deltaX) > Math.abs(deltaY) ? deltaX : deltaY;

      const nextValue = isUniformDeltaResize
        ? clampUniformResizeDelta(
            resizeStartRef.current.delta + delta,
            uniformDeltaResizeConfig!,
            width,
            height,
          )
        : Math.max(
            MIN_SCALE,
            Math.min(
              getMaxWebWindowScale(width, height, sizedByLayout),
              resizeStartRef.current.scale + delta / width,
            ),
          );

      // Throttle state updates (and Tauri setSize IPC calls) to one per
      // animation frame instead of every mousemove (~100-200/sec).
      pendingResizeValueRef.current = nextValue;
      if (rafRef.current === null) {
        rafRef.current = requestAnimationFrame(() => {
          rafRef.current = null;
          if (pendingResizeValueRef.current !== null) {
            if (isUniformDeltaResize) {
              setWindowResizeDelta(pendingResizeValueRef.current);
            } else {
              setWindowScale(pendingResizeValueRef.current);
            }
            pendingResizeValueRef.current = null;
          }
        });
      }
    },
    [
      height,
      isUniformDeltaResize,
      sizedByLayout,
      uniformDeltaResizeConfig,
      width,
    ],
  );

  const handleResizeEnd = useCallback(() => {
    // Cancel any pending RAF and flush the last scale value immediately
    if (rafRef.current !== null) {
      cancelAnimationFrame(rafRef.current);
      rafRef.current = null;
    }
    if (pendingResizeValueRef.current !== null) {
      if (isUniformDeltaResize) {
        setWindowResizeDelta(pendingResizeValueRef.current);
        windowResizeDeltaRef.current = pendingResizeValueRef.current;
      } else {
        setWindowScale(pendingResizeValueRef.current);
        windowScaleRef.current = pendingResizeValueRef.current;
      }
      pendingResizeValueRef.current = null;
    }
    setIsResizing(false);
    if (resizeStartRef.current) {
      if (isUniformDeltaResize) {
        void changeUniformResizeDelta(windowResizeDeltaRef.current);
      } else {
        // Save the scale when resize ends using the ref for current value
        void changeScale(windowScaleRef.current);
      }
    }
    resizeStartRef.current = null;
    document.removeEventListener("mousemove", handleResizeMove);
    document.removeEventListener("mouseup", handleResizeEnd);
  }, [
    changeScale,
    handleResizeMove,
    isUniformDeltaResize,
    changeUniformResizeDelta,
  ]);

  const handleResizeStart = useCallback(
    (e: React.MouseEvent) => {
      e.preventDefault();
      e.stopPropagation();
      setIsResizing(true);
      resizeStartRef.current = {
        delta: windowResizeDeltaRef.current,
        x: e.clientX,
        y: e.clientY,
        scale: windowScaleRef.current,
      };

      document.addEventListener("mousemove", handleResizeMove);
      document.addEventListener("mouseup", handleResizeEnd);
    },
    [handleResizeMove, handleResizeEnd],
  );

  // Cleanup resize listeners and pending RAF on unmount
  useEffect(() => {
    return () => {
      if (rafRef.current !== null) {
        cancelAnimationFrame(rafRef.current);
        rafRef.current = null;
      }
      document.removeEventListener("mousemove", handleResizeMove);
      document.removeEventListener("mouseup", handleResizeEnd);
    };
  }, [handleResizeMove, handleResizeEnd]);

  // Keyboard-focus isolation: keep game focus at all times unless the user
  // is actively typing in a BTUI text field.
  useBTUIInputFocus({ stickyWithinWindow: stickyInputFocus });

  const renderContent = () => {
    if (showSettings) {
      return (
        <div className="pt-16 text-white px-8 bg-neutral-900">
          <div className="font-bold">Window Scale</div>
          <div className="flex justify-center items-center flex-wrap w-full gap-0">
            <DAoCButton
              onClick={() => {
                changeScale(0.5);
              }}
              className="py-4"
            >
              50%
            </DAoCButton>
            <DAoCButton
              onClick={() => {
                changeScale(0.75);
              }}
              className="py-4"
            >
              75%
            </DAoCButton>
            <DAoCButton
              onClick={() => {
                changeScale(1.0);
              }}
              className="py-4"
            >
              100%
            </DAoCButton>
            <DAoCButton
              onClick={() => {
                changeScale(1.25);
              }}
              className="py-4"
            >
              125%
            </DAoCButton>
            <DAoCButton
              onClick={() => {
                changeScale(1.5);
              }}
              className="py-4"
            >
              150%
            </DAoCButton>
          </div>

          <div className="flex justify-center items-center flex-wrap w-full gap-0 mt-16 font-bold">
            <DAoCButton
              onClick={() => {
                setShowSettings(false);
              }}
              className="py-4"
            >
              Continue
            </DAoCButton>
          </div>
        </div>
      );
    }
    return children;
  };
  const alwaysShow =
    new URLSearchParams(window.location.search).get("mock") === "1" ||
    !windowsOverlayFocus;
  // On a Windows BTUI overlay a plain startDragging() is cancelled the instant
  // the modal move loop foregrounds the window, because the focus listener
  // hands focus straight back to the game. start_window_drag marks drag mode so
  // the listener leaves the drag alone until the mouse is released; everywhere
  // else the direct call is fine.
  const beginWindowDrag = async () => {
    if (isTauri && windowsOverlayFocus) {
      try {
        await invoke("start_window_drag");
      } catch (error) {
        console.warn("[BTUIWindow] Failed to start window drag", error);
      }
      return;
    }

    await getCurrentWebviewWindow().startDragging();
  };

  const onClickDragButton = async (
    e: React.MouseEvent<HTMLButtonElement, MouseEvent>,
  ) => {
    if (e.buttons === 1 && e.detail === 1) {
      e.preventDefault();
      // The corner sits inside the shift-drag region, so without this a
      // Shift-click here starts the drag twice off one press — two modal loops
      // and two release watchdogs for a single mouse button.
      e.stopPropagation();
      await beginWindowDrag();
    }
  };

  const closeWindow = async () => {
    await onBeforeClose?.();
    if (await hideCurrentBTUIWindow()) {
      return;
    }
    if (!isTauri) {
      navigate("/", { replace: true });
    }
  };

  const onMainMouseDown = async (
    e: React.MouseEvent<HTMLElement, MouseEvent>,
  ) => {
    if (type === WindowType.FloatingUi) {
      return;
    }

    // Check for shift+left-click
    if (e.shiftKey && e.button === 0) {
      e.preventDefault();
      e.stopPropagation();
      e.nativeEvent.stopImmediatePropagation();
      // Small delay to avoid system-level hooks
      setTimeout(() => {
        void beginWindowDrag();
      }, 1);
    }
  };

  const mouseup = () => {};
  const stopKeyDown = (e: React.KeyboardEvent<HTMLButtonElement>) => {
    e.preventDefault();
  };

  // const leaveWindow = (_e: React.MouseEvent) => {
  //     console.debug("got window leave setting game focus");
  //     invoke("set_game_focused");
  // };

  const debugWindowState = false; //= config?.devMode;

  // Calculate scaled dimensions - use Math.floor to avoid sub-pixel scrollbar issues
  const scaledWidth =
    logicalWidth == null
      ? undefined
      : isUniformDeltaResize
        ? Math.floor(logicalWidth)
        : Math.floor(logicalWidth * windowScale);
  const scaledHeight =
    logicalHeight == null
      ? undefined
      : isUniformDeltaResize
        ? Math.floor(logicalHeight)
        : Math.floor(logicalHeight * windowScale);
  const effectiveOpacity =
    typeof style?.opacity === "number"
      ? Math.max(0, Math.min(1, style.opacity)) * windowOpacity
      : windowOpacity;
  const layoutContextValue = useMemo<BTUIWindowLayoutContextValue>(
    () => ({
      baseHeight: height,
      baseWidth: width,
      logicalHeight,
      logicalWidth,
      resizeMode,
      setUniformResizeDelta: changeUniformResizeDelta,
      uniformResizeDelta: windowResizeDelta,
      windowScale,
    }),
    [
      changeUniformResizeDelta,
      height,
      logicalHeight,
      logicalWidth,
      resizeMode,
      width,
      windowResizeDelta,
      windowScale,
    ],
  );

  return (
    <div
      ref={containerRef}
      style={{
        width: scaledWidth ? `${scaledWidth}px` : undefined,
        height: scaledHeight ? `${scaledHeight}px` : undefined,
        position: "relative",
        overflow: "hidden", // Prevent scrollbars from appearing due to transform
      }}
      onClick={() => contextMenu && setContextMenu(null)}
    >
      {debugWindowState && (
        <div className="absolute top-0 left-0 bg-red-500 text-white p-4 z-50">
          {isGameWindowActive ? "active" : "inactive"}
          <br />
          {isIngame ? "ingame" : "not ingame"}
          <br />
          {isBTUIWindowActive ? "UI is active" : "UI is inactive"}
        </div>
      )}
      <main
        tabIndex={-1}
        style={{
          ...style,
          width: logicalWidth ? `${logicalWidth}px` : "100%",
          height: logicalHeight ? `${logicalHeight}px` : "100%",
          transform: isUniformDeltaResize ? undefined : `scale(${windowScale})`,
          transformOrigin: isUniformDeltaResize ? undefined : "top left",
          opacity: effectiveOpacity,
          overflow: "hidden",
        }}
        onFocus={(_e) => {
          /*e.target.blur()*/
        }}
        onMouseUp={mouseup}
        onMouseDown={onMainMouseDown}
        id="mainBTUI"
        className={`${containerClassName} relative ${
          isCefInGame ||
          alwaysShow ||
          alwaysShowContent ||
          ((isGameWindowActive || isBTUIWindowActive) && isIngame)
            ? "block"
            : "pointer-events-none  hidden"
        } ${initialised || alwaysShow ? "o" : "opacity-0"}`}
        onContextMenu={(e: any) => onContextMenu(e)}
      >
        {/*<div className="bg-red-500 text-white p-4">{initialised ? 'initialised' : ' not yet'}</div>*/}
        {showDragHandle && (
          <button
            tabIndex={-1}
            id="btuidrag"
            onMouseDown={(e) => onClickDragButton(e)}
            onKeyDown={stopKeyDown}
            className="absolute left-[0px] top-0 w-[25px] h-[25px] cursor-move z-10 "
          ></button>
        )}
        {showDefaultCloseButton && (
          <button
            tabIndex={-1}
            onMouseDown={(event) => {
              event.preventDefault();
              event.stopPropagation();
              void closeWindow();
            }}
            className="absolute z-10 right-[0px] top-0 w-[25px] h-[25px] cursor-pointer"
          ></button>
        )}
        {/* Corner button visuals. These are purely indicative (pointer-events
            none) and sit flush with the true window corners next to the real
            drag / close / resize hit areas above, so every window gets them in
            the same place without positioning them per-frame. Each icon is only
            shown when its matching control exists. */}
        {showCornerIcons && (
          <>
            {showDragHandle && (
              <img
                src="/client/ui/MoveCorner50.webp"
                alt=""
                draggable={false}
                className="pointer-events-none absolute left-0 top-0 z-20 h-[24px] w-[24px]"
              />
            )}
            {showDefaultCloseButton && (
              <img
                src="/client/ui/CloseCorner50.webp"
                alt=""
                draggable={false}
                className="pointer-events-none absolute right-0 top-0 z-20 h-[24px] w-[24px]"
              />
            )}
            {showResizeHandle && (
              <img
                src="/client/ui/ScaleCorner50.webp"
                alt=""
                draggable={false}
                className="pointer-events-none absolute bottom-0 right-0 z-20 h-[24px] w-[24px]"
              />
            )}
          </>
        )}
        <BTUIWindowLayoutContext.Provider value={layoutContextValue}>
          <div className="h-full">{renderContent()}</div>
        </BTUIWindowLayoutContext.Provider>
      </main>

      {/* Custom context menu */}
      {contextMenu &&
        (() => {
          const menuW = 154;
          // Header, opacity, the anchor block (a labelled 2×2 of corners over a
          // Center X and an Off row), then Reload / Reset Size / Reset Opacity.
          const menuH = 306;
          const x =
            contextMenu.x + menuW > window.innerWidth
              ? contextMenu.x - menuW
              : contextMenu.x;
          const y =
            contextMenu.y + menuH > window.innerHeight
              ? contextMenu.y - menuH
              : contextMenu.y;
          return (
            <div
              className="overflow-hidden text-left text-sm text-neutral-100 shadow-xl"
              onClick={(event) => event.stopPropagation()}
              onMouseDown={(event) => event.stopPropagation()}
              onContextMenu={(event) => event.preventDefault()}
              style={{
                position: "fixed",
                top: y,
                left: x,
                zIndex: 99999,
                background: "rgba(10,10,10,0.96)",
                border: "1px solid rgba(76,72,68,0.72)",
                minWidth: `${menuW}px`,
                boxShadow: "0 8px 18px rgba(0,0,0,0.7)",
              }}
            >
              <div className="flex h-[27px] items-center justify-between border-b border-[#4a4540]/45 px-3 text-[12px] text-neutral-400">
                <span>Window</span>
                <span className="text-btgold">
                  {isUniformDeltaResize && logicalWidth && logicalHeight
                    ? `${Math.round(logicalWidth)}×${Math.round(logicalHeight)}`
                    : `${Math.round(windowScale * 100)}%`}
                </span>
              </div>
              <div className="border-b border-neutral-800/80 px-3 py-2">
                <div className="mb-1 flex items-center justify-between text-[11px] text-neutral-400">
                  <span>Opacity</span>
                  <span className="text-btgold">
                    {Math.round(windowOpacity * 100)}%
                  </span>
                </div>
                <input
                  aria-label="Window opacity"
                  className="btui-roleplay-slider"
                  type="range"
                  min={MIN_OPACITY}
                  max={MAX_OPACITY}
                  step={0.05}
                  value={windowOpacity}
                  onChange={(event) =>
                    changeOpacity(Number(event.currentTarget.value))
                  }
                />
              </div>
              <div className="border-b border-neutral-800/80 px-3 py-2">
                <div className="mb-1 flex items-center justify-between text-[11px] text-neutral-400">
                  <span>Anchor</span>
                  <span className="text-btgold">
                    {WINDOW_ANCHOR_LABELS[windowAnchor]}
                  </span>
                </div>
                <div className="grid grid-cols-2 gap-1">
                  {WINDOW_CORNER_ANCHORS.map((anchor) => (
                    <button
                      key={anchor}
                      className={anchorButtonClass(anchor)}
                      onClick={() => changeAnchor(anchor)}
                    >
                      {WINDOW_ANCHOR_LABELS[anchor]}
                    </button>
                  ))}
                </div>
                <button
                  className={`mt-1 w-full ${anchorButtonClass("centerX")}`}
                  onClick={() => changeAnchor("centerX")}
                >
                  {WINDOW_ANCHOR_LABELS.centerX}
                </button>
                <button
                  className="mt-1 h-[24px] w-full border border-neutral-700/70 px-1 text-[10px] text-neutral-300 transition-colors hover:bg-[#4a4540]/20 hover:text-white disabled:border-neutral-800/70 disabled:text-neutral-600"
                  onClick={() => changeAnchor("none")}
                  disabled={windowAnchor === "none"}
                >
                  No Anchor
                </button>
              </div>
              <button
                className="block h-[31px] w-full px-3 text-left text-neutral-100 transition-colors hover:bg-[#4a4540]/20 hover:text-white"
                onClick={() => {
                  setContextMenu(null);
                  window.location.reload();
                }}
              >
                Reload
              </button>
              <button
                className="block h-[31px] w-full border-t border-neutral-800/80 px-3 text-left text-neutral-100 transition-colors hover:bg-[#4a4540]/20 hover:text-white disabled:text-neutral-600"
                onClick={() => {
                  setContextMenu(null);
                  if (isUniformDeltaResize) {
                    void changeUniformResizeDelta(defaultUniformResizeDelta);
                  } else {
                    void changeScale(1.0);
                  }
                }}
                disabled={
                  isUniformDeltaResize
                    ? windowResizeDelta === defaultUniformResizeDelta
                    : windowScale === Math.min(1, webMaxWindowScale)
                }
              >
                Reset Size
              </button>
              <button
                className="block h-[31px] w-full border-t border-neutral-800/80 px-3 text-left text-neutral-100 transition-colors hover:bg-[#4a4540]/20 hover:text-white disabled:text-neutral-600"
                onClick={() => {
                  changeOpacity(1);
                }}
                disabled={windowOpacity === 1}
              >
                Reset Opacity
              </button>
            </div>
          );
        })()}

      {showResizeHandle && (
        <>
          {/* Resize handle in bottom-right corner */}
          <div
            onMouseDown={handleResizeStart}
            onDoubleClick={() => {
              if (isUniformDeltaResize) {
                void changeUniformResizeDelta(defaultUniformResizeDelta);
              } else {
                void changeScale(Math.min(1, webMaxWindowScale));
              }
            }}
            aria-label="Resize window"
            className="group flex items-end justify-end"
            role="button"
            style={{
              position: "absolute",
              right: 0,
              bottom: 0,
              width: `${resizeHandleSize}px`,
              height: `${resizeHandleSize}px`,
              cursor: "nwse-resize",
              zIndex: 9999,
            }}
          >
            {/* Grip visual intentionally omitted — the transparent hit area above
            keeps drag-to-resize / double-click-reset working while staying
            invisible (windows now show their own bottom-right icon). */}
          </div>
        </>
      )}

      {/* Scale indicator - shows when resizing or when scale is not 100% */}
      {false && (isResizing || windowScale !== 1) && (
        <div
          style={{
            position: "absolute",
            right: 28,
            bottom: 4,
            background: isResizing
              ? "rgba(0, 0, 0, 0.9)"
              : "rgba(0, 0, 0, 0.6)",
            color: isResizing ? "#fbbf24" : "#9ca3af",
            padding: "2px 6px",
            borderRadius: "4px",
            fontSize: "11px",
            zIndex: 9999,
            pointerEvents: "none",
            fontFamily: "monospace",
            transition: "all 0.15s ease",
          }}
        >
          {Math.round(windowScale * 100)}%
        </div>
      )}
    </div>
  );
}
