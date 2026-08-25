import { contextBridge, ipcRenderer } from "electron";
import {
  IPC,
  type UpdaterEvent,
  type UpdaterState,
  type WindowAction,
  type WindowEventName,
} from "./contracts.js";

type RuntimeEvent<T> = { event: string; payload: T };
type EventHandler<T> = (event: RuntimeEvent<T>) => void;
type UpdateState = {
  status: UpdaterState["phase"];
  version?: string;
  percent?: number;
  message?: string;
};

const eventHandlers = new Map<string, Set<EventHandler<unknown>>>();
const windowEventHandlers = new Map<
  WindowEventName,
  Set<(payload: unknown) => void>
>();
ipcRenderer.on(IPC.eventDispatch, (_event, name: string, payload: unknown) => {
  for (const handler of eventHandlers.get(name) ?? [])
    handler({ event: name, payload });
});
ipcRenderer.on(
  IPC.windowEvent,
  (_event, name: WindowEventName, payload: unknown) => {
    for (const handler of windowEventHandlers.get(name) ?? []) handler(payload);
  },
);

async function listenWindowEvent<T>(
  name: WindowEventName,
  handler: (payload: T) => void,
): Promise<() => void> {
  let handlers = windowEventHandlers.get(name);
  if (!handlers) {
    windowEventHandlers.set(name, (handlers = new Set()));
    await ipcRenderer.invoke(IPC.windowSubscribe, name);
  }
  handlers.add(handler as (payload: unknown) => void);
  return () => handlers?.delete(handler as (payload: unknown) => void);
}

function windowAction<T = void>(action: WindowAction): Promise<T> {
  return ipcRenderer.invoke(IPC.windowAction, action) as Promise<T>;
}

function publicUpdateState(state: UpdaterState): UpdateState {
  return {
    status: state.phase,
    version: state.update?.version,
    percent: state.progress?.percent,
    message: state.error ?? state.installBlockedReason,
  };
}

const bridge = {
  invoke<T = unknown>(
    command: string,
    args?: Record<string, unknown>,
  ): Promise<T> {
    return ipcRenderer.invoke(IPC.invoke, command, args) as Promise<T>;
  },
  events: {
    async listen<T>(
      name: string,
      handler: EventHandler<T>,
    ): Promise<() => void> {
      let handlers = eventHandlers.get(name);
      if (!handlers) eventHandlers.set(name, (handlers = new Set()));
      handlers.add(handler as EventHandler<unknown>);
      return () => handlers?.delete(handler as EventHandler<unknown>);
    },
    emit<T>(name: string, payload?: T): Promise<void> {
      return ipcRenderer.invoke(IPC.eventEmit, name, payload) as Promise<void>;
    },
  },
  window: {
    label: ipcRenderer.sendSync(IPC.windowLabel) as string,
    close: () => windowAction({ action: "close" }),
    destroy: () => windowAction({ action: "destroy" }),
    minimize: () => windowAction({ action: "minimize" }),
    maximize: () => windowAction({ action: "maximize" }),
    unmaximize: () => windowAction({ action: "unmaximize" }),
    toggleMaximize: () => windowAction({ action: "toggleMaximize" }),
    startDragging: () => windowAction({ action: "startDragging" }),
    show: () => windowAction({ action: "show" }),
    hide: () => windowAction({ action: "hide" }),
    setFocus: () => windowAction({ action: "focus" }),
    isFocused: () => windowAction<boolean>({ action: "isFocused" }),
    setSize: (
      widthOrSize: number | { width: number; height: number },
      height?: number,
    ) => {
      const size =
        typeof widthOrSize === "number"
          ? { width: widthOrSize, height: height ?? 0 }
          : widthOrSize;
      return windowAction({ action: "setSize", ...size });
    },
    setSizeDuringResize: (width: number, height: number) => {
      ipcRenderer.send(IPC.windowResizeDuringGesture, { width, height });
    },
    setPosition: (
      xOrPosition: number | { x: number; y: number },
      y?: number,
    ) => {
      const position =
        typeof xOrPosition === "number"
          ? { x: xOrPosition, y: y ?? 0 }
          : xOrPosition;
      return windowAction({ action: "setPosition", ...position });
    },
    setIgnoreCursorEvents: (ignore: boolean) =>
      windowAction({ action: "setIgnoreCursorEvents", ignore }),
    scaleFactor: () => windowAction<number>({ action: "scaleFactor" }),
    outerPosition: () =>
      windowAction<{ x: number; y: number }>({ action: "outerPosition" }),
    outerSize: () =>
      windowAction<{ width: number; height: number }>({ action: "outerSize" }),
    onCloseRequested: (handler: (event: { preventDefault(): void }) => void) =>
      listenWindowEvent("close-requested", () =>
        handler({ preventDefault() {} }),
      ),
    onMoved: (
      handler: (event: { payload: { x: number; y: number } }) => void,
    ) =>
      listenWindowEvent<{ x: number; y: number }>("moved", (payload) =>
        handler({ payload }),
      ),
    onResized: (
      handler: (event: { payload: { width: number; height: number } }) => void,
    ) =>
      listenWindowEvent<{ width: number; height: number }>(
        "resized",
        (payload) => handler({ payload }),
      ),
    onFocusChanged: (handler: (event: { payload: boolean }) => void) =>
      listenWindowEvent<boolean>("focus-changed", (payload) =>
        handler({ payload }),
      ),
  },
  app: {
    getVersion: () => ipcRenderer.invoke(IPC.appVersion) as Promise<string>,
    cefEnabled: () =>
      (process.platform === "win32" || process.platform === "linux") &&
      process.env.BTUI_CEF_MODE !== "0",
    platform: () =>
      process.platform === "win32"
        ? "windows"
        : process.platform === "darwin"
          ? "macos"
          : process.platform,
  },
  shell: {
    openExternal: (url: string) =>
      ipcRenderer.invoke(IPC.shellOpenExternal, url) as Promise<void>,
  },
  updater: {
    async check(): Promise<UpdateState> {
      return publicUpdateState(
        (await ipcRenderer.invoke(IPC.updaterAction, "check")) as UpdaterState,
      );
    },
    async download(): Promise<UpdateState> {
      return publicUpdateState(
        (await ipcRenderer.invoke(
          IPC.updaterAction,
          "download",
        )) as UpdaterState,
      );
    },
    install(): Promise<void> {
      return ipcRenderer.invoke(IPC.updaterAction, "install") as Promise<void>;
    },
    async getState(): Promise<UpdateState> {
      return publicUpdateState(
        (await ipcRenderer.invoke(
          IPC.updaterAction,
          "getState",
        )) as UpdaterState,
      );
    },
    onEvent(handler: (state: UpdateState) => void): () => void {
      const listener = (
        _event: Electron.IpcRendererEvent,
        updateEvent: UpdaterEvent,
      ) => handler(publicUpdateState(updateEvent.state));
      ipcRenderer.on(IPC.updaterEvent, listener);
      void ipcRenderer
        .invoke(IPC.updaterAction, "getState")
        .then((value: UpdaterState) => handler(publicUpdateState(value)));
      return () => ipcRenderer.removeListener(IPC.updaterEvent, listener);
    },
  },
};

contextBridge.exposeInMainWorld("blackthorn", Object.freeze(bridge));
