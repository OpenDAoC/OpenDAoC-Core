import { useState } from "react";
import { Channel, invoke } from "@tauri-apps/api/core";

type ClientFileDownloadEvent =
  | {
      event: "stage";
      data: {
        stage: string;
      };
    }
  | {
      event: "started";
      data: {
        file: String;
        fileNumber: number;
        total: number;
        contentLength: number;
        stage: string;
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
  stage: string;
  percent: number;
  currentFile: string;
  fileNumber: number;
  total: number;
};

export function useCheckForClientUpdates() {
  const [clientUpdateState, setClientUpdateState] = useState<ClientUpdateState>(
    {
      status: "idle",
      stage: "",
      percent: 0,
      currentFile: "",
      fileNumber: 0,
      total: 0,
    },
  );

  const checkForClientUpdates = async (): Promise<void> => {
    setClientUpdateState({
      status: "checking",
      stage: "",
      percent: 0,
      currentFile: "",
      fileNumber: 0,
      total: 0,
    });

    const onEvent = new Channel<ClientFileDownloadEvent>();
    let completedFiles = 0;
    let totalFiles = 0;
    let activeStage = "";

    onEvent.onmessage = (message) => {
      if (message.event === "stage") {
        activeStage = message.data.stage;
        completedFiles = 0;
        totalFiles = 0;
        setClientUpdateState((prev) => ({
          ...prev,
          status: "checking",
          stage: activeStage,
          percent: 0,
          currentFile: "",
          fileNumber: 0,
          total: 0,
        }));
      } else if (message.event === "started") {
        if (message.data.stage !== activeStage) {
          activeStage = message.data.stage;
          completedFiles = 0;
        }
        totalFiles = message.data.total;
        setClientUpdateState({
          status: "patching",
          stage: activeStage,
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
          stage: activeStage,
          percent:
            totalFiles > 0
              ? Math.floor((completedFiles / totalFiles) * 100)
              : 0,
        }));
      }
    };

    try {
      await invoke("client_update", { onEvent });
    } catch (e) {
      console.error("[ClientUpdate] update failed:", e);
      throw e;
    } finally {
      setClientUpdateState({
        status: "idle",
        stage: "",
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
