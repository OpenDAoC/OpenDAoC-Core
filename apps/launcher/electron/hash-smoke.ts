// Invoked only by the unpackaged application's explicit smoke-test mode.
// This exercises the hashing implementation inside dist-electron/main.cjs.
import assert from "node:assert/strict";
import { readFile, writeFile } from "node:fs/promises";
import { blake3File } from "../node-src/services/blake3.ts";

export async function runHashSmokeFixture(fixturePath: string): Promise<void> {
  const fixture = JSON.parse(await readFile(fixturePath, "utf8")) as {
    files: { path: string; expected: string }[];
    missingPath: string;
  };
  for (let round = 0; round < 2; round++) {
    await Promise.all(
      fixture.files.map(async (file) => {
        assert.equal(await blake3File(file.path), file.expected, file.path);
      }),
    );
  }
  await assert.rejects(blake3File(fixture.missingPath), { code: "ENOENT" });
  assert.equal(
    await blake3File(fixture.files[0].path),
    fixture.files[0].expected,
  );
  await writeFile(
    `${fixturePath}.result.json`,
    JSON.stringify({
      versions: process.versions,
      files: fixture.files.length,
      rounds: 2,
    }),
  );
}
