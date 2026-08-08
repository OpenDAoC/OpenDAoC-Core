import { useStore } from "zustand";
import { createStore } from "zustand/vanilla";

/** Values in the shared store must be serializable between browser windows. */
export type BTStoreValue =
  | null
  | boolean
  | number
  | string
  | BTStoreValue[]
  | { [key: string]: BTStoreValue };

export type BTStoreState = Record<string, BTStoreValue>;
export type BTStorePatch = {
  [key: string]: BTStoreValue | undefined;
};
export type BTStoreUpdater = (state: Readonly<BTStoreState>) => BTStorePatch;

interface StoreVersion {
  counter: number;
  source: string;
}

interface StoreEnvelope {
  version: StoreVersion;
  state: BTStoreState;
}

const STORAGE_KEY = "btui:shared-store:v1";
const CHANNEL_NAME = "btui:shared-store:v1";

const sourceId =
  typeof crypto !== "undefined" && typeof crypto.randomUUID === "function"
    ? crypto.randomUUID()
    : `${Date.now()}-${Math.random().toString(36).slice(2)}`;

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === "object" && value !== null && !Array.isArray(value);

function parseEnvelope(raw: string | null): StoreEnvelope | null {
  if (!raw) return null;

  try {
    const value: unknown = JSON.parse(raw);
    if (!isRecord(value) || !isRecord(value.version) || !isRecord(value.state))
      return null;
    if (
      typeof value.version.counter !== "number" ||
      !Number.isSafeInteger(value.version.counter) ||
      value.version.counter < 0 ||
      typeof value.version.source !== "string"
    )
      return null;

    return value as unknown as StoreEnvelope;
  } catch {
    return null;
  }
}

function readPersistedEnvelope(): StoreEnvelope | null {
  if (typeof window === "undefined") return null;

  try {
    return parseEnvelope(window.localStorage.getItem(STORAGE_KEY));
  } catch {
    return null;
  }
}

function compareVersions(left: StoreVersion, right: StoreVersion): number {
  if (left.counter !== right.counter) return left.counter - right.counter;
  return left.source.localeCompare(right.source);
}

function cloneSerializableState(state: BTStoreState): BTStoreState {
  // This also prevents a caller from mutating an object after it was published.
  return JSON.parse(JSON.stringify(state)) as BTStoreState;
}

const persistedEnvelope = readPersistedEnvelope();
let currentVersion: StoreVersion = persistedEnvelope?.version ?? {
  counter: 0,
  source: "",
};

const store = createStore<BTStoreState>(() => persistedEnvelope?.state ?? {});

let channel: BroadcastChannel | null = null;
if (typeof window !== "undefined" && typeof BroadcastChannel !== "undefined") {
  try {
    channel = new BroadcastChannel(CHANNEL_NAME);
  } catch {
    // The storage event remains available when a host disables the API.
  }
}

function applyRemoteEnvelope(envelope: StoreEnvelope): void {
  if (
    envelope.version.source === sourceId ||
    compareVersions(envelope.version, currentVersion) <= 0
  )
    return;

  currentVersion = envelope.version;
  store.setState(envelope.state, true);
}

if (channel) {
  channel.addEventListener("message", (event: MessageEvent<unknown>) => {
    try {
      const envelope = parseEnvelope(JSON.stringify(event.data));
      if (envelope) applyRemoteEnvelope(envelope);
    } catch {
      // Ignore malformed messages sent to the shared channel.
    }
  });
}

if (typeof window !== "undefined") {
  window.addEventListener("storage", (event) => {
    if (event.key !== STORAGE_KEY) return;
    const envelope = parseEnvelope(event.newValue);
    if (envelope) applyRemoteEnvelope(envelope);
  });
}

function publishState(state: BTStoreState): void {
  const serializableState = cloneSerializableState(state);
  const envelope: StoreEnvelope = {
    version: {
      counter: currentVersion.counter + 1,
      source: sourceId,
    },
    state: serializableState,
  };

  currentVersion = envelope.version;
  store.setState(serializableState, true);

  if (typeof window !== "undefined") {
    try {
      window.localStorage.setItem(STORAGE_KEY, JSON.stringify(envelope));
    } catch {
      // Live synchronization can still work when persistence is unavailable.
    }
  }

  channel?.postMessage(envelope);
}

/**
 * Select reactive shared BTUI state in any launcher or CEF window.
 *
 * @example
 * const name = useBTStore((state) => state.name as string | undefined);
 */
export function useBTStore<Selection>(
  selector: (state: Readonly<BTStoreState>) => Selection,
): Selection {
  return useStore(store, selector);
}

/** Merge a patch into the shared state and immediately publish it to all windows. */
export function setBTStoreState(
  patchOrUpdater: BTStorePatch | BTStoreUpdater,
): void {
  const currentState = store.getState();
  const patch =
    typeof patchOrUpdater === "function"
      ? patchOrUpdater(currentState)
      : patchOrUpdater;
  const nextState = { ...currentState };
  for (const [key, value] of Object.entries(patch)) {
    if (value === undefined) delete nextState[key];
    else nextState[key] = value;
  }
  publishState(nextState);
}

/** Replace the complete shared state. Prefer setBTStoreState for normal updates. */
export function replaceBTStoreState(state: BTStoreState): void {
  publishState(state);
}

/** Remove one key from the shared state in every window. */
export function deleteBTStoreState(key: string): void {
  const nextState = { ...store.getState() };
  delete nextState[key];
  publishState(nextState);
}

/** Read the current snapshot outside React. */
export function getBTStoreState(): Readonly<BTStoreState> {
  return store.getState();
}

/** Watch the shared state outside React, for callers that are not components. */
export function subscribeBTStore(
  listener: (
    state: Readonly<BTStoreState>,
    previous: Readonly<BTStoreState>,
  ) => void,
): () => void {
  return store.subscribe(listener);
}
