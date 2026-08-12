import { useState } from "react";
import { Channel } from "../runtime/progress";
import { invoke } from "../runtime";

export type LiveClientPreflight = {
  needsInstall: boolean;
  needsLiveRepair: boolean;
  missingFiles: number;
  blackthornMissingFiles: number;
  presentFiles: number;
  totalFiles: number;
};

export type LiveClientPreflightState = LiveClientPreflight & {
  status: "idle" | "checking" | "ready" | "needs_install" | "error";
};

type ClientFileDownloadEvent =
  | { event: "stage"; data: { stage: string } }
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
  const [liveClientPreflight, setLiveClientPreflight] =
    useState<LiveClientPreflightState>({
      status: "idle",
      needsInstall: false,
      needsLiveRepair: false,
      missingFiles: 0,
      blackthornMissingFiles: 0,
      presentFiles: 0,
      totalFiles: 0,
    });
  const [clientUpdateState, setClientUpdateState] =
    useState<ClientUpdateState>(idleUpdateState);

  const checkLiveClient = async (): Promise<LiveClientPreflight> => {
    setLiveClientPreflight((previous) => ({
      ...previous,
      status: "checking",
    }));
    try {
      const result = await invoke<LiveClientPreflight>("check_live_client");
      setLiveClientPreflight({
        ...result,
        status: result.needsInstall ? "needs_install" : "ready",
      });
      return result;
    } catch (error) {
      setLiveClientPreflight((previous) => ({
        ...previous,
        status: "error",
      }));
      throw error;
    }
  };

  const markLiveClientReady = () => {
    setLiveClientPreflight((previous) => ({
      ...previous,
      status: "ready",
      needsInstall: false,
      needsLiveRepair: false,
      missingFiles: 0,
      blackthornMissingFiles: 0,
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
    const progressStatus = operation === "repairing" ? "patching" : "checking";
    setClientUpdateState({
      ...idleUpdateState(),
      operation,
      status: progressStatus,
    });

    const onEvent = new Channel<ClientFileDownloadEvent>();
    let completedFiles = 0;
    let totalFiles = 0;
    let completedBytes = 0;
    let totalBytes = 0;
    let currentFileBytes = 0;
    let plannedFiles = 0;
    let activeStage: "installing" | "patching" = "installing";

    const patchPercent = (downloadedBytes = 0): number => {
      if (totalBytes > 0) {
        const received = completedBytes + Math.max(0, downloadedBytes);
        return Math.min(100, Math.floor((received / totalBytes) * 100));
      }
      return totalFiles > 0
        ? Math.floor((completedFiles / totalFiles) * 100)
        : 0;
    };

    // The combined updater has two download stages. Treat them as one
    // monotonic repair operation so the second stage starts at 50% instead
    // of resetting the visible progress bar to 0%.
    const overallPercent = (stagePercent = patchPercent()): number =>
      activeStage === "patching"
        ? 50 + Math.floor(stagePercent / 2)
        : Math.floor(stagePercent / 2);

    onEvent.onmessage = (message) => {
      if (message.event === "stage") {
        activeStage =
          message.data.stage === "Patching" ? "patching" : "installing";
        completedFiles = 0;
        completedBytes = 0;
        totalFiles = 0;
        totalBytes = 0;
        plannedFiles = 0;
        setClientUpdateState((previous) => ({
          ...previous,
          status: progressStatus,
          operation,
          stage: message.data.stage,
          percent: activeStage === "patching" ? 50 : 0,
          currentFile: "",
          fileNumber: 0,
          total: 0,
        }));
      } else if (message.event === "scanning") {
        activeStage = "patching";
        setClientUpdateState({
          status: progressStatus,
          operation,
          stage: "Patching",
          percent: 50,
          currentFile: message.data.file,
          fileNumber: message.data.fileNumber,
          total: message.data.total,
        });
      } else if (message.event === "download-plan") {
        plannedFiles = message.data.files;
        totalFiles = message.data.files;
        totalBytes = message.data.totalBytes;
        if (activeStage === "patching" && message.data.files === 0) {
          setClientUpdateState((previous) => ({
            ...previous,
            percent: 100,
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
      await invoke("client_update", { channelId: onEvent.id });
      markLiveClientReady();
    } catch (error) {
      console.error("[ClientUpdate] update failed:", error);
      throw error;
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
