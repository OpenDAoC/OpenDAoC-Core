import type { PlayerInfo } from "../btui/api/player";
import {
  getBTStoreState,
  setBTStoreState,
  subscribeBTStore,
  type BTStoreState,
  type BTStoreValue,
} from "../btui/hooks/useBTStore";

/**
 * The settings that live on the character rather than in config.json.
 *
 * config.json is one file every window can read, so a setting kept there is
 * shared by construction. These are not: the server owns them, each window is
 * told the character's state once and remembers it, and a window has no reason
 * to ask again. Both settings windows can change them, so a change has to be
 * announced or the other window goes on showing what it was told at login.
 */
export type PlayerSettingPatch = Partial<
  Pick<
    PlayerInfo,
    | "isTipsEnabled"
    | "isBtuiMenuEnabled"
    | "isHidingClientEffects"
    | "isScoutWindowAutoOpen"
  >
>;

/**
 * Where a change is announced.
 *
 * The shared BTUI store is the one channel that spans the launcher's windows
 * and the in-game surfaces alike, which is what a setting offered in both
 * places needs.
 */
const STORE_KEY = "settingsPlayerOverrides";

interface StoredChange {
  /** Counts rather than compares: turning a setting off and straight back on
   *  is two announcements, and the second one has to land. */
  revision: number;
  patch: PlayerSettingPatch;
}

const readChange = (
  state: Readonly<BTStoreState>,
): StoredChange | undefined => {
  const stored = state[STORE_KEY];
  if (!stored || typeof stored !== "object" || Array.isArray(stored)) {
    return undefined;
  }

  const change = stored as unknown as StoredChange;
  return typeof change.revision === "number" ? change : undefined;
};

const readRevision = (state: Readonly<BTStoreState>): number =>
  readChange(state)?.revision ?? 0;

export function publishPlayerSettingChange(patch: PlayerSettingPatch): void {
  setBTStoreState((state) => ({
    [STORE_KEY]: {
      revision: readRevision(state) + 1,
      patch,
    } as unknown as BTStoreValue,
  }));
}

/**
 * Hear changes announced from here on. What was in the store before is not
 * replayed: a window that has just opened has already been told the current
 * state by the server.
 */
export function subscribePlayerSettingChanges(
  onChange: (patch: PlayerSettingPatch) => void,
): () => void {
  let served = readRevision(getBTStoreState());

  return subscribeBTStore((state) => {
    const change = readChange(state);
    if (!change || change.revision <= served) return;
    served = change.revision;
    onChange(change.patch);
  });
}
