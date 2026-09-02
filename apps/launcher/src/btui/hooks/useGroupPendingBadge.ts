import { useListen } from "../../hooks/useListen";
import { getBTStore, setBTStoreState, useBTStore } from "./useBTStore";
import { useCharacterChange } from "./useCharacterChange";

/** Re-emitted by serverMessageRouter for each pushed GroupJoinRequest. */
export const GROUP_JOIN_REQUEST_PUSH_EVENT = "groupjoinrequest";

/**
 * How many players are waiting on this leader's decision.
 *
 * It lives in the shared store rather than in an event because the two windows
 * involved cannot talk to each other in game: each BTUI surface is its own CEF
 * page, and `emit` there is a DOM event that never leaves the page it was
 * dispatched in. A push reaches every surface, so the badge lights; answering
 * the request happens in the group window alone, so the badge never went out.
 * The store is relayed through the launcher, which every surface can hear.
 */
const PENDING_COUNT_KEY = "groupPendingCount";

const readPendingCount = () =>
  Number(getBTStore((state) => state[PENDING_COUNT_KEY]) ?? 0);

/** The count as the server last stated it. Clears the badge when it is zero. */
export function publishGroupPendingCount(count: number): void {
  const next = Math.max(0, Math.trunc(count));
  if (readPendingCount() === next) return;

  setBTStoreState({ [PENDING_COUNT_KEY]: next });
}

/**
 * A request arrived. The push says nothing about the total, and every surface
 * gets its own copy, so this only has to be enough to light the badge — the
 * group window replaces it with a real count as soon as it fetches.
 */
export function noteGroupPendingRequest(): void {
  if (readPendingCount() > 0) return;

  setBTStoreState({ [PENDING_COUNT_KEY]: 1 });
}

/** The group dot: players waiting on a leader's decision. */
export function useGroupPendingBadge(enabled: boolean): boolean {
  const pendingCount = useBTStore((state) =>
    Number(state[PENDING_COUNT_KEY] ?? 0),
  );

  // A different character is a different group, so the old count means nothing.
  useCharacterChange(() => publishGroupPendingCount(0));

  useListen(GROUP_JOIN_REQUEST_PUSH_EVENT, () => {
    if (enabled) noteGroupPendingRequest();
  });

  return enabled && pendingCount > 0;
}
