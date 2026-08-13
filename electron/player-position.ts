import {
  findDaocProcess,
  type ProcessAdapter,
} from "../node-src/services/index.ts";
import {
  WindowsPlayerPositionReader,
  type PlayerPosition,
  type Win32Api,
} from "../node-src/native/index.ts";

const SAMPLE_INTERVAL_MS = 100;
const PROCESS_DISCOVERY_INTERVAL_MS = 1_000;

export interface PlayerPositionMonitor {
  getCurrent(): PlayerPosition | null;
  stop(): void;
}

export function startPlayerPositionMonitor(options: {
  api: Win32Api;
  processes: Pick<ProcessAdapter, "list">;
  publish(position: PlayerPosition | null): void;
  logger?: Pick<Console, "info" | "warn">;
}): PlayerPositionMonitor {
  let current: PlayerPosition | null = null;
  let reader: WindowsPlayerPositionReader | undefined;
  let lastDiscoveryAt = 0;
  let tickPending = false;
  let stopped = false;

  const changed = (next: PlayerPosition | null) =>
    next?.x !== current?.x ||
    next?.y !== current?.y ||
    next?.z !== current?.z ||
    next?.heading !== current?.heading;
  const update = (next: PlayerPosition | null) => {
    if (!changed(next)) return;
    current = next;
    options.publish(next);
  };
  const disconnect = () => {
    reader?.close();
    reader = undefined;
    update(null);
  };

  const tick = async () => {
    if (stopped || tickPending) return;
    tickPending = true;
    try {
      const now = Date.now();
      if (!reader && now - lastDiscoveryAt >= PROCESS_DISCOVERY_INTERVAL_MS) {
        lastDiscoveryAt = now;
        const process = findDaocProcess(await options.processes.list());
        if (stopped) return;
        if (process) {
          const candidate = new WindowsPlayerPositionReader(
            options.api,
            process.pid,
          );
          try {
            candidate.connect();
            reader = candidate;
            options.logger?.info("[Player position] connected", {
              processId: process.pid,
            });
          } catch (error) {
            candidate.close();
            options.logger?.warn(
              "[Player position] could not resolve player state",
              error,
            );
          }
        }
      }
      if (reader) update(reader.read());
    } catch (error) {
      options.logger?.warn(
        "[Player position] read failed; reconnecting",
        error,
      );
      disconnect();
    } finally {
      tickPending = false;
    }
  };

  const timer = setInterval(() => void tick(), SAMPLE_INTERVAL_MS);
  void tick();
  return {
    getCurrent: () => current,
    stop() {
      stopped = true;
      clearInterval(timer);
      disconnect();
    },
  };
}
