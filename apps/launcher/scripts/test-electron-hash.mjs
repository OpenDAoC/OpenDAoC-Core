import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { createRequire } from "node:module";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { blake3 } from "@noble/hashes/blake3.js";

const projectRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "..",
);
const root = await mkdtemp(path.join(os.tmpdir(), "bt-bundled-hash-"));
try {
  const files = [];
  for (const size of [
    0, 1, 63, 64, 65, 1023, 1024, 1025, 65535, 65536, 65537, 262143, 262144,
    262145, 1048577,
  ]) {
    const bytes = Buffer.alloc(size);
    for (let i = 0; i < size; i++) bytes[i] = (i * 31 + size) & 255;
    const file = path.join(root, `${size}.bin`);
    await writeFile(file, bytes);
    files.push({
      path: file,
      expected: Buffer.from(blake3(bytes)).toString("hex"),
    });
  }
  const fixture = path.join(root, "fixture.json");
  await writeFile(
    fixture,
    JSON.stringify({ files, missingPath: path.join(root, "missing") }),
  );
  const env = {
    ...process.env,
    BLACKTHORN_SMOKE_TEST: "1",
    BLACKTHORN_HASH_SMOKE_FIXTURE: fixture,
    BTUI_CEF_MODE: "0",
  };
  delete env.ELECTRON_RUN_AS_NODE;
  const child = spawnSync(
    createRequire(import.meta.url)("electron"),
    [
      projectRoot,
      `--user-data-dir=${path.join(root, "profile")}`,
      "--no-sandbox",
    ],
    {
      cwd: projectRoot,
      env,
      encoding: "utf8",
      timeout: 60000,
      windowsHide: true,
    },
  );
  assert.equal(
    child.status,
    0,
    `${child.error ?? ""}\n${child.stdout}\n${child.stderr}`,
  );
  const result = JSON.parse(await readFile(`${fixture}.result.json`, "utf8"));
  const electronPackage = JSON.parse(
    await readFile(
      path.join(projectRoot, "node_modules/electron/package.json"),
      "utf8",
    ),
  );
  assert.equal(result.versions.electron, electronPackage.version);
  assert.equal(result.files, files.length);
  console.log(JSON.stringify({ bundle: "dist-electron/main.cjs", ...result }));
} finally {
  await rm(root, { recursive: true, force: true });
}
