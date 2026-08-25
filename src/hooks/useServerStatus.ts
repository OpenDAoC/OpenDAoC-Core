import { useEffect, useState } from "react";
import { httpGet } from "../http/http";

export interface ServerStats {
  Albion?: number;
  Midgard?: number;
  Hibernia?: number;
  Total?: number;
  Timestamp?: string;
  status?: string;
  accessState?: "online" | "staff_only";
  privLevel?: number;
  isGm?: boolean;
  loaded?: boolean;
}

export const SERVER_STATUS_POLL_MS = 30000;

export function useServerStatus(isPlayerInGame = false) {
  const [serverStats, setServerStats] = useState<ServerStats>({
    loaded: false,
  });

  useEffect(() => {
    if (isPlayerInGame) return;

    let isMounted = true;
    let activeController: AbortController | null = null;
    const checkStatus = async () => {
      const controller = new AbortController();
      activeController = controller;
      const timeout = setTimeout(() => controller.abort(), 4000);
      try {
        const response = await httpGet("stats", { signal: controller.signal });
        if (isMounted) setServerStats({ ...response, loaded: true });
      } catch (E) {
        if (controller.signal.aborted || !isMounted) return;
        console.log("error server status", E);
        setServerStats({ status: "Offline", loaded: true });
      } finally {
        clearTimeout(timeout);
        if (activeController === controller) activeController = null;
      }
    };
    void checkStatus();
    const interval = setInterval(checkStatus, SERVER_STATUS_POLL_MS);
    return () => {
      isMounted = false;
      activeController?.abort();
      clearInterval(interval);
    };
  }, [isPlayerInGame]);

  return { serverStats };
}
