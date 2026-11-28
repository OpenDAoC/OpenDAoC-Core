import type { ChildProcess } from "node:child_process";
import { randomUUID } from "node:crypto";
import {
  appendFile,
  chmod,
  copyFile,
  mkdir,
  readdir,
  readFile,
  rename,
  rm,
  stat,
  writeFile,
} from "node:fs/promises";
import path from "node:path";
import {
  buildCefControlCommand,
  buildCefCreateCommand,
  buildCefHideAllCommand,
  buildCefHostCommand,
  buildCefNameplateCommand,
  buildCefProfileIniCommand,
  buildCefViewportCommand,
  buildCefBridgeHeartbeatCommand,
  createCefSessionPaths,
  BTUI_CEF_PROTOCOL_VERSION,
  BTUI_CEF_REGISTRY_VERSION,
  requiredCefRuntimeFiles,
  validateCefRuntimeManifest,
  validateCefWindowManifest,
  type CefRuntimeManifest,
  type CefRuntimeTarget,
  type CefSessionPaths,
  type CefWindowManifest,
  type CommandSpec,
  type ProfileIniOperation,
} from "./cef-coordinator.ts";
import { downloadFile, extractZipSecurely, sha256File } from "./files.ts";
import { findDaocProcess } from "./processes.ts";
import {
  type CefSpawnBlock,
  type CefSpawnBlockError,
  diagnoseCefHostSpawnBlock,
} from "./cef-spawn-diagnosis.ts";
import type { Logger, ProcessAdapter, ProcessRecord } from "./types.ts";
import { silentLogger } from "./types.ts";

const PREWARMED_CEF_WINDOW_KEYS = [
  "map",
  "craft",
  "minimenu",
  "inventory",
] as const;
const CEF_RUNTIME_RECEIPT = ".btui-runtime.json";
const CEF_CRASH_LOG_TAIL_BYTES = 64 * 1024;
const CEF_CRASH_REPORT_NAME = "btui-cef-crashes.jsonl";
const CEF_HOST_SPAWN_RETRY_DELAYS_MS = [250, 750] as const;

interface CefRuntimeReceipt {
  version: string;
  target: CefRuntimeTarget;
  sha256: string;
  protocolVersion: number;
  registryVersion: number;
}

function runtimeDirectoryName(manifest: CefRuntimeManifest): string {
  return `${manifest.version}-${manifest.sha256.slice(0, 12).toLowerCase()}`;
}

function isRuntimeCacheDirectory(name: string): boolean {
  // Current generations use a 12-character SHA-256 prefix. Older launcher
  // releases used the same version/hash shape but did not consistently keep
  // the hash prefix at 12 characters (for example cef150-p3-r6-27234f7f3a0).
  // Keep accepting those legacy generations so an update can remove them.
  return /^[\w.-]+-[a-f\d]{8,64}(?:-[a-f\d-]{36})?$/i.test(name);
}

function redactCefDiagnostic(value: string): string {
  return value
    .replace(/(btuiRelayToken=)[^&\s'"\]]+/giu, "$1[redacted]")
    .replace(/(accessToken["'=:\s]+)[^&\s'"\],}]+/giu, "$1[redacted]");
}

async function exists(file: string, directory = false): Promise<boolean> {
  return stat(file).then(
    (value) => (directory ? value.isDirectory() : value.isFile()),
    () => false,
  );
}

export async function prepareCefRegistry(
  registryPath: string,
  options: {
    logger?: Logger;
    remove?: (file: string) => Promise<void>;
  } = {},
): Promise<"reset" | "reused"> {
  try {
    await (options.remove ?? ((file) => rm(file, { force: true })))(
      registryPath,
    );
    return "reset";
  } catch (error) {
    // When the launcher is restarted while DAoC is still running, the injected
    // bridge keeps this memory-mapped registry locked on Windows. The new CEF
    // host can safely reopen it: HostApp resets the old host/window state before
    // publishing fresh surfaces and relay credentials.
    if (
      error !== null &&
      typeof error === "object" &&
      "code" in error &&
      error.code === "EBUSY"
    ) {
      options.logger?.warn(
        "[CEF lifecycle] registry is held by the running game; reusing it",
        { registryPath },
      );
      return "reused";
    }
    throw error;
  }
}

export async function isValidCefRuntime(
  runtime: string,
  target: CefRuntimeTarget = "windows-x86",
): Promise<boolean> {
  return (
    (
      await Promise.all(
        requiredCefRuntimeFiles(target).map((file) =>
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
  removePath?(
    target: string,
    options: { recursive?: boolean; force?: boolean },
  ): Promise<void>;
  renamePath?(oldPath: string, newPath: string): Promise<void>;
}

const CEF_FILE_OPERATION_RETRY_DELAYS_MS = [100, 250, 500, 1_000] as const;
const CEF_HOST_EXIT_POLL_ATTEMPTS = 20;
const CEF_HOST_EXIT_POLL_DELAY_MS = 50;

function isTransientFileAccessError(error: unknown): boolean {
  if (error === null || typeof error !== "object" || !("code" in error))
    return false;
  return ["EACCES", "EBUSY", "EPERM"].includes(String(error.code));
}

async function retryFileOperation<T>(operation: () => Promise<T>): Promise<T> {
  for (const delayMs of CEF_FILE_OPERATION_RETRY_DELAYS_MS) {
    try {
      return await operation();
    } catch (error) {
      if (!isTransientFileAccessError(error)) throw error;
      await new Promise((resolve) => setTimeout(resolve, delayMs));
    }
  }
  return operation();
}

export class CefRuntimeInstaller {
  private readonly cacheRoot: string;
  private readonly manifestUrl: string;
  private readonly target: CefRuntimeTarget;
  private readonly dependencies: CefRuntimeInstallerDependencies;
  private readonly logger?: Logger;
  private readonly onProgress?: (progress: CefRuntimeInstallProgress) => void;
  private readonly developmentRuntime?: string;

  constructor(
    cacheRoot: string,
    manifestUrl: string,
    dependencies: CefRuntimeInstallerDependencies,
    options: {
      target?: CefRuntimeTarget;
      logger?: Logger;
      onProgress?: (progress: CefRuntimeInstallProgress) => void;
      developmentRuntime?: string;
    } = {},
  ) {
    this.cacheRoot = cacheRoot;
    this.manifestUrl = manifestUrl;
    this.dependencies = dependencies;
    this.target = options.target ?? "windows-x86";
    this.logger = options.logger;
    this.onProgress = options.onProgress;
    this.developmentRuntime = options.developmentRuntime;
  }

  static withSystemAdapters(options: {
    cacheRoot: string;
    manifestUrl: string;
    target?: CefRuntimeTarget;
    processes: Pick<ProcessAdapter, "run">;
    fetch?: typeof globalThis.fetch;
    logger?: Logger;
    onProgress?: (progress: CefRuntimeInstallProgress) => void;
    embeddedRoot?: string;
    developmentRuntime?: string;
  }): CefRuntimeInstaller {
    const fetcher = options.fetch ?? globalThis.fetch;
    return new CefRuntimeInstaller(
      options.cacheRoot,
      options.manifestUrl,
      {
        async fetchManifest(url, signal) {
          if (options.embeddedRoot) {
            signal?.throwIfAborted();
            return JSON.parse(
              await readFile(
                path.join(options.embeddedRoot, "manifest.json"),
                "utf8",
              ),
            ) as unknown;
          }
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
        downloadArchive: async (manifest, destination, signal) => {
          if (options.embeddedRoot) {
            signal?.throwIfAborted();
            const archiveFile = manifest.archiveFile;
            if (!archiveFile)
              throw new Error("Embedded CEF manifest has no archive filename.");
            const source = path.join(options.embeddedRoot, archiveFile);
            await copyFile(source, destination);
            if (
              (await sha256File(destination)) !== manifest.sha256.toLowerCase()
            )
              throw new Error(
                "Embedded CEF runtime archive checksum mismatch.",
              );
            options.onProgress?.({
              phase: "downloading",
              percent: 80,
              version: manifest.version,
            });
            return;
          }
          options.logger?.info("[CEF installer] downloading runtime", {
            version: manifest.version,
            url: manifest.archiveUrl,
            destination,
          });
          await downloadFile({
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
          });
        },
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
      {
        target: options.target,
        logger: options.logger,
        onProgress: options.onProgress,
        developmentRuntime: options.developmentRuntime,
      },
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
    const receipt = await this.readRuntimeReceipt(runtime);
    if (
      !receipt ||
      receipt.target !== this.target ||
      receipt.protocolVersion !== BTUI_CEF_PROTOCOL_VERSION ||
      receipt.registryVersion !== BTUI_CEF_REGISTRY_VERSION
    ) {
      this.logger?.warn("[CEF installer] active runtime rejected", {
        version,
        runtime,
        reason: "missing or incompatible runtime receipt",
        protocolVersion: receipt?.protocolVersion ?? "missing",
        registryVersion: receipt?.registryVersion ?? "missing",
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
    if (this.developmentRuntime) {
      const runtime = path.resolve(this.developmentRuntime);
      const missing = await this.missingRuntimeRequirements(runtime);
      if (missing.length > 0)
        throw new Error(
          `Local CEF runtime is incomplete (${missing.join(", ")}). Run npm run cef:build and try again.`,
        );
      this.logger?.info("[CEF installer] using local development runtime", {
        runtime,
      });
      this.onProgress?.({ phase: "ready", percent: 100, version: "local" });
      return runtime;
    }
    this.onProgress?.({ phase: "checking", percent: 0 });
    const active = await this.activeRuntime();
    let manifest: CefRuntimeManifest;
    try {
      manifest = validateCefRuntimeManifest(
        await this.dependencies.fetchManifest(this.manifestUrl, signal),
        this.target,
      );
    } catch (error) {
      signal?.throwIfAborted();
      if (!active) throw error;
      this.logger?.warn(
        "[CEF installer] manifest unavailable; using known-good runtime",
        { activeRuntime: active, error },
      );
      this.onProgress?.({
        phase: "ready",
        percent: 100,
        version: path.basename(active),
      });
      return active;
    }
    this.logger?.info("[CEF installer] resolved manifest and cache", {
      manifestVersion: manifest.version,
      activeRuntime: active ?? "none",
      cacheRoot: this.cacheRoot,
    });
    if (active && (await this.runtimeMatchesManifest(active, manifest))) {
      this.onProgress?.({
        phase: "ready",
        percent: 100,
        version: manifest.version,
      });
      return active;
    }
    try {
      return await this.install(manifest, signal);
    } catch (error) {
      signal?.throwIfAborted();
      if (!active) throw error;
      this.logger?.warn(
        "[CEF installer] runtime update failed; using known-good runtime",
        { activeRuntime: active, manifestVersion: manifest.version, error },
      );
      this.onProgress?.({
        phase: "ready",
        percent: 100,
        version: path.basename(active),
      });
      return active;
    }
  }

  async install(
    manifestValue: CefRuntimeManifest,
    signal?: AbortSignal,
  ): Promise<string> {
    const manifest = validateCefRuntimeManifest(manifestValue, this.target);
    await mkdir(this.cacheRoot, { recursive: true });
    const runtimeId = runtimeDirectoryName(manifest);
    const runtime = path.join(this.cacheRoot, runtimeId);
    if (await this.runtimeMatchesManifest(runtime, manifest)) {
      this.logger?.info(
        "[CEF installer] found valid cached manifest version awaiting activation",
        {
          version: manifest.version,
          runtime,
        },
      );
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
      if (!(await isValidCefRuntime(staging, this.target)))
        throw new Error(
          "CEF runtime archive is missing required runtime files.",
        );
      await this.writeRuntimeReceipt(staging, manifest);
      // A stale CEF host or antivirus scanner can keep an invalid cached
      // executable locked on Windows. Prefer the stable hash-based directory,
      // but never make a successful update depend on deleting that invalid
      // cache. The previous working runtime is cleaned up only after the new
      // host has started successfully in cleanupOutdated().
      let installedRuntimeId = runtimeId;
      let installedRuntime = runtime;
      try {
        await retryFileOperation(() =>
          (this.dependencies.removePath ?? rm)(runtime, {
            recursive: true,
            force: true,
          }),
        );
      } catch (error) {
        if (!isTransientFileAccessError(error)) throw error;
        installedRuntimeId = `${runtimeId}-${randomUUID()}`;
        installedRuntime = path.join(this.cacheRoot, installedRuntimeId);
        this.logger?.warn(
          "[CEF installer] cached runtime is locked; installing a new generation",
          { runtime, installedRuntime, error },
        );
      }
      await retryFileOperation(() =>
        (this.dependencies.renamePath ?? rename)(staging, installedRuntime),
      );
      if (this.target === "linux-x64") {
        await Promise.all(
          ["btui_cef_host", "btui_window_control"].map((file) =>
            chmod(path.join(installedRuntime, file), 0o755),
          ),
        );
      }
      return installedRuntime;
    } finally {
      await rm(archive, { force: true });
      await rm(staging, { recursive: true, force: true });
    }
  }

  /**
   * Make a prepared runtime the persistent active runtime only after its host
   * has started successfully. Keeping this separate from install() preserves
   * the previous active marker if CEF fails during startup.
   */
  async confirmRuntime(runtime: string): Promise<void> {
    const cacheRoot = path.resolve(this.cacheRoot);
    const resolvedRuntime = path.resolve(runtime);
    if (path.dirname(resolvedRuntime) !== cacheRoot) {
      this.logger?.debug(
        "[CEF installer] skipping activation for non-cache runtime",
        { runtime },
      );
      return;
    }

    const runtimeId = path.basename(resolvedRuntime);
    if (!isRuntimeCacheDirectory(runtimeId))
      throw new Error(`CEF runtime directory name is invalid: ${runtimeId}`);
    if (!(await isValidCefRuntime(resolvedRuntime, this.target)))
      throw new Error("Cannot activate an incomplete CEF runtime.");
    const receipt = await this.readRuntimeReceipt(resolvedRuntime);
    if (
      !receipt ||
      receipt.target !== this.target ||
      receipt.protocolVersion !== BTUI_CEF_PROTOCOL_VERSION ||
      receipt.registryVersion !== BTUI_CEF_REGISTRY_VERSION
    )
      throw new Error("Cannot activate a CEF runtime with an invalid receipt.");

    await this.activate(runtimeId);
    this.logger?.info("[CEF installer] activated confirmed runtime", {
      runtime: resolvedRuntime,
    });
    this.onProgress?.({
      phase: "ready",
      percent: 100,
      version: receipt.version ?? runtimeId,
    });
  }

  /**
   * Remove old runtime generations after the selected runtime has been
   * confirmed as active and usable by CefLifecycle. Cleanup is deliberately
   * best-effort: a running process or antivirus scanner may still hold an old
   * directory, and preserving that directory is safer than interrupting the
   * working runtime.
   */
  async cleanupOutdated(keepRuntime: string): Promise<void> {
    const cacheRoot = path.resolve(this.cacheRoot);
    const keep = path.resolve(keepRuntime);
    if (path.dirname(keep) !== cacheRoot) {
      this.logger?.debug(
        "[CEF installer] skipping runtime cleanup for non-cache runtime",
        { runtime: keepRuntime, cacheRoot: this.cacheRoot },
      );
      return;
    }

    const active = await this.activeRuntime();
    if (!active || path.resolve(active) !== keep) {
      this.logger?.warn(
        "[CEF installer] skipped outdated runtime cleanup; active runtime changed or is invalid",
        { requestedRuntime: keepRuntime, activeRuntime: active ?? "none" },
      );
      return;
    }

    let entries;
    try {
      entries = await readdir(this.cacheRoot, { withFileTypes: true });
    } catch (error) {
      this.logger?.warn(
        "[CEF installer] could not scan the CEF runtime cache for cleanup",
        { cacheRoot: this.cacheRoot, error },
      );
      return;
    }

    for (const entry of entries) {
      if (!entry.isDirectory() || entry.name === path.basename(keep)) continue;

      const runtime = path.join(this.cacheRoot, entry.name);
      // The cache is launcher-owned, but older releases did not always use
      // the current fixed-width hash suffix. A valid CEF runtime is therefore
      // also a cleanup candidate even when its legacy directory name does not
      // match the modern naming convention.
      const isRuntime =
        isRuntimeCacheDirectory(entry.name) ||
        (await isValidCefRuntime(runtime, this.target));
      if (!isRuntime) continue;
      try {
        await retryFileOperation(() =>
          (this.dependencies.removePath ?? rm)(runtime, {
            recursive: true,
            force: true,
          }),
        );
        this.logger?.info("[CEF installer] removed outdated runtime", {
          runtime,
          activeRuntime: keepRuntime,
        });
      } catch (error) {
        this.logger?.warn(
          "[CEF installer] could not remove outdated runtime; preserving it",
          { runtime, activeRuntime: keepRuntime, error },
        );
      }
    }
  }

  private async missingRuntimeRequirements(runtime: string): Promise<string[]> {
    const checks = await Promise.all(
      requiredCefRuntimeFiles(this.target).map(async (file) => ({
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

  private async runtimeMatchesManifest(
    runtime: string,
    manifest: CefRuntimeManifest,
  ): Promise<boolean> {
    if (!(await isValidCefRuntime(runtime, this.target))) return false;
    const receipt = await this.readRuntimeReceipt(runtime);
    return (
      receipt?.version === manifest.version &&
      receipt.target === this.target &&
      receipt.sha256?.toLowerCase() === manifest.sha256.toLowerCase() &&
      receipt.protocolVersion === manifest.protocolVersion &&
      receipt.registryVersion === manifest.registryVersion
    );
  }

  private async readRuntimeReceipt(
    runtime: string,
  ): Promise<Partial<CefRuntimeReceipt> | undefined> {
    return readFile(path.join(runtime, CEF_RUNTIME_RECEIPT), "utf8")
      .then((value) => JSON.parse(value) as Partial<CefRuntimeReceipt>)
      .catch(() => undefined);
  }

  private async writeRuntimeReceipt(
    runtime: string,
    manifest: CefRuntimeManifest,
  ): Promise<void> {
    const receipt: CefRuntimeReceipt = {
      version: manifest.version,
      target: this.target,
      sha256: manifest.sha256.toLowerCase(),
      protocolVersion: manifest.protocolVersion!,
      registryVersion: manifest.registryVersion!,
    };
    await writeFile(
      path.join(runtime, CEF_RUNTIME_RECEIPT),
      JSON.stringify(receipt),
      "utf8",
    );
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
  bridgeReady: boolean;
  bridgeRegistryPath?: string;
  lastError?: string;
}

export class CefLifecycle {
  private controller?: AbortController;
  private managedHost?: ChildProcess;
  private shutdownPromise?: Promise<void>;
  private runtime?: string;
  private preparedRuntime?: string;
  private token = "";
  private injecting = false;
  private bridgeReady = false;
  private hostStarted = false;
  private session?: CefSessionPaths;
  private lastError?: string;
  private readonly reportedCrashSignatures = new Set<string>();
  private readonly options: {
    installer: CefRuntimeInstaller;
    processes: ProcessAdapter;
    terminate(pid: number): Promise<void>;
    windows: CefWindowManifest;
    uiOrigin?: string;
    realtimeRelay?: { url: string; commandUrl: string; token: string };
    logger?: Logger;
    delay?: (ms: number) => Promise<void>;
    authAttempts?: number;
    authRetryDelayMs?: number;
    createShowAttempts?: number;
    createShowRetryDelayMs?: number;
    injectorPollMs?: number;
    healthPollMs?: number;
    commandWrapper?: (spec: CommandSpec) => CommandSpec;
    target?: CefRuntimeTarget;
    disableGpu?: boolean;
    platform?: NodeJS.Platform;
    environment?: NodeJS.ProcessEnv;
    winePrefix?: string | null;
    /**
     * Reattach to the last session when any DAoC client is running (default).
     * Off when clients this launcher did not start may be running: the first
     * start then makes a fresh session, and later restarts of this lifecycle
     * keep it, since the launcher's own game was launched against it.
     */
    reuseRunningSession?: boolean;
    nativeChatOnly?: () => boolean;
  };
  private ownSessionId?: string;

  constructor(options: {
    installer: CefRuntimeInstaller;
    processes: ProcessAdapter;
    terminate(pid: number): Promise<void>;
    windows: CefWindowManifest;
    uiOrigin?: string;
    realtimeRelay?: { url: string; commandUrl: string; token: string };
    logger?: Logger;
    delay?: (ms: number) => Promise<void>;
    authAttempts?: number;
    authRetryDelayMs?: number;
    createShowAttempts?: number;
    createShowRetryDelayMs?: number;
    injectorPollMs?: number;
    healthPollMs?: number;
    commandWrapper?: (spec: CommandSpec) => CommandSpec;
    target?: CefRuntimeTarget;
    disableGpu?: boolean;
    platform?: NodeJS.Platform;
    environment?: NodeJS.ProcessEnv;
    winePrefix?: string | null;
    reuseRunningSession?: boolean;
    nativeChatOnly?: () => boolean;
  }) {
    this.options = options;
    validateCefWindowManifest(options.windows);
  }

  async prepareRuntime(): Promise<string> {
    const runtime = await this.options.installer.ensure();
    this.preparedRuntime = runtime;
    return runtime;
  }

  async start(token: string): Promise<CefLifecycleStatus> {
    this.options.logger?.info("[CEF lifecycle] starting", {
      tokenPresent: Boolean(token),
      uiOrigin: this.options.uiOrigin,
    });
    await this.shutdown();
    this.reportedCrashSignatures.clear();
    this.token = token;
    this.controller = new AbortController();
    this.runtime =
      this.preparedRuntime ??
      (await this.options.installer.ensure(this.controller.signal));
    this.preparedRuntime = undefined;
    this.hostStarted = false;
    const sessionId = await this.resolveSessionId(this.runtime);
    this.session = createCefSessionPaths({
      platform: this.options.platform ?? process.platform,
      runtime: this.runtime,
      sessionId,
      environment: this.options.environment,
      winePrefix: this.options.winePrefix,
    });
    await mkdir(this.session.nativeRoot, { recursive: true, mode: 0o700 });
    await writeFile(
      path.join(this.runtime, "active-session.txt"),
      sessionId,
      "utf8",
    );
    this.options.logger?.info("[CEF lifecycle] runtime ready", {
      runtime: this.runtime,
      target: this.target(),
      platform: this.options.platform ?? process.platform,
      architecture: process.arch,
      node: process.versions.node,
      electron: process.versions.electron ?? "none",
      sessionNativeRoot: this.session.nativeRoot,
      sessionBridgeRoot: this.session.bridgeRoot,
      registryNativePath: this.session.nativeRegistry,
      registryBridgePath: this.session.bridgeRegistry,
      cefNativeLogPath:
        this.session.cefLogPath ??
        path.join(this.session.nativeRoot, "btui-cef-native.log"),
    });
    await rm(path.join(this.session.nativeRoot, "btui-game-bridge.log"), {
      force: true,
    });
    void this.streamBridgeDiagnostics(this.controller.signal).catch((error) =>
      this.recordError(error),
    );
    void this.streamDiagnosticFile(
      this.session.cefLogPath ??
        path.join(this.session.nativeRoot, "btui-cef-native.log"),
      "[CEF native]",
      this.controller.signal,
    ).catch((error) => this.recordError(error));
    await this.ensureHost(this.controller.signal);
    this.options.logger?.info("[CEF lifecycle] host ready");
    await this.refreshAuthAndHide(this.controller.signal);
    this.options.logger?.info(
      "[CEF lifecycle] authenticated and surfaces hidden",
    );
    await this.options.installer.confirmRuntime(this.runtime);
    await this.options.installer.cleanupOutdated(this.runtime);
    this.injecting = false;
    this.bridgeReady = false;
    void this.watchForBridge(this.controller.signal).catch((error) =>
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
    if (this.options.nativeChatOnly?.() && windowKey !== "overlay-tooltip")
      throw new Error("Regular panels use the Companion display.");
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
        target: this.target(),
        session: this.session,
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
        target: this.target(),
        session: this.session,
        window,
        uiOrigin: this.options.uiOrigin,
        realtimeRelay: this.options.realtimeRelay,
      }),
    );

    await this.showAfterCreate(window.key);
  }

  /**
   * Put every BTUI surface away, and report which ones were up.
   *
   * BTUI belongs to a character in the world, and the client keeps running
   * between characters with whatever was open still on top of the select
   * screen. The returned keys are the windows that were actually visible,
   * bottom of the stack first, so the caller can put the same stack back with
   * ordinary `show` calls on the way into the next world.
   *
   * A surface that was never created has nothing to hide and never appears
   * here, which is also why this is one command rather than one per configured
   * window: most of them do not exist yet.
   */
  async hideAllWindows(): Promise<string[]> {
    if (!this.runtime) throw new Error("CEF lifecycle has not been started.");
    const configured = new Set(
      this.options.windows.windows.map((window) => window.key),
    );
    const result = await this.run(
      buildCefHideAllCommand({
        runtime: this.runtime,
        target: this.target(),
        session: this.session,
      }),
    );
    if (result.exitCode !== 0)
      throw new Error(
        result.stderr || `Hiding CEF surfaces failed (${result.exitCode}).`,
      );
    const hidden = result.stdout
      .split(/\r?\n/u)
      .map((line) => line.trim())
      .filter((key) => configured.has(key));
    this.options.logger?.info("[CEF lifecycle] hid all surfaces", { hidden });
    return hidden;
  }

  /**
   * Raise a surface that has just been created.
   *
   * Creating is a request, not an act: the command goes onto the registry queue
   * and the host builds the browser when it next pumps it. The show above ran
   * before any of that existed, which is exactly why it failed and why this
   * path was reached — so on its own, a window's very first open leaves it
   * built but never raised, and the player has to ask a second time.
   *
   * Always a show, never a toggle, even when the request that got here was a
   * toggle: the player asking for a window that did not exist yet meant open.
   */
  private async showAfterCreate(key: string): Promise<void> {
    const attempts = this.options.createShowAttempts ?? 40;
    const delayMs = this.options.createShowRetryDelayMs ?? 50;
    const signal = this.controller?.signal ?? new AbortController().signal;

    for (let attempt = 0; attempt < attempts; attempt++) {
      if (signal.aborted) return;
      const shown = await this.run(
        buildCefControlCommand({
          runtime: this.runtime!,
          target: this.target(),
          session: this.session,
          key,
          action: "show",
        }),
      );
      if (shown.exitCode === 0) return;
      await this.delay(delayMs, signal);
    }

    this.options.logger?.warn(
      "[CEF lifecycle] newly created surface never accepted a show",
      { key, attempts },
    );
  }

  async requestNameplateRange(monsterRange: number): Promise<void> {
    if (!this.runtime || !this.session)
      throw new Error("CEF lifecycle has not been started.");
    await this.runChecked(
      buildCefNameplateCommand({
        runtime: this.runtime,
        target: this.target(),
        session: this.session,
        monsterRange,
      }),
    );
  }

  private profileIniQueue: Promise<void> = Promise.resolve();

  requestProfileIni(
    operation: ProfileIniOperation,
    characterName: string,
  ): Promise<void> {
    const result = this.profileIniQueue
      .catch(() => {})
      .then(() => this.applyProfileIni(operation, characterName));
    this.profileIniQueue = result;
    return result;
  }

  private async applyProfileIni(
    operation: ProfileIniOperation,
    characterName: string,
  ): Promise<void> {
    if (!this.runtime || !this.session)
      throw new Error("CEF lifecycle has not been started.");
    this.options.logger?.info("[CEF profile INI] request started", {
      operation,
      characterName,
    });
    await this.runChecked(
      buildCefProfileIniCommand({
        runtime: this.runtime,
        target: this.target(),
        session: this.session,
        operation,
        characterName,
      }),
    );
    this.options.logger?.info("[CEF profile INI] request completed", {
      operation,
      characterName,
    });
  }

  async getGameViewport(): Promise<{ width: number; height: number }> {
    if (!this.runtime || !this.session)
      throw new Error("CEF lifecycle has not been started.");
    const result = await this.run(
      buildCefViewportCommand({
        runtime: this.runtime,
        target: this.target(),
        session: this.session,
      }),
    );
    if (result.exitCode !== 0)
      throw new Error(
        result.stderr ||
          `Reading the game viewport failed (${result.exitCode}).`,
      );
    const match = /^(\d+)\s+(\d+)$/u.exec(result.stdout.trim());
    const width = Number(match?.[1]);
    const height = Number(match?.[2]);
    if (!match || width <= 0 || height <= 0)
      throw new Error("The BTUI bridge returned an invalid game viewport.");
    return { width, height };
  }

  /**
   * Whether there is a session the game bridge can be asked through.
   *
   * Companion mode also owns a session for native chat links and tooltips;
   * its regular panels are still Electron windows.
   */
  get started(): boolean {
    return this.runtime !== undefined && this.session !== undefined;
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
      bridgeReady: this.bridgeReady,
      bridgeRegistryPath: this.session?.bridgeRegistry,
      lastError: this.lastError,
    };
  }

  shutdown(): Promise<void> {
    if (this.shutdownPromise) return this.shutdownPromise;

    this.shutdownPromise = this.shutdownInternal().finally(() => {
      this.shutdownPromise = undefined;
    });
    return this.shutdownPromise;
  }

  private async shutdownInternal(): Promise<void> {
    const runtime = this.runtime;
    const session = this.session;
    const managedHost = this.managedHost;

    this.controller?.abort();
    this.controller = undefined;
    this.injecting = false;
    this.bridgeReady = false;
    this.managedHost = undefined;
    if (managedHost?.pid && managedHost.exitCode === null) {
      try {
        managedHost.kill();
      } catch (error) {
        // The process can exit after the exitCode check but before kill().
        // Treat that race as an already-completed shutdown.
        if ((error as NodeJS.ErrnoException).code !== "ESRCH") throw error;
        this.options.logger?.debug(
          "[CEF lifecycle] managed host exited before shutdown signal",
          { pid: managedHost.pid },
        );
      }
    }
    if (runtime) {
      for (const window of this.options.windows.windows) {
        await this.run(
          buildCefControlCommand({
            runtime,
            target: this.target(),
            session,
            key: window.key,
            action: "hide",
          }),
        ).catch(() => undefined);
      }
      for (const host of await this.hostProcesses(runtime)) {
        await this.options.terminate(host.pid).catch(() => undefined);
      }
      await this.waitForHostsToExit(runtime);
    }
    if (session?.ephemeral)
      await rm(session.nativeRoot, { recursive: true, force: true }).catch(
        (error) =>
          this.options.logger?.warn(
            "[CEF lifecycle] could not remove ephemeral session",
            { sessionRoot: session.nativeRoot, error },
          ),
      );
    this.runtime = undefined;
    this.session = undefined;
    this.hostStarted = false;
    this.token = "";
  }

  private async waitForHostsToExit(runtime: string): Promise<void> {
    for (let attempt = 0; attempt < CEF_HOST_EXIT_POLL_ATTEMPTS; attempt++) {
      if ((await this.hostProcesses(runtime)).length === 0) return;
      await new Promise<void>((resolve) =>
        setTimeout(resolve, CEF_HOST_EXIT_POLL_DELAY_MS),
      );
    }

    const remaining = await this.hostProcesses(runtime);
    if (remaining.length > 0)
      this.options.logger?.warn(
        "[CEF lifecycle] host processes did not exit after shutdown",
        { runtime, pids: remaining.map((host) => host.pid) },
      );
  }

  private async ensureHost(signal: AbortSignal): Promise<void> {
    const runtime = this.runtime!;
    let hosts = await this.hostProcesses(runtime);
    this.options.logger?.info("[CEF lifecycle] discovered hosts", {
      pids: hosts.map((host) => host.pid),
    });
    // Every lifecycle owns an explicit isolated session registry (reused only
    // when reconnecting to an already-running game). A host inherited from a
    // previous launcher must be recreated with this launcher's relay state.
    if (hosts.length > 0) {
      for (const host of hosts) await this.options.terminate(host.pid);
      // Do not begin runtime cleanup while an old host still has libcef or a
      // child process loaded from its generation. On Windows that race leaves
      // the old directory behind even though the host was terminated.
      await this.waitForHostsToExit(runtime);
      hosts = [];
    }
    const registryPath = this.session!.nativeRegistry;
    if (!this.hostStarted)
      await prepareCefRegistry(registryPath, {
        logger: this.options.logger,
      });
    this.options.logger?.info("[CEF lifecycle] using session registry", {
      registryPath,
    });
    const nativeChatOnly = this.options.nativeChatOnly?.() === true;
    if (
      nativeChatOnly &&
      !this.options.windows.windows.some(
        (window) => window.key === "overlay-tooltip",
      )
    )
      throw new Error("Companion chat requires the tooltip overlay surface.");
    const spec = this.wrapCommand(
      buildCefHostCommand({
        runtime,
        target: this.target(),
        session: this.session,
        token: this.token,
        manifest: this.options.windows,
        uiOrigin: this.options.uiOrigin,
        realtimeRelay: this.options.realtimeRelay,
        disableGpu: this.options.disableGpu,
        preloadWindowKeys: nativeChatOnly
          ? ["overlay-tooltip"]
          : PREWARMED_CEF_WINDOW_KEYS,
        presentation: nativeChatOnly ? "companion" : "inGame",
      }),
    );
    this.managedHost = await this.spawnHost(spec, signal);
    this.hostStarted = true;
    this.options.logger?.info("[CEF lifecycle] host spawned", {
      command: spec.command,
      pid: this.managedHost.pid,
      target: this.target(),
      runtime,
      cwd: spec.cwd,
      registryPath,
    });
    this.attachHostStream(this.managedHost.stdout, "stdout", "info");
    this.attachHostStream(this.managedHost.stderr, "stderr", "warn");
    this.managedHost.once("error", (error) => this.recordError(error));
    this.managedHost.once("exit", (code, signalName) => {
      void this.logHostExit(code, signalName).catch((error) =>
        this.recordError(error),
      );
    });
  }

  private async spawnHost(
    spec: CommandSpec,
    signal: AbortSignal,
  ): Promise<ChildProcess> {
    for (let attempt = 0; ; attempt++) {
      signal.throwIfAborted();
      try {
        const child = this.options.processes.spawn(spec.command, spec.args, {
          cwd: spec.cwd,
          env: spec.env,
          stdio: ["ignore", "pipe", "pipe"],
        });
        // Node assigns pid synchronously when CreateProcess succeeds. When
        // Windows rejects it, spawn() can still return a ChildProcess and emit
        // the useful error on the next tick.
        if (child.pid !== undefined) return child;
        await new Promise<void>((resolve, reject) => {
          const spawned = () => {
            child.removeListener("error", failed);
            resolve();
          };
          const failed = (error: Error) => {
            child.removeListener("spawn", spawned);
            reject(error);
          };
          child.once("spawn", spawned);
          child.once("error", failed);
        });
        return child;
      } catch (error) {
        const delayMs = CEF_HOST_SPAWN_RETRY_DELAYS_MS[attempt];
        if (delayMs === undefined || !this.isRetryableHostSpawnError(error)) {
          const detail = error instanceof Error ? error.message : String(error);
          const block = await this.diagnoseSpawnBlock(spec.command, error);
          const failure: CefSpawnBlockError = new Error(
            `CEF host spawn failed: ${detail}; command=${spec.command}; cwd=${spec.cwd}` +
              (block ? `; likely cause: ${block.detail}` : ""),
            error instanceof Error ? { cause: error } : undefined,
          );
          if (block) failure.cefSpawnBlock = block;
          throw failure;
        }
        this.options.logger?.warn(
          "[CEF lifecycle] OS rejected the host start; retrying",
          {
            attempt: attempt + 1,
            delayMs,
            code:
              error !== null && typeof error === "object" && "code" in error
                ? String(error.code)
                : undefined,
            message: error instanceof Error ? error.message : String(error),
          },
        );
        await this.delay(delayMs, signal);
      }
    }
  }

  /** Windows `spawn UNKNOWN` hides the Win32 code; look for the usual blocks. */
  private async diagnoseSpawnBlock(
    command: string,
    error: unknown,
  ): Promise<CefSpawnBlock | undefined> {
    if ((this.options.platform ?? process.platform) !== "win32")
      return undefined;
    const code =
      error !== null && typeof error === "object" && "code" in error
        ? String(error.code).toUpperCase()
        : "";
    const message = error instanceof Error ? error.message : String(error);
    if (code !== "UNKNOWN" && !/spawn(?:sync)? unknown/iu.test(message))
      return undefined;
    const block = await diagnoseCefHostSpawnBlock(command, {
      processes: this.options.processes,
      environment: this.options.environment,
    }).catch(() => undefined);
    this.options.logger?.warn("[CEF lifecycle] host start blocked", {
      command,
      cause: block?.cause ?? "unknown",
      detail: block?.detail,
    });
    return block;
  }

  private isRetryableHostSpawnError(error: unknown): boolean {
    if (error === null || typeof error !== "object") return false;
    const code = "code" in error ? String(error.code).toUpperCase() : "";
    const message = error instanceof Error ? error.message.toUpperCase() : "";
    return (
      code === "UNKNOWN" ||
      code === "EBUSY" ||
      code === "EACCES" ||
      code === "EPERM" ||
      /SPAWN(?:SYNC)? UNKNOWN/u.test(message)
    );
  }

  private async resolveSessionId(runtime: string): Promise<string> {
    if (this.options.reuseRunningSession === false)
      return (this.ownSessionId ??= randomUUID());
    const runningGame = Boolean(
      findDaocProcess(await this.options.processes.list()),
    );
    if (runningGame) {
      const previous = await readFile(
        path.join(runtime, "active-session.txt"),
        "utf8",
      ).then(
        (value) => value.trim(),
        () => "",
      );
      if (/^[a-f\d-]{8,80}$/iu.test(previous)) {
        this.options.logger?.info(
          "[CEF lifecycle] reusing the running game's session",
          { sessionId: previous },
        );
        return previous;
      }
    }
    return randomUUID();
  }

  private attachHostStream(
    stream: NodeJS.ReadableStream | null,
    streamName: "stdout" | "stderr",
    level: "info" | "warn",
  ): void {
    if (!stream) return;
    let pending = "";
    const emit = (line: string) => {
      if (!line) return;
      const redacted = redactCefDiagnostic(line);
      this.options.logger?.[level](`[CEF host ${streamName}]`, {
        pid: this.managedHost?.pid,
        line: redacted,
      });
      if (
        streamName === "stderr" &&
        /stack smashing|segmentation fault|fatal error|core dumped/iu.test(
          redacted,
        ) &&
        !this.reportedCrashSignatures.has(redacted)
      ) {
        this.reportedCrashSignatures.add(redacted);
        const crashReportPath = this.session
          ? path.join(this.session.nativeRoot, CEF_CRASH_REPORT_NAME)
          : undefined;
        this.options.logger?.error("[CEF crash signature detected]", {
          browserPid: this.managedHost?.pid,
          signature: redacted,
          note: "CEF child processes inherit this stderr pipe; correlate with the native CEF log and renderer termination event for the failing process type.",
          cefNativeLogPath: this.session
            ? (this.session.cefLogPath ??
              path.join(this.session.nativeRoot, "btui-cef-native.log"))
            : undefined,
          portableCrashReportPath: crashReportPath,
          optionalSystemdCoreCommands:
            this.target() === "linux-x64"
              ? "coredumpctl list btui_cef_host; coredumpctl info btui_cef_host"
              : undefined,
        });
        if (crashReportPath) {
          void appendFile(
            crashReportPath,
            `${JSON.stringify({
              timestamp: new Date().toISOString(),
              browserPid: this.managedHost?.pid,
              target: this.target(),
              runtime: this.runtime,
              signature: redacted,
              cefNativeLogPath:
                this.session!.cefLogPath ??
                path.join(this.session!.nativeRoot, "btui-cef-native.log"),
            })}\n`,
            { encoding: "utf8", mode: 0o600 },
          ).catch((error) => this.recordError(error));
        }
      }
    };
    stream.on("data", (chunk) => {
      pending += String(chunk);
      const lines = pending.split(/\r?\n/u);
      pending = lines.pop() ?? "";
      for (const line of lines) emit(line);
    });
    stream.on("end", () => {
      emit(pending);
      pending = "";
    });
  }

  private async logHostExit(
    code: number | null,
    signalName: NodeJS.Signals | null,
  ): Promise<void> {
    const diagnosticPath = this.session
      ? (this.session.cefLogPath ??
        path.join(this.session.nativeRoot, "btui-cef-native.log"))
      : undefined;
    let cefLogTail = "";
    if (diagnosticPath) {
      cefLogTail = await readFile(diagnosticPath).then(
        (contents) =>
          contents
            .subarray(Math.max(0, contents.length - CEF_CRASH_LOG_TAIL_BYTES))
            .toString("utf8"),
        () => "",
      );
    }
    const relatedProcesses = this.runtime
      ? await this.hostProcesses(this.runtime).catch(() => [])
      : [];
    this.options.logger?.warn("[CEF lifecycle] host exited", {
      pid: this.managedHost?.pid,
      code,
      signal: signalName,
      target: this.target(),
      runtime: this.runtime,
      diagnosticPath,
      relatedProcesses,
      cefLogTail: redactCefDiagnostic(cefLogTail),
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
              target: this.target(),
              session: this.session,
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

  private async watchForBridge(signal: AbortSignal): Promise<void> {
    let previousHeartbeat = 0;
    while (!signal.aborted) {
      if (findDaocProcess(await this.options.processes.list())) {
        const result = await this.run(
          buildCefBridgeHeartbeatCommand({
            runtime: this.runtime!,
            target: this.target(),
            session: this.session!,
          }),
        );
        const heartbeat = Number.parseInt(result.stdout.trim(), 10);
        if (
          result.exitCode === 0 &&
          heartbeat > 0 &&
          heartbeat !== previousHeartbeat
        ) {
          this.bridgeReady = true;
          this.options.logger?.info(
            "[CEF lifecycle] self-loaded bridge is healthy",
            {
              heartbeat,
            },
          );
          return;
        }
        if (heartbeat > 0) previousHeartbeat = heartbeat;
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
    await this.streamDiagnosticFile(
      path.join(this.session!.nativeRoot, "btui-game-bridge.log"),
      "[CEF bridge]",
      signal,
    );
  }

  private async streamDiagnosticFile(
    diagnosticPath: string,
    prefix: string,
    signal: AbortSignal,
  ): Promise<void> {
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
        this.options.logger?.info(prefix, redactCefDiagnostic(line));
      }
      await this.delay(500, signal);
    }
  }

  private async hostProcesses(runtime: string): Promise<ProcessRecord[]> {
    const hostName =
      this.target() === "linux-x64" ? "btui_cef_host" : "btui_cef_host.exe";
    const executable = path.resolve(runtime, hostName).toLowerCase();
    const hosts = (await this.options.processes.list()).filter(
      (process) =>
        (process.executable
          ? path.resolve(process.executable).toLowerCase() === executable
          : false) ||
        process.name.toLowerCase() === hostName ||
        process.commandLine?.toLowerCase().includes(hostName),
    );
    // Beside other launchers (automation) the runtime is shared with their
    // hosts, which serve their own games: only the host this lifecycle
    // spawned is its own to restart, stop or report.
    if (this.options.reuseRunningSession === false)
      return hosts.filter((process) => process.pid === this.managedHost?.pid);
    return hosts;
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
  private target(): CefRuntimeTarget {
    return this.options.target ?? "windows-x86";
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
