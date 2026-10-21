import {
  findDaocProcess,
  type ProcessAdapter,
} from "../node-src/services/index.ts";
import {
  WindowsPlayerPositionReader,
  isWin32Error,
  type PlayerPosition,
  type Win32Api,
} from "../node-src/native/index.ts";

const SAMPLE_INTERVAL_MS = 100;
const PROCESS_DISCOVERY_INTERVAL_MS = 1_000;
const ACCESS_DENIED = 5;
const ACCESS_DENIED_RETRY_INTERVAL_MS = 10_000;

export interface PlayerPositionMonitor {
  getCurrent(): PlayerPosition | null;
  stop(): void;
}

export function startPlayerPositionMonitor(options: {
  api: Win32Api;
  processes: Pick<ProcessAdapter, "list">;
  publish(position: PlayerPosition | null): void;
  logger?: Pick<Console, "info" | "warn">;
  /**
   * Read only this game process (when clients this launcher did not start may
   * be running). Undefined until the launcher has started its game.
   */
  onlyProcess?: () => number | undefined;
}): PlayerPositionMonitor {
  let current: PlayerPosition | null = null;
  let reader: WindowsPlayerPositionReader | undefined;
  let lastDiscoveryAt = 0;
  let nextDiscoveryAt = 0;
  let accessDeniedPid: number | undefined;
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
  const reportAccessDenied = (processId: number) => {
    nextDiscoveryAt = Date.now() + ACCESS_DENIED_RETRY_INTERVAL_MS;
    if (accessDeniedPid === processId) return;
    accessDeniedPid = processId;
    options.logger?.warn(
      "[Player position] access denied while opening the game process; run the launcher with the same Windows permissions as the game",
      { processId },
    );
  };

  const tick = async () => {
    if (stopped || tickPending) return;
    tickPending = true;
    try {
      const now = Date.now();
      if (
        !reader &&
        now - lastDiscoveryAt >= PROCESS_DISCOVERY_INTERVAL_MS &&
        now >= nextDiscoveryAt
      ) {
        lastDiscoveryAt = now;
        const processes = await options.processes.list();
        const onlyPid = options.onlyProcess?.();
        const process = options.onlyProcess
          ? onlyPid === undefined
            ? undefined
            : findDaocProcess(processes.filter((p) => p.pid === onlyPid))
          : findDaocProcess(processes);
        if (stopped) return;
        if (!process) {
          accessDeniedPid = undefined;
          nextDiscoveryAt = 0;
        } else {
          const candidate = new WindowsPlayerPositionReader(
            options.api,
            process.pid,
          );
          try {
            candidate.connect();
            reader = candidate;
            accessDeniedPid = undefined;
            nextDiscoveryAt = 0;
            options.logger?.info("[Player position] connected", {
              processId: process.pid,
            });
          } catch (error) {
            candidate.close();
            if (isWin32Error(error, ACCESS_DENIED))
              reportAccessDenied(process.pid);
            else
              options.logger?.warn(
                "[Player position] could not resolve player state",
                error,
              );
          }
        }
      }
      if (reader) update(reader.read());
    } catch (error) {
      if (reader && isWin32Error(error, ACCESS_DENIED))
        reportAccessDenied(reader.processId);
      else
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
