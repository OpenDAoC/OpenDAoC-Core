import assert from "node:assert/strict";
import { mkdtemp, rm, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { blake3 } from "@noble/hashes/blake3.js";
import { blake3File } from "./blake3.ts";

test("file BLAKE3 matches the independent implementation across block and read boundaries", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-blake3-boundaries-"));
  try {
    const sizes = [
      0, 1, 63, 64, 65, 1023, 1024, 1025, 65535, 65536, 65537, 262143, 262144,
      262145, 1048577,
    ];
    const cases = await Promise.all(
      sizes.map(async (size) => {
        const bytes = Buffer.alloc(size);
        for (let i = 0; i < size; i++) bytes[i] = (i * 31 + size) & 255;
        const file = path.join(root, String(size));
        await writeFile(file, bytes);
        return { file, expected: Buffer.from(blake3(bytes)).toString("hex") };
      }),
    );
    // More simultaneous files than the idle pool cap; repeat to test reused
    // states as well as newly created instances and empty-file resets.
    for (let round = 0; round < 2; round++) {
      await Promise.all(
        cases.map(async ({ file, expected }) => {
          assert.equal(await blake3File(file), expected, file);
        }),
      );
    }
    await assert.rejects(blake3File(path.join(root, "missing")), {
      code: "ENOENT",
    });
    assert.equal(await blake3File(cases[0].file), cases[0].expected);
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});
