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
}

export function useServerStatus() {
  const [serverStats, setServerStats] = useState<ServerStats>({});

  useEffect(() => {
    let isMounted = true;
    const checkStatus = async () => {
      try {
        const response = await httpGet("stats");
        if (isMounted) setServerStats(response);
      } catch (E) {
        console.log("error server status", E);
        if (isMounted) setServerStats({ status: "Offline" } as any);
      }
    };
    checkStatus();
    const interval = setInterval(checkStatus, 5000);
    return () => {
      isMounted = false;
      clearInterval(interval);
    };
  }, []);

  return { serverStats };
}
