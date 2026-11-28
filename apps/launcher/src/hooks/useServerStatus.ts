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
  /** True when the status request itself failed (no reply from the API),
   *  as opposed to the API answering that the game server is offline. */
  unreachable?: boolean;
}

export const SERVER_STATUS_POLL_MS = 30000;
export const SERVER_STATUS_OFFLINE_POLL_MS = 5000;

export function useServerStatus(isPlayerInGame = false) {
  const [serverStats, setServerStats] = useState<ServerStats>({
    loaded: false,
  });

  useEffect(() => {
    if (isPlayerInGame) return;

    let isMounted = true;
    let disposed = false;
    let activeController: AbortController | null = null;
    let pollTimer: ReturnType<typeof setTimeout> | null = null;
    let lastPollStartedAt = 0;
    let pollOffline = false;

    const scheduleNextPoll = () => {
      if (!isMounted) return;

      const interval = pollOffline
        ? SERVER_STATUS_OFFLINE_POLL_MS
        : SERVER_STATUS_POLL_MS;
      const elapsed = Date.now() - lastPollStartedAt;
      const delay = Math.max(0, interval - elapsed);
      pollTimer = setTimeout(() => {
        pollTimer = null;
        void checkStatus();
      }, delay);
    };

    const checkStatus = async () => {
      lastPollStartedAt = Date.now();
      const controller = new AbortController();
      activeController = controller;
      const timeout = setTimeout(() => controller.abort(), 4000);
      try {
        const response = await httpGet("stats", { signal: controller.signal });
        pollOffline = response?.status === "Offline";
        if (isMounted) setServerStats({ ...response, loaded: true });
      } catch (E) {
        if (disposed || !isMounted) return;
        console.log("error server status", E);
        pollOffline = true;
        setServerStats({ status: "Offline", loaded: true, unreachable: true });
      } finally {
        clearTimeout(timeout);
        if (activeController === controller) activeController = null;
        if (isMounted && !disposed) scheduleNextPoll();
      }
    };

    void checkStatus();
    return () => {
      disposed = true;
      isMounted = false;
      activeController?.abort();
      if (pollTimer) clearTimeout(pollTimer);
    };
  }, [isPlayerInGame]);

  return { serverStats };
}
