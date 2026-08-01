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
let lastProgressLogPercent = -10;
let lastProgressLogTime = 0;

function redactUpdaterLog(value: unknown): string {
  const text =
    value instanceof Error ? (value.stack ?? value.message) : String(value);
  return text
    .replace(
      /\b(authorization|token|access[_-]?token|api[_-]?key|signature)(\s*[:=]\s*)([^\r\n,;}]+)/gi,
      "$1$2<redacted>",
    )
    .replace(/([?&](?:token|key|signature|auth)=)[^&\s]+/gi, "$1<redacted>");
}

function safeFeedUrl(): string | null {
  try {
    const value = autoUpdater.getFeedURL();
    if (!value) return null;
    const url = new URL(value);
    url.username = "";
    url.password = "";
    for (const key of [...url.searchParams.keys()]) {
      if (/token|key|signature|auth/i.test(key))
        url.searchParams.set(key, "<redacted>");
    }
    return url.toString();
  } catch (error) {
    console.warn(
      "[Updater] could not resolve feed URL",
      redactUpdaterLog(error),
    );
    return null;
  }
}

function updaterContext() {
  return {
    version: app.getVersion(),
    packaged: app.isPackaged,
    platform: process.platform,
    arch: process.arch,
    appImage: Boolean(process.env.APPIMAGE),
    appDir: Boolean(process.env.APPDIR),
    snap: Boolean(process.env.SNAP),
    supported: updatesSupported(),
    feedUrl: safeFeedUrl(),
    channel: autoUpdater.channel,
    allowPrerelease: autoUpdater.allowPrerelease,
    autoDownload: autoUpdater.autoDownload,
    autoInstallOnAppQuit: autoUpdater.autoInstallOnAppQuit,
  };
}

function logUpdaterError(action: string, error: unknown): void {
  const candidate = error as {
    name?: unknown;
    message?: unknown;
    code?: unknown;
  };
  console.error(`[Updater] ${action} failed`, {
    name: typeof candidate?.name === "string" ? candidate.name : undefined,
    message:
      typeof candidate?.message === "string"
        ? redactUpdaterLog(candidate.message)
        : redactUpdaterLog(error),
    code: candidate?.code,
    stack:
      error instanceof Error ? redactUpdaterLog(error.stack ?? "") : undefined,
  });
}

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

function logSummary(info: UpdateInfo) {
  return {
    version: info.version,
    releaseDate: info.releaseDate,
    releaseName: info.releaseName,
    releaseNotes:
      typeof info.releaseNotes === "string"
        ? `${info.releaseNotes.length} characters`
        : Array.isArray(info.releaseNotes)
          ? `${info.releaseNotes.length} entries`
          : null,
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
  if (initialized) {
    console.info("[Updater] initialization skipped; already initialized");
    return;
  }
  initialized = true;
  autoUpdater.autoDownload = false;
  // A downloaded update is applied on the next ordinary launcher exit when
  // an immediate restart is deferred (for example while DAoC is running).
  autoUpdater.autoInstallOnAppQuit = true;
  autoUpdater.logger = {
    info: (message) =>
      console.info("[Updater:internal]", redactUpdaterLog(message)),
    warn: (message) =>
      console.warn("[Updater:internal]", redactUpdaterLog(message)),
    error: (message) =>
      console.error("[Updater:internal]", redactUpdaterLog(message)),
    debug: (message) =>
      console.info("[Updater:internal:debug]", redactUpdaterLog(message)),
  };
  console.info("[Updater] initialized", updaterContext());
  if (!updatesSupported()) {
    console.warn(
      "[Updater] automatic updates are disabled: packaged Linux builds require the APPIMAGE environment variable",
      updaterContext(),
    );
  }
  autoUpdater.on("checking-for-update", () => {
    console.info("[Updater] checking for update", updaterContext());
    publish({ phase: "checking", error: undefined });
  });
  autoUpdater.on("update-available", (info) => {
    console.info("[Updater] update available", logSummary(info));
    publish({ phase: "available", update: summary(info), progress: undefined });
  });
  autoUpdater.on("update-not-available", (info) => {
    console.info("[Updater] update not available", logSummary(info));
    publish({
      phase: "not-available",
      update: summary(info),
      progress: undefined,
    });
  });
  autoUpdater.on("download-progress", (info) => {
    const now = Date.now();
    if (
      info.percent >= lastProgressLogPercent + 5 ||
      now - lastProgressLogTime >= 5000
    ) {
      lastProgressLogPercent = Math.floor(info.percent / 5) * 5;
      lastProgressLogTime = now;
      console.info("[Updater] download progress", progress(info));
    }
    publish({ phase: "downloading", progress: progress(info) });
  });
  autoUpdater.on("update-downloaded", (info) => {
    console.info("[Updater] update downloaded", logSummary(info));
    publish({
      phase: "downloaded",
      update: summary(info),
      progress: undefined,
    });
  });
  autoUpdater.on("update-cancelled", (info) =>
    console.warn("[Updater] update cancelled", logSummary(info)),
  );
  autoUpdater.on("appimage-filename-updated", (filename) =>
    console.info("[Updater] AppImage filename updated", { filename }),
  );
  autoUpdater.on("error", (error, message) => {
    logUpdaterError("updater event", error);
    if (message)
      console.error("[Updater] error detail", redactUpdaterLog(message));
    publish({ phase: "error", error: redactUpdaterLog(error.message) });
  });
  onGameActivityChanged((activity) => {
    console.info("[Updater] game activity changed", { activity });
    publish({ installBlockedReason: undefined });
  });
}

export function subscribeToUpdater(contents: WebContents): () => void {
  const wasSubscribed = subscribers.has(contents);
  subscribers.add(contents);
  if (!wasSubscribed) {
    contents.once("destroyed", () => subscribers.delete(contents));
    console.info("[Updater] renderer subscribed", {
      webContentsId: contents.id,
      subscriberCount: subscribers.size,
      phase: state.phase,
    });
  }
  const event: UpdaterEvent = {
    type: "state-changed",
    state: structuredClone(state),
  };
  contents.send(IPC.updaterEvent, event);
  return () => {
    subscribers.delete(contents);
    console.info("[Updater] renderer unsubscribed", {
      webContentsId: contents.id,
      subscriberCount: subscribers.size,
    });
  };
}

export function getUpdaterState(): UpdaterState {
  return structuredClone(state);
}

export async function checkForUpdates(): Promise<UpdaterState> {
  if (!updatesSupported()) {
    console.warn(
      "[Updater] update check skipped; platform is unsupported",
      updaterContext(),
    );
    return getUpdaterState();
  }
  console.info("[Updater] update check requested", updaterContext());
  try {
    const result = await autoUpdater.checkForUpdates();
    console.info("[Updater] update check completed", {
      result: result ? logSummary(result.updateInfo) : null,
      phase: state.phase,
    });
    return getUpdaterState();
  } catch (error) {
    logUpdaterError("update check", error);
    throw error;
  }
}

export async function downloadUpdate(): Promise<UpdaterState> {
  if (state.phase !== "available" && state.phase !== "downloading") {
    console.warn("[Updater] download rejected", { phase: state.phase });
    throw new Error("No update is available to download");
  }
  console.info("[Updater] download requested", { update: state.update });
  try {
    const files = await autoUpdater.downloadUpdate();
    console.info("[Updater] download call completed", {
      files: files.map((file) => redactUpdaterLog(file)),
      phase: state.phase,
    });
    return getUpdaterState();
  } catch (error) {
    logUpdaterError("download", error);
    throw error;
  }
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
    console.warn("[Updater] install blocked", {
      reason: installBlockedReason,
      phase: state.phase,
      gameActivity: getGameActivity(),
    });
    publish({ installBlockedReason });
    return getUpdaterState();
  }

  // This is the sole update-install path. It is unreachable unless the trusted
  // main-process game monitor has explicitly observed that the game is stopped.
  console.info("[Updater] installing downloaded update", {
    update: state.update,
    gameActivity: getGameActivity(),
  });
  autoUpdater.quitAndInstall(false, true);
  return getUpdaterState();
}
