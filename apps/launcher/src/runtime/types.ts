export type UnlistenFn = () => void;

export interface RuntimeEvent<T = unknown> {
  event: string;
  payload: T;
  id?: number;
}

export interface RuntimeEvents {
  listen<T>(
    event: string,
    handler: (event: RuntimeEvent<T>) => void,
  ): Promise<UnlistenFn>;
  emit<T>(event: string, payload?: T): Promise<void>;
}

export interface UpdateState {
  status:
    | "idle"
    | "checking"
    | "available"
    | "not-available"
    | "downloading"
    | "downloaded"
    | "error";
  version?: string;
  percent?: number;
  message?: string;
}

export interface RuntimeUpdater {
  check(): Promise<UpdateState>;
  download(): Promise<UpdateState>;
  install(): Promise<void>;
  getState(): Promise<UpdateState>;
  onEvent(handler: (state: UpdateState) => void): UnlistenFn;
}

export interface RuntimeWindow {
  readonly label: string;
  close(): Promise<void>;
  minimize(): Promise<void>;
  maximize(): Promise<void>;
  unmaximize(): Promise<void>;
  toggleMaximize(): Promise<void>;
  startDragging(): Promise<void>;
  show(): Promise<void>;
  hide(): Promise<void>;
  setFocus(): Promise<void>;
  isFocused(): Promise<boolean>;
  destroy(): Promise<void>;
  setSize(size: { width: number; height: number }): Promise<void>;
  setSize(width: number, height: number): Promise<void>;
  /** Resize without waiting for an IPC round trip; used only during a drag. */
  setSizeDuringResize(width: number, height: number): void;
  setPosition(position: { x: number; y: number }): Promise<void>;
  setPosition(x: number, y: number): Promise<void>;
  setIgnoreCursorEvents(ignore: boolean): Promise<void>;
  scaleFactor(): Promise<number>;
  outerPosition(): Promise<{ x: number; y: number }>;
  outerSize(): Promise<{ width: number; height: number }>;
  onCloseRequested(
    handler: (event: { preventDefault(): void }) => void,
  ): Promise<UnlistenFn>;
  onMoved(
    handler: (event: { payload: { x: number; y: number } }) => void,
  ): Promise<UnlistenFn>;
  onResized(
    handler: (event: { payload: { width: number; height: number } }) => void,
  ): Promise<UnlistenFn>;
  onFocusChanged(
    handler: (event: { payload: boolean }) => void,
  ): Promise<UnlistenFn>;
}

export interface BlackthornHostBridge {
  invoke<T = unknown>(
    command: string,
    args?: Record<string, unknown>,
  ): Promise<T>;
  events: RuntimeEvents;
  window: RuntimeWindow;
  app: {
    getVersion(): Promise<string>;
    cefEnabled(): boolean;
    platform(): string;
  };
  shell?: { openExternal(url: string): Promise<void> };
  updater: RuntimeUpdater;
}

declare global {
  interface Window {
    blackthorn?: BlackthornHostBridge;
  }
}
