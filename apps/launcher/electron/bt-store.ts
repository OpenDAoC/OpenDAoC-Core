import { randomUUID } from "node:crypto";
import {
  applyPatches,
  enablePatches,
  produceWithPatches,
  type Patch,
} from "immer";
import { cloneSerializable } from "../node-src/services/clone.ts";

enablePatches();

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

export interface BTStoreSnapshot {
  kind: "bt-store-snapshot";
  sessionId: string;
  revision: number;
  state: BTStoreState;
}

export interface BTStoreUpdate {
  kind: "bt-store-update";
  sessionId: string;
  revision: number;
  patches: Patch[];
}

const FORBIDDEN_PATH_PARTS = new Set(["__proto__", "prototype", "constructor"]);

function isSerializableValue(
  value: unknown,
  seen = new Set<object>(),
): boolean {
  if (value === null || typeof value === "string" || typeof value === "boolean")
    return true;
  if (typeof value === "number") return Number.isFinite(value);
  if (typeof value !== "object") return false;
  if (seen.has(value)) return false;
  seen.add(value);
  const valid = Array.isArray(value)
    ? value.every((entry) => isSerializableValue(entry, seen))
    : Object.getPrototypeOf(value) === Object.prototype &&
      Object.entries(value).every(
        ([key, entry]) =>
          !FORBIDDEN_PATH_PARTS.has(key) && isSerializableValue(entry, seen),
      );
  seen.delete(value);
  return valid;
}

export function validateBTStorePatches(value: unknown): Patch[] {
  if (!Array.isArray(value) || value.length > 256)
    throw new TypeError(
      "BTStore patches must be an array of at most 256 entries.",
    );

  return value.map((candidate) => {
    if (!candidate || typeof candidate !== "object" || Array.isArray(candidate))
      throw new TypeError("BTStore patch is invalid.");
    const patch = candidate as Partial<Patch>;
    if (
      !patch.path ||
      !Array.isArray(patch.path) ||
      patch.path.length === 0 ||
      patch.path.length > 32 ||
      typeof patch.path[0] !== "string"
    )
      throw new TypeError("BTStore patch path is invalid.");
    if (
      patch.path.some(
        (part) =>
          (typeof part !== "string" && typeof part !== "number") ||
          (typeof part === "string" && FORBIDDEN_PATH_PARTS.has(part)),
      )
    )
      throw new TypeError("BTStore patch path is unsafe.");
    if (!["add", "replace", "remove"].includes(String(patch.op)))
      throw new TypeError("BTStore patch operation is invalid.");
    if (patch.op !== "remove" && !isSerializableValue(patch.value))
      throw new TypeError("BTStore patch value must be serializable.");
    return cloneSerializable(patch as Patch);
  });
}

export class BTStoreCoordinator {
  private readonly sessionId = randomUUID();
  private revision = 0;
  private state: BTStoreState = {};
  private readonly publish: (update: BTStoreUpdate) => void;

  constructor(publish: (update: BTStoreUpdate) => void) {
    this.publish = publish;
  }

  getSnapshot(): BTStoreSnapshot {
    return {
      kind: "bt-store-snapshot",
      sessionId: this.sessionId,
      revision: this.revision,
      state: cloneSerializable(this.state),
    };
  }

  apply(rawPatches: unknown): BTStoreSnapshot {
    const patches = validateBTStorePatches(rawPatches);
    if (patches.length === 0) return this.getSnapshot();

    const next = applyPatches(this.state, patches);
    if (!isSerializableValue(next))
      throw new TypeError("BTStore state must remain serializable.");

    this.state = next;
    this.revision += 1;
    this.publish({
      kind: "bt-store-update",
      sessionId: this.sessionId,
      revision: this.revision,
      patches,
    });
    return this.getSnapshot();
  }

  set(mutator: (draft: BTStoreState) => unknown): BTStoreSnapshot {
    const [, patches] = produceBTStorePatches(this.state, (draft) => {
      mutator(draft);
    });
    return this.apply(patches);
  }

  get<Selection>(
    selector: (state: Readonly<BTStoreState>) => Selection,
  ): Selection {
    return selector(this.state);
  }
}

const mainStoreListeners = new Set<(update: BTStoreUpdate) => void>();

/** The authoritative store shared by all modules in the Electron main process. */
export const btStore = new BTStoreCoordinator((update) => {
  for (const listener of mainStoreListeners) listener(update);
});

export function subscribeBTStoreUpdates(
  listener: (update: BTStoreUpdate) => void,
): () => void {
  mainStoreListeners.add(listener);
  return () => mainStoreListeners.delete(listener);
}
