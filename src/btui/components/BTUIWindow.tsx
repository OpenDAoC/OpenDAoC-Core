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
import {
  isCefInGame,
  isCompanionWindow,
  isInExecutable,
  isTauri,
} from "../../http/http";
import { hasElectronHost, invoke, listen } from "../../runtime";
import { MessageType } from "../../websockets/MessageType";
import { info, warn } from "../../runtime/log";
import { saveWindowGeometry, StateFlags } from "../windowState";

import { WindowType } from "../../util";
import DAoCButton from "./DAoCButton";
import { LogicalSize } from "../../runtime/geometry";
import { useNavigate } from "react-router-dom";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { useBTUIInputFocus } from "../hooks/useBTUIInputFocus";
import { useWindowSettings } from "../hooks/useWindowSettings";
import { CONFIG } from "../../config";
import { supportsWindowsOverlayFocus } from "../../platform";
import {
  hideCurrentBTUIWindow,
  resetCurrentBTUIWindowSize,
  setCurrentBTUIWindowAnchor,
  setCurrentCompanionWindowOpacity,
  subscribeBTUIWindowAction,
} from "../runtime/windowControl";
import {
  openWindowSettingsSurface,
  windowSettingsKey,
  type WindowSettingsLink,
} from "../runtime/windowSettingsSurface";
import {
  MAX_WINDOW_OPACITY,
  MIN_WINDOW_OPACITY,
  MIN_WINDOW_OPACITY_MOVING,
  WindowAnchorPicker,
  WindowOpacitySlider,
} from "./windowSettingsControls";
import type { WindowAnchor } from "../../models/config";
import {
  DEFAULT_MOVING_OPACITY,
  isMovingOpacityEnabled,
} from "../movingOpacity";
import { usePlayerMoving } from "../../hooks/usePlayerMoving";

// Size of the move / close / resize corner hit areas
const CORNER_HIT_AREA_SIZE = 25;

// Minimum and maximum scale factors for resizing
const MIN_SCALE = 0.5;
const MAX_SCALE = 1.5;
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

/**
 * The bounds are the sliders' own, so what a control offers and what is drawn
 * can never drift apart: a floor kept only here would silently hold a window at
 * 10% while its slider read 0%.
 */
const clampWindowOpacity = (opacity: number) =>
  Math.max(MIN_WINDOW_OPACITY, Math.min(MAX_WINDOW_OPACITY, opacity));

/** Fading while moving goes all the way to invisible, unlike the opacity a
 *  window is left sitting at. */
const clampMovingOpacity = (opacity: number) =>
  Math.max(MIN_WINDOW_OPACITY_MOVING, Math.min(MAX_WINDOW_OPACITY, opacity));

/** Opacity and the anchored corner are saved per window in config.json, so they
 *  read back the same in the launcher and in game — an in-game surface's own
 *  storage is thrown away with its session. */
const EMPTY_WINDOW_OPACITY: Record<string, number> = {};

const EMPTY_WINDOW_ANCHORS: Record<string, WindowAnchor> = {};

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
  /** Offered by the settings panel as the way on to this window's own richer
   *  settings, for the windows that have some. */
  settingsLink?: WindowSettingsLink;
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
  settingsLink,
}: Props) {
  //const isBTWindowActive = useClientStore((state) => state.isWindowActive);    const [isBTUIWindowActive, setIsBTUIWindowActive] = useState<boolean>(false);
  const [isBTUIWindowActive, setIsBTUIWindowActive] = useState<boolean>(false);
  const [isGameWindowActive, setIsGameWindowActive] = useState<boolean>(true);
  const [isClosed, setIsClosed] = useState<boolean>(false);
  const [isIngame, setIsIngame] = useState<boolean>(true);
  // const [number, setNumber] = useState<number>(0);
  const navigate = useNavigate();
  const windowsOverlayFocus = supportsWindowsOverlayFocus();
  const isElectronCompanionWindow = isCompanionWindow && hasElectronHost();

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
    previewScale: number;
    x: number;
    y: number;
    useVerticalAxis: boolean | null;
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
    savedWindowOpacity[windowSettingsKey(type)] ?? 1,
  );
  const [movingOpacity] = useWindowSettings(
    "movingOpacity",
    DEFAULT_MOVING_OPACITY,
  );
  const fadesWhileMoving = isMovingOpacityEnabled(
    movingOpacity,
    windowSettingsKey(type),
  );
  const isPlayerMoving = usePlayerMoving(fadesWhileMoving);
  // The saved opacity is left exactly as the player set it, so standing still
  // is simply this override going away again.
  const activeWindowOpacity =
    fadesWhileMoving && isPlayerMoving
      ? clampMovingOpacity(movingOpacity.opacity)
      : windowOpacity;
  // Companion windows are faded by the window manager rather than in CSS, which
  // is the only way a desktop window is seen through. Assumed to work until the
  // host says otherwise, so the two never both apply and dim the window twice.
  const [nativeOpacityApplied, setNativeOpacityApplied] =
    useState(isCompanionWindow);
  const [savedWindowAnchors, updateWindowAnchors] = useWindowSettings(
    "windowAnchors",
    EMPTY_WINDOW_ANCHORS,
  );
  const windowAnchor: WindowAnchor =
    savedWindowAnchors[windowSettingsKey(type)] ?? "none";
  const containerRef = useRef<HTMLDivElement>(null);
  const hasSentInitialCefSizeRef = useRef(false);
  const windowScaleRef = useRef(windowScale);
  const windowResizeDeltaRef = useRef(windowResizeDelta);
  // RAF throttle refs for smooth resize
  const rafRef = useRef<number | null>(null);
  const pendingResizeValueRef = useRef<number | null>(null);
  const nativeResizeRef = useRef<{
    active: boolean;
    lastApplied: { width: number; height: number } | null;
    pending: {
      width: number;
      height: number;
      waiters: Array<() => void>;
    } | null;
  }>({
    active: false,
    lastApplied: null,
    pending: null,
  });
  const nativeResizeErrorLoggedRef = useRef(false);
  const surfaceRef = useRef<HTMLElement | null>(null);

  // Native BrowserWindow resizing is asynchronous. Keep only the newest
  // requested size while one IPC call is in flight; otherwise a fast mouse
  // drag queues stale setSize calls and the window visibly chases the cursor.
  const queueNativeWindowResize = useCallback(
    (
      requestedWidth: number,
      requestedHeight: number,
      waitForCompletion = true,
    ): Promise<void> => {
      const width = Math.max(1, Math.floor(requestedWidth));
      const height = Math.max(1, Math.floor(requestedHeight));

      const completion = new Promise<void>((resolve) => {
        const resizeState = nativeResizeRef.current;
        if (
          !resizeState.active &&
          !resizeState.pending &&
          resizeState.lastApplied?.width === width &&
          resizeState.lastApplied?.height === height
        ) {
          resolve();
          return;
        }

        if (resizeState.pending) {
          resizeState.pending.width = width;
          resizeState.pending.height = height;
          if (waitForCompletion) resizeState.pending.waiters.push(resolve);
        } else {
          resizeState.pending = {
            width,
            height,
            waiters: waitForCompletion ? [resolve] : [],
          };
        }

        if (resizeState.active) return;

        resizeState.active = true;
        void (async () => {
          try {
            while (resizeState.pending) {
              const request = resizeState.pending;
              resizeState.pending = null;

              try {
                if (
                  resizeState.lastApplied?.width !== request.width ||
                  resizeState.lastApplied?.height !== request.height
                ) {
                  await getCurrentWebviewWindow().setSize(
                    new LogicalSize(request.width, request.height),
                  );
                  nativeResizeErrorLoggedRef.current = false;
                  resizeState.lastApplied = {
                    width: request.width,
                    height: request.height,
                  };
                }
              } catch (error) {
                if (!nativeResizeErrorLoggedRef.current) {
                  nativeResizeErrorLoggedRef.current = true;
                  console.warn("[BTUIWindow] Could not resize window", error);
                }
              } finally {
                request.waiters.forEach((waiter) => waiter());
              }
            }
          } finally {
            resizeState.active = false;
          }
        })();
      });
      return waitForCompletion ? completion : Promise.resolve();
    },
    [],
  );

  // During a drag, do not serialize every native resize through an awaited
  // IPC round trip. The preview is already throttled to animation frames, so
  // send the latest dimensions straight to the host and let the renderer
  // commit the final scale after mouse-up.
  const resizeNativeWindowDuringGesture = useCallback(
    (requestedWidth: number, requestedHeight: number) => {
      if (!isInExecutable()) return;
      const width = Math.max(1, Math.floor(requestedWidth));
      const height = Math.max(1, Math.floor(requestedHeight));
      try {
        const currentWindow = getCurrentWebviewWindow();
        if (typeof currentWindow.setSizeDuringResize === "function") {
          currentWindow.setSizeDuringResize(width, height);
        } else {
          // Older native bridges do not expose the fire-and-forget channel;
          // keep their resize behavior functional while new hosts use the
          // low-latency path above.
          void currentWindow.setSize(width, height);
        }
        nativeResizeErrorLoggedRef.current = false;
        nativeResizeRef.current.lastApplied = { width, height };
      } catch (error) {
        if (!nativeResizeErrorLoggedRef.current) {
          nativeResizeErrorLoggedRef.current = true;
          console.warn(
            "[BTUIWindow] Could not resize window during gesture",
            error,
          );
        }
      }
    },
    [],
  );

  const logicalWidth =
    isUniformDeltaResize && width != null ? width + windowResizeDelta : width;
  const logicalHeight =
    isUniformDeltaResize && height != null
      ? height + windowResizeDelta
      : height;

  const applyResizePreview = useCallback(
    (visualScale: number, nativeScale = visualScale) => {
      const surface = surfaceRef.current;
      if (!surface) return;

      surface.style.setProperty(
        "--btui-resize-transform",
        Math.abs(visualScale - 1) > 0.0001 ? `scale(${visualScale})` : "none",
      );
      surface.style.transformOrigin = "top left";
      surface.style.willChange = "transform";

      // The page body centers BTUI roots. Keep the root's live dimensions in
      // step with the native window while React is intentionally not
      // re-rendering the whole content tree for every pointer event. Companion
      // windows use CSS pixels after Chromium's text-scale zoom, so their live
      // root follows the visual preview scale rather than the native DIP size.
      if (logicalWidth != null && logicalHeight != null) {
        const container = containerRef.current;
        if (container) {
          if (isElectronCompanionWindow) {
            container.style.setProperty(
              "--btui-resize-width",
              `${Math.max(1, Math.floor(logicalWidth * visualScale))}px`,
            );
            container.style.setProperty(
              "--btui-resize-height",
              `${Math.max(1, Math.floor(logicalHeight * visualScale))}px`,
            );
          } else {
            container.style.width = `${Math.max(
              1,
              Math.floor(logicalWidth * nativeScale),
            )}px`;
            container.style.height = `${Math.max(
              1,
              Math.floor(logicalHeight * nativeScale),
            )}px`;
          }
        }
      }
    },
    [isElectronCompanionWindow, logicalHeight, logicalWidth],
  );

  // Chromium's page zoom changes the CSS viewport while the native companion
  // surface remains the same logical/DIP size. Keep the outer wrapper tied to
  // that live viewport and apply the matching ratio to the fixed BTUI design
  // surface, so a Windows accessibility text scale cannot clip the frame.
  const [companionViewportScale, setCompanionViewportScale] = useState(1);
  useEffect(() => {
    if (
      !isElectronCompanionWindow ||
      logicalWidth == null ||
      logicalHeight == null
    ) {
      return;
    }

    const syncCompanionViewportScale = () => {
      // The drag preview owns the compositor transform until mouse-up. Letting
      // every native resize event update React here would repaint the whole
      // BTUI tree between preview frames and bring the jiggle back.
      if (isResizing) return;
      // This is the scale the page can actually draw at right now. Do not
      // calculate it against the requested windowScale: during a drag the
      // native BrowserWindow may still be applying the latest setSize call,
      // and doing so would cancel the visual preview on every React render.
      const widthScale = window.innerWidth / Math.max(1, logicalWidth);
      const heightScale = window.innerHeight / Math.max(1, logicalHeight);
      const nextScale = Math.max(
        0.5,
        Math.min(2.5, Math.min(widthScale, heightScale)),
      );
      setCompanionViewportScale((current) =>
        Math.abs(current - nextScale) < 0.0001 ? current : nextScale,
      );
    };

    syncCompanionViewportScale();
    window.addEventListener("resize", syncCompanionViewportScale);
    window.addEventListener("pageshow", syncCompanionViewportScale);
    return () => {
      window.removeEventListener("resize", syncCompanionViewportScale);
      window.removeEventListener("pageshow", syncCompanionViewportScale);
    };
  }, [
    isElectronCompanionWindow,
    isResizing,
    isUniformDeltaResize,
    logicalHeight,
    logicalWidth,
  ]);

  const renderedWindowScale = isUniformDeltaResize
    ? 1
    : isElectronCompanionWindow
      ? companionViewportScale
      : windowScale;
  // The drag/close hit areas live inside the scaled <main>, but the resize
  // handle sits on the unscaled outer container, so it has to apply the scale
  // itself to stay the same on-screen size as them.
  const resizeHandleSize = CORNER_HIT_AREA_SIZE * renderedWindowScale;

  // Declared ahead of the resize effect so the corner is already published when
  // a window that mounts with a saved anchor sends its first size: the bridge
  // measures the gap it is to keep against the position the window loaded at.
  useEffect(() => {
    setCurrentBTUIWindowAnchor(windowAnchor);
  }, [windowAnchor]);

  useEffect(() => {
    if (!isCefInGame || logicalWidth == null || logicalHeight == null) return;
    const nativeWidth = Math.max(1, Math.floor(logicalWidth));
    const nativeHeight = Math.max(1, Math.floor(logicalHeight));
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
      // Those dimensions are only the layout's while the two agree. A surface
      // is created at its manifest size, and a window whose layout has several
      // shapes - the inventory's four - is only ever that size by coincidence.
      // The zoom the player set lives in the surface's device scale factor, not
      // in its base size, so publishing the real base leaves it alone; leaving a
      // wrong base in place makes both sides read the difference as zoom, which
      // is a window that opens magnified and then treats magnified as its 100%.
      // The viewport is the surface's base size in game, so it is what the page
      // compares itself against.
      if (
        window.innerWidth === nativeWidth &&
        window.innerHeight === nativeHeight
      ) {
        return;
      }
    }
    const setWindowSize = window.btuiHost?.setWindowSize;
    if (typeof setWindowSize !== "function") return;
    setWindowSize(nativeWidth, nativeHeight);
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
  }, [height, sizedByLayout, type, uniformDeltaResizeConfig, width]);

  useEffect(() => {
    if (isTauri && authStatus === AuthStatus.InValid) {
      const redirectTarget = `${window.location.pathname}${window.location.search}`;
      navigate(`/?redirect=${encodeURIComponent(redirectTarget)}`);
    }
  }, [authStatus, navigate]);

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
              await queueNativeWindowResize(
                width * nextScale,
                height * nextScale,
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
      // The native host owns visibility, z-order, and focus. The renderer only
      // updates its content state here.
      // Avoid another show/focus operation here because it can reactivate the
      // overlay after the host has deliberately shown it without focus.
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
  // Legacy native hosts still need one no-activate handshake. Electron
  // companion windows are created with their no-activate policy already set,
  // so they skip this post-paint IPC entirely.
  const noactivateAppliedRef = useRef(false);

  useEffect(() => {
    async function dstuff() {
      try {
        const container = document.getElementById("mainBTUI");
        if (!container) {
          return;
        }
        // Scale-mode drag frames use the direct compositor preview and the
        // fire-and-forget native resize path below. Re-running this async
        // effect for every frame would reintroduce the same IPC feedback loop.
        if (isResizing && !isUniformDeltaResize) {
          return;
        }
        const newScale = isUniformDeltaResize ? 1 : windowScale;

        // Set window size based on scale (using CSS transform, not zoom)
        // Use Math.floor to avoid sub-pixel issues that can cause scrollbars
        if (logicalWidth && logicalHeight) {
          const scaledWidth = Math.floor(logicalWidth * newScale);
          const scaledHeight = Math.floor(logicalHeight * newScale);
          // Await the resize so the window is the correct size before we show
          // it. On first open the OS window is created at the default 1000×657
          // size; we must resize it THEN show it to avoid a visible size flash.
          const resizePromise = queueNativeWindowResize(
            scaledWidth,
            scaledHeight,
            !isResizing,
          );
          if (isResizing) {
            void resizePromise;
            return;
          }
          await resizePromise;
          // Only show() on first open — skipping it during resize avoids an
          // extra round-trip IPC call on every drag frame.
          if (!initialised && !isCompanionWindow) {
            await getCurrentWebviewWindow().show();
            setIsClosed(false);
            setIsBTUIWindowActive(true);
            setIsIngame(true);
          } else if (!initialised && isCompanionWindow) {
            // The Electron host reveals the window after ready-to-show. Keep
            // this renderer-side state update separate from native visibility.
            setIsClosed(false);
            setIsBTUIWindowActive(true);
            setIsIngame(true);
          }
          // Mark content as visible (removes opacity-0 placeholder class).
          setInitialised(true);
          if (!initialised && isCompanionWindow) {
            // Electron keeps newly-created companion windows hidden until the
            // renderer has applied this first logical/DIP size. Revealing on
            // ready-to-show alone races this effect and exposes the stale
            // persisted/native frame on a launcher restart.
            void invoke("companion_window_ready").catch((error) =>
              console.warn(
                "[BTUIWindow] failed to announce companion readiness",
                error,
              ),
            );
          }
          // Legacy hosts apply WS_EX_NOACTIVATE after the first paint. Electron
          // companion windows use BrowserWindow's creation-time focusable:false
          // option instead, before Chromium can process mouse input.
          if (
            windowsOverlayFocus &&
            !isElectronCompanionWindow &&
            !noactivateAppliedRef.current
          ) {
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
    isElectronCompanionWindow,
    queueNativeWindowResize,
  ]);

  //This is handled with hiding a window
  useEffect(() => {
    try {
      if (isInExecutable() && windowsOverlayFocus) {
        if (isCompanionWindow) {
          // Companion input is owned by the Electron host. The host restores
          // ordinary panels to native mouse input and permanently enforces
          // click-through for passive surfaces. Renderer-side calls here race
          // hide/show and can leave a reused BrowserWindow click-through after
          // a teleport.
          return;
        }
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
    isCompanionWindow,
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
    // In game the menu below is drawn inside this surface, and a surface is
    // exactly the size of its window — so on the small ones there is nowhere
    // for it to go and it is simply cut off. The settings panel is a surface of
    // its own with room for the same controls. The panel itself is the one
    // window that cannot use it, since it would only re-point itself.
    if (
      type !== WindowType.WindowSettings &&
      openWindowSettingsSurface(type, settingsLink, e.clientX, e.clientY)
    ) {
      return;
    }

    setContextMenu({ x: e.clientX, y: e.clientY });
  };

  // Keep ref in sync with state
  useEffect(() => {
    windowScaleRef.current = windowScale;
  }, [windowScale]);

  useEffect(() => {
    windowResizeDeltaRef.current = windowResizeDelta;
  }, [windowResizeDelta]);

  // Do not touch storage on every animation frame of a resize gesture. The
  // final value is persisted by changeScale/changeUniformResizeDelta, while
  // this effect keeps non-drag changes (for example viewport fitting) saved.
  useEffect(() => {
    if (isResizing) return;
    persistWindowScale(type, windowScale);
  }, [isResizing, type, windowScale]);

  useEffect(() => {
    if (isResizing || !isUniformDeltaResize) return;
    persistWindowResizeDelta(type, windowResizeDelta);
  }, [isResizing, isUniformDeltaResize, type, windowResizeDelta]);

  const persistWindowGeometry = useCallback(async () => {
    if (!isInExecutable()) {
      return;
    }

    // Electron persists native window state below app.getPath("userData"),
    // which survives launcher updates. Do not write window state below the
    // install/resources directory: NSIS replaces that directory on update.
    await saveWindowGeometry(StateFlags.ALL);
  }, []);

  const changeScale = useCallback(
    async (scale: number) => {
      const nextScale = Math.min(
        clampWindowScale(scale),
        getMaxWebWindowScale(width, height, sizedByLayout),
      );
      setWindowScale(nextScale);
      windowScaleRef.current = nextScale;
      persistWindowScale(type, nextScale);
      await persistWindowGeometry();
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
      await persistWindowGeometry();
    },
    [height, persistWindowGeometry, type, uniformDeltaResizeConfig, width],
  );

  const resetWindowSize = useCallback(() => {
    // In game the size is the bridge's, not this page's: the scale below only
    // sizes a desktop window, so asking the host is the whole reset there.
    if (isCefInGame && resetCurrentBTUIWindowSize()) {
      return;
    }

    if (isUniformDeltaResize) {
      void changeUniformResizeDelta(defaultUniformResizeDelta);
    } else {
      void changeScale(
        Math.min(1, getMaxWebWindowScale(width, height, sizedByLayout)),
      );
    }
  }, [
    changeScale,
    changeUniformResizeDelta,
    defaultUniformResizeDelta,
    height,
    isUniformDeltaResize,
    sizedByLayout,
    width,
  ]);

  // Reloading and resetting the size are things only this window can do to
  // itself, so the settings panel — which lives in another surface — asks for
  // them rather than doing them.
  useEffect(() => {
    const windowKey = windowSettingsKey(type);
    const unsubscribes = [
      subscribeBTUIWindowAction(windowKey, "reload", () =>
        window.location.reload(),
      ),
      subscribeBTUIWindowAction(windowKey, "resetSize", resetWindowSize),
    ];
    return () => unsubscribes.forEach((unsubscribe) => unsubscribe());
  }, [resetWindowSize, type]);

  const changeOpacity = (opacity: number) => {
    updateWindowOpacity({
      [windowSettingsKey(type)]: clampWindowOpacity(opacity),
    });
  };

  const changeAnchor = (anchor: WindowAnchor) => {
    updateWindowAnchors({ [windowSettingsKey(type)]: anchor });
  };

  // Resize handlers using refs for stable references
  const handleResizeMove = useCallback(
    (e: MouseEvent) => {
      if (!resizeStartRef.current || !width) return;

      const deltaX = e.clientX - resizeStartRef.current.x;
      const deltaY = e.clientY - resizeStartRef.current.y;

      // Use one axis for the whole gesture. Re-selecting the larger delta on
      // every mousemove makes a diagonal drag switch between X and Y when the
      // values are close, which makes the resize corner visibly jiggle.
      if (
        resizeStartRef.current.useVerticalAxis === null &&
        (deltaX !== 0 || deltaY !== 0)
      ) {
        resizeStartRef.current.useVerticalAxis =
          Math.abs(deltaY) > Math.abs(deltaX);
      }
      const delta =
        resizeStartRef.current.useVerticalAxis === true ? deltaY : deltaX;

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

      // Throttle preview updates and native resize messages to one per
      // animation frame instead of every mousemove (~100-200/sec). Scale
      // mode avoids a React state update here so the content tree stays put.
      pendingResizeValueRef.current = nextValue;
      if (rafRef.current === null) {
        rafRef.current = requestAnimationFrame(() => {
          rafRef.current = null;
          if (pendingResizeValueRef.current !== null) {
            const nextValue = pendingResizeValueRef.current;
            if (isUniformDeltaResize) {
              windowResizeDeltaRef.current = nextValue;
              setWindowResizeDelta(nextValue);
            } else {
              windowScaleRef.current = nextValue;
              const start = resizeStartRef.current;
              const previewScale = start
                ? start.previewScale * (nextValue / start.scale)
                : nextValue;
              applyResizePreview(previewScale, nextValue);
              resizeNativeWindowDuringGesture(
                (logicalWidth ?? width ?? 1) * nextValue,
                (logicalHeight ?? height ?? 1) * nextValue,
              );
            }
            pendingResizeValueRef.current = null;
          }
        });
      }
    },
    [
      height,
      isUniformDeltaResize,
      applyResizePreview,
      logicalHeight,
      logicalWidth,
      resizeNativeWindowDuringGesture,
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
        const nextScale = pendingResizeValueRef.current;
        windowScaleRef.current = nextScale;
        const start = resizeStartRef.current;
        const previewScale = start
          ? start.previewScale * (nextScale / start.scale)
          : nextScale;
        applyResizePreview(previewScale, nextScale);
        resizeNativeWindowDuringGesture(
          (logicalWidth ?? width ?? 1) * nextScale,
          (logicalHeight ?? height ?? 1) * nextScale,
        );
      }
      pendingResizeValueRef.current = null;
    }
    if (resizeStartRef.current) {
      if (isUniformDeltaResize) {
        void changeUniformResizeDelta(windowResizeDeltaRef.current);
      } else {
        // Save the scale when resize ends using the ref for current value
        const finalScale = windowScaleRef.current;
        const start = resizeStartRef.current;
        const finalPreviewScale = start
          ? start.previewScale * (finalScale / start.scale)
          : finalScale;
        applyResizePreview(finalPreviewScale, finalScale);
        if (isElectronCompanionWindow) {
          setCompanionViewportScale(finalPreviewScale);
        }
        setWindowScale(finalScale);
        // The live channel uses coalesced Electron BrowserWindow bounds for
        // companions. Force the authoritative final logical resize so
        // Electron's cached bounds catch up before the next gesture, even
        // when the last pointer frame was flushed before mouse-up.
        nativeResizeRef.current.lastApplied = null;
        void queueNativeWindowResize(
          (logicalWidth ?? width ?? 1) * finalScale,
          (logicalHeight ?? height ?? 1) * finalScale,
        );
        void changeScale(windowScaleRef.current);
      }
    }
    surfaceRef.current?.style.removeProperty("--btui-resize-transform");
    surfaceRef.current?.style.removeProperty("will-change");
    if (isElectronCompanionWindow) {
      containerRef.current?.style.removeProperty("--btui-resize-width");
      containerRef.current?.style.removeProperty("--btui-resize-height");
    }
    setIsResizing(false);
    resizeStartRef.current = null;
    document.removeEventListener("mousemove", handleResizeMove);
    document.removeEventListener("mouseup", handleResizeEnd);
  }, [
    applyResizePreview,
    changeScale,
    handleResizeMove,
    height,
    isUniformDeltaResize,
    changeUniformResizeDelta,
    isElectronCompanionWindow,
    logicalHeight,
    logicalWidth,
    queueNativeWindowResize,
    resizeNativeWindowDuringGesture,
    width,
  ]);

  const handleResizeStart = useCallback(
    (e: React.MouseEvent) => {
      e.preventDefault();
      e.stopPropagation();
      setIsResizing(true);
      resizeStartRef.current = {
        delta: windowResizeDeltaRef.current,
        previewScale: renderedWindowScale,
        x: e.clientX,
        y: e.clientY,
        scale: windowScaleRef.current,
        useVerticalAxis: null,
      };

      document.addEventListener("mousemove", handleResizeMove);
      document.addEventListener("mouseup", handleResizeEnd);
    },
    [handleResizeEnd, handleResizeMove, renderedWindowScale],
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

  // Desktop companion windows must return to no-activate mode as soon as the
  // user leaves a text field. Keeping focus sticky after that point makes the
  // next button, drag, resize or close gesture activate the companion HWND and
  // steals the game's foreground focus. In-game surfaces retain their legacy
  // opt-in sticky behavior.
  useBTUIInputFocus({
    stickyWithinWindow: isElectronCompanionWindow ? false : stickyInputFocus,
  });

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
    !windowsOverlayFocus ||
    (isCompanionWindow && !isClosed && isIngame);
  // Electron has no imperative frameless-window drag API (its compatibility
  // startDragging call is intentionally a no-op), so Windows companion windows
  // enter the native caption move loop through start_window_drag. Everywhere
  // else the host's direct drag call is fine.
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
    const target = e.target instanceof Element ? e.target : null;
    // Some surfaces own their Shift-drag gesture and invoke the native command
    // from a descendant capture handler. This ancestor also runs in capture
    // phase, so waiting for the descendant to stop propagation is too late:
    // without this guard both handlers can start competing drag loops.
    const hasDedicatedShiftDrag = Boolean(
      target?.closest("[data-btui-shift-drag-surface]"),
    );

    if (isElectronCompanionWindow && e.button === 0) {
      const dragRegion = target?.closest("[data-tauri-drag-region]");
      const interactiveTarget = target?.closest(
        'button, input, select, textarea, a, [role="button"]',
      );

      if (dragRegion && !interactiveTarget) {
        e.preventDefault();
        e.stopPropagation();
        void beginWindowDrag();
        return;
      }
    }

    // Check for shift+left-click
    if (!hasDedicatedShiftDrag && e.shiftKey && e.button === 0) {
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
      ? Math.max(0, Math.min(1, style.opacity)) * activeWindowOpacity
      : activeWindowOpacity;
  // Nothing is drawn, so nothing should answer the mouse: a window faded out
  // entirely must not hover, drag or click where the player cannot see it.
  const isFullyFaded = effectiveOpacity <= 0;
  useEffect(() => {
    if (!isCompanionWindow) return;

    let cancelled = false;
    void setCurrentCompanionWindowOpacity(effectiveOpacity).then((applied) => {
      if (!cancelled) setNativeOpacityApplied(applied);
    });
    return () => {
      cancelled = true;
    };
  }, [effectiveOpacity, isCompanionWindow]);
  // Whichever of the two actually fades this window; never both.
  const cssOpacity =
    isCompanionWindow && nativeOpacityApplied ? undefined : effectiveOpacity;
  // A scale(1) transform still forces Chromium to composite the entire BTUI
  // page as a transformed layer. That makes scrolling inside every window
  // look less direct in CEF OSR. Keep the transform only when it changes the
  // visual size; the native surface already has the exact size at 100%.
  const hasScaleTransform =
    !isUniformDeltaResize && Math.abs(renderedWindowScale - 1) > 0.0001;
  const isDirectScaleResize = isResizing && !isUniformDeltaResize;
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
      className={
        isElectronCompanionWindow
          ? "btui-window-root btui-electron-companion"
          : "btui-window-root"
      }
      style={{
        width: isElectronCompanionWindow
          ? isDirectScaleResize
            ? "var(--btui-resize-width, 100vw)"
            : "100vw"
          : scaledWidth
            ? `${scaledWidth}px`
            : undefined,
        height: isElectronCompanionWindow
          ? isDirectScaleResize
            ? "var(--btui-resize-height, 100vh)"
            : "100vh"
          : scaledHeight
            ? `${scaledHeight}px`
            : undefined,
        boxSizing: "border-box",
        minWidth: 0,
        minHeight: 0,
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
        ref={surfaceRef}
        tabIndex={-1}
        style={{
          ...style,
          width: logicalWidth ? `${logicalWidth}px` : "100%",
          height: logicalHeight ? `${logicalHeight}px` : "100%",
          boxSizing: "border-box",
          minWidth: 0,
          minHeight: 0,
          transform: isDirectScaleResize
            ? "var(--btui-resize-transform, none)"
            : hasScaleTransform
              ? `scale(${renderedWindowScale})`
              : undefined,
          transformOrigin:
            isDirectScaleResize || hasScaleTransform ? "top left" : undefined,
          willChange: isDirectScaleResize
            ? "transform"
            : isResizing && hasScaleTransform
              ? "transform"
              : undefined,
          opacity: cssOpacity,
          // Only where opacity actually changes on its own: everywhere else a
          // transition would also catch the window being shown or hidden.
          transition:
            fadesWhileMoving && cssOpacity != null
              ? "opacity 150ms linear"
              : undefined,
          pointerEvents: isFullyFaded ? "none" : undefined,
          overflow: "hidden",
        }}
        onFocus={(_e) => {
          /*e.target.blur()*/
        }}
        onMouseUp={mouseup}
        onMouseDownCapture={onMainMouseDown}
        id="mainBTUI"
        className={`btui-window-surface ${
          isCompanionWindow ? "btui-companion-window" : ""
        } ${containerClassName} relative ${
          isCefInGame ||
          (isCompanionWindow && isIngame) ||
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
                <WindowOpacitySlider
                  opacity={windowOpacity}
                  onChange={changeOpacity}
                />
              </div>
              <div className="border-b border-neutral-800/80 px-3 py-2">
                <WindowAnchorPicker
                  anchor={windowAnchor}
                  onChange={changeAnchor}
                />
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
                  resetWindowSize();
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
            onDoubleClick={resetWindowSize}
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
              pointerEvents: "auto",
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
