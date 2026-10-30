import { httpGet, httpPost } from "../../http/http";

export interface TrainingDummySnapshot {
  id: string;
  name: string;
  level: number;
  classId: string;
  className: string;
  realm: number;
  armor: string;
  health: number;
  maxHealth: number;
  mana: number;
  maxMana: number;
  endurance: number;
  maxEndurance: number;
  armorFactor: number;
  absorption: number;
  stats: Record<string, number>;
  resists: Record<string, number>;
  damage: number;
  hits: number;
  kills: number;
  dps: number;
  resetRemainingMs: number;
  canConfigure: boolean;
  lockReason: string;
}

export interface TrainingDummyResponse {
  success: boolean;
  error?: string;
  dummy?: TrainingDummySnapshot;
  armors?: string[];
  classes?: { id: string; name: string; realm: number }[];
}

export const DUMMY_READ_INTERVAL_MS = 5_000;

let readQueue: Promise<void> = Promise.resolve();
let nextReadAt = 0;

function waitForReadSlot(signal?: AbortSignal): Promise<void> {
  return new Promise((resolve, reject) => {
    const abort = () => {
      clearTimeout(timer);
      signal?.removeEventListener("abort", abort);
      reject(signal?.reason ?? new DOMException("Aborted", "AbortError"));
    };
    const timer = setTimeout(
      () => {
        signal?.removeEventListener("abort", abort);
        resolve();
      },
      Math.ceil(Math.max(0, nextReadAt - performance.now())),
    );
    if (signal?.aborted) abort();
    else signal?.addEventListener("abort", abort, { once: true });
  });
}

// Share the limit across targets and manual refreshes, including failed reads.
export const getTrainingDummy = (
  dummyId?: string,
  signal?: AbortSignal,
): Promise<TrainingDummyResponse> => {
  const result = readQueue.then(async () => {
    await waitForReadSlot(signal);
    signal?.throwIfAborted();
    nextReadAt = performance.now() + DUMMY_READ_INTERVAL_MS;
    return httpGet(
      `training-dummy?${new URLSearchParams(dummyId ? { dummyId } : {})}`,
      { signal },
    );
  });
  readQueue = result.then(
    () => undefined,
    () => undefined,
  );
  return result;
};

export const configureTrainingDummy = (
  dummyId: string,
  action: "class" | "armor" | "reset",
  value?: string,
): Promise<TrainingDummyResponse> =>
  httpPost("training-dummy/configure", { dummyId, action, value });
