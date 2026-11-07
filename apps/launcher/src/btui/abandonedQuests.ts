import {
  getBTStore,
  setBTStoreState,
  subscribeBTStore,
} from "./hooks/useBTStore";
import { Quest } from "../models/Quest";
import { abandonQuest } from "./api/player";

/**
 * The server applies an abandon on its own game loop and never pushes a
 * RefetchQuests notification for it, so `quests/get` keeps reporting the quest
 * as held long after `quests/abandon` confirms it. Each window therefore keeps
 * a local overlay of quests the server has confirmed abandoned, drops them out
 * of the quest list right away, and refetches on a backoff until its own data
 * agrees.
 */
const abandonedQuestIds = new Set<number>();
const listeners = new Set<() => void>();
let version = 0;

/**
 * Keeps the other BTUI windows (BTMap, /questsview, journal) in step with this
 * one. The shared BT store reaches every window, in game too; the old runtime
 * event only existed in the desktop launcher, so in-game windows never heard
 * about an abandon made in another window.
 */
const SHARED_ABANDONED_KEY = "abandonedQuestIds";

const readSharedAbandoned = (): number[] => {
  const value = getBTStore((state) => state[SHARED_ABANDONED_KEY]);
  return Array.isArray(value)
    ? value.map(Number).filter((id) => Number.isFinite(id))
    : [];
};

const emitChange = () => {
  version += 1;
  for (const listener of listeners) {
    listener();
  }
};

const markQuestAbandoned = (questId: number, shouldBroadcast = true) => {
  if (shouldBroadcast) {
    const shared = readSharedAbandoned();
    if (!shared.includes(questId))
      setBTStoreState({ [SHARED_ABANDONED_KEY]: [...shared, questId] });
  }

  if (abandonedQuestIds.has(questId)) {
    return;
  }

  abandonedQuestIds.add(questId);
  emitChange();
};

let isListeningForBroadcasts = false;

const ensureBroadcastListener = () => {
  if (isListeningForBroadcasts) {
    return;
  }

  isListeningForBroadcasts = true;
  const sync = () => {
    for (const questId of readSharedAbandoned()) {
      markQuestAbandoned(questId, false);
    }
  };
  sync();
  subscribeBTStore((state, previous) => {
    if (state[SHARED_ABANDONED_KEY] !== previous[SHARED_ABANDONED_KEY]) sync();
  });
};

export const subscribeAbandonedQuests = (listener: () => void) => {
  ensureBroadcastListener();
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
};

export const getAbandonedQuestsVersion = () => version;

/** Whether the server has confirmed this quest abandoned in this session. */
export const isQuestAbandoned = (questId: number) =>
  abandonedQuestIds.has(questId);

/**
 * Rewrites quests the player has abandoned so they read as un-acquired. They
 * drop out of "Current Quests" and, if still relevant, reappear as available
 * quests instead of vanishing from the list entirely.
 */
export const applyAbandonedQuests = (quests: Quest[]): Quest[] => {
  if (abandonedQuestIds.size === 0) {
    return quests;
  }

  return quests.map((quest) => {
    if (!abandonedQuestIds.has(quest.id)) {
      return quest;
    }

    return {
      ...quest,
      playerHas: false,
      isComplete: false,
      isFinished: false,
      steps: quest.steps.map((step) => ({
        ...step,
        current: 0,
        isComplete: false,
      })),
    };
  });
};

/**
 * Drops the overlay for quests the server has caught up on, so its data takes
 * over again the moment it is correct (including a re-acquired quest).
 */
export const reconcileAbandonedQuests = (quests: Quest[]) => {
  if (abandonedQuestIds.size === 0) {
    return;
  }

  let changed = false;
  for (const questId of [...abandonedQuestIds]) {
    const quest = quests.find((item) => item.id === questId);
    if (!quest || !quest.playerHas) {
      abandonedQuestIds.delete(questId);
      const shared = readSharedAbandoned();
      if (shared.includes(questId))
        setBTStoreState({
          [SHARED_ABANDONED_KEY]: shared.filter((id) => id !== questId),
        });
      changed = true;
    }
  }

  if (changed) {
    emitChange();
  }
};

const sleep = (ms: number) =>
  new Promise((resolve) => window.setTimeout(resolve, ms));

const CONFIRM_DELAYS_MS = [1000, 3000, 8000];

let confirmAttempt = 0;
let isConfirming = false;
let confirmRefetchQuests: (() => Promise<any> | void) | null = null;

/**
 * Refetches on a backoff until the server stops reporting the abandoned quests
 * as held. One loop covers every pending quest so abandoning a batch does not
 * fan out into a request per quest. If the server never catches up the overlay
 * stays for the rest of the session, which still beats listing quests the
 * player has already dropped.
 */
const confirmAbandonedQuests = async () => {
  if (isConfirming) {
    // A fresh abandon deserves the full retry schedule again.
    confirmAttempt = 0;
    return;
  }

  isConfirming = true;
  try {
    while (
      confirmAttempt < CONFIRM_DELAYS_MS.length &&
      abandonedQuestIds.size > 0
    ) {
      await sleep(CONFIRM_DELAYS_MS[confirmAttempt++]);

      if (abandonedQuestIds.size === 0) {
        return;
      }

      try {
        await confirmRefetchQuests?.();
      } catch (error) {
        console.error("[Quests] Failed to confirm abandoned quests", error);
        return;
      }
    }

    if (abandonedQuestIds.size > 0) {
      console.warn("[Quests] Server still reports abandoned quests as held", [
        ...abandonedQuestIds,
      ]);
    }
  } finally {
    isConfirming = false;
  }
};

export const abandonQuestAndSync = async (
  questId: number,
  refetchQuests: () => Promise<any> | void,
) => {
  // Only the server can say whether the quest is really gone. Hiding a quest it
  // still holds would stick until the window reloads, since the overlay only
  // clears once the quest list stops reporting it.
  const response = await abandonQuest(questId);
  if (response?.success !== true) {
    throw new Error(
      response?.error || "The server did not abandon this quest.",
    );
  }

  // The overlay updates the list on its own, so the only refetches worth making
  // are the ones that check whether the server has caught up yet.
  markQuestAbandoned(questId);

  confirmRefetchQuests = refetchQuests;
  confirmAttempt = 0;
  void confirmAbandonedQuests();
};
