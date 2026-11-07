import { useRef, useState } from "react";
import { Channel } from "../runtime/progress";
import { hasElectronHost, invoke } from "../runtime";
import { useListen } from "../hooks/useListen";

export type LiveClientPreflight = {
  needsInstall: boolean;
  needsLiveRepair: boolean;
  missingFiles: number;
  presentFiles: number;
  totalFiles: number;
  cachedFiles?: number;
};

export type LiveClientPreflightState = LiveClientPreflight & {
  status: "idle" | "checking" | "ready" | "needs_install" | "error";
  phase: "preparing" | "verifying";
  checkedFiles: number;
  currentFile: string;
  error?: string;
};

export type ClientFileDownloadEvent =
  | { event: "complete" }
  | { event: "stage"; data: { stage: string } }
  | {
      event: "verification";
      data: {
        phase: "manifests" | "verifying";
        checkedFiles: number;
        totalFiles: number;
        currentFile: string;
      };
    }
  | {
      event: "scanning";
      data: { file: string; fileNumber: number; total: number };
    }
  | { event: "download-plan"; data: { files: number; totalBytes: number } }
  | {
      event: "started";
      data: {
        file: string;
        fileNumber: number;
        total: number;
        contentLength: number;
        stage?: string;
      };
    }
  | {
      event: "progress";
      data: { file: string; downloaded: number; contentLength: number };
    }
  | {
      event: "finished";
      data: {
        file: string;
        fileNumber: number;
        total: number;
        contentLength: number;
        success: boolean;
      };
    };

type ClientUpdateResult =
  | {
      status: "live-repair-required";
      missingFiles: number;
      presentFiles: number;
      totalFiles: number;
    }
  | { downloaded?: string[] };

const LIVE_REPAIR_REQUIRED_MESSAGE =
  "Live game files require repair before entering the realm.";
const CLIENT_CONNECTION_GUIDANCE =
  "Check your internet connection, DNS, VPN, firewall, proxy, or antivirus settings, then try again.";
const CLIENT_DNS_ERROR_MESSAGE = `Could not resolve the game file server address. ${CLIENT_CONNECTION_GUIDANCE}`;
const CLIENT_OFFLINE_ERROR_MESSAGE = `Your internet connection appears to be offline. ${CLIENT_CONNECTION_GUIDANCE}`;
const CLIENT_TIMEOUT_ERROR_MESSAGE = `The connection to the game file server timed out. ${CLIENT_CONNECTION_GUIDANCE}`;
const CLIENT_CONNECTION_RESET_ERROR_MESSAGE = `The connection to the game file server was interrupted. ${CLIENT_CONNECTION_GUIDANCE}`;
const CLIENT_GENERIC_CONNECTION_ERROR_MESSAGE = `Could not connect to the game file servers. ${CLIENT_CONNECTION_GUIDANCE}`;
const CLIENT_PATH_ERROR_MESSAGE =
  "The configured game folder is invalid. Open Launcher Settings and re-select the folder containing the game files, then try again.";
const PATCH_SCAN_PERCENT = 25;

export function formatClientUpdateError(error: unknown): string {
  const message =
    error instanceof Error
      ? error.message
      : typeof error === "string"
        ? error
        : error && typeof error === "object" && "message" in error
          ? String(error.message)
          : "";
  const normalized = message.trim();
  const lower = normalized.toLowerCase();

  if (
    /err_content_length_mismatch|size mismatch|exceeded expected size/.test(
      lower,
    )
  ) {
    return "The game file download was incomplete or had an unexpected size. Retry the file check to download it again.";
  }
  if (/\benospc\b/.test(lower)) {
    return "There is not enough free disk space to update the game files. Free space on the game drive, then try again.";
  }
  if (/\beperm\b|\beacces\b|access denied|permission denied/.test(lower)) {
    return "The launcher could not write to the game folder. Close the game and check that your account can write to the selected folder, then try again.";
  }
  if (/\benoent\b/.test(lower)) {
    return "A file or folder needed to update the game could not be found. Check the selected game folder in Launcher Settings, then retry the file check.";
  }

  if (/err_name_not_resolved|enotfound|eai_again|dns/.test(lower)) {
    return CLIENT_DNS_ERROR_MESSAGE;
  }

  if (
    /err_internet_disconnected|err_network_changed|enetunreach|ehostunreach|offline|unreachable/.test(
      lower,
    )
  ) {
    return CLIENT_OFFLINE_ERROR_MESSAGE;
  }

  if (/err_connection_timed_out|etimedout|timed out|timeout/.test(lower)) {
    return CLIENT_TIMEOUT_ERROR_MESSAGE;
  }

  if (
    /err_connection_(?:reset|closed|refused|aborted)|econnreset|econnrefused|econnaborted|fetch failed|network|socket|certificate|tls|proxy/.test(
      lower,
    )
  ) {
    return CLIENT_CONNECTION_RESET_ERROR_MESSAGE;
  }

  if (!normalized) {
    return CLIENT_GENERIC_CONNECTION_ERROR_MESSAGE;
  }

  if (
    /configured game path is not an absolute windows folder path|game path is empty|game folder is invalid/.test(
      lower,
    )
  ) {
    return CLIENT_PATH_ERROR_MESSAGE;
  }

  const httpStatus = normalized.match(/\bHTTP\s+(\d{3})\b/i)?.[1];
  if (httpStatus) {
    return `The game file server returned HTTP ${httpStatus}. ${CLIENT_CONNECTION_GUIDANCE}`;
  }

  return normalized;
}

export type ClientUpdateState = {
  status: "idle" | "checking" | "patching";
  operation: "patching" | "repairing" | "entering-realm";
  stage: string;
  percent: number;
  currentFile: string;
  fileNumber: number;
  total: number;
};

export const CLIENT_UPDATE_STAGES = {
  preparing: "Preparing",
  verifying: "Verifying",
  scanning: "Scanning",
  patching: "Patching",
  repairing: "Repairing",
  installing: "Installing",
} as const;

function canonicalizeClientUpdateStage(stage: string): string {
  const normalized = stage
    .trim()
    .replace(/[.…]+$/u, "")
    .replace(/\s+files?$/i, "")
    .trim()
    .toLowerCase();

  switch (normalized) {
    case "preparing":
      return CLIENT_UPDATE_STAGES.preparing;
    case "verifying":
      return CLIENT_UPDATE_STAGES.verifying;
    case "scanning":
      return CLIENT_UPDATE_STAGES.scanning;
    case "patching":
      return CLIENT_UPDATE_STAGES.patching;
    case "repairing":
      return CLIENT_UPDATE_STAGES.repairing;
    case "installing":
      return CLIENT_UPDATE_STAGES.installing;
    default:
      return stage;
  }
}

const idleUpdateState = (): ClientUpdateState => ({
  status: "idle",
  operation: "patching",
  stage: "",
  percent: 0,
  currentFile: "",
  fileNumber: 0,
  total: 0,
});

/**
 * Keeps the renderer's progress state independent from React's render timing.
 * A client operation can be retried in an elevated worker after Windows
 * denies a write. That worker repeats the initial stage and verification
 * events, but it is still the same user operation and must not reset the
 * visible progress back to zero.
 */
export class ClientUpdateProgressTracker {
  private state: ClientUpdateState;
  private activeStage: "installing" | "patching" = "installing";
  private patchScanPercent = 0;
  private patchDownloadsStarted = false;
  private totalFiles = 0;
  private totalBytes = 0;
  private plannedFiles = 0;
  private completedFiles = 0;
  private readonly fileBytes = new Map<string, number>();
  private readonly fileSizes = new Map<string, number>();
  private readonly completedFileNames = new Set<string>();
  private hasSeenStage = false;
  private lastStage = "";
  private verificationCompleted = false;
  private downloadStarted = false;
  private suppressRetryVerification = false;

  public constructor(
    private readonly operation: ClientUpdateState["operation"],
    private readonly preflightWasReady: boolean,
  ) {
    this.state = {
      ...idleUpdateState(),
      operation,
      status: "checking",
    };
  }

  public handle(
    message: ClientFileDownloadEvent,
  ): ClientUpdateState | undefined {
    if (message.event === "stage") {
      const isElevatedRetry =
        this.hasSeenStage &&
        message.data.stage === "Installing" &&
        (this.lastStage === "Installing" ||
          this.verificationCompleted ||
          this.downloadStarted ||
          this.preflightWasReady);
      this.hasSeenStage = true;
      this.lastStage = message.data.stage;

      if (isElevatedRetry) {
        this.suppressRetryVerification = true;
        return undefined;
      }

      this.suppressRetryVerification = false;
      this.activeStage =
        message.data.stage === CLIENT_UPDATE_STAGES.patching
          ? "patching"
          : "installing";
      this.resetDownloadProgress();
      return this.replaceState({
        // Installing begins with live-file verification. Keep the verification
        // state visible until a real download or Blackthorn scan starts.
        status:
          message.data.stage === CLIENT_UPDATE_STAGES.patching
            ? "patching"
            : "checking",
        stage: message.data.stage,
        percent: this.activeStage === "patching" ? 50 : 0,
        currentFile: "",
        fileNumber: 0,
        total: 0,
      });
    }

    if (message.event === "verification") {
      if (this.suppressRetryVerification) return undefined;
      const percent =
        message.data.totalFiles > 0
          ? Math.min(
              100,
              Math.floor(
                (message.data.checkedFiles / message.data.totalFiles) * 100,
              ),
            )
          : 0;
      if (
        message.data.phase === "verifying" &&
        message.data.totalFiles > 0 &&
        message.data.checkedFiles >= message.data.totalFiles
      )
        this.verificationCompleted = true;
      return this.replaceState({
        status: "checking",
        stage:
          message.data.phase === "manifests"
            ? CLIENT_UPDATE_STAGES.preparing
            : CLIENT_UPDATE_STAGES.verifying,
        percent,
        currentFile:
          message.data.currentFile ||
          (message.data.phase === "manifests" ? "Preparing..." : ""),
        fileNumber: message.data.checkedFiles,
        total: message.data.totalFiles,
      });
    }

    if (message.event === "scanning") {
      this.suppressRetryVerification = false;
      this.activeStage = "patching";
      this.patchScanPercent =
        message.data.total > 0
          ? Math.min(
              100,
              Math.floor((message.data.fileNumber / message.data.total) * 100),
            )
          : 0;
      return this.replaceState({
        status: "patching",
        stage: CLIENT_UPDATE_STAGES.scanning,
        percent: this.overallPercent(0),
        currentFile: message.data.file,
        fileNumber: message.data.fileNumber,
        total: message.data.total,
      });
    }

    if (message.event === "download-plan") {
      this.suppressRetryVerification = false;
      this.plannedFiles = Math.max(0, message.data.files);
      this.totalFiles = this.plannedFiles;
      this.totalBytes = Math.max(0, message.data.totalBytes);
      this.resetFileProgress();

      if (this.activeStage === "patching")
        this.patchDownloadsStarted = this.plannedFiles > 0;

      if (this.plannedFiles === 0) {
        // A repair with no missing files is complete. For the install path the
        // operation may still continue into the Blackthorn patch stage, so do
        // not replace its current verification state with a misleading 0%.
        if (this.operation === "repairing" || this.activeStage === "patching")
          return this.replaceState({
            status: "patching",
            stage:
              this.activeStage === "patching"
                ? CLIENT_UPDATE_STAGES.patching
                : CLIENT_UPDATE_STAGES.repairing,
            percent: 100,
            currentFile: "",
            fileNumber: 0,
            total: 0,
          });
        return undefined;
      }

      return this.replaceState({
        status: "patching",
        stage:
          this.activeStage === "patching"
            ? CLIENT_UPDATE_STAGES.patching
            : this.operation === "repairing"
              ? CLIENT_UPDATE_STAGES.repairing
              : CLIENT_UPDATE_STAGES.installing,
        percent: this.overallPercent(0),
        currentFile: "",
        fileNumber: 0,
        total: this.plannedFiles,
      });
    }

    if (message.event === "started") {
      // Normally download-plan arrives first. Recover gracefully if a status
      // poll misses that structural event rather than dropping all progress.
      this.suppressRetryVerification = false;
      this.downloadStarted = true;
      if (this.activeStage === "patching") this.patchDownloadsStarted = true;
      this.totalFiles = Math.max(this.totalFiles, message.data.total);
      this.plannedFiles = Math.max(this.plannedFiles, message.data.total);
      this.fileSizes.set(
        message.data.file,
        Math.max(0, message.data.contentLength),
      );
      this.fileBytes.set(message.data.file, 0);
      this.completedFileNames.delete(message.data.file);
      const stage =
        message.data.stage ??
        (this.activeStage === "patching"
          ? CLIENT_UPDATE_STAGES.patching
          : this.operation === "repairing"
            ? CLIENT_UPDATE_STAGES.repairing
            : CLIENT_UPDATE_STAGES.installing);
      return this.replaceState({
        status: "patching",
        stage,
        percent: this.overallPercent(),
        currentFile: message.data.file,
        fileNumber: message.data.fileNumber,
        total: message.data.total,
      });
    }

    if (message.event === "progress") {
      this.downloadStarted = true;
      const contentLength = Math.max(0, message.data.contentLength);
      this.fileSizes.set(message.data.file, contentLength);
      this.fileBytes.set(
        message.data.file,
        Math.min(contentLength, Math.max(0, message.data.downloaded)),
      );
      return this.replaceState({
        status: "patching",
        stage:
          this.activeStage === "patching"
            ? CLIENT_UPDATE_STAGES.patching
            : this.operation === "repairing"
              ? CLIENT_UPDATE_STAGES.repairing
              : CLIENT_UPDATE_STAGES.installing,
        percent: this.overallPercent(),
        currentFile: message.data.file,
      });
    }

    if (message.event === "finished") {
      this.totalFiles = Math.max(this.totalFiles, message.data.total);
      this.plannedFiles = Math.max(this.plannedFiles, message.data.total);
      if (this.activeStage === "patching") this.patchDownloadsStarted = true;
      const contentLength = Math.max(0, message.data.contentLength);
      if (contentLength > 0)
        this.fileSizes.set(message.data.file, contentLength);
      if (
        message.data.success &&
        !this.completedFileNames.has(message.data.file)
      ) {
        this.completedFileNames.add(message.data.file);
        this.completedFiles++;
        const size = this.fileSizes.get(message.data.file);
        if (size !== undefined) this.fileBytes.set(message.data.file, size);
      }
      return this.replaceState({ percent: this.overallPercent() });
    }

    return undefined;
  }

  private resetDownloadProgress(): void {
    this.totalFiles = 0;
    this.totalBytes = 0;
    this.plannedFiles = 0;
    this.completedFiles = 0;
    this.patchScanPercent = 0;
    this.patchDownloadsStarted = false;
    this.downloadStarted = false;
    this.resetFileProgress();
  }

  private resetFileProgress(): void {
    this.fileBytes.clear();
    this.fileSizes.clear();
    this.completedFileNames.clear();
    this.completedFiles = 0;
  }

  private patchPercent(): number {
    // Keep a fallback for older helpers that may omit the download plan while
    // still reporting started/progress or finished events with file sizes.
    let totalBytes = this.totalBytes;
    if (totalBytes <= 0) {
      for (const size of this.fileSizes.values()) totalBytes += size;
    }
    if (totalBytes > 0) {
      let received = 0;
      for (const bytes of this.fileBytes.values()) received += bytes;
      return Math.min(100, Math.floor((received / totalBytes) * 100));
    }
    return this.totalFiles > 0
      ? Math.floor((this.completedFiles / this.totalFiles) * 100)
      : 0;
  }

  private overallPercent(stagePercent = this.patchPercent()): number {
    if (this.operation === "repairing") return stagePercent;
    if (this.activeStage !== "patching") return Math.floor(stagePercent / 2);
    if (!this.patchDownloadsStarted)
      return (
        50 + Math.floor((this.patchScanPercent * PATCH_SCAN_PERCENT) / 100)
      );
    return (
      50 +
      PATCH_SCAN_PERCENT +
      Math.floor((stagePercent * (50 - PATCH_SCAN_PERCENT)) / 100)
    );
  }

  private replaceState(changes: Partial<ClientUpdateState>): ClientUpdateState {
    this.state = {
      ...this.state,
      operation: this.operation,
      ...changes,
      ...(changes.stage !== undefined
        ? { stage: canonicalizeClientUpdateStage(changes.stage) }
        : {}),
    };
    return this.state;
  }
}

export function useCheckForClientUpdates() {
  const livePreflightGeneration = useRef(0);
  // A startup preflight and a user retry can otherwise issue two native
  // commands for the same game path. Keep one authoritative request alive and
  // let every caller observe that same result.
  const livePreflightRequest = useRef<Promise<LiveClientPreflight> | null>(
    null,
  );
  // Progress is delivered over a separate Electron event channel from the
  // check_live_client() response. Once the response has completed, late
  // progress notifications belong to that finished check and must not put the
  // UI back into the checking state.
  const livePreflightInFlight = useRef(false);
  const [liveClientPreflight, setLiveClientPreflight] =
    useState<LiveClientPreflightState>({
      status: "idle",
      needsInstall: false,
      needsLiveRepair: false,
      missingFiles: 0,
      presentFiles: 0,
      totalFiles: 0,
      cachedFiles: 0,
      phase: "preparing",
      checkedFiles: 0,
      currentFile: "",
      error: "",
    });
  const [clientUpdateState, setClientUpdateState] =
    useState<ClientUpdateState>(idleUpdateState);

  useListen(
    "client-preflight-progress",
    (event: {
      payload?: {
        phase?: "manifests" | "verifying";
        checkedFiles?: number;
        totalFiles?: number;
        currentFile?: string;
      };
    }) => {
      if (!livePreflightInFlight.current) return;

      const progress = event.payload;
      if (
        !progress ||
        typeof progress.checkedFiles !== "number" ||
        typeof progress.totalFiles !== "number"
      )
        return;

      const checkedFiles =
        progress.phase === "manifests" ? 0 : (progress.checkedFiles ?? 0);
      const totalFiles =
        progress.phase === "manifests" ? 0 : (progress.totalFiles ?? 0);

      const terminal =
        progress.phase === "verifying" &&
        progress.totalFiles > 0 &&
        progress.checkedFiles >= progress.totalFiles;

      setLiveClientPreflight((previous) => {
        // The terminal progress notification and the invoke() response use
        // separate Electron IPC deliveries. The notification can arrive
        // after checkLiveClient has already applied the completed result;
        // never regress a terminal state back to "checking" in that case.
        if (
          terminal &&
          (previous.status === "ready" ||
            previous.status === "needs_install" ||
            previous.status === "error")
        )
          return previous;

        return {
          ...previous,
          status: "checking",
          error: "",
          phase: progress.phase === "manifests" ? "preparing" : "verifying",
          checkedFiles,
          totalFiles,
          currentFile:
            progress.currentFile ||
            (progress.phase === "manifests" ? "Preparing..." : ""),
        };
      });
    },
  );

  const checkLiveClient = async (): Promise<LiveClientPreflight> => {
    if (livePreflightRequest.current) return livePreflightRequest.current;

    const generation = ++livePreflightGeneration.current;
    livePreflightInFlight.current = true;
    const request = (async () => {
      setLiveClientPreflight((previous) => ({
        ...previous,
        status: "checking",
        phase: "preparing",
        checkedFiles: 0,
        totalFiles: 0,
        currentFile: "Preparing...",
        error: "",
      }));
      try {
        const result = await invoke<LiveClientPreflight>("check_live_client");
        if (generation !== livePreflightGeneration.current) return result;
        setLiveClientPreflight({
          ...result,
          cachedFiles: result.cachedFiles ?? 0,
          status: result.needsInstall ? "needs_install" : "ready",
          phase: "verifying",
          checkedFiles: result.totalFiles,
          currentFile: "",
          error: "",
        });
        return result;
      } catch (error) {
        if (generation !== livePreflightGeneration.current) throw error;
        const message = formatClientUpdateError(error);
        setLiveClientPreflight((previous) => ({
          ...previous,
          status: "error",
          error: message,
        }));
        throw new Error(message);
      } finally {
        livePreflightInFlight.current = false;
        livePreflightRequest.current = null;
      }
    })();
    livePreflightRequest.current = request;
    return request;
  };

  const markLiveClientReady = () => {
    setLiveClientPreflight((previous) => ({
      ...previous,
      status: "ready",
      needsInstall: false,
      needsLiveRepair: false,
      missingFiles: 0,
      phase: "verifying",
      checkedFiles: previous.totalFiles,
      currentFile: "",
      error: "",
    }));
  };

  const markLiveRepairReady = () => {
    setLiveClientPreflight((previous) => ({
      ...previous,
      status: "ready",
      needsInstall: false,
      needsLiveRepair: false,
      missingFiles: 0,
      phase: "verifying",
      checkedFiles: previous.totalFiles,
      currentFile: "",
      error: "",
    }));
  };

  const checkForClientUpdates = async (
    options: {
      operation?: "patching" | "repairing" | "entering-realm";
    } = {},
  ): Promise<void> => {
    const operation = options.operation ?? "patching";
    // Repair Game Files is already gated by the live-client preflight. Keep
    // its UI in the repair/progress state while the backend prepares and
    // scans its manifests instead of flashing a second verification state
    // between the live and Blackthorn stages.
    setClientUpdateState({
      ...idleUpdateState(),
      operation,
      status: "checking",
    });
    setLiveClientPreflight((previous) => ({
      ...previous,
      error: "",
    }));

    const onEvent = new Channel<ClientFileDownloadEvent>();
    let resolveEventsComplete!: () => void;
    const eventsComplete = new Promise<void>((resolve) => {
      resolveEventsComplete = resolve;
    });
    const progressTracker = new ClientUpdateProgressTracker(
      operation,
      operation === "repairing" &&
        (liveClientPreflight.status === "ready" ||
          liveClientPreflight.status === "needs_install"),
    );

    onEvent.onmessage = (message) => {
      if (message.event === "complete") {
        resolveEventsComplete();
        return;
      }
      const nextState = progressTracker.handle(message);
      if (nextState) setClientUpdateState(nextState);
    };

    try {
      await onEvent.waitUntilReady();
      const mode =
        operation === "entering-realm"
          ? "entering-realm"
          : operation === "repairing"
            ? "repairing"
            : "installing";
      const result = await invoke<ClientUpdateResult>("client_update", {
        channelId: onEvent.id,
        mode,
      });
      if (hasElectronHost()) await eventsComplete;
      if (
        result &&
        "status" in result &&
        result.status === "live-repair-required"
      ) {
        setLiveClientPreflight((previous) => ({
          ...previous,
          status: "needs_install",
          needsInstall: true,
          needsLiveRepair: true,
          missingFiles: result.missingFiles,
          presentFiles: result.presentFiles,
          totalFiles: result.totalFiles,
          phase: "verifying",
          checkedFiles: result.totalFiles,
          currentFile: "",
        }));
        throw new Error(LIVE_REPAIR_REQUIRED_MESSAGE);
      }
      if (operation === "repairing") markLiveRepairReady();
      else markLiveClientReady();
    } catch (error) {
      const message = formatClientUpdateError(error);
      if (
        !(
          operation === "entering-realm" &&
          message === LIVE_REPAIR_REQUIRED_MESSAGE
        )
      ) {
        setLiveClientPreflight((previous) => ({
          ...previous,
          status: "error",
          error: message,
        }));
      }
      console.error("[ClientUpdate] update failed:", error);
      throw new Error(message);
    } finally {
      onEvent.dispose();
      setClientUpdateState(idleUpdateState());
    }
  };

  return {
    checkForClientUpdates,
    checkLiveClient,
    liveClientPreflight,
    markLiveClientReady,
    clientUpdateState,
  };
}
