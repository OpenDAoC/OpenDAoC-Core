import assert from "node:assert/strict";
import test from "node:test";
import { applyPatchToBuffer, findSignature } from "./memory-patch.ts";

test("signature matching supports wildcard bytes", () => {
  assert.deepEqual(
    findSignature(Uint8Array.from([1, 2, 3, 1, 9, 3]), [1, null, 3]),
    [0, 3],
  );
});

test("buffer patch applies changes relative to a unique signature without mutating input", () => {
  const input = Uint8Array.from([0, 0xaa, 0xbb, 0xcc, 0]);
  const result = applyPatchToBuffer(input, {
    name: "branch",
    signature: [0xaa, null, 0xcc],
    changes: { 1: 0xff },
  });
  assert.equal(result.foundAt, 1);
  assert.deepEqual([...result.data], [0, 0xaa, 0xff, 0xcc, 0]);
  assert.equal(input[2], 0xbb);
});

test("buffer patch rejects missing, ambiguous, and out-of-bounds patches", () => {
  assert.throws(
    () =>
      applyPatchToBuffer(Uint8Array.from([1]), {
        name: "missing",
        signature: [2],
        changes: {},
      }),
    /not found/,
  );
  assert.throws(
    () =>
      applyPatchToBuffer(Uint8Array.from([1, 1]), {
        name: "many",
        signature: [1],
        changes: {},
      }),
    /Multiple/,
  );
  assert.throws(
    () =>
      applyPatchToBuffer(Uint8Array.from([1]), {
        name: "outside",
        signature: [1],
        changes: { 1: 2 },
      }),
    /outside/,
  );
});
