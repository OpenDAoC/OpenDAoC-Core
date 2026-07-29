import type { ChildProcess } from "node:child_process";
import {
  mkdir,
  readFile,
  readdir,
  rename,
  rm,
  stat,
  writeFile,
} from "node:fs/promises";
import path from "node:path";
import {
  buildCefControlCommand,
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
  private readonly localArchiveDirectory?: string;

  constructor(
    cacheRoot: string,
    manifestUrl: string,
    dependencies: CefRuntimeInstallerDependencies,
    localArchiveDirectory?: string,
  ) {
    this.cacheRoot = cacheRoot;
    this.manifestUrl = manifestUrl;
    this.dependencies = dependencies;
    this.localArchiveDirectory = localArchiveDirectory;
  }

  static withSystemAdapters(options: {
    cacheRoot: string;
    manifestUrl: string;
    processes: Pick<ProcessAdapter, "run">;
    fetch?: typeof globalThis.fetch;
    localArchiveDirectory?: string;
  }): CefRuntimeInstaller {
    const fetcher = options.fetch ?? globalThis.fetch;
    return new CefRuntimeInstaller(
      options.cacheRoot,
      options.manifestUrl,
      {
        async fetchManifest(url, signal) {
          if (new URL(url).protocol !== "https:")
            throw new Error("CEF runtime manifest URL must use HTTPS.");
          const response = await fetcher(url, { signal });
          if (!response.ok)
            throw new Error(
              `Failed to download CEF runtime manifest: HTTP ${response.status}.`,
            );
          return response.json();
        },
        downloadArchive: (manifest, destination, signal) =>
          downloadFile({
            url: manifest.archiveUrl,
            destination,
            expectedSha256: manifest.sha256,
            fetch: fetcher,
            signal,
          }),
        extractArchive: (archive, destination, signal) => {
          signal?.throwIfAborted();
          return extractZipSecurely(archive, destination, options.processes);
        },
      },
      options.localArchiveDirectory,
    );
  }

  async activeRuntime(): Promise<string | undefined> {
    const version = await readFile(
      path.join(this.cacheRoot, "active-version.txt"),
      "utf8",
    ).then(
      (value) => value.trim(),
      () => "",
    );
    if (!/^[\w.-]{1,80}$/.test(version)) return undefined;
    const runtime = path.join(this.cacheRoot, version);
    return (await isValidCefRuntime(runtime)) ? runtime : undefined;
  }

  async ensure(signal?: AbortSignal): Promise<string> {
    signal?.throwIfAborted();
    const localArchive = await this.findLocalArchive();
    if (localArchive)
      return this.installLocalArchive(
        localArchive.version,
        localArchive.archive,
        signal,
      );
    const manifest = validateCefRuntimeManifest(
      await this.dependencies.fetchManifest(this.manifestUrl, signal),
    );
    const active = await this.activeRuntime();
    if (active && path.basename(active) === manifest.version) return active;
    return this.install(manifest, signal);
  }

  async installLocalArchive(
    version: string,
    archive: string,
    signal?: AbortSignal,
  ): Promise<string> {
    if (!/^[\w.-]{1,80}$/.test(version))
      throw new Error("Local CEF runtime archive has an invalid version.");
    await mkdir(this.cacheRoot, { recursive: true });
    const runtime = path.join(this.cacheRoot, version);
    if (await isValidCefRuntime(runtime)) {
      await this.activate(version);
      return runtime;
    }
    const staging = path.join(
      this.cacheRoot,
      `${version}.installing-${process.pid}`,
    );
    await rm(staging, { recursive: true, force: true });
    try {
      signal?.throwIfAborted();
      await mkdir(staging, { recursive: true });
      await this.dependencies.extractArchive(archive, staging, signal);
      signal?.throwIfAborted();
      if (!(await isValidCefRuntime(staging)))
        throw new Error(
          "Local CEF runtime archive is missing required runtime files.",
        );
      await rm(runtime, { recursive: true, force: true });
      await rename(staging, runtime);
      await this.activate(version);
      return runtime;
    } finally {
      await rm(staging, { recursive: true, force: true });
    }
  }

  private async findLocalArchive(): Promise<
    { version: string; archive: string } | undefined
  > {
    if (!this.localArchiveDirectory) return undefined;
    const candidates = await readdir(this.localArchiveDirectory, {
      withFileTypes: true,
    }).catch(() => []);
    const matches = candidates
      .filter((entry) => entry.isFile())
      .map((entry) => ({
        entry,
        match: /^btui-cef-windows-x86-(.+)\.zip$/i.exec(entry.name),
      }))
      .filter(
        (
          candidate,
        ): candidate is typeof candidate & { match: RegExpExecArray } =>
          Boolean(candidate.match),
      );
    for (const candidate of matches.reverse()) {
      const archive = path.join(
        this.localArchiveDirectory,
        candidate.entry.name,
      );
      const metadata = await stat(archive);
      if (metadata.size <= 1024) {
        const contents = await readFile(archive, "utf8").catch(() => "");
        if (contents.startsWith("version https://git-lfs.github.com/spec/"))
          throw new Error(
            `CEF runtime archive '${candidate.entry.name}' is a Git LFS pointer, not the ZIP payload.`,
          );
      }
      return { version: candidate.match[1], archive };
    }
    return undefined;
  }

  async install(
    manifestValue: CefRuntimeManifest,
    signal?: AbortSignal,
  ): Promise<string> {
    const manifest = validateCefRuntimeManifest(manifestValue);
    await mkdir(this.cacheRoot, { recursive: true });
    const runtime = path.join(this.cacheRoot, manifest.version);
    if (await isValidCefRuntime(runtime)) {
      await this.activate(manifest.version);
      return runtime;
    }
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
      return runtime;
    } finally {
      await rm(archive, { force: true });
      await rm(staging, { recursive: true, force: true });
    }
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
    logger?: Logger;
    delay?: (ms: number) => Promise<void>;
    authAttempts?: number;
    injectorPollMs?: number;
    healthPollMs?: number;
  };

  constructor(options: {
    installer: CefRuntimeInstaller;
    processes: ProcessAdapter;
    terminate(pid: number): Promise<void>;
    windows: CefWindowManifest;
    uiOrigin?: string;
    logger?: Logger;
    delay?: (ms: number) => Promise<void>;
    authAttempts?: number;
    injectorPollMs?: number;
    healthPollMs?: number;
  }) {
    this.options = options;
    validateCefWindowManifest(options.windows);
  }

  async start(token: string): Promise<CefLifecycleStatus> {
    await this.shutdown();
    this.token = token;
    this.controller = new AbortController();
    this.runtime = await this.options.installer.ensure(this.controller.signal);
    await this.ensureHost(this.controller.signal);
    await this.refreshAuthAndHide(this.controller.signal);
    this.injecting = true;
    void this.injectWhenDaocStarts(this.controller.signal).catch((error) =>
      this.recordError(error),
    );
    void this.monitor(this.controller.signal).catch((error) =>
      this.recordError(error),
    );
    return this.status();
  }

  async control(routePath: string, forceShow: boolean): Promise<void> {
    if (!this.runtime) throw new Error("CEF lifecycle has not been started.");
    const window = this.options.windows.windows.find(
      (candidate) => candidate.path === routePath,
    );
    if (!window)
      throw new Error(`No configured CEF surface for route ${routePath}.`);
    await this.runChecked(
      buildCefControlCommand({
        runtime: this.runtime,
        key: window.key,
        action: forceShow ? "show" : "toggle",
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
    const spec = buildCefHostCommand({
      runtime,
      token: this.token,
      manifest: this.options.windows,
      uiOrigin: this.options.uiOrigin,
    });
    this.managedHost = this.options.processes.spawn(spec.command, spec.args, {
      cwd: spec.cwd,
      env: spec.env,
      stdio: "ignore",
    });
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
    await this.retry(
      async () => {
        for (const window of this.options.windows.windows) {
          if (
            (
              await this.run(
                buildCefControlCommand({
                  runtime,
                  key: window.key,
                  action: "hide",
                }),
              )
            ).exitCode !== 0
          )
            return false;
        }
        return true;
      },
      "Could not reset preloaded CEF surfaces to hidden.",
      signal,
    );
  }

  private async injectWhenDaocStarts(signal: AbortSignal): Promise<void> {
    while (!signal.aborted) {
      if (findDaocProcess(await this.options.processes.list())) {
        if (
          (await this.run(buildCefInjectorCommand(this.runtime!))).exitCode ===
          0
        ) {
          this.injecting = false;
          return;
        }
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

  private async hostProcesses(runtime: string): Promise<ProcessRecord[]> {
    const executable = path.resolve(runtime, "btui_cef_host.exe").toLowerCase();
    return (await this.options.processes.list()).filter((process) =>
      process.executable
        ? path.resolve(process.executable).toLowerCase() === executable
        : process.name.toLowerCase() === "btui_cef_host.exe",
    );
  }

  private run(spec: CommandSpec) {
    return this.options.processes.run(spec.command, spec.args, {
      cwd: spec.cwd,
      env: spec.env,
    });
  }
  private async runChecked(spec: CommandSpec): Promise<void> {
    const result = await this.run(spec);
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
      attempt < (this.options.authAttempts ?? 200);
      attempt++
    ) {
      signal.throwIfAborted();
      if (await operation()) return;
      await this.delay(25, signal);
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
