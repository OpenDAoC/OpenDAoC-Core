import assert from "node:assert/strict";
import { mkdtemp, mkdir, readFile, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import {
  LAUNCHER_OWNERSHIP_MANIFEST,
  listLauncherFiles,
  writeLauncherOwnershipManifest,
} from "./launcher-ownership-manifest.mjs";

test("ownership manifests contain every packaged file in stable order", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "blackthorn-manifest-"));
  await mkdir(path.join(root, "resources", "nested"), { recursive: true });
  await writeFile(path.join(root, "Blackthorn Launcher.exe"), "launcher");
  await writeFile(path.join(root, "resources", "regions.dat"), "regions");
  await writeFile(
    path.join(root, "resources", "nested", "runtime.dll"),
    "runtime",
  );
  await writeFile(
    path.join(root, LAUNCHER_OWNERSHIP_MANIFEST),
    "stale manifest",
  );

  const files = await listLauncherFiles(root);
  assert.deepEqual(files, [
    "Blackthorn Launcher.exe",
    "resources/nested/runtime.dll",
    "resources/regions.dat",
  ]);

  const result = await writeLauncherOwnershipManifest(root);
  assert.equal(result.files.length, 3);
  assert.equal(
    await readFile(result.manifestPath, "utf8"),
    "Blackthorn Launcher.exe\r\nresources/nested/runtime.dll\r\nresources/regions.dat\r\n",
  );
});
