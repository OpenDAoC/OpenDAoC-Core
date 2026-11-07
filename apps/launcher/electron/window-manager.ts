import { BrowserWindow, type BrowserWindowConstructorOptions } from "electron";
import path from "node:path";
import { IPC, type WindowEventName } from "./contracts.js";
import { getWindowsTextZoomFactor } from "./windows-text-scale.js";

const moduleDir = __dirname;
const preload = path.join(moduleDir, "preload.cjs");
const windows = new Map<string, BrowserWindow>();
let defaultIconPath: string | undefined;

// Chromium zooms the entire page on Ctrl+wheel and on the Ctrl+[+/-/0]
// accelerators. BTUI sizes its own windows, so browser zoom only fights the
// layout and the Windows text-scale lock. Remember the factor the renderer
// asked for and restore it whenever Chromium changes it behind our back.
const lockedZoomFactors = new WeakMap<BrowserWindow, number>();

export function setLockedZoomFactor(
  window: BrowserWindow,
  scaleFactor: number,
): void {
  lockedZoomFactors.set(window, scaleFactor);
  window.webContents.setZoomFactor(scaleFactor);
}

export interface LauncherWindowOptions {
  label: string;
  route?: string;
  show?: boolean;
  width: number;
  height: number;
  minWidth?: number;
  minHeight?: number;
  resizable?: boolean;
  transparent?: boolean;
  skipTaskbar?: boolean;
  title?: string;
  iconPath?: string;
  x?: number;
  y?: number;
  alwaysOnTop?: boolean;
  focusable?: boolean;
  backgroundThrottling?: boolean;
  frame?: boolean;
  thickFrame?: boolean;
  shadow?: boolean;
}

/**
 * Electron/Windows silently ignores setSize/setBounds for a BrowserWindow
 * whose resizable flag is false. Companion windows intentionally disable OS
 * edge resizing, but their renderer still has to shrink the transparent
 * native surface to its actual BTUI layout. Temporarily permit only this
 * synchronous programmatic resize, then restore the user's fixed frame.
 */
export function setWindowBoundsProgrammatically(
  window: BrowserWindow,
  bounds: Electron.Rectangle,
  animate = false,
): void {
  const restoreFixedSize = !window.isResizable();
  if (restoreFixedSize) window.setResizable(true);
  try {
    window.setBounds(bounds, animate);
  } finally {
    if (restoreFixedSize && !window.isDestroyed()) window.setResizable(false);
  }
}

// Companion windows on Windows are intentionally not OS-resizable: their
// frameless BTUI surface owns the resize corner. Electron ignores setBounds on
// a non-resizable BrowserWindow, so temporarily enabling that flag is required
// for programmatic sizing. Keep it enabled across a burst of animation-frame
// requests and restore it only after the burst; toggling the native style for
// every pointer event is what makes companion resizing hitch and jump.
const companionResizeRestoreTimers = new WeakMap<
  BrowserWindow,
  ReturnType<typeof setTimeout>
>();
const COMPANION_RESIZE_SETTLE_MS = 80;

export function setCompanionWindowBoundsProgrammatically(
  window: BrowserWindow,
  bounds: Electron.Rectangle,
  animate = false,
): void {
  const hadPendingRestore = companionResizeRestoreTimers.has(window);
  const restoreFixedSize = !window.isResizable() || hadPendingRestore;
  if (!window.isResizable()) window.setResizable(true);

  try {
    window.setBounds(bounds, animate);
  } finally {
    if (restoreFixedSize && !window.isDestroyed()) {
      const previousTimer = companionResizeRestoreTimers.get(window);
      if (previousTimer !== undefined) clearTimeout(previousTimer);

      const restoreTimer = setTimeout(() => {
        companionResizeRestoreTimers.delete(window);
        if (!window.isDestroyed()) window.setResizable(false);
      }, COMPANION_RESIZE_SETTLE_MS);
      companionResizeRestoreTimers.set(window, restoreTimer);
    }
  }
}

export function setWindowSizeProgrammatically(
  window: BrowserWindow,
  width: number,
  height: number,
  animate = false,
): void {
  const { x, y } = window.getBounds();
  setWindowBoundsProgrammatically(window, { x, y, width, height }, animate);
}

function rendererUrl(route: string, label: string): string {
  const base = process.env.ELECTRON_RENDERER_URL ?? "blackthorn://launcher/";
  const url = new URL(
    route.replace(/^\//, ""),
    base.endsWith("/") ? base : `${base}/`,
  );
  url.searchParams.set("label", label);
  return url.toString();
}

function hardenWindow(window: BrowserWindow, label: string): void {
  window.webContents.on("zoom-changed", () => {
    // Only user-driven zoom requests reach this event, so restoring the locked
    // factor leaves ordinary wheel scrolling and the map's wheel zoom alone.
    const locked = lockedZoomFactors.get(window) ?? 1;
    if (window.webContents.getZoomFactor() !== locked)
      window.webContents.setZoomFactor(locked);
  });
  window.webContents.on("before-input-event", (event, input) => {
    if (input.type !== "keyDown" || !(input.control || input.meta)) return;
    if (!["+", "=", "-", "_", "0"].includes(input.key)) return;
    event.preventDefault();
  });
  window.webContents.on(
    "console-message",
    (_event, level, message, line, sourceId) => {
      const output = `[renderer:${level}] ${message} (${sourceId}:${line})`;
      if (level >= 3) console.error(output);
      else if (level >= 2) console.warn(output);
      else console.log(output);
    },
  );
  window.webContents.on("render-process-gone", (_event, details) => {
    console.error("Renderer process exited", {
      window: label,
      url: window.webContents.getURL(),
      ...details,
    });
  });
  window.webContents.on("did-fail-load", (_event, code, description, url) => {
    console.error("Renderer failed to load", { code, description, url });
  });
  window.webContents.setWindowOpenHandler(({ url }) => {
    // External navigation is available only through the validated shell bridge.
    console.warn(`[security] blocked window.open to ${url}`);
    return { action: "deny" };
  });
  window.webContents.on("will-navigate", (event, url) => {
    const target = new URL(url);
    const allowed =
      target.protocol === "blackthorn:" ||
      (process.env.ELECTRON_RENDERER_URL !== undefined &&
        target.origin === new URL(process.env.ELECTRON_RENDERER_URL).origin);
    if (!allowed) event.preventDefault();
  });
}

function wireWindowEvents(window: BrowserWindow): void {
  const subscriptions = () =>
    (
      window as BrowserWindow & {
        __blackthornSubscriptions?: Set<WindowEventName>;
      }
    ).__blackthornSubscriptions;
  const send = (name: WindowEventName, payload: unknown) => {
    if (subscriptions()?.has(name) && !window.webContents.isDestroyed())
      window.webContents.send(IPC.windowEvent, name, payload);
  };
  window.on("close", (event) => {
    if (subscriptions()?.has("close-requested")) {
      event.preventDefault();
      send("close-requested", undefined);
    }
  });
  window.on("moved", () => {
    const [x, y] = window.getPosition();
    send("moved", { x, y });
  });
  window.on("resized", () => {
    const [width, height] = window.getSize();
    send("resized", { width, height });
  });
  window.on("focus", () => send("focus-changed", true));
  window.on("blur", () => send("focus-changed", false));
}

export function createLauncherWindow(
  options: LauncherWindowOptions,
): BrowserWindow {
  const existing = windows.get(options.label);
  if (existing && !existing.isDestroyed()) return existing;

  const browserOptions: BrowserWindowConstructorOptions = {
    title: options.title ?? "Blackthorn Launcher",
    icon: options.iconPath ?? defaultIconPath,
    x: options.x,
    y: options.y,
    width: options.width,
    height: options.height,
    minWidth: options.minWidth,
    minHeight: options.minHeight,
    resizable: options.resizable ?? false,
    transparent: options.transparent ?? true,
    frame: options.frame ?? false,
    hasShadow: options.shadow ?? false,
    alwaysOnTop: options.alwaysOnTop ?? false,
    focusable: options.focusable ?? true,
    show: options.show ?? false,
    skipTaskbar: options.skipTaskbar ?? false,
    backgroundColor: options.transparent ? "#00000000" : "#0c0a12",
    thickFrame: options.thickFrame,
    webPreferences: {
      preload,
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
      webSecurity: true,
      // Keep hidden launcher renderers throttled so they do not compete with
      // the game for CPU/GPU time on lower-end machines.
      backgroundThrottling: options.backgroundThrottling ?? true,
      allowRunningInsecureContent: false,
      spellcheck: false,
    },
  };
  const window = new BrowserWindow(browserOptions);
  windows.set(options.label, window);
  hardenWindow(window, options.label);
  // Set the page zoom before the first navigation. The renderer also
  // reasserts this after startup, but waiting for that IPC round-trip lets
  // Chromium lay out the first BTUI frame using a stale Windows text/DPI
  // scale. The native companion bounds are already final at this point, so
  // that first layout can be clipped after a launcher restart even though a
  // live focus/visibility pass later appears to repair it.
  setLockedZoomFactor(window, getWindowsTextZoomFactor());
  wireWindowEvents(window);
  window.once("closed", () => {
    // A companion window may be replaced before Electron emits `closed`.
    // Do not let the old window's delayed cleanup remove its replacement.
    if (windows.get(options.label) === window) windows.delete(options.label);
  });
  void window.loadURL(rendererUrl(options.route ?? "/", options.label));
  return window;
}

export function createInitialWindows(
  iconPath: string,
  options: { headless?: boolean } = {},
): {
  launcher: BrowserWindow;
  splash: BrowserWindow;
} {
  defaultIconPath = iconPath;
  const splash = createLauncherWindow({
    label: "splashscreen",
    route: "/splashscreen.html",
    title: "BTUI - Splashscreen",
    width: 480,
    height: 200,
    transparent: true,
    skipTaskbar: true,
    show: !options.headless,
    iconPath,
  });
  const launcher = createLauncherWindow({
    label: "launcher",
    width: 1280,
    height: 760,
    minWidth: 790,
    minHeight: 510,
    // The launcher paints every pixel. Keeping this as a layered transparent
    // window on Windows causes intermittent whole-window compositor flashes.
    transparent: false,
    // Keep the launcher border fully renderer-owned. Without this, Windows
    // adds a native thick-frame hairline around the otherwise frameless window.
    thickFrame: process.platform === "win32" ? false : undefined,
    show: false,
    iconPath,
  });
  // Headless runs keep the window hidden; the tray can still open it.
  if (!options.headless) launcher.once("ready-to-show", () => launcher.show());
  return { launcher, splash };
}

export function getWindow(label: string): BrowserWindow | undefined {
  const window = windows.get(label);
  return window && !window.isDestroyed() ? window : undefined;
}

export function getWindowLabel(window: BrowserWindow): string {
  for (const [label, candidate] of windows)
    if (candidate === window) return label;
  throw new Error("Window is not managed by Blackthorn");
}

export function getAllWindows(): BrowserWindow[] {
  return [...windows.values()].filter((window) => !window.isDestroyed());
}

export function sendRuntimeEvent(
  name: string,
  payload: unknown,
  label?: string,
): void {
  const targets = label
    ? [getWindow(label)].filter((value): value is BrowserWindow =>
        Boolean(value),
      )
    : getAllWindows();
  for (const window of targets) {
    if (!window.webContents.isDestroyed())
      window.webContents.send(IPC.eventDispatch, name, payload);
  }
}
