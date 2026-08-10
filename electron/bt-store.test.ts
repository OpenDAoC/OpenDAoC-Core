import assert from "node:assert/strict";
import test from "node:test";
import { BTStoreCoordinator, validateBTStorePatches } from "./bt-store.ts";

test("BTStoreCoordinator applies recipes and publishes revisioned patches", () => {
  const updates: unknown[] = [];
  const store = new BTStoreCoordinator((update) => updates.push(update));

  store.set((state) => (state.name = "dog"));
  store.set((state) => (state.counter = Number(state.counter ?? 0) + 1));

  assert.equal(
    store.get((state) => state.name),
    "dog",
  );
  assert.equal(
    store.get((state) => state.counter),
    1,
  );
  assert.equal(store.getSnapshot().revision, 2);
  assert.equal(updates.length, 2);
});

test("BTStoreCoordinator rejects unsafe patch paths", () => {
  assert.throws(
    () =>
      validateBTStorePatches([
        { op: "add", path: ["__proto__", "polluted"], value: true },
      ]),
    /unsafe/,
  );
});
