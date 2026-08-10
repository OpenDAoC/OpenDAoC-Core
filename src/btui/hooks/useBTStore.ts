import {
  applyPatches,
  enablePatches,
  produceWithPatches,
  type Patch,
} from "immer";
import { useStore } from "zustand";
import { createStore } from "zustand/vanilla";

import { hasElectronHost, invoke, listen } from "../../runtime";
import { isCefInGame } from "../../http/http";
import { subscribeCefBTStoreMessages } from "../../services/cefRealtimeBridge";

enablePatches();

/** Values in the shared store must be serializable between browser windows. */
export type BTStoreValue =
  | null
  | boolean
  | number
  | string
  | BTStoreValue[]
  | { [key: string]: BTStoreValue };

export type BTStoreState = Record<string, BTStoreValue>;
const produceBTStorePatches = produceWithPatches as unknown as (
  state: BTStoreState,
  recipe: (draft: BTStoreState) => void,
) => [BTStoreState, Patch[], Patch[]];
export type BTStorePatch = {
  [key: string]: BTStoreValue | undefined;
};
export type BTStoreUpdater = (state: Readonly<BTStoreState>) => BTStorePatch;
export type BTStoreMutator = (state: BTStoreState) => unknown;

interface StoreVersion {
  counter: number;
  source: string;
}

interface StoreEnvelope {
  version: StoreVersion;
  state: BTStoreState;
}

interface BTStoreSnapshot {
  kind: "bt-store-snapshot";
  sessionId: string;
  revision: number;
  state: BTStoreState;
}

interface BTStoreUpdate {
  kind: "bt-store-update";
  sessionId: string;
  revision: number;
  patches: Patch[];
}

const STORAGE_KEY = "btui:shared-store:v1";
const CHANNEL_NAME = "btui:shared-store:v1";
const AUTHORITY_UPDATE_EVENT = "bt-store-update";

const sourceId =
  typeof crypto !== "undefined" && typeof crypto.randomUUID === "function"
    ? crypto.randomUUID()
    : `${Date.now()}-${Math.random().toString(36).slice(2)}`;

const usesMainAuthority =
  typeof window !== "undefined" && (hasElectronHost() || isCefInGame);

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
  if (typeof window === "undefined" || usesMainAuthority) return null;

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
  return JSON.parse(JSON.stringify(state)) as BTStoreState;
}

const persistedEnvelope = readPersistedEnvelope();
let currentVersion: StoreVersion = persistedEnvelope?.version ?? {
  counter: 0,
  source: "",
};

const store = createStore<BTStoreState>(() => persistedEnvelope?.state ?? {});

let channel: BroadcastChannel | null = null;
if (
  !usesMainAuthority &&
  typeof window !== "undefined" &&
  typeof BroadcastChannel !== "undefined"
) {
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

if (!usesMainAuthority && typeof window !== "undefined") {
  window.addEventListener("storage", (event) => {
    if (event.key !== STORAGE_KEY) return;
    const envelope = parseEnvelope(event.newValue);
    if (envelope) applyRemoteEnvelope(envelope);
  });
}

function publishBrowserState(state: BTStoreState): void {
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

let authoritySessionId = "";
let authorityRevision = -1;
let pendingAuthorityWrites = 0;
let pendingAuthoritySnapshot: BTStoreSnapshot | null = null;
let resyncPromise: Promise<void> | null = null;

function isSnapshot(value: unknown): value is BTStoreSnapshot {
  return Boolean(
    isRecord(value) &&
      value.kind === "bt-store-snapshot" &&
      typeof value.sessionId === "string" &&
      Number.isSafeInteger(value.revision) &&
      isRecord(value.state),
  );
}

function isUpdate(value: unknown): value is BTStoreUpdate {
  return Boolean(
    isRecord(value) &&
      value.kind === "bt-store-update" &&
      typeof value.sessionId === "string" &&
      Number.isSafeInteger(value.revision) &&
      Array.isArray(value.patches),
  );
}

function applyAuthoritySnapshot(value: unknown): void {
  if (!isSnapshot(value)) return;
  if (
    value.sessionId === authoritySessionId &&
    value.revision < authorityRevision
  )
    return;
  authoritySessionId = value.sessionId;
  authorityRevision = value.revision;
  store.setState(value.state, true);
}

function acceptAuthoritySnapshot(value: unknown): void {
  if (!isSnapshot(value)) return;
  if (pendingAuthorityWrites === 0) {
    applyAuthoritySnapshot(value);
    return;
  }
  if (
    !pendingAuthoritySnapshot ||
    pendingAuthoritySnapshot.sessionId !== value.sessionId ||
    pendingAuthoritySnapshot.revision < value.revision
  )
    pendingAuthoritySnapshot = value;
}

function resyncAuthority(): Promise<void> {
  if (!usesMainAuthority) return Promise.resolve();
  if (resyncPromise) return resyncPromise;
  resyncPromise = invoke<BTStoreSnapshot>("bt_store_get")
    .then(acceptAuthoritySnapshot)
    .catch((error) => console.error("[BTStore] Failed to load snapshot", error))
    .finally(() => {
      resyncPromise = null;
    });
  return resyncPromise;
}

function applyAuthorityUpdate(value: unknown): void {
  if (!isUpdate(value)) return;
  if (
    value.sessionId !== authoritySessionId ||
    value.revision !== authorityRevision + 1
  ) {
    if (
      value.sessionId !== authoritySessionId ||
      value.revision > authorityRevision
    )
      void resyncAuthority();
    return;
  }

  try {
    store.setState(applyPatches(store.getState(), value.patches), true);
    authorityRevision = value.revision;
  } catch (error) {
    console.warn(
      "[BTStore] Could not apply update; requesting snapshot",
      error,
    );
    void resyncAuthority();
  }
}

if (usesMainAuthority) {
  if (hasElectronHost()) {
    void listen<BTStoreUpdate>(AUTHORITY_UPDATE_EVENT, (event) =>
      applyAuthorityUpdate(event.payload),
    );
  } else if (isCefInGame) {
    subscribeCefBTStoreMessages(applyAuthorityUpdate);
  }
  void resyncAuthority();
}

function publishPatches(nextState: BTStoreState, patches: Patch[]): void {
  if (patches.length === 0) return;
  if (!usesMainAuthority) {
    publishBrowserState(nextState);
    return;
  }

  // Keep controls instant while Electron main serializes and broadcasts the
  // authoritative revision to every Electron and CEF renderer.
  store.setState(nextState, true);
  pendingAuthorityWrites += 1;
  void invoke<BTStoreSnapshot>("bt_store_apply", { patches })
    .then(acceptAuthoritySnapshot)
    .catch((error) => {
      console.error("[BTStore] Failed to publish update", error);
      void resyncAuthority();
    })
    .finally(() => {
      pendingAuthorityWrites -= 1;
      if (pendingAuthorityWrites === 0 && pendingAuthoritySnapshot) {
        const snapshot = pendingAuthoritySnapshot;
        pendingAuthoritySnapshot = null;
        applyAuthoritySnapshot(snapshot);
      }
    });
}

/** Select reactive shared BTUI state in any launcher or CEF window. */
export function useBTStore<Selection>(
  selector: (state: Readonly<BTStoreState>) => Selection,
): Selection {
  return useStore(store, selector);
}

/** Read a selected value outside React without subscribing. */
export function getBTStore<Selection>(
  selector: (state: Readonly<BTStoreState>) => Selection,
): Selection {
  return selector(store.getState());
}

/** Mutate a draft and propagate its serializable patches to every window. */
export function setBTStore(mutator: BTStoreMutator): void {
  const [nextState, patches] = produceBTStorePatches(
    store.getState(),
    (draft) => {
      // Intentionally ignore the callback's return value so terse assignment
      // recipes such as `state => state.name = "dog"` remain valid.
      mutator(draft);
    },
  );
  publishPatches(nextState, patches);
}

/** Merge a patch into the shared state and immediately publish it. */
export function setBTStoreState(
  patchOrUpdater: BTStorePatch | BTStoreUpdater,
): void {
  const currentState = store.getState();
  const patch =
    typeof patchOrUpdater === "function"
      ? patchOrUpdater(currentState)
      : patchOrUpdater;
  setBTStore((draft) => {
    for (const [key, value] of Object.entries(patch)) {
      if (value === undefined) delete draft[key];
      else draft[key] = value;
    }
  });
}

/** Replace the complete shared state. Prefer setBTStore for normal updates. */
export function replaceBTStoreState(state: BTStoreState): void {
  setBTStore((draft) => {
    for (const key of Object.keys(draft)) delete draft[key];
    Object.assign(draft, state);
  });
}

/** Remove one key from the shared state in every window. */
export function deleteBTStoreState(key: string): void {
  setBTStore((draft) => {
    delete draft[key];
  });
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
