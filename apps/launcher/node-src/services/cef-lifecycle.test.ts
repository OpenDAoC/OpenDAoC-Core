import assert from "node:assert/strict";
import { EventEmitter } from "node:events";
import {
  mkdtemp,
  mkdir,
  readFile,
  rm,
  stat,
  writeFile,
} from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { PassThrough } from "node:stream";
import test from "node:test";
import type { ChildProcess } from "node:child_process";
import {
  CefLifecycle,
  CefRuntimeInstaller,
  isValidCefRuntime,
  prepareCefRegistry,
} from "./cef-lifecycle.ts";
import {
  createCefSessionPaths,
  REQUIRED_CEF_RUNTIME_FILES,
} from "./cef-coordinator.ts";
import type { ProcessAdapter, ProcessRecord } from "./types.ts";

const runtimeManifest = {
  version: "1.2.3",
  platform: "windows" as const,
  architecture: "x86" as const,
  protocolVersion: 4,
  registryVersion: 7,
  archiveUrl: "https://example.test/cef.zip",
  sha256: "a".repeat(64),
};

test("production CEF runtime excludes client-distributed bridge tools", () => {
  const requiredFiles: readonly string[] = REQUIRED_CEF_RUNTIME_FILES;
  assert.equal(requiredFiles.includes("btui_game_bridge.dll"), false);
  assert.equal(requiredFiles.includes("btui_game_patcher.exe"), false);
});

test("CEF lifecycle shutdown tolerates a managed host that already exited", async () => {
  const lifecycle = new CefLifecycle({
    installer: {} as never,
    processes: {} as never,
    windows,
    async terminate() {},
  });
  const child = Object.assign(new EventEmitter(), {
    pid: 123,
    exitCode: null as number | null,
    kill() {
      throw Object.assign(new Error("kill ESRCH"), { code: "ESRCH" });
    },
  }) as unknown as ChildProcess;
  (
    lifecycle as unknown as {
      managedHost?: ChildProcess;
    }
  ).managedHost = child;

  await assert.doesNotReject(lifecycle.shutdown());
});

test("CEF lifecycle without running-session reuse keeps its own session across restarts", async () => {
  // Another client is running, as when automation runs beside other local servers.
  const processes = {
    list: async () => [{ name: "game1127.dll", pid: 7 }],
  } as unknown as ProcessAdapter;
  const resolve = (lifecycle: CefLifecycle) =>
    (
      lifecycle as unknown as {
        resolveSessionId(runtime: string): Promise<string>;
      }
    ).resolveSessionId(os.tmpdir());
  const own = new CefLifecycle({
    installer: {} as never,
    processes,
    windows,
    async terminate() {},
    reuseRunningSession: false,
  });
  const first = await resolve(own);
  assert.equal(await resolve(own), first);

  const another = new CefLifecycle({
    installer: {} as never,
    processes,
    windows,
    async terminate() {},
    reuseRunningSession: false,
  });
  assert.notEqual(await resolve(another), first);
});

test("CEF lifecycle shutdown terminates orphaned host processes", async () => {
  const runtime = path.join(os.tmpdir(), "bt-cef-orphan-runtime");
  let records: ProcessRecord[] = [
    {
      pid: 501,
      name: "btui_cef_host.exe",
      executable: path.join(runtime, "btui_cef_host.exe"),
      commandLine: path.join(runtime, "btui_cef_host.exe"),
    },
  ];
  const terminated: number[] = [];
  const lifecycle = new CefLifecycle({
    installer: {} as never,
    processes: {
      async list() {
        return records;
      },
      async run() {
        return { stdout: "", stderr: "", exitCode: 0 };
      },
    } as never,
    windows,
    terminate: async (pid) => {
      terminated.push(pid);
      records = records.filter((process) => process.pid !== pid);
    },
  });
  (lifecycle as unknown as { runtime: string }).runtime = runtime;

  await lifecycle.shutdown();

  assert.deepEqual(terminated, [501]);
  assert.deepEqual(records, []);
});

test("CEF lifecycle beside other launchers leaves their hosts running", async () => {
  const runtime = path.join(os.tmpdir(), "bt-cef-shared-runtime");
  const records: ProcessRecord[] = [
    {
      pid: 503,
      name: "btui_cef_host.exe",
      executable: path.join(runtime, "btui_cef_host.exe"),
      commandLine: path.join(runtime, "btui_cef_host.exe"),
    },
  ];
  const terminated: number[] = [];
  const lifecycle = new CefLifecycle({
    installer: {} as never,
    processes: {
      async list() {
        return records;
      },
      async run() {
        return { stdout: "", stderr: "", exitCode: 0 };
      },
    } as never,
    windows,
    terminate: async (pid) => {
      terminated.push(pid);
    },
    reuseRunningSession: false,
  });
  (lifecycle as unknown as { runtime: string }).runtime = runtime;

  assert.deepEqual((await lifecycle.status()).hostPids, []);
  await lifecycle.shutdown();

  assert.deepEqual(terminated, []);
});

test("CEF lifecycle serializes overlapping shutdown requests", async () => {
  const runtime = path.join(os.tmpdir(), "bt-cef-overlapping-shutdown-runtime");
  let records: ProcessRecord[] = [
    {
      pid: 502,
      name: "btui_cef_host.exe",
      executable: path.join(runtime, "btui_cef_host.exe"),
      commandLine: path.join(runtime, "btui_cef_host.exe"),
    },
  ];
  const calls: string[][] = [];
  const terminated: number[] = [];
  const lifecycle = new CefLifecycle({
    installer: {} as never,
    processes: {
      async list() {
        return records;
      },
      async run(command: string, args: readonly string[]) {
        calls.push([command, ...args]);
        return { stdout: "", stderr: "", exitCode: 0 };
      },
    } as never,
    windows,
    terminate: async (pid) => {
      terminated.push(pid);
      records = records.filter((process) => process.pid !== pid);
    },
  });
  (lifecycle as unknown as { runtime: string }).runtime = runtime;

  await Promise.all([lifecycle.shutdown(), lifecycle.shutdown()]);

  assert.equal(calls.length, windows.windows.length);
  assert.deepEqual(terminated, [502]);
  assert.deepEqual(records, []);
  assert.equal(
    (lifecycle as unknown as { runtime?: string }).runtime,
    undefined,
  );
});

const windows = {
  version: 1,
  windows: [
    { key: "map", path: "/btui/map", width: 100, height: 100, x: 1, y: 2 },
    {
      key: "craft",
      path: "/btui/craft",
      width: 100,
      height: 100,
      x: 1,
      y: 2,
    },
    {
      key: "minimenu",
      path: "/btui/minimenu",
      width: 100,
      height: 100,
      x: 1,
      y: 2,
    },
    {
      key: "inventory",
      path: "/btui/inventory",
      width: 100,
      height: 100,
      x: 1,
      y: 2,
    },
    {
      key: "group",
      path: "/btui/group",
      width: 100,
      height: 100,
      x: 1,
      y: 2,
    },
  ],
};

test("CEF lifecycle reuses a registry locked by the running game", async () => {
  const registryPath = "C:\\Blackthorn\\btui-mvp.registry";
  const warnings: Array<{ message: string; details: unknown }> = [];
  const result = await prepareCefRegistry(registryPath, {
    remove: async () => {
      throw Object.assign(new Error("resource busy or locked"), {
        code: "EBUSY",
      });
    },
    logger: {
      debug() {},
      info() {},
      warn: (message, details) => warnings.push({ message, details }),
      error() {},
    },
  });

  assert.equal(result, "reused");
  assert.deepEqual(warnings, [
    {
      message:
        "[CEF lifecycle] registry is held by the running game; reusing it",
      details: { registryPath },
    },
  ]);
});

test("CEF lifecycle does not hide unrelated registry removal failures", async () => {
  await assert.rejects(
    () =>
      prepareCefRegistry("denied.registry", {
        remove: async () => {
          throw Object.assign(new Error("access denied"), { code: "EACCES" });
        },
      }),
    { code: "EACCES" },
  );
});

async function writeRuntime(directory: string): Promise<void> {
  await mkdir(path.join(directory, "locales"), { recursive: true });
  await Promise.all(
    REQUIRED_CEF_RUNTIME_FILES.map((file) =>
      writeFile(path.join(directory, file), file),
    ),
  );
}

async function writeRuntimeReceipt(
  directory: string,
  manifest = runtimeManifest,
): Promise<void> {
  await writeFile(
    path.join(directory, ".btui-runtime.json"),
    JSON.stringify({
      version: manifest.version,
      target: "windows-x86",
      sha256: manifest.sha256,
      protocolVersion: manifest.protocolVersion,
      registryVersion: manifest.registryVersion,
    }),
  );
}

test("CEF runtime installer validates before activation and atomically activates on confirmation", async () => {
  const cache = await mkdtemp(path.join(os.tmpdir(), "bt-cef-"));
  let downloads = 0;
  const installer = new CefRuntimeInstaller(
    cache,
    "https://example.test/manifest.json",
    {
      async fetchManifest() {
        return runtimeManifest;
      },
      async downloadArchive(_manifest, destination) {
        downloads++;
        await writeFile(destination, "zip");
      },
      async extractArchive(_archive, destination) {
        await writeRuntime(destination);
      },
    },
  );
  const runtime = await installer.ensure();
  assert.equal(await isValidCefRuntime(runtime), true);
  await assert.rejects(readFile(path.join(cache, "active-version.txt")), {
    code: "ENOENT",
  });
  await installer.confirmRuntime(runtime);
  assert.equal(
    await readFile(path.join(cache, "active-version.txt"), "utf8"),
    `1.2.3-${"a".repeat(12)}`,
  );
  assert.equal(await installer.ensure(), runtime);
  assert.equal(downloads, 1);
  assert.equal(
    (await stat(path.join(runtime, "btui_cef_host.exe"))).isFile(),
    true,
  );
});

test("CEF runtime installer removes old generations only after cleanup is requested", async () => {
  const cache = await mkdtemp(path.join(os.tmpdir(), "bt-cef-cleanup-"));
  const oldRuntime = path.join(cache, `0.9.0-${"b".repeat(12)}`);
  await writeRuntime(oldRuntime);
  await writeRuntimeReceipt(oldRuntime, {
    ...runtimeManifest,
    version: "0.9.0",
    sha256: "b".repeat(64),
  });
  const installer = new CefRuntimeInstaller(
    cache,
    "https://example.test/manifest.json",
    {
      async fetchManifest() {
        return runtimeManifest;
      },
      async downloadArchive(_manifest, destination) {
        await writeFile(destination, "zip");
      },
      async extractArchive(_archive, destination) {
        await writeRuntime(destination);
      },
    },
  );

  const installed = await installer.ensure();
  assert.equal((await stat(oldRuntime)).isDirectory(), true);
  await installer.confirmRuntime(installed);
  await installer.cleanupOutdated(installed);
  await assert.rejects(stat(oldRuntime), { code: "ENOENT" });
  assert.equal((await stat(installed)).isDirectory(), true);
});

test("CEF runtime cleanup preserves an outdated generation that is locked", async () => {
  const cache = await mkdtemp(path.join(os.tmpdir(), "bt-cef-cleanup-locked-"));
  const oldRuntime = path.join(cache, `0.9.0-${"b".repeat(12)}`);
  await writeRuntime(oldRuntime);
  await writeRuntimeReceipt(oldRuntime, {
    ...runtimeManifest,
    version: "0.9.0",
    sha256: "b".repeat(64),
  });
  const warnings: string[] = [];
  const installer = new CefRuntimeInstaller(
    cache,
    "https://example.test/manifest.json",
    {
      async fetchManifest() {
        return runtimeManifest;
      },
      async downloadArchive(_manifest, destination) {
        await writeFile(destination, "zip");
      },
      async extractArchive(_archive, destination) {
        await writeRuntime(destination);
      },
      async removePath(target, options) {
        if (target === oldRuntime)
          throw Object.assign(new Error("operation not permitted"), {
            code: "EPERM",
          });
        await rm(target, options);
      },
    },
    {
      logger: {
        debug() {},
        info() {},
        warn: (message) => warnings.push(message),
        error() {},
      },
    },
  );

  const installed = await installer.ensure();
  await installer.confirmRuntime(installed);
  await installer.cleanupOutdated(installed);
  assert.equal((await stat(oldRuntime)).isDirectory(), true);
  assert.ok(
    warnings.includes(
      "[CEF installer] could not remove outdated runtime; preserving it",
    ),
  );
});

test("CEF runtime cleanup removes legacy generations with variable hash suffixes", async () => {
  const cache = await mkdtemp(path.join(os.tmpdir(), "bt-cef-cleanup-legacy-"));
  const legacyRuntimes = [
    "cef150-p3-r6-74aa3a0702187",
    "cef150-p3-r6-27234f7f3a0",
    "cef150-p4-r6-a9d817fb1263",
  ].map((name) => path.join(cache, name));
  for (const runtime of legacyRuntimes) await writeRuntime(runtime);
  const unrelated = path.join(cache, "not-a-cef-runtime");
  await mkdir(unrelated, { recursive: true });
  await writeFile(path.join(unrelated, "keep.txt"), "keep");

  const installer = new CefRuntimeInstaller(
    cache,
    "https://example.test/manifest.json",
    {
      async fetchManifest() {
        return runtimeManifest;
      },
      async downloadArchive(_manifest, destination) {
        await writeFile(destination, "zip");
      },
      async extractArchive(_archive, destination) {
        await writeRuntime(destination);
      },
    },
  );

  const installed = await installer.ensure();
  await installer.confirmRuntime(installed);
  await installer.cleanupOutdated(installed);

  for (const runtime of legacyRuntimes)
    await assert.rejects(stat(runtime), { code: "ENOENT" });
  assert.equal((await stat(unrelated)).isDirectory(), true);
});

test("CEF runtime installer bypasses an invalid runtime locked by another process", async () => {
  const cache = await mkdtemp(path.join(os.tmpdir(), "bt-cef-locked-"));
  const runtimeId = `1.2.3-${"a".repeat(12)}`;
  const lockedRuntime = path.join(cache, runtimeId);
  await writeRuntime(lockedRuntime);
  let removalAttempts = 0;
  const installer = new CefRuntimeInstaller(
    cache,
    "https://example.test/manifest.json",
    {
      async fetchManifest() {
        return runtimeManifest;
      },
      async downloadArchive(_manifest, destination) {
        await writeFile(destination, "zip");
      },
      async extractArchive(_archive, destination) {
        await writeRuntime(destination);
      },
      async removePath(target, options) {
        if (target === lockedRuntime) {
          removalAttempts++;
          throw Object.assign(new Error("operation not permitted"), {
            code: "EPERM",
          });
        }
        await rm(target, options);
      },
    },
  );

  const installed = await installer.ensure();
  assert.equal(removalAttempts, 5);
  assert.match(path.basename(installed), new RegExp(`^${runtimeId}-`));
  assert.notEqual(installed, lockedRuntime);
  assert.equal(await isValidCefRuntime(installed), true);
  await installer.confirmRuntime(installed);
  assert.equal(
    await readFile(path.join(cache, "active-version.txt"), "utf8"),
    path.basename(installed),
  );
});

test("CEF runtime manifest requests bypass Electron's HTTP cache", async () => {
  const cache = await mkdtemp(path.join(os.tmpdir(), "bt-cef-cache-"));
  const runtime = path.join(cache, runtimeManifest.version);
  await writeRuntime(runtime);
  await writeRuntimeReceipt(runtime);
  await writeFile(
    path.join(cache, "active-version.txt"),
    runtimeManifest.version,
  );
  let requestUrl: URL | undefined;
  let requestInit: RequestInit | undefined;
  const installer = CefRuntimeInstaller.withSystemAdapters({
    cacheRoot: cache,
    manifestUrl: "https://example.test/manifest.json?channel=stable",
    processes: {
      async run() {
        throw new Error("The cached runtime should not invoke a process.");
      },
    },
    fetch: (async (input, init) => {
      requestUrl = new URL(String(input));
      requestInit = init;
      return new Response(JSON.stringify(runtimeManifest), {
        headers: { "content-type": "application/json" },
      });
    }) as typeof globalThis.fetch,
  });

  assert.equal(await installer.ensure(), runtime);
  assert.equal(requestUrl?.searchParams.get("channel"), "stable");
  assert.ok(requestUrl?.searchParams.get("btuiNoCache"));
  assert.equal(requestInit?.cache, "no-store");
  assert.equal(
    new Headers(requestInit?.headers).get("cache-control"),
    "no-cache",
  );
});

test("CEF runtime installer replaces a same-version cache when SHA changes", async () => {
  const cache = await mkdtemp(path.join(os.tmpdir(), "bt-cef-sha-"));
  const runtime = path.join(cache, runtimeManifest.version);
  await writeRuntime(runtime);
  await writeRuntimeReceipt(runtime, {
    ...runtimeManifest,
    sha256: "b".repeat(64),
  });
  await writeFile(
    path.join(cache, "active-version.txt"),
    runtimeManifest.version,
  );
  let downloads = 0;
  const installer = new CefRuntimeInstaller(
    cache,
    "https://example.test/manifest.json",
    {
      async fetchManifest() {
        return runtimeManifest;
      },
      async downloadArchive(_manifest, destination) {
        downloads++;
        await writeFile(destination, "zip");
      },
      async extractArchive(_archive, destination) {
        await writeRuntime(destination);
      },
    },
  );

  const installed = await installer.ensure();
  assert.notEqual(installed, runtime);
  assert.equal(installed, path.join(cache, `1.2.3-${"a".repeat(12)}`));
  assert.equal(downloads, 1);
  assert.deepEqual(
    JSON.parse(
      await readFile(path.join(installed, ".btui-runtime.json"), "utf8"),
    ),
    {
      version: runtimeManifest.version,
      target: "windows-x86",
      sha256: runtimeManifest.sha256,
      protocolVersion: runtimeManifest.protocolVersion,
      registryVersion: runtimeManifest.registryVersion,
    },
  );
});

test("CEF runtime installer falls back to a valid active runtime during an outage", async () => {
  const cache = await mkdtemp(path.join(os.tmpdir(), "bt-cef-fallback-"));
  const runtime = path.join(cache, runtimeManifest.version);
  await writeRuntime(runtime);
  await writeRuntimeReceipt(runtime);
  await writeFile(
    path.join(cache, "active-version.txt"),
    runtimeManifest.version,
  );
  const installer = new CefRuntimeInstaller(
    cache,
    "https://example.test/manifest.json",
    {
      async fetchManifest() {
        throw new Error("temporary outage");
      },
      async downloadArchive() {
        throw new Error("download must not run");
      },
      async extractArchive() {
        throw new Error("extract must not run");
      },
    },
  );

  assert.equal(await installer.ensure(), runtime);
});

test("CEF runtime installer does not trust a runtime with an incompatible receipt", async () => {
  const cache = await mkdtemp(
    path.join(os.tmpdir(), "bt-cef-incompatible-receipt-"),
  );
  const runtime = path.join(cache, runtimeManifest.version);
  await writeRuntime(runtime);
  await writeRuntimeReceipt(runtime, {
    ...runtimeManifest,
    protocolVersion: 3,
  });
  await writeFile(
    path.join(cache, "active-version.txt"),
    runtimeManifest.version,
  );
  const installer = new CefRuntimeInstaller(
    cache,
    "https://example.test/manifest.json",
    {
      async fetchManifest() {
        throw new Error("temporary outage");
      },
      async downloadArchive() {
        throw new Error("download must not run");
      },
      async extractArchive() {
        throw new Error("extract must not run");
      },
    },
  );

  await assert.rejects(installer.ensure(), /temporary outage/);
});

async function checkChatLifecycle(
  t: import("node:test").TestContext,
  companion: boolean,
) {
  const cache = await mkdtemp(path.join(os.tmpdir(), "bt-cef-life-"));
  const installer = new CefRuntimeInstaller(
    cache,
    "https://example.test/manifest.json",
    {
      async fetchManifest() {
        return runtimeManifest;
      },
      async downloadArchive(_manifest, destination) {
        await writeFile(destination, "zip");
      },
      async extractArchive(_archive, destination) {
        await writeRuntime(destination);
      },
    },
  );
  const runtime = await installer.ensure();
  const hostExecutable = path.join(runtime, "btui_cef_host.exe");
  const staleRegistry = path.join(runtime, "btui-mvp.registry");
  const runningGameSession = "12345678-abcd";
  await writeFile(path.join(runtime, "active-session.txt"), runningGameSession);
  await writeFile(staleRegistry, "stale");
  let records: ProcessRecord[] = [
    {
      pid: 99,
      name: "btui_cef_host.exe",
      executable: hostExecutable,
      commandLine: hostExecutable,
    },
    { pid: 77, name: "game1127.dll" },
  ];
  const calls: string[][] = [];
  let spawnedArgs: string[] = [];
  let spawnAttempts = 0;
  let firstProbe = true;
  let heartbeat = 0;
  const hostStdout = new PassThrough();
  const hostStderr = new PassThrough();
  const child = Object.assign(new EventEmitter(), {
    pid: 100,
    exitCode: null as number | null,
    stdout: hostStdout,
    stderr: hostStderr,
    kill() {
      this.exitCode = 0;
      records = records.filter((item) => item.pid !== 100);
      return true;
    },
  }) as unknown as ChildProcess;
  const processes: ProcessAdapter = {
    async list() {
      return records;
    },
    async commandExists() {
      return true;
    },
    async run(command, args) {
      calls.push([command, ...args]);
      if (args.includes("@auth") && firstProbe) {
        firstProbe = false;
        return { stdout: "", stderr: "old", exitCode: 1 };
      }
      if (args.includes("@bridge"))
        return { stdout: String(++heartbeat), stderr: "", exitCode: 0 };
      return { stdout: "", stderr: "", exitCode: 0 };
    },
    spawn(command, args) {
      spawnAttempts++;
      if (spawnAttempts === 1) {
        const rejected = new EventEmitter() as ChildProcess;
        queueMicrotask(() =>
          rejected.emit(
            "error",
            Object.assign(new Error("spawn UNKNOWN"), { code: "UNKNOWN" }),
          ),
        );
        return rejected;
      }
      spawnedArgs = [...args];
      records.push({
        pid: 100,
        name: "btui_cef_host.exe",
        executable: command,
        commandLine: [command, ...args].join(" "),
      });
      return child;
    },
  };
  const terminated: number[] = [];
  const logEntries: Array<{
    level: string;
    message: string;
    details: unknown;
  }> = [];
  const lifecycle = new CefLifecycle({
    installer,
    processes,
    windows: {
      ...windows,
      windows: [
        ...windows.windows,
        {
          key: "overlay-tooltip",
          path: "/btui/tooltip-overlay",
          width: 1920,
          height: 1080,
          x: 0,
          y: 0,
        },
      ],
    },
    nativeChatOnly: () => companion,
    terminate: async (pid) => {
      terminated.push(pid);
      records = records.filter((item) => item.pid !== pid);
    },
    healthPollMs: 1000,
    injectorPollMs: 1,
    logger: {
      debug: (message, details) =>
        logEntries.push({ level: "debug", message, details }),
      info: (message, details) =>
        logEntries.push({ level: "info", message, details }),
      warn: (message, details) =>
        logEntries.push({ level: "warn", message, details }),
      error: (message, details) =>
        logEntries.push({ level: "error", message, details }),
    },
  });
  t.after(async () => lifecycle.shutdown());
  const started = await lifecycle.start("token");
  // Legacy runtime-root registries are no longer session registries and are
  // left untouched; the bridge no longer discovers them implicitly.
  assert.equal((await stat(staleRegistry)).isFile(), true);
  assert.deepEqual(terminated, [99]);
  assert.equal(spawnAttempts, 2);
  assert.equal(started.running, true);
  assert.deepEqual(
    spawnedArgs
      .filter((arg) => arg.startsWith("--window="))
      .map((arg) => arg.slice("--window=".length).split("|", 1)[0]),
    companion ? ["overlay-tooltip"] : ["map", "craft", "minimenu", "inventory"],
  );
  if (companion)
    assert.match(
      spawnedArgs.find((arg) => arg.startsWith("--window="))!,
      /btuiPresentation=companion/,
    );
  const expectedSession = createCefSessionPaths({
    platform: process.platform,
    runtime,
    sessionId: runningGameSession,
  });
  const expectedLogPath =
    expectedSession.cefLogPath ??
    path.join(expectedSession.nativeRoot, "btui-cef-native.log");
  assert.ok(spawnedArgs.includes(`--log-path=${expectedLogPath}`));
  hostStderr.write("renderer btuiRelayToken=secret-value");
  hostStderr.write("&next=1\n*** stack smashing detected ***: terminated\n");
  hostStderr.write("*** stack smashing detected ***: terminated\n");
  await new Promise((resolve) => setTimeout(resolve, 20));
  assert.equal(
    logEntries.filter(
      (entry) => entry.message === "[CEF crash signature detected]",
    ).length,
    1,
  );
  assert.doesNotMatch(JSON.stringify(logEntries), /secret-value/u);
  assert.match(JSON.stringify(logEntries), /\[redacted\]/u);
  const crashReport = await readFile(
    path.join(expectedSession.nativeRoot, "btui-cef-crashes.jsonl"),
    "utf8",
  );
  assert.match(crashReport, /stack smashing detected/u);
  assert.doesNotMatch(crashReport, /secret-value/u);
  assert.ok(
    calls.every((call) => !call.some((arg) => arg.includes("injector"))),
  );
  assert.ok(calls.some((call) => call.includes("refresh")));
  assert.equal((await lifecycle.status()).bridgeReady, true);
  const sessionRegistryArg = spawnedArgs.find((arg) =>
    arg.startsWith("--registry="),
  );
  assert.equal(
    sessionRegistryArg,
    `--registry=${expectedSession.nativeRegistry}`,
  );
  if (companion)
    await assert.rejects(lifecycle.control("map", "show"), /Companion display/);
  else {
    await lifecycle.control("map", "show");
    assert.ok(calls.some((call) => call.includes("show")));
  }
}
test("CEF lifecycle replaces host and detects the bridge (in-game UI)", (t) =>
  checkChatLifecycle(t, false));
test("Companion keeps native chat without preloading regular CEF panels", (t) =>
  checkChatLifecycle(t, true));

/**
 * A window is built the first time anyone asks for it, and the ask that builds
 * it is the one that fails: the show runs before the surface exists, so the
 * lifecycle falls through to a create. Until the show is repeated afterwards,
 * a window's first open leaves it built but never raised — which the player
 * sees as having to open everything twice.
 */
test("CEF lifecycle raises a surface it had to create first", async () => {
  const runtime = await mkdtemp(path.join(os.tmpdir(), "btui-create-show-"));
  const calls: string[][] = [];
  const existing = new Set<string>();

  const lifecycle = new CefLifecycle({
    installer: {
      async ensure() {
        return runtime;
      },
    } as never,
    processes: {
      async list() {
        return [];
      },
      async commandExists() {
        return true;
      },
      async run(_command: string, args: string[]) {
        calls.push([...args]);
        const key = args[1] ?? "";
        // The real control command fails until the host has picked the create
        // command up off the registry queue and built the browser.
        if (args.includes("@create")) {
          existing.add(args[2] ?? "");
          return { stdout: "", stderr: "", exitCode: 0 };
        }
        return existing.has(key)
          ? { stdout: "", stderr: "", exitCode: 0 }
          : { stdout: "", stderr: "", exitCode: 1 };
      },
      spawn() {
        return new EventEmitter() as never;
      },
    } as unknown as ProcessAdapter,
    windows,
    terminate: async () => {},
    delay: async () => {},
    createShowRetryDelayMs: 0,
  } as never);

  // Skips start(), which would download and spawn a host this test has no use
  // for. control() only needs to know where the runtime lives.
  (lifecycle as unknown as { runtime: string }).runtime = runtime;

  await lifecycle.control("map", "show");

  const actions = calls.map((call) => call.join(" "));
  const createIndex = actions.findIndex((call) => call.includes("@create"));
  const showAfterCreate = actions.findIndex(
    (call, index) => index > createIndex && call.includes("show"),
  );

  assert.ok(createIndex >= 0, "expected the missing surface to be created");
  assert.ok(
    showAfterCreate > createIndex,
    "expected a show to follow the create so the window is actually raised",
  );
});

/**
 * The sweep to character select is one command that reports what it put away,
 * not one command per configured window. The caller relies on that report to
 * raise the same stack again, so anything the host did not name — a window
 * that was already down, or a key this build does not configure — must not
 * come back on the way into the next world.
 */
test("CEF lifecycle hides every surface at once and reports what was up", async () => {
  const runtime = await mkdtemp(path.join(os.tmpdir(), "btui-hide-all-"));
  const calls: string[][] = [];

  const lifecycle = new CefLifecycle({
    installer: {
      async ensure() {
        return runtime;
      },
    } as never,
    processes: {
      async list() {
        return [];
      },
      async commandExists() {
        return true;
      },
      async run(_command: string, args: string[]) {
        calls.push([...args]);
        return {
          stdout: "map\ncraft\nretired-window\n",
          stderr: "",
          exitCode: 0,
        };
      },
      spawn() {
        return new EventEmitter() as never;
      },
    } as unknown as ProcessAdapter,
    windows,
    terminate: async () => {},
    delay: async () => {},
  } as never);

  (lifecycle as unknown as { runtime: string }).runtime = runtime;

  const hidden = await lifecycle.hideAllWindows();

  assert.deepEqual(hidden, ["map", "craft"]);
  assert.equal(calls.length, 1, "expected a single sweep command");
  assert.ok(calls[0]?.includes("@windows"));
  assert.ok(calls[0]?.includes("hide_all"));
});

test("CEF host spawn UNKNOWN on Windows names the likely block", async () => {
  const folder = await mkdtemp(path.join(os.tmpdir(), "bt-cef-blocked-"));
  let attempts = 0;
  const lifecycle = new CefLifecycle({
    installer: {} as never,
    processes: {
      async run() {
        return { stdout: "", stderr: "", exitCode: 0 };
      },
      spawn() {
        attempts++;
        const rejected = new EventEmitter() as ChildProcess;
        queueMicrotask(() =>
          rejected.emit(
            "error",
            Object.assign(new Error("spawn UNKNOWN"), { code: "UNKNOWN" }),
          ),
        );
        return rejected;
      },
    } as unknown as ProcessAdapter,
    windows,
    platform: "win32",
    environment: { SystemRoot: "C:\Windows" },
    delay: async () => {},
    async terminate() {},
  });
  const spawnHost = (
    lifecycle as unknown as {
      spawnHost(
        spec: { command: string; args: string[]; cwd: string },
        signal: AbortSignal,
      ): Promise<ChildProcess>;
    }
  ).spawnHost.bind(lifecycle);

  await assert.rejects(
    spawnHost(
      {
        command: path.join(folder, "btui_cef_host.exe"),
        args: [],
        cwd: folder,
      },
      new AbortController().signal,
    ),
    (error: Error & { cefSpawnBlock?: { cause: string } }) => {
      assert.match(error.message, /spawn UNKNOWN/);
      assert.match(
        error.message,
        /likely cause: btui_cef_host\.exe is missing/,
      );
      assert.equal(error.cefSpawnBlock?.cause, "missing");
      return true;
    },
  );
  assert.equal(attempts, 3);
});
