import { app, type WebContents } from "electron";
import electronUpdater, {
  type ProgressInfo,
  type UpdateInfo,
} from "electron-updater";
import {
  IPC,
  type UpdateSummary,
  type UpdaterEvent,
  type UpdaterState,
} from "./contracts.js";
import { getGameActivity, onGameActivityChanged } from "./game-activity.js";

const { autoUpdater } = electronUpdater;

let state: UpdaterState = { phase: "idle", gameActivity: getGameActivity() };
const subscribers = new Set<WebContents>();
let initialized = false;

function updatesSupported(): boolean {
  // electron-updater's Linux self-update transport is AppImage-specific.
  // Extracted AppImages and distro/container wrappers do not expose APPIMAGE.
  return (
    !app.isPackaged ||
    process.platform !== "linux" ||
    Boolean(process.env.APPIMAGE)
  );
}

function summary(info: UpdateInfo): UpdateSummary {
  const notes =
    typeof info.releaseNotes === "string" ? info.releaseNotes : null;
  return {
    version: info.version,
    releaseDate: info.releaseDate,
    releaseName: info.releaseName,
    releaseNotes: notes,
  };
}

function publish(patch: Partial<UpdaterState>): void {
  state = { ...state, ...patch, gameActivity: getGameActivity() };
  const event: UpdaterEvent = {
    type: "state-changed",
    state: structuredClone(state),
  };
  for (const contents of subscribers) {
    if (contents.isDestroyed()) subscribers.delete(contents);
    else contents.send(IPC.updaterEvent, event);
  }
}

function progress(value: ProgressInfo): UpdaterState["progress"] {
  return {
    percent: value.percent,
    bytesPerSecond: value.bytesPerSecond,
    transferred: value.transferred,
    total: value.total,
  };
}

export function initializeUpdater(): void {
  if (initialized) return;
  initialized = true;
  autoUpdater.autoDownload = false;
  // A downloaded update is applied on the next ordinary launcher exit when
  // an immediate restart is deferred (for example while DAoC is running).
  autoUpdater.autoInstallOnAppQuit = true;
  autoUpdater.on("checking-for-update", () =>
    publish({ phase: "checking", error: undefined }),
  );
  autoUpdater.on("update-available", (info) =>
    publish({ phase: "available", update: summary(info), progress: undefined }),
  );
  autoUpdater.on("update-not-available", (info) =>
    publish({
      phase: "not-available",
      update: summary(info),
      progress: undefined,
    }),
  );
  autoUpdater.on("download-progress", (info) =>
    publish({ phase: "downloading", progress: progress(info) }),
  );
  autoUpdater.on("update-downloaded", (info) =>
    publish({
      phase: "downloaded",
      update: summary(info),
      progress: undefined,
    }),
  );
  autoUpdater.on("error", (error) =>
    publish({ phase: "error", error: error.message }),
  );
  onGameActivityChanged(() => publish({ installBlockedReason: undefined }));
}

export function subscribeToUpdater(contents: WebContents): () => void {
  subscribers.add(contents);
  contents.once("destroyed", () => subscribers.delete(contents));
  const event: UpdaterEvent = {
    type: "state-changed",
    state: structuredClone(state),
  };
  contents.send(IPC.updaterEvent, event);
  return () => subscribers.delete(contents);
}

export function getUpdaterState(): UpdaterState {
  return structuredClone(state);
}

export async function checkForUpdates(): Promise<UpdaterState> {
  if (!updatesSupported()) return getUpdaterState();
  await autoUpdater.checkForUpdates();
  return getUpdaterState();
}

export async function downloadUpdate(): Promise<UpdaterState> {
  if (state.phase !== "available" && state.phase !== "downloading") {
    throw new Error("No update is available to download");
  }
  await autoUpdater.downloadUpdate();
  return getUpdaterState();
}

export function installUpdate(): UpdaterState {
  let installBlockedReason: UpdaterState["installBlockedReason"];
  if (state.phase !== "downloaded")
    installBlockedReason = "update-not-downloaded";
  else if (getGameActivity() === "unknown")
    installBlockedReason = "game-state-unknown";
  else if (getGameActivity() === "running")
    installBlockedReason = "game-running";

  if (installBlockedReason) {
    publish({ installBlockedReason });
    return getUpdaterState();
  }

  // This is the sole update-install path. It is unreachable unless the trusted
  // main-process game monitor has explicitly observed that the game is stopped.
  autoUpdater.quitAndInstall(false, true);
  return getUpdaterState();
}
