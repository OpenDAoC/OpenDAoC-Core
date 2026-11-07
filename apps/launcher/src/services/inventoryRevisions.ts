// Gap detection for the server's inventory push stream.
//
// Every inventory push carries the revision it produces (Revision) and the one
// it must be applied on top of (PrevRevision); every inventory fetch returns the
// container's current revision. Comparing the two catches a dropped or
// reordered push at the moment the next one arrives, so a window can refetch
// instead of silently drifting out of sync.
//
// The launcher window that owns the hub connection is the one that sees the
// stream, while each BTUI window fetches for itself, so the refetch request is
// broadcast the same way server messages are.

// Backpack, equipment and the personal vault share one revision counter and one
// PartialInventoryUpdated stream, even though they are separate fetches.
export const CHARACTER_INVENTORY_CONTAINER = "character";

// Every reason is prefixed so one log search finds all of them.
export type InventoryResyncReason =
  | "resync-gap"
  | "resync-session-reset"
  | "resync-stale-snapshot"
  | "resync-reconnect"
  | "resync-inventory-updated"
  | "resync-character-change";

export interface InventoryResyncEvent {
  container: string;
  reason: InventoryResyncReason;
}

export const INVENTORY_RESYNC_EVENT = "inventoryresync";

export const vaultContainerKey = (vaultType: string): string =>
  // The personal vault and the saddlebags are slots of the character's own
  // inventory, so they share its revision.
  vaultType === "personal" || vaultType === "saddlebags"
    ? CHARACTER_INVENTORY_CONTAINER
    : `vault:${vaultType}`;

export const houseVaultContainerKey = (
  houseNumber: number,
  vaultIndex: number,
): string => `house:${houseNumber}:${vaultIndex}`;

export const consignmentContainerKey = (houseNumber: number): string =>
  `consignment:${houseNumber}`;

// A refetch is debounced, then backed off while mismatches keep coming, so a
// bug that mismatches persistently cannot turn into a refetch loop.
const RESYNC_DEBOUNCE_MS = 500;
const RESYNC_MAX_DELAY_MS = 30_000;
const BACKOFF_RESET_MS = 60_000;
// A push we already hold and a push from a restarted session look identical
// (both carry a revision at or below the one we hold). Only a push arriving
// shortly after a fetch can be the snapshot's own tail; anything later is a
// counter that restarted and has to be re-anchored.
const DUPLICATE_WINDOW_MS = 15_000;

interface ContainerRevisionState {
  lastRevision: number | null;
  anchoredAt: number;
  resyncTimer: ReturnType<typeof setTimeout> | null;
  resyncDelay: number;
  lastResyncAt: number;
}

const containers = new Map<string, ContainerRevisionState>();

const containerState = (container: string): ContainerRevisionState => {
  const existing = containers.get(container);
  if (existing) {
    return existing;
  }
  const created: ContainerRevisionState = {
    lastRevision: null,
    anchoredAt: 0,
    resyncTimer: null,
    resyncDelay: RESYNC_DEBOUNCE_MS,
    lastResyncAt: 0,
  };
  containers.set(container, created);
  return created;
};

const toRevision = (value: unknown): number | null =>
  typeof value === "number" && Number.isFinite(value) ? value : null;

// Every open view of the container refetches; surfaces filter by container key.
// Subscribe with useInventoryResync rather than this event name.
// The host bridge is used directly rather than through src/runtime: this module
// is imported by the API layer, and the runtime module pulls in host detection
// that has no business being on that path.
function emitInventoryResync(event: InventoryResyncEvent): void {
  if (window.blackthorn) {
    void window.blackthorn.events.emit(INVENTORY_RESYNC_EVENT, event);
  } else {
    window.dispatchEvent(
      new CustomEvent(INVENTORY_RESYNC_EVENT, { detail: event }),
    );
  }
}

export function requestInventoryResync(
  container: string,
  reason: InventoryResyncReason,
): void {
  const state = containerState(container);
  if (state.resyncTimer) {
    return;
  }

  const now = Date.now();
  if (now - state.lastResyncAt > BACKOFF_RESET_MS) {
    state.resyncDelay = RESYNC_DEBOUNCE_MS;
  }
  const delay = state.resyncDelay;

  state.resyncTimer = setTimeout(() => {
    state.resyncTimer = null;
    state.lastResyncAt = Date.now();
    state.resyncDelay = Math.min(state.resyncDelay * 2, RESYNC_MAX_DELAY_MS);
    // The reason mix across clients is how a missing push on the server side is
    // found, so every refetch says why it happened.
    // One line, not an object: the in-game consoles flatten objects to
    // "[object Object]", and this is the line the launcher log is searched for.
    console.info(
      `[InventoryRevision] refetching ${container} (${reason}, after ${delay}ms)`,
    );
    emitInventoryResync({ container, reason });
  }, delay);
}

// Anchor a container on a fetch. `revision` is whatever the route returned;
// routes that don't carry one yet leave the anchor untouched.
export function noteInventoryFetch(container: string, revision: unknown): void {
  const next = toRevision(revision);
  if (next == null) {
    return;
  }

  const state = containerState(container);
  const previous = state.lastRevision;
  state.lastRevision = next;
  state.anchoredAt = Date.now();

  if (previous != null && previous > next) {
    // Pushes newer than this snapshot were applied while it was in flight, and
    // the snapshot has just replaced them with older contents.
    requestInventoryResync(container, "resync-stale-snapshot");
  }
}

// Decide what to do with an incoming push. Returns true when it is safe to
// apply; a false return means the container is refetching instead, because the
// slots the push carries are correct but the ones it doesn't carry are not.
export function shouldApplyInventoryPush(
  container: string,
  revision: unknown,
  prevRevision: unknown,
): boolean {
  const next = toRevision(revision);
  const previous = toRevision(prevRevision);
  if (next == null || previous == null) {
    // Server build without revisions; behave exactly as before.
    return true;
  }

  const state = containerState(container);
  const last = state.lastRevision;

  if (last == null || previous === last) {
    state.lastRevision = next;
    return true;
  }

  if (next <= last) {
    if (Date.now() - state.anchoredAt <= DUPLICATE_WINDOW_MS) {
      // Already included in the snapshot we just fetched.
      return false;
    }
    // Counters live on the character's server-side session and restart at zero
    // with it, so a lower revision is a fresh session rather than corruption.
    requestInventoryResync(container, "resync-session-reset");
    return false;
  }

  requestInventoryResync(container, "resync-gap");
  return false;
}

// Revisions from before a break are not comparable to the ones after it.
export function resetInventoryRevisions(
  reason: InventoryResyncReason,
  options: { requestResync?: boolean; skipResyncFor?: string[] } = {},
): void {
  const keys = [...containers.keys()];
  for (const key of keys) {
    const state = containerState(key);
    state.lastRevision = null;
    state.anchoredAt = 0;
  }
  if (!options.requestResync) {
    return;
  }
  // A container the launcher holds centrally is refreshed there once, rather
  // than by each surface that happens to be tracking its revisions.
  const skipped = new Set(options.skipResyncFor ?? []);
  for (const key of keys) {
    if (!skipped.has(key)) {
      requestInventoryResync(key, reason);
    }
  }
}

// Test seam: drop all tracked containers and pending refetches.
export function clearInventoryRevisionState(): void {
  for (const state of containers.values()) {
    if (state.resyncTimer) {
      clearTimeout(state.resyncTimer);
    }
  }
  containers.clear();
}
