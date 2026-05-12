import { useState } from "react";
import { Channel, invoke } from "@tauri-apps/api/core";

type ClientFileDownloadEvent =
  | {
      event: "started";
      data: {
        file: String;
        file_number: number;
        total: number;
        content_length: number;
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

export function useCheckForClientUpdates() {
  const [clientUpdateProgress, setClientUpdateProgress] = useState<{
    patching: boolean;
    percent: number;
  }>({ patching: true, percent: 0 });

  const checkForClientUpdates = async (): Promise<void> => {
    const onEvent = new Channel<ClientFileDownloadEvent>();
    onEvent.onmessage = (message) => {
      console.log(`got download event ${message.event}`);
    };

    invoke("client_update", { onEvent });
  };

  return {
    checkForClientUpdates,
    clientUpdateProgress,
  };
}
