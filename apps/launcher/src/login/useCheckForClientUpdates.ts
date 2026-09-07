import { useRef, useState } from "react";
import { Channel } from "../runtime/progress";
import { invoke } from "../runtime";
import { useListen } from "../hooks/useListen";

export type LiveClientPreflight = {
  needsInstall: boolean;
  needsLiveRepair: boolean;
  needsPatching: boolean;
  missingFiles: number;
  blackthornMissingFiles: number;
  deletePendingFiles: number;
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

type ClientFileDownloadEvent =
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
  | { event: "finished"; data: { success: boolean } };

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

const idleUpdateState = (): ClientUpdateState => ({
  status: "idle",
  operation: "patching",
  stage: "",
  percent: 0,
  currentFile: "",
  fileNumber: 0,
  total: 0,
});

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
      needsPatching: false,
      missingFiles: 0,
      blackthornMissingFiles: 0,
      deletePendingFiles: 0,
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
      needsPatching: false,
      missingFiles: 0,
      blackthornMissingFiles: 0,
      deletePendingFiles: 0,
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
    // scans its manifests instead of flashing "Verifying files..." between
    // the live and Blackthorn stages.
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
    let completedFiles = 0;
    let totalFiles = 0;
    let completedBytes = 0;
    let totalBytes = 0;
    let currentFileBytes = 0;
    let plannedFiles = 0;
    let activeStage: "installing" | "patching" = "installing";
    let patchScanPercent = 0;
    let patchDownloadsStarted = false;

    const patchPercent = (downloadedBytes = 0): number => {
      if (totalBytes > 0) {
        const received = completedBytes + Math.max(0, downloadedBytes);
        return Math.min(100, Math.floor((received / totalBytes) * 100));
      }
      return totalFiles > 0
        ? Math.floor((completedFiles / totalFiles) * 100)
        : 0;
    };

    // Installing/launching can combine live files and Blackthorn files into
    // two stages. Repairing is deliberately live-client-only, so its live
    // download stage is the complete 0-100% operation.
    const overallPercent = (stagePercent = patchPercent()): number => {
      if (operation === "repairing") return stagePercent;
      if (activeStage !== "patching") return Math.floor(stagePercent / 2);

      // Patching has two distinct phases: first the launcher scans the
      // manifest, then it downloads the files that need replacing. Keep the
      // scan visible instead of making the button appear frozen at 50%.
      if (!patchDownloadsStarted)
        return 50 + Math.floor((patchScanPercent * PATCH_SCAN_PERCENT) / 100);

      return (
        50 +
        PATCH_SCAN_PERCENT +
        Math.floor((stagePercent * (50 - PATCH_SCAN_PERCENT)) / 100)
      );
    };

    onEvent.onmessage = (message) => {
      if (message.event === "stage") {
        activeStage =
          message.data.stage === "Patching" ? "patching" : "installing";
        completedFiles = 0;
        completedBytes = 0;
        totalFiles = 0;
        totalBytes = 0;
        plannedFiles = 0;
        patchScanPercent = 0;
        patchDownloadsStarted = false;
        setClientUpdateState((previous) => ({
          ...previous,
          // The Installing stage begins with live-file verification. Keep the
          // verification button visible until actual downloads or Blackthorn
          // scanning start.
          status: message.data.stage === "Patching" ? "patching" : "checking",
          operation,
          stage: message.data.stage,
          percent: activeStage === "patching" ? 50 : 0,
          currentFile: "",
          fileNumber: 0,
          total: 0,
        }));
      } else if (message.event === "verification") {
        const percent =
          message.data.totalFiles > 0
            ? Math.min(
                100,
                Math.floor(
                  (message.data.checkedFiles / message.data.totalFiles) * 100,
                ),
              )
            : 0;
        setClientUpdateState({
          status: "checking",
          operation,
          stage:
            message.data.phase === "manifests"
              ? "Preparing"
              : "Verifying Files",
          percent,
          currentFile:
            message.data.currentFile ||
            (message.data.phase === "manifests" ? "Preparing..." : ""),
          fileNumber: message.data.checkedFiles,
          total: message.data.totalFiles,
        });
      } else if (message.event === "scanning") {
        activeStage = "patching";
        patchScanPercent =
          message.data.total > 0
            ? Math.min(
                100,
                Math.floor(
                  (message.data.fileNumber / message.data.total) * 100,
                ),
              )
            : 0;
        setClientUpdateState({
          status: "patching",
          operation,
          stage: "Scanning Files",
          percent: overallPercent(0),
          currentFile: message.data.file,
          fileNumber: message.data.fileNumber,
          total: message.data.total,
        });
      } else if (message.event === "download-plan") {
        plannedFiles = message.data.files;
        totalFiles = message.data.files;
        totalBytes = message.data.totalBytes;
        if (activeStage === "patching") {
          patchDownloadsStarted = message.data.files > 0;
          setClientUpdateState((previous) => ({
            ...previous,
            stage: message.data.files > 0 ? "Patching" : previous.stage,
            percent: message.data.files === 0 ? 100 : overallPercent(0),
            currentFile: "",
          }));
        }
      } else if (message.event === "started") {
        // Both the live updater and Blackthorn patcher emit a download-plan
        // before they can emit started.
        if (plannedFiles === 0) return;
        totalFiles = message.data.total;
        currentFileBytes = message.data.contentLength;
        setClientUpdateState({
          status: "patching",
          operation,
          stage: message.data.stage ?? "Patching",
          percent: overallPercent(),
          currentFile: message.data.file,
          fileNumber: message.data.fileNumber,
          total: message.data.total,
        });
      } else if (message.event === "progress") {
        setClientUpdateState((previous) => ({
          ...previous,
          percent: overallPercent(
            patchPercent(
              Math.min(message.data.downloaded, message.data.contentLength),
            ),
          ),
          currentFile: message.data.file,
        }));
      } else if (message.event === "finished") {
        if (message.data.success) {
          completedFiles++;
          completedBytes += currentFileBytes;
        }
        setClientUpdateState((previous) => ({
          ...previous,
          percent: overallPercent(),
        }));
      }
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
          needsPatching: false,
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
