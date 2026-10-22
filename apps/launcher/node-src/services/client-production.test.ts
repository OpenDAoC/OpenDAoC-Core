import assert from "node:assert/strict";
import { EventEmitter } from "node:events";
import { mkdtemp, mkdir, readFile, writeFile } from "node:fs/promises";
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
  config.uiOptions.disableMapPatching = true;
  const store = new ConfigStore(path.join(root, "config.json"));
  await store.save(config);
  await mkdir(game, { recursive: true });
  await writeFile(path.join(game, "btui_game_bridge.dll"), "development");
  await writeFile(path.join(game, "obsolete.dat"), "obsolete");
  const atlantisUiPath = path.join(game, "ui", "atlantis");
  await mkdir(atlantisUiPath, { recursive: true });
  for (const fileName of [
    "realmwar_alb.xml",
    "realmwar_hib.xml",
    "realmwar_mid.xml",
  ]) {
    await writeFile(path.join(atlantisUiPath, fileName), fileName);
  }
  const customRegionsPath = path.join(
    game,
    "ui",
    "custom",
    "ArbitraryUI",
    "Maps",
    "regions.dat",
  );
  await mkdir(path.dirname(customRegionsPath), { recursive: true });
  await writeFile(
    customRegionsPath,
    "[region001]\nzone_count=1\nzone0_number=0\n[region239]\nzone_count=1\nzone0_number=239\n",
  );
  const spawns: string[] = [];
  const spawnOptions: Array<Parameters<ProcessAdapter["spawn"]>[2]> = [];
  const child = Object.assign(new EventEmitter(), {
    pid: 3,
    stdout: null,
    stderr: null,
  });
  let spawnAttempts = 0;
  const runs: Array<{ command: string; args: readonly string[] }> = [];
  const processes: ProcessAdapter = {
    async list() {
      return [];
    },
    async commandExists() {
      return true;
    },
    async run(command, args) {
      runs.push({ command, args });
      return { stdout: "41", stderr: "", exitCode: 0 };
    },
    spawn(command, _args, options) {
      spawns.push(command);
      spawnOptions.push(options);
      queueMicrotask(() => {
        spawnAttempts++;
        child.emit(
          "error",
          Object.assign(new Error("access denied"), { code: "EACCES" }),
        );
      });
      return child as never;
    },
  };
  let patchOptions:
    | {
        signal?: AbortSignal;
        onProgress?: (progress: unknown) => void;
        cachePath?: string;
        manifest?: Array<{ path: string }>;
        prevalidatedMissingEntries?: ReadonlyArray<{ path: string }>;
        disableMapPatching?: boolean;
      }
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
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    const pathname = new URL(url).pathname;
    if (pathname.endsWith("/client.json"))
      return Response.json([
        {
          path: "btui_game_bridge.dll",
          hash: "a".repeat(64),
          size: 123,
        },
        {
          path: "ui/maps/custom.map",
          hash: "c".repeat(64),
          size: 789,
        },
        { path: "data/normal.dat", hash: "b".repeat(64), size: 456 },
      ]);
    if (pathname.endsWith("/delete.json"))
      return Response.json({
        files: ["btui_game_bridge.dll", "obsolete.dat"],
        folders: [],
      });
    if (url.includes("daoc-live.prod"))
      return new Response(
        '<MythicMFT><product><manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos><filerepos><repo url="http://example.test/files/" /></filerepos></product></MythicMFT>',
      );
    return new Response("", { status: 404 });
  };
  const operations = new ClientOperations({
    config: store,
    bootstrap: new ClientBootstrapInstaller(resources),
    processes,
    patcher,
    cacheDirectory: path.join(root, "launcher-user-data", "client-cache"),
    fetch: fetcher,
    bootstrapRetryDelayMs: 0,
    platform: "win32",
    environment: { BTUI_CEF_DEV_RUNTIME: path.join(root, "cef-runtime") },
  });
  const events: ClientOperationProgress[] = [];
  const installed = await operations.installGame({
    onProgress: (event) => events.push(event),
  });
  assert.equal(installed.installed, true);
  assert.equal(installed.processId, 41);
  assert.equal(spawns[0], path.join(game, "camelot.exe"));
  assert.equal(
    spawns.length,
    3,
    "EACCES launch is retried before shell fallback",
  );
  assert.equal(spawnOptions[0]?.windowsHide, false);
  assert.equal(runs[0]?.command, "powershell.exe");
  assert.match(runs[0]?.args.at(-1) ?? "", /Start-Process/);
  assert.deepEqual(
    events
      .filter((event) => event.event === "install-status")
      .map((event) => event.status),
    ["installing", "launching", "complete"],
  );
  await operations.patchClient();
  const livePreflight = await operations.checkLiveClient();
  assert.equal(livePreflight.needsLiveRepair, false);
  assert.equal(livePreflight.needsPatching, true);
  assert.equal(livePreflight.deletePendingFiles, 1);
  assert.equal(
    await readFile(path.join(game, "obsolete.dat"), "utf8"),
    "obsolete",
  );
  assert.equal(
    await readFile(path.join(game, "btui_game_bridge.dll"), "utf8"),
    "development",
  );
  // A UAC worker has a fresh ClientOperations instance. It must be able to
  // resume the prepared plan from launcher-owned metadata without another
  // full verification pass.
  const resumedOperations = new ClientOperations({
    config: store,
    bootstrap: new ClientBootstrapInstaller(resources),
    processes,
    patcher,
    cacheDirectory: path.join(root, "launcher-user-data", "client-cache"),
    fetch: fetcher,
    bootstrapRetryDelayMs: 0,
    platform: "win32",
    environment: { BTUI_CEF_DEV_RUNTIME: path.join(root, "cef-runtime") },
  });
  const controller = new AbortController();
  const updateEvents: string[] = [];
  await resumedOperations.clientUpdate({
    signal: controller.signal,
    onProgress: (event) => updateEvents.push(event.event),
  });
  assert.equal(patchOptions?.signal, controller.signal);
  assert.match(
    patchOptions?.cachePath ?? "",
    /launcher-user-data[\\/]client-cache[\\/][0-9a-f]{64}$/,
  );
  assert.equal(patchOptions?.disableMapPatching, true);
  assert.deepEqual(
    patchOptions?.manifest?.map((entry) => entry.path),
    ["data/normal.dat"],
  );
  assert.deepEqual(
    patchOptions?.prevalidatedMissingEntries?.map((entry) => entry.path),
    ["data/normal.dat"],
  );
  assert.equal(
    await readFile(path.join(game, "btui_game_bridge.dll"), "utf8"),
    "development",
  );
  const patchedCustomRegions = await readFile(customRegionsPath, "utf8");
  assert.match(
    patchedCustomRegions,
    /\[region239\]\nzone_count=1\nzone0_number=0/,
  );
  assert.match(
    patchedCustomRegions,
    /;\[region239\]\n;zone_count=1\n;zone0_number=239/,
  );
  await assert.rejects(() => readFile(path.join(game, "obsolete.dat")), {
    code: "ENOENT",
  });
  // The startup preflight is the authoritative plan for this update. The
  // client operation must not verify the same files a second time.
  assert.equal(updateEvents.includes("verification"), false);
  assert.deepEqual(
    updateEvents.filter((event) => event !== "verification"),
    ["stage", "download-plan", "stage", "complete"],
  );
  controller.abort();
  await assert.rejects(
    () => operations.clientUpdate({ signal: controller.signal }),
    /abort/i,
  );
});

test("client preflight rejects a drive-relative Windows game path", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-invalid-game-path-"));
  const config = structuredClone(defaultLauncherConfig);
  config.gamePath = "E:";
  const store = new ConfigStore(path.join(root, "config.json"));
  await store.save(config);

  const operations = new ClientOperations({
    config: store,
    bootstrap: new ClientBootstrapInstaller(root),
    processes: {
      async list() {
        return [];
      },
      async commandExists() {
        return true;
      },
      async run() {
        return { stdout: "", stderr: "", exitCode: 0 };
      },
      spawn() {
        throw new Error("spawn should not be called");
      },
    },
    platform: "win32",
  });

  await assert.rejects(
    () => operations.checkLiveClient(),
    /not an absolute Windows folder path.*re-select the game folder/i,
  );
});

test("repairing reuses the live preflight and leaves Blackthorn files untouched", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-live-only-repair-"));
  const resources = path.join(root, "resources");
  const game = path.join(root, "game");
  await mkdir(path.join(resources, "client-installer"), { recursive: true });
  await mkdir(game, { recursive: true });
  await writeFile(path.join(game, "delete-me.dll"), "keep");

  const config = structuredClone(defaultLauncherConfig);
  config.gamePath = game;
  const store = new ConfigStore(path.join(root, "config.json"));
  await store.save(config);

  const signature =
    "AIDldoR6QjSFefGSP2X1Ep5mYJHoTCq+jLi6sGDmnichELZQavlxXLBz+Jmzv9xXZRl7ABfJyEDanHcaJH6prldHVdK6yOP+/onRCU3WDsw8FA6DrCWWRTeg7ng8FynEyTbUGaUSJYXNnlSr7HyyhaGTLGScVWXKJ9ReT9fcw6caNw==";
  const requests: string[] = [];
  let failLiveDownloads = false;
  const fetcher: typeof globalThis.fetch = async (input) => {
    const url = String(input);
    const pathname = new URL(url).pathname;
    requests.push(url);
    if (pathname.endsWith("/client.json"))
      return Response.json([
        { path: "blackthorn.dll", hash: "a".repeat(64), size: 10 },
      ]);
    if (pathname.endsWith("/delete.json"))
      return Response.json({ files: ["delete-me.dll"], folders: [] });
    if (url.includes("daoc-live.prod"))
      return new Response(
        '<MythicMFT><product><manifestrepos><repo url="http://example.test/manifest/" /></manifestrepos><filerepos><repo url="http://example.test/files/" /></filerepos><stage name="base" verifyunpacked="0"><package rpath="base"><manifest n="pkg.mft" /></package></stage></product></MythicMFT>',
      );
    if (url.endsWith("/base/pkg.mft"))
      return new Response('<MythicMFT><manifest n="files.mft" /></MythicMFT>');
    if (url.endsWith("/base/files.mft"))
      return new Response(
        `<MythicMFT><f n="live.dll" ul="4"><sig id="30" v="${signature}" /></f></MythicMFT>`,
      );
    if (url.includes("/base/unpacked/")) {
      if (failLiveDownloads) throw new TypeError("fetch failed");
      return new Response("live");
    }
    throw new Error(`Unexpected request ${url}`);
  };

  let patcherCalls = 0;
  const patcher = {
    async update() {
      patcherCalls++;
      return {
        downloaded: [],
        unchanged: [],
        deleted: [],
        cacheHits: 0,
        filesHashed: 0,
      };
    },
  } as unknown as ClientPatcher;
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
    spawn() {
      throw new Error("spawn should not be called");
    },
  };
  const operations = new ClientOperations({
    config: store,
    bootstrap: new ClientBootstrapInstaller(resources),
    processes,
    patcher,
    fetch: fetcher,
  });

  const preflight = await operations.checkLiveClient();
  assert.equal(preflight.needsLiveRepair, true);
  assert.equal(preflight.blackthornMissingFiles, 1);
  assert.equal(preflight.deletePendingFiles, 1);
  const progress: ClientOperationProgress[] = [];

  failLiveDownloads = true;
  const coldOperations = new ClientOperations({
    config: store,
    bootstrap: new ClientBootstrapInstaller(resources),
    processes,
    patcher,
    fetch: fetcher,
  });
  await assert.rejects(
    () => coldOperations.clientUpdate({ mode: "repairing" }),
    /fetch failed/,
    "repair should rebuild a missing preflight plan instead of requiring a prior check",
  );
  await assert.rejects(
    () => operations.clientUpdate({ mode: "repairing" }),
    /fetch failed/,
  );
  assert.equal(
    patcherCalls,
    0,
    "a failed live download must not continue into Blackthorn patching",
  );
  failLiveDownloads = false;
  const requestsAfterFailedRepair = requests.length;

  await operations.clientUpdate({
    mode: "repairing",
    onProgress: (event) => progress.push(event),
  });

  assert.equal(await readFile(path.join(game, "live.dll"), "utf8"), "live");
  assert.equal(
    await readFile(path.join(game, "delete-me.dll"), "utf8"),
    "keep",
  );
  assert.equal(patcherCalls, 0);
  assert.equal(
    requests.length - requestsAfterFailedRepair,
    1,
    "repair should download the planned live file without fetching manifests again",
  );
  assert.equal(
    progress.filter((event) => event.event === "verification").length,
    0,
  );

  const requestsAfterRepair = requests.length;
  await operations.clientUpdate({ mode: "entering-realm" });
  assert.equal(
    requests.length,
    requestsAfterRepair,
    "entering the realm after repair should not verify the live files again",
  );
  assert.equal(patcherCalls, 1);
  await assert.rejects(() => readFile(path.join(game, "delete-me.dll")), {
    code: "ENOENT",
  });
});

test("Linux client install and patch launch the PE32 bootstrap through configured Wine", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-linux-ops-"));
  const resources = path.join(root, "resources");
  const game = path.join(root, "game");
  await mkdir(path.join(resources, "client-installer"), { recursive: true });
  await writeFile(
    path.join(resources, "client-installer", "camelot.exe"),
    "bootstrap",
  );
  const config = structuredClone(defaultLauncherConfig);
  config.gamePath = game;
  config.uiOptions.linuxWineExecutable = "/opt/wine/bin/wine";
  config.uiOptions.linuxWinePrefix = path.join(root, "wine-prefix");
  const store = new ConfigStore(path.join(root, "config.json"));
  await store.save(config);
  const spawns: Array<{
    command: string;
    args: readonly string[];
    cwd?: string;
    winePrefix?: string;
  }> = [];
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
    spawn(command, args, options) {
      spawns.push({
        command,
        args,
        cwd: options?.cwd?.toString(),
        winePrefix: options?.env?.WINEPREFIX,
      });
      const child = Object.assign(new EventEmitter(), {
        pid: 73,
        stdout: null,
        stderr: null,
      });
      queueMicrotask(() => child.emit("spawn"));
      return child as never;
    },
  };
  const operations = new ClientOperations({
    config: store,
    bootstrap: new ClientBootstrapInstaller(resources),
    processes,
    platform: "linux",
    environment: {},
  });

  assert.equal((await operations.installGame()).processId, 73);
  assert.equal((await operations.patchClient()).processId, 73);
  assert.equal(spawns.length, 2);
  for (const spawn of spawns) {
    assert.equal(spawn.command, "/opt/wine/bin/wine");
    assert.deepEqual(spawn.args, [path.join(game, "camelot.exe")]);
    assert.equal(spawn.cwd, game);
    assert.equal(spawn.winePrefix, config.uiOptions.linuxWinePrefix);
  }
});
