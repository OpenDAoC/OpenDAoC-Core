import assert from "node:assert/strict";
import { mkdtemp, mkdir, readFile, stat, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import {
  applyDeleteManifest,
  ClientPatcher,
  fetchClientPatchManifests,
  HttpsClientFileSource,
  installClientArchive,
  loadHashCache,
  parseClientManifest,
  parseDeleteManifest,
  safeManifestPath,
  type ClientFileSource,
} from "./client-patcher.ts";
import { sha256File, sha256Text } from "./files.ts";

test("client and delete manifests validate paths, hashes, sizes, and duplicates", () => {
  assert.deepEqual(
    parseClientManifest([
      { path: "data/game.dat", hash: "a".repeat(64), size: 4 },
    ])[0],
    {
      path: "data/game.dat",
      hash: "a".repeat(64),
      size: 4,
    },
  );
  for (const unsafe of ["../escape", "/absolute", "C:/drive", "a//b", "a\\b"])
    assert.throws(() => safeManifestPath(unsafe));
  assert.throws(
    () =>
      parseClientManifest([
        { path: "Data/file", hash: "a".repeat(64), size: 1 },
        { path: "data/FILE", hash: "b".repeat(64), size: 1 },
      ]),
    /duplicate/,
  );
  assert.deepEqual(
    parseDeleteManifest({
      files: ["old/a.dat", "old/a.dat"],
      folders: ["cache"],
    }),
    { files: ["old/a.dat"], folders: ["cache"] },
  );
});

test("delete manifest removes only declared files/folders and rejects type mismatches", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-delete-"));
  await mkdir(path.join(root, "old", "folder"), { recursive: true });
  await writeFile(path.join(root, "old", "file.dat"), "old");
  await writeFile(path.join(root, "old", "folder", "nested.dat"), "old");
  const deleted = await applyDeleteManifest(root, {
    files: ["old/file.dat"],
    folders: ["old/folder"],
  });
  assert.deepEqual(deleted, ["old/file.dat", "old/folder"]);
  await mkdir(path.join(root, "directory"));
  await assert.rejects(
    () => applyDeleteManifest(root, { files: ["directory"], folders: [] }),
    /not a file/,
  );
});

test("client patcher verifies downloads, retries corruption, caches stat/hash, and reports progress", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-patch-"));
  const fresh = "fresh-data";
  const unchanged = "same";
  await mkdir(path.join(root, "data"));
  await writeFile(path.join(root, "data", "same.dat"), unchanged);
  let attempts = 0;
  const source: ClientFileSource = {
    async download({ destination, onProgress }) {
      attempts++;
      const content = attempts === 1 ? "corrupt!!!" : fresh;
      await writeFile(destination, content);
      onProgress(Math.floor(content.length / 2));
      onProgress(content.length);
    },
  };
  let hashes = 0;
  const hashFile = async (file: string) => {
    hashes++;
    return sha256File(file);
  };
  const patcher = new ClientPatcher({ hashFile, source, retries: 1 });
  const manifest = parseClientManifest([
    {
      path: "data/same.dat",
      hash: sha256Text(unchanged),
      size: unchanged.length,
    },
    { path: "data/fresh.dat", hash: sha256Text(fresh), size: fresh.length },
  ]);
  const events: string[] = [];
  const plans: Array<{ files: number; totalBytes: number }> = [];
  const first = await patcher.update({
    gamePath: root,
    manifest,
    onProgress: (progress) => {
      events.push(progress.event);
      if (progress.event === "download-plan") {
        plans.push({ files: progress.files, totalBytes: progress.totalBytes });
      }
    },
  });
  assert.deepEqual(first.downloaded, ["data/fresh.dat"]);
  assert.deepEqual(first.unchanged, ["data/same.dat"]);
  assert.equal(attempts, 2);
  assert.equal(
    await readFile(path.join(root, "data", "fresh.dat"), "utf8"),
    fresh,
  );
  assert.ok(events.includes("progress"));
  assert.ok(events.includes("download-plan"));
  assert.deepEqual(plans, [{ files: 1, totalBytes: fresh.length }]);
  const hashCountAfterFirst = hashes;
  const second = await patcher.update({ gamePath: root, manifest });
  assert.equal(second.cacheHits, 2);
  assert.equal(hashes, hashCountAfterFirst);
  assert.deepEqual(Object.keys(await loadHashCache(root)).sort(), [
    "data/fresh.dat",
    "data/same.dat",
  ]);
});

test("client patch cancellation stops before network or mutation", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-cancel-"));
  const controller = new AbortController();
  controller.abort();
  let called = false;
  const patcher = new ClientPatcher({
    hashFile: sha256File,
    source: {
      async download() {
        called = true;
      },
    },
  });
  await assert.rejects(
    () =>
      patcher.update({
        gamePath: root,
        manifest: [{ path: "file", hash: "a".repeat(64), size: 1 }],
        signal: controller.signal,
      }),
    /abort/i,
  );
  assert.equal(called, false);
});

test("installer extraction normalizes the legacy Electronic Arts directory", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-install-"));
  let calls = 0;
  const processes = {
    async run(_command: string, args: readonly string[]) {
      calls++;
      if (calls === 1)
        return {
          stdout: "Electronic Arts/Dark Age of Camelot/camelot.exe\n",
          stderr: "",
          exitCode: 0,
        };
      const destination = args.at(-1)!;
      const nested = path.join(
        destination,
        "Electronic Arts",
        "Dark Age of Camelot",
      );
      await mkdir(nested, { recursive: true });
      await writeFile(path.join(nested, "camelot.exe"), "game");
      return { stdout: "", stderr: "", exitCode: 0 };
    },
  };
  await installClientArchive({
    archive: path.join(root, "client.zip"),
    targetPath: path.join(root, "game"),
    processes,
    platform: "linux",
  });
  assert.equal(
    (await stat(path.join(root, "game", "camelot.exe"))).isFile(),
    true,
  );
});

test("HTTPS manifest/source transport encodes paths and treats delete.json as optional", async () => {
  const requests: string[] = [];
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    requests.push(url);
    if (url.endsWith("delete.json")) return new Response("", { status: 404 });
    if (url.endsWith("client.json"))
      return Response.json([
        { path: "data/my file.dat", hash: "a".repeat(64), size: 3 },
      ]);
    return new Response("abc", { status: 200 });
  };
  const manifests = await fetchClientPatchManifests({
    baseUrl: "https://client.example/patch",
    fetch: fetcher,
  });
  assert.equal(manifests.client[0].path, "data/my file.dat");
  assert.deepEqual(manifests.delete, { files: [], folders: [] });
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-https-"));
  await new HttpsClientFileSource(
    "https://client.example/patch",
    fetcher,
  ).download({
    entry: manifests.client[0],
    destination: path.join(root, "download"),
    onProgress() {},
  });
  assert.ok(requests.some((request) => request.endsWith("data/my%20file.dat")));
});
