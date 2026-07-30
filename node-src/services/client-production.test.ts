import assert from "node:assert/strict";
import { EventEmitter } from "node:events";
import { mkdtemp, mkdir, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { blake3File, blake3Text, keyedBlake3Text } from "./blake3.ts";
import { ClientBootstrapInstaller } from "./client-bootstrap.ts";
import {
  ClientOperations,
  type ClientOperationProgress,
} from "./client-operations.ts";
import type { ClientPatcher } from "./client-patcher.ts";
import { ConfigStore, defaultLauncherConfig } from "./config.ts";
import {
  getClientVersion,
  PowerShellFileVersionAdapter,
} from "./client-version.ts";
import type { ProcessAdapter } from "./types.ts";

test("BLAKE3 text, keyed and streaming file hashing match canonical behavior", async () => {
  assert.equal(
    blake3Text(""),
    "af1349b9f5f9a1a6a0404dea36dcc9499bcb25c9adc112b7cc9a93cae41f3262",
  );
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-blake3-"));
  const file = path.join(root, "payload");
  await writeFile(file, "blackthorn");
  assert.equal(await blake3File(file), blake3Text("blackthorn"));
  assert.equal(keyedBlake3Text(new Uint8Array(32), "blackthorn").length, 64);
  assert.throws(() => keyedBlake3Text(new Uint8Array(31), "x"), /32 bytes/);
});

test("client version validates PowerShell output and falls back to legacy version.txt", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-version-"));
  await writeFile(path.join(root, "game1127.dll"), "dll");
  await writeFile(path.join(root, "version.txt"), "legacy-1");
  let versionOutput = "1.127.0.7\r\n";
  const adapter = new PowerShellFileVersionAdapter({
    async run(command, args, options) {
      assert.equal(command, "powershell.exe");
      assert.ok(args.includes("-NonInteractive"));
      assert.equal(
        options?.env?.BT_CLIENT_VERSION_FILE,
        path.join(root, "game1127.dll"),
      );
      return { stdout: versionOutput, stderr: "", exitCode: 0 };
    },
  });
  assert.equal(
    await getClientVersion(root, { platform: "win32", windows: adapter }),
    "1.127.0.7",
  );
  versionOutput = "untrusted output";
  assert.equal(
    await getClientVersion(root, { platform: "win32", windows: adapter }),
    "legacy-1",
  );
  assert.equal(await getClientVersion(root, { platform: "linux" }), "legacy-1");
  assert.equal(
    await getClientVersion(path.join(root, "missing"), { platform: "linux" }),
    "0",
  );
});

test("client operations compose bootstrap install, patch launch, update progress and cancellation", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-ops-"));
  const resources = path.join(root, "resources");
  const game = path.join(root, "game");
  await mkdir(path.join(resources, "client-installer"), { recursive: true });
  await writeFile(
    path.join(resources, "client-installer", "camelot.exe"),
    "bootstrap",
  );
  const config = structuredClone(defaultLauncherConfig);
  config.gamePath = game;
  const store = new ConfigStore(path.join(root, "config.json"));
  await store.save(config);
  const spawns: string[] = [];
  const spawnOptions: Array<Parameters<ProcessAdapter["spawn"]>[2]> = [];
  const child = Object.assign(new EventEmitter(), {
    pid: 3,
    stdout: null,
    stderr: null,
  });
  let spawnAttempts = 0;
  const processes: ProcessAdapter = {
    async list() {
      return [];
    },
    async commandExists() {
      return true;
    },
    async run() {
      return { stdout: "", stderr: "", exitCode: 0 };
    },
    spawn(command, _args, options) {
      spawns.push(command);
      spawnOptions.push(options);
      queueMicrotask(() => {
        spawnAttempts++;
        if (spawnAttempts === 1) {
          child.emit(
            "error",
            Object.assign(new Error("access denied"), { code: "EACCES" }),
          );
        } else {
          child.emit("spawn");
        }
      });
      return child as never;
    },
  };
  let patchOptions:
    | { signal?: AbortSignal; onProgress?: (progress: unknown) => void }
    | undefined;
  const patcher = {
    async update(options: typeof patchOptions & { gamePath: string }) {
      patchOptions = options;
      options.onProgress?.({
        event: "complete",
        downloaded: 0,
        cached: 0,
        hashed: 0,
      });
      return {
        downloaded: [],
        unchanged: [],
        deleted: [],
        cacheHits: 0,
        filesHashed: 0,
      };
    },
  } as unknown as ClientPatcher;
  const fetcher: typeof globalThis.fetch = async (input) =>
    String(input).endsWith("client.json")
      ? Response.json([])
      : new Response("", { status: 404 });
  const operations = new ClientOperations({
    config: store,
    bootstrap: new ClientBootstrapInstaller(resources),
    processes,
    patcher,
    fetch: fetcher,
    bootstrapRetryDelayMs: 0,
  });
  const events: ClientOperationProgress[] = [];
  const installed = await operations.installGame({
    onProgress: (event) => events.push(event),
  });
  assert.equal(installed.installed, true);
  assert.equal(spawns[0], path.join(game, "camelot.exe"));
  assert.equal(spawns.length, 2, "EACCES launch is retried once");
  assert.equal(spawnOptions[0]?.windowsHide, false);
  assert.deepEqual(
    events
      .filter((event) => event.event === "install-status")
      .map((event) => event.status),
    ["installing", "launching", "complete"],
  );
  await operations.patchClient();
  const controller = new AbortController();
  const updateEvents: string[] = [];
  await operations.clientUpdate({
    signal: controller.signal,
    onProgress: (event) => updateEvents.push(event.event),
  });
  assert.equal(patchOptions?.signal, controller.signal);
  assert.deepEqual(updateEvents, ["complete"]);
  controller.abort();
  await assert.rejects(
    () => operations.clientUpdate({ signal: controller.signal }),
    /abort/i,
  );
});
