export const IPC = {
  invoke: "blackthorn:invoke",
  eventListen: "blackthorn:event:listen",
  eventUnlisten: "blackthorn:event:unlisten",
  eventEmit: "blackthorn:event:emit",
  eventDispatch: "blackthorn:event:dispatch",
  windowAction: "blackthorn:window:action",
  windowResizeDuringGesture: "blackthorn:window:resize-during-gesture",
  windowSubscribe: "blackthorn:window:subscribe",
  windowEvent: "blackthorn:window:event",
  windowLabel: "blackthorn:window:label",
  appVersion: "blackthorn:app:version",
  shellOpenExternal: "blackthorn:shell:open-external",
  updaterAction: "blackthorn:updater:action",
  updaterEvent: "blackthorn:updater:event",
} as const;

export type WindowAction =
  | {
      action:
        | "close"
        | "destroy"
        | "minimize"
        | "maximize"
        | "unmaximize"
        | "toggleMaximize"
        | "startDragging"
        | "show"
        | "hide"
        | "focus"
        | "isFocused"
        | "scaleFactor"
        | "outerPosition"
        | "outerSize";
    }
  | { action: "setSize"; width: number; height: number }
  | { action: "setPosition"; x: number; y: number }
  | { action: "setIgnoreCursorEvents"; ignore: boolean };

export type WindowEventName =
  | "close-requested"
  | "moved"
  | "resized"
  | "focus-changed";

export type UpdaterAction = "check" | "download" | "install" | "getState";

export type GameActivity = "unknown" | "running" | "stopped";

export interface UpdateSummary {
  version: string;
  releaseDate?: string;
  releaseName?: string | null;
  releaseNotes?: string | null;
}

export type UpdaterPhase =
  | "idle"
  | "checking"
  | "available"
  | "not-available"
  | "downloading"
  | "downloaded"
  | "error";

export interface UpdaterState {
  phase: UpdaterPhase;
  gameActivity: GameActivity;
  update?: UpdateSummary;
  progress?: {
    percent: number;
    bytesPerSecond: number;
    transferred: number;
    total: number;
  };
  error?: string;
  installBlockedReason?:
    | "game-running"
    | "game-state-unknown"
    | "update-not-downloaded";
}

export interface UpdaterEvent {
  type: "state-changed";
  state: UpdaterState;
}
