import type { ChildProcess } from "node:child_process";
import { randomUUID } from "node:crypto";
import { mkdir, readFile, rename, rm, stat, writeFile } from "node:fs/promises";
import path from "node:path";
import {
  buildCefControlCommand,
  buildCefCreateCommand,
  buildCefHostCommand,
  buildCefInjectorCommand,
  REQUIRED_CEF_RUNTIME_FILES,
  validateCefRuntimeManifest,
  validateCefWindowManifest,
  type CefRuntimeManifest,
  type CefWindowManifest,
  type CommandSpec,
} from "./cef-coordinator.ts";
import { downloadFile, extractZipSecurely } from "./files.ts";
import { findDaocProcess } from "./processes.ts";
import type { Logger, ProcessAdapter, ProcessRecord } from "./types.ts";
import { silentLogger } from "./types.ts";

const PREWARMED_CEF_WINDOW_KEYS = [
  "map",
  "craft",
  "minimenu",
  "inventory",
] as const;

async function exists(file: string, directory = false): Promise<boolean> {
  return stat(file).then(
    (value) => (directory ? value.isDirectory() : value.isFile()),
    () => false,
  );
}

export async function isValidCefRuntime(runtime: string): Promise<boolean> {
  return (
    (
      await Promise.all(
        REQUIRED_CEF_RUNTIME_FILES.map((file) =>
          exists(path.join(runtime, file)),
        ),
      )
    ).every(Boolean) && (await exists(path.join(runtime, "locales"), true))
  );
}

export type CefRuntimeInstallPhase =
  | "checking"
  | "downloading"
  | "extracting"
  | "ready";

export interface CefRuntimeInstallProgress {
  phase: CefRuntimeInstallPhase;
  percent: number;
  version?: string;
  receivedBytes?: number;
  totalBytes?: number;
  completedEntries?: number;
  totalEntries?: number;
}

export interface CefRuntimeInstallerDependencies {
  fetchManifest(url: string, signal?: AbortSignal): Promise<unknown>;
  downloadArchive(
    manifest: CefRuntimeManifest,
    destination: string,
    signal?: AbortSignal,
  ): Promise<void>;
  extractArchive(
    archive: string,
    destination: string,
    signal?: AbortSignal,
  ): Promise<void>;
}

export class CefRuntimeInstaller {
  private readonly cacheRoot: string;
  private readonly manifestUrl: string;
  private readonly dependencies: CefRuntimeInstallerDependencies;
  private readonly logger?: Logger;
  private readonly onProgress?: (progress: CefRuntimeInstallProgress) => void;

  constructor(
    cacheRoot: string,
    manifestUrl: string,
    dependencies: CefRuntimeInstallerDependencies,
    options: {
      logger?: Logger;
      onProgress?: (progress: CefRuntimeInstallProgress) => void;
    } = {},
  ) {
    this.cacheRoot = cacheRoot;
    this.manifestUrl = manifestUrl;
    this.dependencies = dependencies;
    this.logger = options.logger;
    this.onProgress = options.onProgress;
  }

  static withSystemAdapters(options: {
    cacheRoot: string;
    manifestUrl: string;
    processes: Pick<ProcessAdapter, "run">;
    fetch?: typeof globalThis.fetch;
    logger?: Logger;
    onProgress?: (progress: CefRuntimeInstallProgress) => void;
  }): CefRuntimeInstaller {
    const fetcher = options.fetch ?? globalThis.fetch;
    return new CefRuntimeInstaller(
      options.cacheRoot,
      options.manifestUrl,
      {
        async fetchManifest(url, signal) {
          const requestUrl = new URL(url);
          if (requestUrl.protocol !== "https:")
            throw new Error("CEF runtime manifest URL must use HTTPS.");
          requestUrl.searchParams.set("btuiNoCache", randomUUID());
          options.logger?.info("[CEF installer] fetching manifest", {
            url: requestUrl.toString(),
          });
          const response = await fetcher(requestUrl.toString(), {
            signal,
            cache: "no-store",
            headers: {
              "cache-control": "no-cache",
              pragma: "no-cache",
            },
          });
          if (!response.ok)
            throw new Error(
              `Failed to download CEF runtime manifest: HTTP ${response.status}.`,
            );
          return response.json();
        },
        downloadArchive: (manifest, destination, signal) => (
          options.logger?.info("[CEF installer] downloading runtime", {
            version: manifest.version,
            url: manifest.archiveUrl,
            destination,
          }),
          downloadFile({
            url: manifest.archiveUrl,
            destination,
            expectedSha256: manifest.sha256,
            fetch: fetcher,
            signal,
            onProgress: (receivedBytes, totalBytes) =>
              options.onProgress?.({
                phase: "downloading",
                percent: totalBytes
                  ? Math.min(80, Math.round((receivedBytes / totalBytes) * 80))
                  : 0,
                version: manifest.version,
                receivedBytes,
                totalBytes,
              }),
          })
        ),
        extractArchive: (archive, destination, signal) => {
          options.logger?.info("[CEF installer] extracting runtime", {
            archive,
            destination,
          });
          signal?.throwIfAborted();
          return extractZipSecurely(
            archive,
            destination,
            undefined,
            undefined,
            (completedEntries, totalEntries) =>
              options.onProgress?.({
                phase: "extracting",
                percent: totalEntries
                  ? 80 + Math.round((completedEntries / totalEntries) * 20)
                  : 80,
                completedEntries,
                totalEntries,
              }),
          );
        },
      },
      { logger: options.logger, onProgress: options.onProgress },
    );
  }

  async activeRuntime(): Promise<string | undefined> {
    const activeVersionPath = path.join(this.cacheRoot, "active-version.txt");
    const version = await readFile(activeVersionPath, "utf8").then(
      (value) => value.trim(),
      () => "",
    );
    if (!/^[\w.-]{1,80}$/.test(version)) {
      this.logger?.info("[CEF installer] no valid active runtime marker", {
        cacheRoot: this.cacheRoot,
        activeVersionPath,
        marker: version || "missing",
      });
      return undefined;
    }
    const runtime = path.join(this.cacheRoot, version);
    const missing = await this.missingRuntimeRequirements(runtime);
    if (missing.length > 0) {
      this.logger?.warn("[CEF installer] active runtime rejected", {
        version,
        runtime,
        missing,
      });
      return undefined;
    }
    this.logger?.info("[CEF installer] active runtime is valid", {
      version,
      runtime,
    });
    return runtime;
  }

  async ensure(signal?: AbortSignal): Promise<string> {
    signal?.throwIfAborted();
    this.onProgress?.({ phase: "checking", percent: 0 });
    const manifest = validateCefRuntimeManifest(
      await this.dependencies.fetchManifest(this.manifestUrl, signal),
    );
    const active = await this.activeRuntime();
    this.logger?.info("[CEF installer] resolved manifest and cache", {
      manifestVersion: manifest.version,
      activeRuntime: active ?? "none",
      cacheRoot: this.cacheRoot,
    });
    if (active && path.basename(active) === manifest.version) {
      this.onProgress?.({
        phase: "ready",
        percent: 100,
        version: manifest.version,
      });
      return active;
    }
    return this.install(manifest, signal);
  }

  async install(
    manifestValue: CefRuntimeManifest,
    signal?: AbortSignal,
  ): Promise<string> {
    const manifest = validateCefRuntimeManifest(manifestValue);
    await mkdir(this.cacheRoot, { recursive: true });
    const runtime = path.join(this.cacheRoot, manifest.version);
    if (await isValidCefRuntime(runtime)) {
      this.logger?.info(
        "[CEF installer] activating valid cached manifest version",
        {
          version: manifest.version,
          runtime,
        },
      );
      await this.activate(manifest.version);
      this.onProgress?.({
        phase: "ready",
        percent: 100,
        version: manifest.version,
      });
      return runtime;
    }
    this.logger?.warn(
      "[CEF installer] manifest runtime requires installation",
      {
        version: manifest.version,
        runtime,
        missing: await this.missingRuntimeRequirements(runtime),
      },
    );
    const archive = path.join(this.cacheRoot, `${manifest.version}.zip.part`);
    const staging = path.join(
      this.cacheRoot,
      `${manifest.version}.installing-${process.pid}`,
    );
    await rm(archive, { force: true });
    await rm(staging, { recursive: true, force: true });
    try {
      signal?.throwIfAborted();
      await this.dependencies.downloadArchive(manifest, archive, signal);
      await mkdir(staging, { recursive: true });
      await this.dependencies.extractArchive(archive, staging, signal);
      signal?.throwIfAborted();
      if (!(await isValidCefRuntime(staging)))
        throw new Error(
          "CEF runtime archive is missing required runtime files.",
        );
      await rm(runtime, { recursive: true, force: true });
      await rename(staging, runtime);
      await this.activate(manifest.version);
      this.onProgress?.({
        phase: "ready",
        percent: 100,
        version: manifest.version,
      });
      return runtime;
    } finally {
      await rm(archive, { force: true });
      await rm(staging, { recursive: true, force: true });
    }
  }

  private async missingRuntimeRequirements(runtime: string): Promise<string[]> {
    const checks = await Promise.all(
      REQUIRED_CEF_RUNTIME_FILES.map(async (file) => ({
        file,
        present: await exists(path.join(runtime, file)),
      })),
    );
    const missing: string[] = checks
      .filter(({ present }) => !present)
      .map(({ file }) => file);
    if (!(await exists(path.join(runtime, "locales"), true)))
      missing.push("locales/");
    return missing;
  }

  private async activate(version: string): Promise<void> {
    const temporary = path.join(
      this.cacheRoot,
      `active-version.${process.pid}.tmp`,
    );
    await writeFile(temporary, version, "utf8");
    await rename(temporary, path.join(this.cacheRoot, "active-version.txt"));
  }
}

export interface CefLifecycleStatus {
  running: boolean;
  runtime?: string;
  hostPids: number[];
  injecting: boolean;
  lastError?: string;
}

export class CefLifecycle {
  private controller?: AbortController;
  private managedHost?: ChildProcess;
  private runtime?: string;
  private token = "";
  private injecting = false;
  private lastError?: string;
  private readonly options: {
    installer: CefRuntimeInstaller;
    processes: ProcessAdapter;
    terminate(pid: number): Promise<void>;
    windows: CefWindowManifest;
    uiOrigin?: string;
    realtimeRelay?: { url: string; token: string };
    logger?: Logger;
    delay?: (ms: number) => Promise<void>;
    authAttempts?: number;
    authRetryDelayMs?: number;
    injectorPollMs?: number;
    healthPollMs?: number;
    commandWrapper?: (spec: CommandSpec) => CommandSpec;
  };

  constructor(options: {
    installer: CefRuntimeInstaller;
    processes: ProcessAdapter;
    terminate(pid: number): Promise<void>;
    windows: CefWindowManifest;
    uiOrigin?: string;
    realtimeRelay?: { url: string; token: string };
    logger?: Logger;
    delay?: (ms: number) => Promise<void>;
    authAttempts?: number;
    authRetryDelayMs?: number;
    injectorPollMs?: number;
    healthPollMs?: number;
    commandWrapper?: (spec: CommandSpec) => CommandSpec;
  }) {
    this.options = options;
    validateCefWindowManifest(options.windows);
  }

  async start(token: string): Promise<CefLifecycleStatus> {
    this.options.logger?.info("[CEF lifecycle] starting", {
      tokenPresent: Boolean(token),
      uiOrigin: this.options.uiOrigin,
    });
    await this.shutdown();
    this.token = token;
    this.controller = new AbortController();
    this.runtime = await this.options.installer.ensure(this.controller.signal);
    this.options.logger?.info("[CEF lifecycle] runtime ready", {
      runtime: this.runtime,
    });
    await rm(path.join(this.runtime, "btui-game-bridge.log"), { force: true });
    void this.streamBridgeDiagnostics(this.controller.signal).catch((error) =>
      this.recordError(error),
    );
    await this.ensureHost(this.controller.signal);
    this.options.logger?.info("[CEF lifecycle] host ready");
    await this.refreshAuthAndHide(this.controller.signal);
    this.options.logger?.info(
      "[CEF lifecycle] authenticated and surfaces hidden",
    );
    this.injecting = true;
    void this.injectWhenDaocStarts(this.controller.signal).catch((error) =>
      this.recordError(error),
    );
    void this.monitor(this.controller.signal).catch((error) =>
      this.recordError(error),
    );
    return this.status();
  }

  async control(
    windowKey: string,
    action: "show" | "hide" | "toggle",
  ): Promise<void> {
    if (!this.runtime) throw new Error("CEF lifecycle has not been started.");
    const window = this.options.windows.windows.find(
      (candidate) => candidate.key === windowKey,
    );
    if (!window)
      throw new Error(`No configured CEF surface with key ${windowKey}.`);
    this.options.logger?.info("[CEF lifecycle] controlling window", {
      routePath: window.path,
      key: window.key,
      action,
    });
    const controlled = await this.run(
      buildCefControlCommand({
        runtime: this.runtime,
        key: window.key,
        action,
      }),
    );
    if (controlled.exitCode === 0 || action === "hide") return;

    // Surfaces are created lazily. A first show/toggle creates the requested
    // surface; later requests use the control command above without reloading.
    await this.runChecked(
      buildCefCreateCommand({
        runtime: this.runtime,
        window,
        uiOrigin: this.options.uiOrigin,
        realtimeRelay: this.options.realtimeRelay,
      }),
    );
  }

  async status(): Promise<CefLifecycleStatus> {
    const hostPids = this.runtime
      ? await this.hostProcesses(this.runtime).then((items) =>
          items.map((item) => item.pid),
        )
      : [];
    return {
      running: hostPids.length > 0,
      runtime: this.runtime,
      hostPids,
      injecting: this.injecting,
      lastError: this.lastError,
    };
  }

  async shutdown(): Promise<void> {
    this.controller?.abort();
    this.controller = undefined;
    this.injecting = false;
    if (this.managedHost?.pid && this.managedHost.exitCode === null)
      this.managedHost.kill();
    this.managedHost = undefined;
    if (this.runtime) {
      for (const window of this.options.windows.windows) {
        await this.run(
          buildCefControlCommand({
            runtime: this.runtime,
            key: window.key,
            action: "hide",
          }),
        ).catch(() => undefined);
      }
      for (const host of await this.hostProcesses(this.runtime)) {
        await this.options.terminate(host.pid).catch(() => undefined);
      }
    }
  }

  private async ensureHost(signal: AbortSignal): Promise<void> {
    const runtime = this.runtime!;
    let hosts = await this.hostProcesses(runtime);
    this.options.logger?.info("[CEF lifecycle] discovered hosts", {
      pids: hosts.map((host) => host.pid),
    });
    if (hosts.length > 0) {
      // Relay credentials are generated per launcher process and embedded in
      // the preloaded page URLs, so an inherited host must be recreated.
      if (this.options.realtimeRelay) {
        for (const host of hosts) await this.options.terminate(host.pid);
        await this.delay(250, signal);
        hosts = [];
      }
    }
    if (hosts.length > 0) {
      const compatible = await this.run(
        buildCefControlCommand({
          runtime,
          key: "@auth",
          action: "refresh",
          token: this.token,
        }),
      );
      if (compatible.exitCode === 0) return;
      for (const host of hosts) await this.options.terminate(host.pid);
      await this.delay(250, signal);
      hosts = [];
    }
    const registryPath = path.join(runtime, "btui-mvp.registry");
    await rm(registryPath, { force: true });
    this.options.logger?.info("[CEF lifecycle] removed stale registry", {
      registryPath,
    });
    const spec = this.wrapCommand(
      buildCefHostCommand({
        runtime,
        token: this.token,
        manifest: this.options.windows,
        uiOrigin: this.options.uiOrigin,
        realtimeRelay: this.options.realtimeRelay,
        preloadWindowKeys: PREWARMED_CEF_WINDOW_KEYS,
      }),
    );
    this.managedHost = this.options.processes.spawn(spec.command, spec.args, {
      cwd: spec.cwd,
      env: spec.env,
      stdio: ["ignore", "pipe", "pipe"],
    });
    this.options.logger?.info("[CEF lifecycle] host spawned", {
      command: spec.command,
      pid: this.managedHost.pid,
    });
    this.managedHost.stdout?.on("data", (chunk) =>
      this.options.logger?.info("[CEF host stdout]", String(chunk).trimEnd()),
    );
    this.managedHost.stderr?.on("data", (chunk) =>
      this.options.logger?.warn("[CEF host stderr]", String(chunk).trimEnd()),
    );
    this.managedHost.once("error", (error) => this.recordError(error));
    this.managedHost.once("exit", (code, signalName) =>
      this.options.logger?.warn("[CEF lifecycle] host exited", {
        code,
        signal: signalName,
      }),
    );
  }

  private async refreshAuthAndHide(signal: AbortSignal): Promise<void> {
    const runtime = this.runtime!;
    await this.retry(
      async () =>
        (
          await this.run(
            buildCefControlCommand({
              runtime,
              key: "@auth",
              action: "refresh",
              token: this.token,
            }),
          )
        ).exitCode === 0,
      "Could not refresh the CEF host access token.",
      signal,
    );
  }

  private async injectWhenDaocStarts(signal: AbortSignal): Promise<void> {
    let processSeen = false;
    while (!signal.aborted) {
      if (findDaocProcess(await this.options.processes.list())) {
        if (!processSeen) {
          processSeen = true;
          this.options.logger?.info(
            "[CEF lifecycle] DAoC detected; starting injector",
          );
        }
        const result = await this.run(buildCefInjectorCommand(this.runtime!));
        if (result.exitCode === 0) {
          this.options.logger?.info("[CEF lifecycle] injector succeeded");
          this.injecting = false;
          return;
        }
        this.options.logger?.warn("[CEF lifecycle] injector attempt failed", {
          exitCode: result.exitCode,
          stderr: result.stderr.trim(),
        });
      }
      await this.delay(this.options.injectorPollMs ?? 1000, signal);
    }
  }

  private async monitor(signal: AbortSignal): Promise<void> {
    while (!signal.aborted) {
      await this.delay(this.options.healthPollMs ?? 5000, signal);
      if ((await this.hostProcesses(this.runtime!)).length === 0) {
        this.options.logger?.warn("CEF host stopped; restarting.");
        await this.ensureHost(signal);
        await this.refreshAuthAndHide(signal);
      }
    }
  }

  private async streamBridgeDiagnostics(signal: AbortSignal): Promise<void> {
    const diagnosticPath = path.join(this.runtime!, "btui-game-bridge.log");
    let emittedLength = 0;
    while (!signal.aborted) {
      const contents = await readFile(diagnosticPath, "utf8").catch(
        (error: NodeJS.ErrnoException) => {
          if (error.code === "ENOENT") return "";
          throw error;
        },
      );
      if (contents.length < emittedLength) emittedLength = 0;
      const appended = contents.slice(emittedLength);
      emittedLength = contents.length;
      for (const line of appended.split(/\r?\n/u).filter(Boolean)) {
        this.options.logger?.info("[CEF bridge]", line);
      }
      await this.delay(500, signal);
    }
  }

  private async hostProcesses(runtime: string): Promise<ProcessRecord[]> {
    const executable = path.resolve(runtime, "btui_cef_host.exe").toLowerCase();
    return (await this.options.processes.list()).filter(
      (process) =>
        (process.executable
          ? path.resolve(process.executable).toLowerCase() === executable
          : false) ||
        process.name.toLowerCase() === "btui_cef_host.exe" ||
        process.commandLine?.toLowerCase().includes("btui_cef_host.exe"),
    );
  }

  private run(spec: CommandSpec) {
    spec = this.wrapCommand(spec);
    return this.options.processes.run(spec.command, spec.args, {
      cwd: spec.cwd,
      env: spec.env,
    });
  }
  private wrapCommand(spec: CommandSpec): CommandSpec {
    return this.options.commandWrapper?.(spec) ?? spec;
  }
  private async runChecked(spec: CommandSpec): Promise<void> {
    const result = await this.run(spec);
    this.options.logger?.info("[CEF lifecycle] command completed", {
      command: path.basename(spec.command),
      exitCode: result.exitCode,
      stderr: result.stderr.trim(),
    });
    if (result.exitCode !== 0)
      throw new Error(
        result.stderr ||
          `CEF command failed with exit code ${result.exitCode}.`,
      );
  }
  private async retry(
    operation: () => Promise<boolean>,
    message: string,
    signal: AbortSignal,
  ): Promise<void> {
    for (
      let attempt = 0;
      attempt < (this.options.authAttempts ?? 240);
      attempt++
    ) {
      signal.throwIfAborted();
      if (await operation()) return;
      await this.delay(this.options.authRetryDelayMs ?? 250, signal);
    }
    throw new Error(message);
  }
  private delay(ms: number, signal: AbortSignal): Promise<void> {
    if (this.options.delay)
      return this.options.delay(ms).then(() => signal.throwIfAborted());
    return new Promise((resolve, reject) => {
      const timer = setTimeout(resolve, ms);
      signal.addEventListener(
        "abort",
        () => {
          clearTimeout(timer);
          reject(signal.reason ?? new Error("Cancelled"));
        },
        { once: true },
      );
    });
  }
  private recordError(error: unknown): void {
    if ((error as Error).name === "AbortError") return;
    this.lastError = (error as Error).message;
    (this.options.logger ?? silentLogger).error("CEF lifecycle failure", error);
  }
}
