import assert from "node:assert/strict";
import { EventEmitter } from "node:events";
import { mkdtemp, mkdir, readFile, stat, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import type { ChildProcess } from "node:child_process";
import {
  CefLifecycle,
  CefRuntimeInstaller,
  isValidCefRuntime,
} from "./cef-lifecycle.ts";
import { REQUIRED_CEF_RUNTIME_FILES } from "./cef-coordinator.ts";
import type { ProcessAdapter, ProcessRecord } from "./types.ts";

const runtimeManifest = {
  version: "1.2.3",
  archiveUrl: "https://example.test/cef.zip",
  sha256: "a".repeat(64),
};
const windows = {
  version: 1,
  windows: [
    { key: "map", path: "/btui/map", width: 100, height: 100, x: 1, y: 2 },
  ],
};

async function writeRuntime(directory: string): Promise<void> {
  await mkdir(path.join(directory, "locales"), { recursive: true });
  await Promise.all(
    REQUIRED_CEF_RUNTIME_FILES.map((file) =>
      writeFile(path.join(directory, file), file),
    ),
  );
}

test("CEF runtime installer downloads, validates and atomically activates cache", async () => {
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
  assert.equal(
    await readFile(path.join(cache, "active-version.txt"), "utf8"),
    "1.2.3",
  );
  assert.equal(await installer.ensure(), runtime);
  assert.equal(downloads, 1);
  assert.equal(
    (await stat(path.join(runtime, "btui_cef_host.exe"))).isFile(),
    true,
  );
});

test("CEF runtime installer prefers a patched archive in the game directory", async () => {
  const cache = await mkdtemp(path.join(os.tmpdir(), "bt-cef-local-cache-"));
  const game = await mkdtemp(path.join(os.tmpdir(), "bt-cef-local-game-"));
  const archive = path.join(game, "btui-cef-windows-x86-2.0.0.zip");
  await writeFile(archive, "zip");
  let fetched = false;
  const installer = new CefRuntimeInstaller(
    cache,
    "https://example.test/manifest.json",
    {
      async fetchManifest() {
        fetched = true;
        return runtimeManifest;
      },
      async downloadArchive() {
        throw new Error("remote archive should not be downloaded");
      },
      async extractArchive(received, destination) {
        assert.equal(received, archive);
        await writeRuntime(destination);
      },
    },
    game,
  );
  const runtime = await installer.ensure();
  assert.equal(path.basename(runtime), "2.0.0");
  assert.equal(fetched, false);
});

test("CEF runtime installer reports Git LFS pointers in the game directory", async () => {
  const cache = await mkdtemp(path.join(os.tmpdir(), "bt-cef-lfs-cache-"));
  const game = await mkdtemp(path.join(os.tmpdir(), "bt-cef-lfs-game-"));
  await writeFile(
    path.join(game, "btui-cef-windows-x86-1.0.0.zip"),
    "version https://git-lfs.github.com/spec/v1\noid sha256:test\nsize 1\n",
  );
  const installer = new CefRuntimeInstaller(
    cache,
    "https://example.test/manifest.json",
    {
      async fetchManifest() {
        return runtimeManifest;
      },
      async downloadArchive() {},
      async extractArchive() {},
    },
    game,
  );
  await assert.rejects(() => installer.ensure(), /Git LFS pointer/);
});

test("CEF lifecycle replaces incompatible host, refreshes auth, hides windows and injects after DAoC appears", async () => {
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
  const runtime = path.join(cache, runtimeManifest.version);
  const hostExecutable = path.join(runtime, "btui_cef_host.exe");
  let records: ProcessRecord[] = [
    { pid: 99, name: "btui_cef_host.exe", executable: hostExecutable },
    { pid: 77, name: "game1127.dll" },
  ];
  const calls: string[][] = [];
  let firstProbe = true;
  const child = Object.assign(new EventEmitter(), {
    pid: 100,
    exitCode: null as number | null,
    stdout: null,
    stderr: null,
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
      return { stdout: "", stderr: "", exitCode: 0 };
    },
    spawn(command) {
      records.push({
        pid: 100,
        name: "btui_cef_host.exe",
        executable: command,
      });
      return child;
    },
  };
  const terminated: number[] = [];
  const lifecycle = new CefLifecycle({
    installer,
    processes,
    windows,
    terminate: async (pid) => {
      terminated.push(pid);
      records = records.filter((item) => item.pid !== pid);
    },
    healthPollMs: 1000,
  });
  const started = await lifecycle.start("token");
  assert.deepEqual(terminated, [99]);
  assert.equal(started.running, true);
  await new Promise((resolve) => setTimeout(resolve, 20));
  assert.ok(calls.some((call) => call[0].endsWith("btui_bridge_injector.exe")));
  assert.ok(calls.some((call) => call.includes("hide")));
  assert.equal((await lifecycle.status()).injecting, false);
  await lifecycle.control("/btui/map", true);
  assert.ok(calls.some((call) => call.includes("show")));
  await lifecycle.shutdown();
});
