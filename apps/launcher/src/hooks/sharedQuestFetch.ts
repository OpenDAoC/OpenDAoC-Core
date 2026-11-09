import {
  getBTStore,
  setBTStoreState,
  subscribeBTStore,
  type BTStoreValue,
} from "../btui/hooks/useBTStore";

/**
 * Quest lists shared between BTUI windows (BTMap, /questsview, journal,
 * compass) through the cross-window BT store, so one server request serves
 * every open window instead of one each.
 *
 * Each list lives under `key` as { owner, at, data }; a fetch in flight is
 * announced under `key:fetching` so a window that wants the same list a
 * moment later waits for that answer rather than asking the server again.
 */
export interface SharedQuestEntry<T> {
  owner: string;
  at: number;
  data: T;
}

/** A fetch announced longer ago than this is assumed dead. */
const IN_FLIGHT_MS = 8000;

export function readSharedQuests<T>(
  key: string,
  owner: string,
): SharedQuestEntry<T> | null {
  const entry = getBTStore((state) => state[key]) as unknown as
    | SharedQuestEntry<T>
    | undefined;
  return entry && entry.owner === owner ? entry : null;
}

export function writeSharedQuests<T>(
  key: string,
  owner: string,
  data: T,
  at: number = Date.now(),
) {
  setBTStoreState({
    [key]: { owner, at, data } as unknown as BTStoreValue,
  });
}

function waitForSharedQuests<T>(
  key: string,
  owner: string,
  newerThan: number,
  timeoutMs: number,
): Promise<SharedQuestEntry<T> | null> {
  return new Promise((resolve) => {
    let done = false;
    const finish = (value: SharedQuestEntry<T> | null) => {
      if (done) return;
      done = true;
      unsubscribe();
      window.clearTimeout(timer);
      resolve(value);
    };
    const unsubscribe = subscribeBTStore(() => {
      const entry = readSharedQuests<T>(key, owner);
      if (entry && entry.at >= newerThan) finish(entry);
    });
    const timer = window.setTimeout(() => finish(null), timeoutMs);
  });
}

/**
 * Return the shared list when another window fetched it within `maxAgeMs`,
 * wait for another window's fetch already in flight, or else fetch it here
 * and share the result.
 */
export async function fetchSharedQuests<T>(
  key: string,
  owner: string,
  maxAgeMs: number,
  fetcher: () => Promise<T>,
): Promise<T> {
  const now = Date.now();
  const entry = readSharedQuests<T>(key, owner);
  if (entry && now - entry.at <= maxAgeMs) return entry.data;

  const lockKey = `${key}:fetching`;
  const lock = getBTStore((state) => state[lockKey]) as unknown as
    | { owner: string; at: number }
    | undefined;
  if (lock && lock.owner === owner && now - lock.at < IN_FLIGHT_MS) {
    const result = await waitForSharedQuests<T>(
      key,
      owner,
      lock.at,
      IN_FLIGHT_MS - (now - lock.at),
    );
    if (result) return result.data;
  }

  setBTStoreState({ [lockKey]: { owner, at: now } });
  try {
    const data = await fetcher();
    writeSharedQuests(key, owner, data);
    return data;
  } finally {
    setBTStoreState({ [lockKey]: undefined });
  }
}
