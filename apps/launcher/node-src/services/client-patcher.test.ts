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
  assert.deepEqual(
    parseClientManifest([
      {
        path: "btui_game_bridge.dll",
        hash: "a".repeat(64),
        size: 10,
        sha256: "c".repeat(64),
        downloadPath: "btui_game_bridge-b.dll",
        downloadHash: "b".repeat(64),
        downloadSize: 20,
        downloadSha256: "d".repeat(64),
      },
    ])[0],
    {
      path: "btui_game_bridge.dll",
      hash: "b".repeat(64),
      size: 20,
      sha256: "d".repeat(64),
      sourcePath: "btui_game_bridge-b.dll",
    },
  );
  assert.deepEqual(
    parseClientManifest([
      {
        path: "btui_game_bridge.dll",
        hash: "b".repeat(64),
        size: 20,
        sourcePath: "btui_game_bridge-b.dll",
      },
    ])[0],
    {
      path: "btui_game_bridge.dll",
      hash: "b".repeat(64),
      size: 20,
      sourcePath: "btui_game_bridge-b.dll",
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
  const sourcePaths: Array<string | undefined> = [];
  const source: ClientFileSource = {
    async download({ destination, onProgress, entry }) {
      attempts++;
      sourcePaths.push(entry.sourcePath);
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
    {
      path: "data/fresh.dat",
      hash: sha256Text(fresh),
      size: fresh.length,
      downloadPath: "data/fresh-v2.dat",
      downloadHash: sha256Text(fresh),
      downloadSize: fresh.length,
    },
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
  assert.deepEqual(sourcePaths, ["data/fresh-v2.dat", "data/fresh-v2.dat"]);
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

test("client patcher reuses preflight missing entries without rescanning", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-patch-prevalidated-"));
  const existing = "same";
  const missing = "fresh";
  await writeFile(path.join(root, "same.dat"), existing);
  let hashCalls = 0;
  const downloaded: string[] = [];
  const manifest = parseClientManifest([
    { path: "same.dat", hash: sha256Text(existing), size: existing.length },
    { path: "missing.dat", hash: sha256Text(missing), size: missing.length },
  ]);
  const patcher = new ClientPatcher({
    hashFile: async (file) => {
      hashCalls++;
      return sha256File(file);
    },
    source: {
      async download({ entry, destination }) {
        downloaded.push(entry.path);
        await writeFile(destination, missing);
      },
    },
  });
  const scanEvents: string[] = [];

  const result = await patcher.update({
    gamePath: root,
    manifest,
    prevalidatedMissingEntries: [manifest[1]!],
    onProgress: (progress) => scanEvents.push(progress.event),
  });

  assert.deepEqual(downloaded, ["missing.dat"]);
  assert.deepEqual(result.downloaded, ["missing.dat"]);
  assert.deepEqual(result.unchanged, ["same.dat"]);
  assert.equal(hashCalls, 1, "only the downloaded file is verified");
  assert.equal(scanEvents.includes("scanning"), false);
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

test("client patcher skips map files and map deletions when disabled", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-patch-maps-"));
  await mkdir(path.join(root, "ui", "maps"), { recursive: true });
  await writeFile(path.join(root, "ui", "maps", "keep.map"), "keep");
  await writeFile(path.join(root, "ui", "maps", "delete.map"), "keep");
  await writeFile(path.join(root, "old.dat"), "old");
  const downloaded: string[] = [];
  const patcher = new ClientPatcher({
    hashFile: sha256File,
    source: {
      async download({ entry, destination }) {
        downloaded.push(entry.path);
        await writeFile(destination, "fresh");
      },
    },
  });
  const manifest = parseClientManifest([
    { path: "ui/maps/new.map", hash: sha256Text("new"), size: 3 },
    { path: "data/new.dat", hash: sha256Text("fresh"), size: 5 },
  ]);

  const result = await patcher.update({
    gamePath: root,
    manifest,
    deleteManifest: {
      files: ["ui/maps/delete.map", "old.dat"],
      folders: ["ui"],
    },
    disableMapPatching: true,
  });

  assert.deepEqual(downloaded, ["data/new.dat"]);
  assert.deepEqual(result.downloaded, ["data/new.dat"]);
  assert.deepEqual(result.deleted, ["old.dat"]);
  assert.equal(
    await readFile(path.join(root, "ui", "maps", "keep.map"), "utf8"),
    "keep",
  );
  assert.equal(
    await readFile(path.join(root, "ui", "maps", "delete.map"), "utf8"),
    "keep",
  );
  assert.equal(
    await readFile(path.join(root, "data", "new.dat"), "utf8"),
    "fresh",
  );
});

test("installer extraction normalizes the legacy Electronic Arts directory", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-install-"));
  const archive = path.join(root, "client.zip");
  await writeFile(
    archive,
    Buffer.from(
      "UEsDBBQAAAAAAI+N/lwAAAAAAAAAAAAAAAAQACAARWxlY3Ryb25pYyBBcnRzL3V4CwABBAAAAAAEAAAAAFVUDQAHbn9ram5/a2puf2tqUEsDBBQAAAAAAI+N/lwAAAAAAAAAAAAAAAAkACAARWxlY3Ryb25pYyBBcnRzL0RhcmsgQWdlIG9mIENhbWVsb3QvdXgLAAEEAAAAAAQAAAAAVVQNAAduf2tqbn9ram5/a2pQSwMEFAAIAAgAj43+XAAAAAAAAAAAAAAAAC8AIABFbGVjdHJvbmljIEFydHMvRGFyayBBZ2Ugb2YgQ2FtZWxvdC9jYW1lbG90LmV4ZXV4CwABBAAAAAAEAAAAAFVUDQAHbn9ram5/a2puf2tqS0/MTQUAUEsHCIwxKyMGAAAABAAAAFBLAQIUAxQAAAAAAI+N/lwAAAAAAAAAAAAAAAAQABgAAAAAAAAAAAD/QQAAAABFbGVjdHJvbmljIEFydHMvdXgLAAEEAAAAAAQAAAAAVVQFAAFuf2tqUEsBAhQDFAAAAAAAj43+XAAAAAAAAAAAAAAAACQAGAAAAAAAAAAAAP9BTgAAAEVsZWN0cm9uaWMgQXJ0cy9EYXJrIEFnZSBvZiBDYW1lbG90L3V4CwABBAAAAAAEAAAAAFVUBQABbn9ralBLAQIUAxQACAAIAI+N/lyMMSsjBgAAAAQAAAAvABgAAAAAAAAAAAD/gbAAAABFbGVjdHJvbmljIEFydHMvRGFyayBBZ2Ugb2YgQ2FtZWxvdC9jYW1lbG90LmV4ZXV4CwABBAAAAAAEAAAAAFVUBQABbn9ralBLBQYAAAAAAwADADUBAAAzAQAAAAA=",
      "base64",
    ),
  );
  await installClientArchive({
    archive,
    targetPath: path.join(root, "game"),
    processes: { run: async () => ({ stdout: "", stderr: "", exitCode: 0 }) },
  });
  assert.equal(
    (await stat(path.join(root, "game", "camelot.exe"))).isFile(),
    true,
  );
});

test("HTTPS manifest/source transport encodes paths and treats delete.json as optional", async () => {
  const requests: Array<{ url: string; init?: RequestInit }> = [];
  const fetcher: typeof globalThis.fetch = async (input, init) => {
    const url = new URL(String(input));
    requests.push({ url: url.toString(), init });
    if (url.pathname.endsWith("/delete.json"))
      return new Response("", { status: 404 });
    if (url.pathname.endsWith("/client.json"))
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
  const manifestRequest = requests.find((request) =>
    request.url.includes("/client.json?"),
  );
  assert.ok(manifestRequest);
  assert.equal(manifestRequest.init?.cache, "no-store");
  assert.ok(new URL(manifestRequest.url).searchParams.has("btuiManifest"));
  assert.ok(
    requests.some((request) => request.url.endsWith("data/my%20file.dat")),
  );
});
