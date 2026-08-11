import { useState } from "react";
import { Channel } from "../runtime/progress";
import { invoke } from "../runtime";

export type LiveClientPreflight = {
  needsInstall: boolean;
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
  operation: "patching" | "repairing";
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
      missingFiles: 0,
      blackthornMissingFiles: 0,
    }));
  };

  const checkForClientUpdates = async (
    options: {
      operation?: "patching" | "repairing";
    } = {},
  ): Promise<void> => {
    const operation = options.operation ?? "patching";
    setClientUpdateState({
      ...idleUpdateState(),
      operation,
      status: "checking",
    });

    const onEvent = new Channel<ClientFileDownloadEvent>();
    let completedFiles = 0;
    let totalFiles = 0;
    let completedBytes = 0;
    let totalBytes = 0;
    let currentFileBytes = 0;
    let plannedFiles = 0;

    const patchPercent = (downloadedBytes = 0): number => {
      if (totalBytes > 0) {
        const received = completedBytes + Math.max(0, downloadedBytes);
        return Math.min(100, Math.floor((received / totalBytes) * 100));
      }
      return totalFiles > 0
        ? Math.floor((completedFiles / totalFiles) * 100)
        : 0;
    };

    onEvent.onmessage = (message) => {
      if (message.event === "stage") {
        completedFiles = 0;
        completedBytes = 0;
        totalFiles = 0;
        totalBytes = 0;
        plannedFiles = 0;
        setClientUpdateState((previous) => ({
          ...previous,
          status: "checking",
          operation,
          stage: message.data.stage,
          percent: 0,
          currentFile: "",
          fileNumber: 0,
          total: 0,
        }));
      } else if (message.event === "scanning") {
        setClientUpdateState({
          status: "checking",
          operation,
          stage: "Patching",
          percent:
            message.data.total > 0
              ? Math.floor((message.data.fileNumber / message.data.total) * 100)
              : 0,
          currentFile: message.data.file,
          fileNumber: message.data.fileNumber,
          total: message.data.total,
        });
      } else if (message.event === "download-plan") {
        plannedFiles = message.data.files;
        totalFiles = message.data.files;
        totalBytes = message.data.totalBytes;
      } else if (message.event === "started") {
        // A patching progress bar represents an actual download, never just
        // manifest scanning. Both the live updater and Blackthorn patcher
        // emit a download-plan before they can emit started.
        if (plannedFiles === 0) return;
        totalFiles = message.data.total;
        currentFileBytes = message.data.contentLength;
        setClientUpdateState({
          status: "patching",
          operation,
          stage: message.data.stage ?? "Patching",
          percent: patchPercent(),
          currentFile: message.data.file,
          fileNumber: message.data.fileNumber,
          total: message.data.total,
        });
      } else if (message.event === "progress") {
        setClientUpdateState((previous) => ({
          ...previous,
          percent: patchPercent(
            Math.min(message.data.downloaded, message.data.contentLength),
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
          percent: patchPercent(),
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
