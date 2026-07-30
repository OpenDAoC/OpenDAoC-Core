import { useState } from "react";
import { Channel } from "../runtime/progress";
import { invoke } from "../runtime";

type ClientFileDownloadEvent =
  | {
      event: "scanning";
      data: {
        file: string;
        fileNumber: number;
        total: number;
      };
    }
  | {
      event: "download-plan";
      data: {
        files: number;
        totalBytes: number;
      };
    }
  | {
      event: "started";
      data: {
        file: string;
        fileNumber: number;
        total: number;
        contentLength: number;
      };
    }
  | {
      event: "progress";
      data: {
        file: string;
        downloaded: number;
        contentLength: number;
      };
    }
  | {
      event: "finished";
      data: {
        success: boolean;
      };
    };

export type ClientUpdateState = {
  status: "idle" | "checking" | "patching";
  percent: number;
  currentFile: string;
  fileNumber: number;
  total: number;
};

export function useCheckForClientUpdates() {
  const [clientUpdateState, setClientUpdateState] = useState<ClientUpdateState>(
    {
      status: "idle",
      percent: 0,
      currentFile: "",
      fileNumber: 0,
      total: 0,
    },
  );

  const checkForClientUpdates = async (): Promise<void> => {
    setClientUpdateState({
      status: "checking",
      percent: 0,
      currentFile: "",
      fileNumber: 0,
      total: 0,
    });

    const onEvent = new Channel<ClientFileDownloadEvent>();
    let completedFiles = 0;
    let totalFiles = 0;
    let completedBytes = 0;
    let totalBytes = 0;
    let currentFileBytes = 0;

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
      if (message.event === "scanning") {
        setClientUpdateState({
          status: "checking",
          percent:
            message.data.total > 0
              ? Math.floor((message.data.fileNumber / message.data.total) * 100)
              : 0,
          currentFile: message.data.file,
          fileNumber: message.data.fileNumber,
          total: message.data.total,
        });
      } else if (message.event === "download-plan") {
        totalFiles = message.data.files;
        totalBytes = message.data.totalBytes;
      } else if (message.event === "started") {
        totalFiles = message.data.total;
        currentFileBytes = message.data.contentLength;
        setClientUpdateState({
          status: "patching",
          percent: patchPercent(),
          currentFile: message.data.file,
          fileNumber: message.data.fileNumber,
          total: message.data.total,
        });
      } else if (message.event === "progress") {
        setClientUpdateState((prev) => ({
          ...prev,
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
        setClientUpdateState((prev) => ({
          ...prev,
          percent: patchPercent(),
        }));
      }
    };

    try {
      await onEvent.waitUntilReady();
      await invoke("client_update", { channelId: onEvent.id });
    } catch (e) {
      console.error("[ClientUpdate] update failed:", e);
      throw e;
    } finally {
      onEvent.dispose();
      setClientUpdateState({
        status: "idle",
        percent: 0,
        currentFile: "",
        fileNumber: 0,
        total: 0,
      });
    }
  };

  return {
    checkForClientUpdates,
    clientUpdateState,
  };
}
