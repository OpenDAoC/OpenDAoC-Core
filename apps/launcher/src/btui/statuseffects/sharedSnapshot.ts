import type { StatusEffectsSnapshot } from "../api/statusEffects";

/**
 * The positive and negative windows are two views of one player's effects, but
 * they are separate webviews with no shared memory. Left alone they each fetch
 * the list on every trigger and the server sees two identical requests.
 *
 * localStorage is shared across same-origin webviews, and its `storage` event
 * fires in every context except the one that wrote — so a window that fetches
 * can hand the result to the other. Note that propagation between webviews is
 * *not* instant, which is why this is a publish/subscribe channel and not a
 * lock: two windows racing for a claim can both win, so nothing here is allowed
 * to depend on winning one.
 */
const STORAGE_KEY = "btuiStatusEffectsSnapshot";

export type SharedRecord = {
  at: number;
  snapshot: StatusEffectsSnapshot | null;
};

/** Hand the fetched list to the other window. */
export const publishStatusEffectsSnapshot = (
  snapshot: StatusEffectsSnapshot | null,
) => {
  try {
    const record: SharedRecord = { at: Date.now(), snapshot };
    localStorage.setItem(STORAGE_KEY, JSON.stringify(record));
  } catch (error) {
    console.warn("[StatusEffects] Failed to share snapshot", error);
  }
};

/** A snapshot another window fetched at or after `since`, if there is one.
 *  Covers the case where the other window published before this one even got
 *  around to looking. The publish time comes back with it, because the caller
 *  has to know how old the list is before letting it overwrite anything. */
export const readSharedStatusEffects = (
  since: number,
): SharedRecord | undefined => {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (!raw) return undefined;

    const record = JSON.parse(raw) as SharedRecord;
    if (typeof record?.at !== "number" || record.at < since) return undefined;
    return record;
  } catch (_error) {
    return undefined;
  }
};

/** Fires only in the windows that did not do the writing, which is exactly the
 *  set that needs telling. */
export const onSharedStatusEffects = (
  callback: (snapshot: StatusEffectsSnapshot | null, at: number) => void,
) => {
  const handler = (event: StorageEvent) => {
    if (event.key !== STORAGE_KEY || !event.newValue) return;

    try {
      const record = JSON.parse(event.newValue) as SharedRecord;
      if (typeof record?.at !== "number") return;
      callback(record.snapshot ?? null, record.at);
    } catch (_error) {
      // A malformed record just means no shared result this time.
    }
  };

  window.addEventListener("storage", handler);
  return () => window.removeEventListener("storage", handler);
};

/**
 * Which window does the fetching cannot be decided at trigger time: both react
 * within a millisecond of each other, and a claim written by one is not visible
 * to the other for some time after. Waiting on a timer doesn't settle it either,
 * because "the other window is slow" and "the other window isn't open" look
 * identical until the timer expires.
 *
 * So the leader says it is open continuously, well ahead of any trigger. By the
 * time one arrives the follower already knows whether anyone is going to answer
 * it, and no race is involved.
 */
const LEADER_KEY = "btuiStatusEffectsLeader";
const LEADER_HEARTBEAT_MS = 2000;
/** Generous enough that a busy window is never mistaken for a closed one. */
const LEADER_STALE_MS = 6000;

export const startLeaderHeartbeat = () => {
  const beat = () => {
    try {
      localStorage.setItem(LEADER_KEY, String(Date.now()));
    } catch (_error) {
      // Without a heartbeat the follower just fetches for itself.
    }
  };

  beat();
  const timer = window.setInterval(beat, LEADER_HEARTBEAT_MS);
  return () => window.clearInterval(timer);
};

export const isLeaderPresent = () => {
  try {
    const at = Number(localStorage.getItem(LEADER_KEY));
    return Number.isFinite(at) && Date.now() - at < LEADER_STALE_MS;
  } catch (_error) {
    return false;
  }
};
