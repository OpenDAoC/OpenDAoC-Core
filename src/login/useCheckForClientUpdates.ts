import { useState } from "react";
import { Channel, invoke } from "@tauri-apps/api/core";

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
  const [liveClientPreflight, setLiveClientPreflight] =
    useState<LiveClientPreflightState>({
      status: "idle",
      needsInstall: false,
      missingFiles: 0,
      blackthornMissingFiles: 0,
      presentFiles: 0,
      totalFiles: 0,
    });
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

  const checkLiveClient = async (): Promise<LiveClientPreflight> => {
    setLiveClientPreflight({
      status: "checking",
      needsInstall: false,
      missingFiles: 0,
      blackthornMissingFiles: 0,
      presentFiles: 0,
      totalFiles: 0,
    });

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
    }));
  };

  const runClientUpdate = async (command: "client_update" | "install_game") => {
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
    const installMode = command === "install_game";

    onEvent.onmessage = (message) => {
      if (message.event === "stage") {
        activeStage = message.data.stage;
        completedFiles = 0;
        totalFiles = 0;
        setClientUpdateState((prev) => ({
          ...prev,
          // A stage event only means that manifest preparation or
          // verification has started. Switch to the progress bar only after
          // the backend reports the first actual file download.
          status: "checking",
          stage: "",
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
        const displayStage = installMode ? "Installing" : "Patching";
        setClientUpdateState({
          status: "patching",
          stage: displayStage,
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
          stage: installMode ? "Installing" : "Patching",
          percent:
            totalFiles > 0
              ? Math.floor((completedFiles / totalFiles) * 100)
              : 0,
        }));
      }
    };

    try {
      await invoke(command, { onEvent });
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

  const checkForClientUpdates = async (): Promise<void> => {
    await runClientUpdate("client_update");
  };

  const installGame = async (): Promise<void> => {
    await runClientUpdate("install_game");
  };

  return {
    checkLiveClient,
    liveClientPreflight,
    markLiveClientReady,
    checkForClientUpdates,
    installGame,
    clientUpdateState,
  };
}
