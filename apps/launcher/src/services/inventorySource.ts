import { getInventoryItems } from "../btui/api/inventory";
import { InventoryItem } from "../btui/auctionhouse/types";
import {
  getBTStore,
  setBTStore,
  useBTStore,
  type BTStoreValue,
} from "../btui/hooks/useBTStore";
import {
  relayCefRealtimeCommand,
  shouldProxyCefRealtime,
} from "./cefRealtimeBridge";
import { getCachedPlayerInfo } from "./playerInfoSource";

/**
 * One inventory for the whole launcher.
 *
 * Nine screens read the character's inventory and every in-game surface is its
 * own browser, so a hook that fetches per mount turned one inventory into a
 * server call per open window, repeated on every transition into the world —
 * and a zone is such a transition, indistinguishable from a login. The copy
 * lives in the shared BT store instead: the launcher fetches it, applies the
 * incremental pushes to it, and every surface reads the result. In-game
 * surfaces never call the server; they ask the launcher to refresh.
 */
const STORE_KEY = "characterInventory";

/**
 * How stale the shared copy may be before an ask reaches the server.
 *
 * Entering the world wakes every surface at once, and the point of this module
 * is that they collapse into a single fetch rather than one each.
 */
const SHARED_MAX_AGE_MS = 3000;

/**
 * A fetch during a loading screen finds no player yet.
 *
 * The server answers `{ success: false, error: "no player found" }` while the
 * character is between zones, which is not an empty inventory — committing it
 * as one is what left windows blank with the items still on the character. The
 * previous copy is kept and the read is retried a few times instead.
 */
const RETRY_DELAY_MS = 1500;
const MAX_RETRIES = 3;

/**
 * Which slots a push may add to this copy.
 *
 * A push carries every slot that moved, vaults and merchants included, and this
 * copy only answers for what `GET /inventory` returned. A slot already in the
 * copy is one the fetch handed us, so it is kept current; anything else is only
 * taken when it is a backpack slot, which is how an item newly picked up
 * appears. The rest belongs to containers the vault hooks hold, and merging it
 * would pile up slots no refetch ever clears.
 */
const BACKPACK_SLOTS = { first: 40, last: 79 };

export interface SharedInventory {
  /** Whose inventory this is, so a surface never shows it to another
   *  character. Empty when the launcher had no player info at fetch time. */
  character: string;
  /** Keyed by slot: a slot update patches one key, which is what keeps the
   *  broadcast to every window small. */
  itemsBySlot: Record<string, InventoryItem>;
  /** When the read behind this copy was *sent*, not when it came back. A copy
   *  is only as current as the moment the server was asked. */
  fetchedAt: number;
}

/** The freshness a caller wants: the shared bound, which collapses the burst of
 *  asks one event produces, or a read that always reaches the server. */
export const INVENTORY_FRESHNESS = {
  Shared: SHARED_MAX_AGE_MS,
  ReadThrough: 0,
} as const;

const EMPTY_ITEMS: InventoryItem[] = [];

const asStoreValue = (value: SharedInventory): BTStoreValue =>
  value as unknown as BTStoreValue;

const asSharedInventory = (value: BTStoreValue | undefined) =>
  (value ?? null) as SharedInventory | null;

export const readSharedInventory = (): SharedInventory | null =>
  asSharedInventory(getBTStore((state) => state[STORE_KEY]));

/** Subscribe a component to the shared copy. */
export const useSharedInventory = (): SharedInventory | null =>
  useBTStore((state) => asSharedInventory(state[STORE_KEY]));

/** Slot-keyed storage is what keeps updates cheap; screens want a list. */
export const sharedInventoryItems = (
  snapshot: SharedInventory | null,
): InventoryItem[] =>
  snapshot ? Object.values(snapshot.itemsBySlot) : EMPTY_ITEMS;

const currentCharacter = (): string =>
  getCachedPlayerInfo()?.name?.trim() ?? "";

/**
 * The shared store rejects anything it cannot serialize, and a rejected write
 * takes the whole update with it — the store rolls back and the inventory
 * silently stops moving. A round trip through JSON drops `undefined` fields and
 * any prototype an item picked up, so what reaches the store always survives it.
 */
const toSerializable = <T>(value: T): T =>
  JSON.parse(JSON.stringify(value)) as T;

const toItemsBySlot = (
  items: InventoryItem[],
): Record<string, InventoryItem> => {
  const bySlot: Record<string, InventoryItem> = {};
  for (const item of items) {
    if (typeof item?.slot === "number") {
      bySlot[String(item.slot)] = item;
    }
  }
  return toSerializable(bySlot);
};

let inFlight: Promise<void> | null = null;
let retryTimer: ReturnType<typeof setTimeout> | null = null;
let retriesLeft = MAX_RETRIES;

function writeSharedInventory(items: InventoryItem[], fetchedAt: number): void {
  const snapshot: SharedInventory = {
    character: currentCharacter(),
    itemsBySlot: toItemsBySlot(items),
    fetchedAt,
  };
  setBTStore((draft) => {
    draft[STORE_KEY] = asStoreValue(snapshot);
  });
}

function scheduleRetry(reason: string): void {
  if (retryTimer || retriesLeft <= 0) {
    return;
  }
  retriesLeft -= 1;
  retryTimer = setTimeout(() => {
    retryTimer = null;
    void refreshSharedInventory(`${reason}-retry`, { maxAgeMs: 0 });
  }, RETRY_DELAY_MS);
}

/**
 * Bring the shared copy up to date.
 *
 * `maxAgeMs` is how old the current copy may be for this ask to be answered
 * from it; pass 0 to always read through. In-game surfaces hand the request to
 * the launcher, whose write reaches them as an ordinary store update.
 */
export async function refreshSharedInventory(
  reason: string,
  options: { maxAgeMs?: number } = {},
): Promise<void> {
  const maxAgeMs = options.maxAgeMs ?? SHARED_MAX_AGE_MS;
  const snapshot = readSharedInventory();
  if (snapshot && Date.now() - snapshot.fetchedAt < maxAgeMs) {
    return;
  }

  if (shouldProxyCefRealtime) {
    try {
      // The bound travels with the request: a screen asking after an action it
      // just took must not be answered from a copy taken before it.
      await relayCefRealtimeCommand("RefreshInventory", { maxAgeMs });
    } catch (error) {
      console.warn("[Inventory] relayed refresh failed", error, { reason });
    }
    return;
  }

  if (inFlight) {
    return inFlight;
  }

  const startedAt = Date.now();
  inFlight = getInventoryItems()
    .then((response) => {
      const items = Array.isArray(response?.items) ? response.items : null;
      if (!items) {
        // No player yet, or a failed read. The character still has its items,
        // so the copy on screen stays and the read is tried again.
        console.warn("[Inventory] refresh returned no items; keeping copy", {
          reason,
          error: response?.error,
        });
        scheduleRetry(reason);
        return;
      }
      retriesLeft = MAX_RETRIES;
      writeSharedInventory(items, startedAt);
    })
    .catch((error) => {
      console.error("[Inventory] refresh failed", error, { reason });
      scheduleRetry(reason);
    })
    .finally(() => {
      inFlight = null;
    });

  return inFlight;
}

/**
 * Merge an incremental push into the shared copy.
 *
 * Runs once, in the window that owns the realtime connection, rather than once
 * per surface — the patch it produces is what every other window applies.
 */
export function applySharedInventoryUpdates(
  updates: Array<{ slot?: number; item?: InventoryItem | null }>,
): void {
  const snapshot = readSharedInventory();
  if (!snapshot) {
    // Nothing to patch yet; the first fetch will carry these slots.
    return;
  }

  setBTStore((draft) => {
    const shared = draft[STORE_KEY] as unknown as SharedInventory | undefined;
    if (!shared) {
      return;
    }
    for (const update of updates) {
      if (typeof update?.slot !== "number") {
        continue;
      }
      const key = String(update.slot);
      const isCovered =
        key in shared.itemsBySlot ||
        (update.slot >= BACKPACK_SLOTS.first &&
          update.slot <= BACKPACK_SLOTS.last);
      if (!isCovered) {
        continue;
      }
      if (update.item) {
        shared.itemsBySlot[key] = toSerializable(update.item);
      } else {
        delete shared.itemsBySlot[key];
      }
    }
  });
}

/** Test seam: drop the shared copy and any pending retry. */
export function resetSharedInventory(): void {
  if (retryTimer) {
    clearTimeout(retryTimer);
    retryTimer = null;
  }
  retriesLeft = MAX_RETRIES;
  inFlight = null;
  setBTStore((draft) => {
    delete draft[STORE_KEY];
  });
}
