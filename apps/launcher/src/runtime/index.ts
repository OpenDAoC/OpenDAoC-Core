import type {
  BlackthornHostBridge,
  RuntimeEvent,
  RuntimeUpdater,
  RuntimeWindow,
  UnlistenFn,
} from "./types";
import { isCefInGame } from "../http/http";
import { relayCefNativeCommand } from "../services/cefRealtimeBridge";

export type {
  BlackthornHostBridge,
  RuntimeEvent,
  RuntimeUpdater,
  RuntimeWindow,
  UnlistenFn,
  UpdateState,
} from "./types";

export const hasElectronHost = (): boolean =>
  typeof window !== "undefined" && Boolean(window.blackthorn);
export async function invoke<T = unknown>(
  command: string,
  args?: Record<string, unknown>,
): Promise<T> {
  if (window.blackthorn) {
    return window.blackthorn.invoke<T>(command, args);
  }
  if (isCefInGame) return relayCefNativeCommand<T>(command, args);
  throw new Error(
    `Native command '${command}' is unavailable outside the launcher`,
  );
}

export async function listen<T = unknown>(
  event: string,
  handler: (event: RuntimeEvent<T>) => void,
): Promise<UnlistenFn> {
  if (window.blackthorn) {
    return window.blackthorn.events.listen(event, handler);
  }
  const domHandler = (value: Event) => {
    handler({ event, payload: (value as CustomEvent<T>).detail });
  };
  window.addEventListener(event, domHandler);
  return () => window.removeEventListener(event, domHandler);
}

export async function emit<T = unknown>(
  event: string,
  payload?: T,
): Promise<void> {
  if (window.blackthorn) {
    return window.blackthorn.events.emit(event, payload);
  }
  window.dispatchEvent(new CustomEvent(event, { detail: payload }));
}

const browserWindow: RuntimeWindow = {
  get label() {
    return new URLSearchParams(window.location.search).get("label") ?? "main";
  },
  async close() {
    window.close();
  },
  async minimize() {},
  async maximize() {},
  async unmaximize() {},
  async toggleMaximize() {},
  async startDragging() {
    window.btuiHost?.startDragging();
  },
  async show() {},
  async hide() {},
  async setFocus() {
    window.focus();
  },
  async isFocused() {
    return document.hasFocus();
  },
  async destroy() {
    window.close();
  },
  async setSize(
    widthOrSize: number | { width: number; height: number },
    height?: number,
  ) {
    const size =
      typeof widthOrSize === "number"
        ? { width: widthOrSize, height: height ?? 0 }
        : widthOrSize;
    window.resizeTo(size.width, size.height);
  },
  setSizeDuringResize(width: number, height: number) {
    window.resizeTo(width, height);
  },
  async setPosition(
    xOrPosition: number | { x: number; y: number },
    y?: number,
  ) {
    const position =
      typeof xOrPosition === "number"
        ? { x: xOrPosition, y: y ?? 0 }
        : xOrPosition;
    window.moveTo(position.x, position.y);
  },
  async setIgnoreCursorEvents() {},
  async scaleFactor() {
    return window.devicePixelRatio || 1;
  },
  async outerPosition() {
    return { x: window.screenX, y: window.screenY };
  },
  async outerSize() {
    return { width: window.outerWidth, height: window.outerHeight };
  },
  async onCloseRequested(handler) {
    const listener = (event: BeforeUnloadEvent) =>
      handler({ preventDefault: () => event.preventDefault() });
    window.addEventListener("beforeunload", listener);
    return () => window.removeEventListener("beforeunload", listener);
  },
  async onMoved() {
    return () => {};
  },
  async onResized(handler) {
    const listener = () =>
      handler({
        payload: { width: window.outerWidth, height: window.outerHeight },
      });
    window.addEventListener("resize", listener);
    return () => window.removeEventListener("resize", listener);
  },
  async onFocusChanged(handler) {
    const focus = () => handler({ payload: true });
    const blur = () => handler({ payload: false });
    window.addEventListener("focus", focus);
    window.addEventListener("blur", blur);
    return () => {
      window.removeEventListener("focus", focus);
      window.removeEventListener("blur", blur);
    };
  },
};

function electronWindow(): RuntimeWindow | null {
  const target = window.blackthorn?.window;
  if (!target) return null;
  return {
    ...browserWindow,
    ...target,
    destroy: target.close,
    setSize: async (
      widthOrSize: number | { width: number; height: number },
      height?: number,
    ) => {
      const size =
        typeof widthOrSize === "number"
          ? { width: widthOrSize, height: height ?? 0 }
          : widthOrSize;
      await target.setSize(size.width, size.height);
    },
    setSizeDuringResize: (width: number, height: number) => {
      target.setSizeDuringResize(width, height);
    },
    setPosition: async (
      xOrPosition: number | { x: number; y: number },
      y?: number,
    ) => {
      const position =
        typeof xOrPosition === "number"
          ? { x: xOrPosition, y: y ?? 0 }
          : xOrPosition;
      await target.setPosition(position.x, position.y);
    },
  };
}

export function getCurrentWindow(): RuntimeWindow {
  const electron = electronWindow();
  if (electron) return electron;

  return browserWindow;
}

export const getCurrentWebviewWindow = getCurrentWindow;

export function getUpdater(): RuntimeUpdater | null {
  return window.blackthorn?.updater ?? null;
}

export async function getVersion(): Promise<string> {
  if (window.blackthorn) return window.blackthorn.app.getVersion();
  return "web";
}

export function platform(): string {
  if (window.blackthorn) return window.blackthorn.app.platform();
  return "web";
}

export async function openExternal(url: string): Promise<void> {
  if (window.blackthorn?.shell)
    return window.blackthorn.shell.openExternal(url);
  // The in-game overlay has no browser of its own, and window.open on an
  // offscreen CEF browser hangs the window, so hand the URL to the host.
  if (window.btuiHost?.openExternal) {
    window.btuiHost.openExternal(url);
    return;
  }
  window.open(url, "_blank", "noopener,noreferrer");
}
