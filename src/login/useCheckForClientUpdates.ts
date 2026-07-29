import { useState } from "react";
import { Channel } from "../runtime/progress";
import { invoke } from "../runtime";

type ClientFileDownloadEvent =
  | {
      event: "started";
      data: {
        file: String;
        fileNumber: number;
        total: number;
        contentLength: number;
      };
    }
  | {
      event: "progress";
      data: {
        downloaded: number;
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

    onEvent.onmessage = (message) => {
      if (message.event === "started") {
        totalFiles = message.data.total;
        setClientUpdateState({
          status: "patching",
          percent:
            totalFiles > 0
              ? Math.floor((completedFiles / totalFiles) * 100)
              : 0,
          currentFile: message.data.file as string,
          fileNumber: message.data.fileNumber,
          total: message.data.total,
        });
      } else if (message.event === "finished") {
        if (message.data.success) completedFiles++;
        setClientUpdateState((prev) => ({
          ...prev,
          percent:
            totalFiles > 0
              ? Math.floor((completedFiles / totalFiles) * 100)
              : 0,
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
