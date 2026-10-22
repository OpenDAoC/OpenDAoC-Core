import { createHash, createHmac, timingSafeEqual } from "node:crypto";
import { mkdir, readFile, rename, rm, writeFile } from "node:fs/promises";
import path from "node:path";
import { blake3File } from "./blake3.ts";
import { ClientBootstrapInstaller } from "./client-bootstrap.ts";
import {
  applyDeleteManifest,
  ClientPatcher,
  fetchClientPatchManifests,
  filterClientManifest,
  filterDeleteManifest,
  HttpsClientFileSource,
  parseClientManifest,
  parseDeleteManifest,
  type ClientFileManifestEntry,
  type ClientPatchProgress,
  type ClientPatchResult,
  type DeleteManifest,
} from "./client-patcher.ts";
import {
  LiveClientUpdater,
  deserializeLiveClientUpdatePlan,
  serializeLiveClientUpdatePlan,
  type LiveClientStatus,
  type LiveClientUpdatePlan,
  type LiveClientVerificationProgress,
} from "./live-client.ts";
import { patchCustomUiRegions } from "./regions-dat-patcher.ts";
import type { ConfigStore } from "./config.ts";
import { resolveLinuxGameRunner } from "./platform-runtime.ts";
import type { Environment, Platform, ProcessAdapter } from "./types.ts";
import type { SpawnOptions } from "node:child_process";

const DEVELOPMENT_BRIDGE_PATH = "btui_game_bridge.dll";

function hasDevelopmentBridgeOverride(environment?: Environment): boolean {
  return Boolean(
    environment?.BTUI_CEF_DEV_RUNTIME?.trim() ||
      environment?.BTUI_CEF_DEV_BRIDGE?.trim(),
  );
}

function withoutDevelopmentBridge<T extends { path: string }>(
  entries: T[],
): T[] {
  return entries.filter(
    (entry) => entry.path.toLowerCase() !== DEVELOPMENT_BRIDGE_PATH,
  );
}

export type ClientOperationProgress =
  | { event: "install-status"; status: "installing" | "launching" | "complete" }
  | ({ event: "verification" } & LiveClientVerificationProgress)
  | ClientPatchProgress;

export type ClientUpdateMode = "installing" | "repairing" | "entering-realm";

export type ClientUpdateResult =
  | ClientPatchResult
  | {
      status: "live-repair-required";
      missingFiles: number;
      presentFiles: number;
      totalFiles: number;
    };

type PreparedClientUpdate = {
  patchManifest: ClientFileManifestEntry[];
  deleteManifest: DeleteManifest;
  livePlan: LiveClientUpdatePlan;
};

type CachedClientUpdate = PreparedClientUpdate & {
  gamePath: string;
  disableMapPatching: boolean;
};

const PREPARED_CLIENT_UPDATE_VERSION = 1;
const PREPARED_CLIENT_UPDATE_FILE = "prepared-client-update.json";

type SerializedPreparedClientUpdate = {
  version: number;
  gamePath: string;
  disableMapPatching: boolean;
  patchManifest: ClientFileManifestEntry[];
  deleteManifest: DeleteManifest;
  livePlan: ReturnType<typeof serializeLiveClientUpdatePlan>;
  integrity?: string;
};

export class ClientOperations {
  private readonly patcher: ClientPatcher;
  private readonly liveUpdater: LiveClientUpdater;
  private readonly hashFile: (file: string) => Promise<string>;
  // The startup preflight produces the complete live and Blackthorn plan.
  // Keep it for the next user action so Install, Repair, and Enter do not
  // immediately verify the same files a second time.
  private preparedClientUpdate: CachedClientUpdate | undefined;
  private completedLiveRepair: CachedClientUpdate | undefined;
  private operationQueue: Promise<void> = Promise.resolve();
  private readonly options: {
    config: ConfigStore;
    bootstrap: ClientBootstrapInstaller;
    processes: ProcessAdapter;
    cacheDirectory?: string;
    realmwarXmlDirectory?: string;
    patchBaseUrl?: string;
    fetch?: typeof globalThis.fetch;
    patcher?: ClientPatcher;
    hashFile?: (file: string) => Promise<string>;
    bootstrapRetryDelayMs?: number;
    platform?: Platform;
    environment?: Environment;
  };

  constructor(options: {
    config: ConfigStore;
    bootstrap: ClientBootstrapInstaller;
    processes: ProcessAdapter;
    cacheDirectory?: string;
    realmwarXmlDirectory?: string;
    patchBaseUrl?: string;
    fetch?: typeof globalThis.fetch;
    patcher?: ClientPatcher;
    hashFile?: (file: string) => Promise<string>;
    bootstrapRetryDelayMs?: number;
    platform?: Platform;
    environment?: Environment;
  }) {
    this.options = options;
    this.hashFile = options.hashFile ?? blake3File;
    this.patcher =
      options.patcher ??
      new ClientPatcher({
        hashFile: this.hashFile,
        source: new HttpsClientFileSource(
          options.patchBaseUrl ?? "https://client.blackthorn-daoc.com/",
          options.fetch,
        ),
      });
    this.liveUpdater = new LiveClientUpdater(options.fetch);
  }

  private withOperationLock<T>(operation: () => Promise<T>): Promise<T> {
    const previous = this.operationQueue;
    let release!: () => void;
    this.operationQueue = new Promise<void>((resolve) => {
      release = resolve;
    });
    return previous.then(operation).finally(release);
  }

  private clientCachePath(gamePath: string): string {
    const cacheDirectory = this.options.cacheDirectory;
    if (!cacheDirectory) return gamePath;
    // Keep multiple configured game folders from sharing stat/hash metadata.
    const platform = this.options.platform ?? process.platform;
    const cacheKey =
      platform === "win32"
        ? path.win32.normalize(gamePath).toLowerCase()
        : path.resolve(gamePath);
    return path.join(
      cacheDirectory,
      createHash("sha256").update(cacheKey, "utf8").digest("hex"),
    );
  }

  private preparedClientUpdatePath(cachePath: string): string {
    return path.join(cachePath, PREPARED_CLIENT_UPDATE_FILE);
  }

  private async savePreparedClientUpdate(
    cachePath: string,
    prepared: CachedClientUpdate,
    integrityKey?: string,
  ): Promise<void> {
    const destination = this.preparedClientUpdatePath(cachePath);
    const temporary = `${destination}.${process.pid}.tmp`;
    const snapshot: SerializedPreparedClientUpdate = {
      version: PREPARED_CLIENT_UPDATE_VERSION,
      gamePath: prepared.gamePath,
      disableMapPatching: prepared.disableMapPatching,
      patchManifest: prepared.patchManifest,
      deleteManifest: prepared.deleteManifest,
      livePlan: serializeLiveClientUpdatePlan(prepared.livePlan),
    };
    const payload = JSON.stringify(snapshot);
    if (integrityKey)
      snapshot.integrity = createHmac("sha256", integrityKey)
        .update(payload, "utf8")
        .digest("hex");
    try {
      await mkdir(cachePath, { recursive: true });
      await writeFile(temporary, JSON.stringify(snapshot), {
        encoding: "utf8",
        mode: 0o600,
      });
      await rename(temporary, destination);
    } catch (error) {
      await rm(temporary, { force: true }).catch(() => {});
      // Plan persistence only enables the cross-process UAC retry. A failure
      // to write launcher metadata must never make an otherwise valid update
      // fail; the elevated worker can rebuild the plan when needed.
      console.warn("Could not persist the prepared client update", error);
    }
  }

  private async loadPreparedClientUpdate(
    cachePath: string,
    integrityKey?: string,
  ): Promise<CachedClientUpdate | undefined> {
    try {
      const snapshot = JSON.parse(
        await readFile(this.preparedClientUpdatePath(cachePath), "utf8"),
      ) as unknown;
      if (!snapshot || typeof snapshot !== "object" || Array.isArray(snapshot))
        return undefined;
      const value = snapshot as Partial<SerializedPreparedClientUpdate>;
      if (
        value.version !== PREPARED_CLIENT_UPDATE_VERSION ||
        typeof value.gamePath !== "string" ||
        typeof value.disableMapPatching !== "boolean" ||
        !Array.isArray(value.patchManifest) ||
        !value.deleteManifest ||
        !value.livePlan
      )
        return undefined;
      if (integrityKey) {
        if (typeof value.integrity !== "string") return undefined;
        const { integrity: _integrity, ...unsignedSnapshot } = value;
        const expected = createHmac("sha256", integrityKey)
          .update(JSON.stringify(unsignedSnapshot), "utf8")
          .digest("hex");
        const actualBytes = Buffer.from(value.integrity, "hex");
        const expectedBytes = Buffer.from(expected, "hex");
        if (
          actualBytes.length !== expectedBytes.length ||
          !timingSafeEqual(actualBytes, expectedBytes)
        )
          return undefined;
      }
      return {
        gamePath: value.gamePath,
        disableMapPatching: value.disableMapPatching,
        patchManifest: parseClientManifest(value.patchManifest),
        deleteManifest: parseDeleteManifest(value.deleteManifest),
        livePlan: deserializeLiveClientUpdatePlan(value.livePlan),
      };
    } catch {
      return undefined;
    }
  }

  private async clearPreparedClientUpdate(cachePath: string): Promise<void> {
    await rm(this.preparedClientUpdatePath(cachePath), { force: true }).catch(
      () => {},
    );
  }

  async installGame(
    options: {
      signal?: AbortSignal;
      onProgress?: (progress: ClientOperationProgress) => void;
    } = {},
  ): Promise<{ installed: boolean; processId?: number }> {
    return this.withOperationLock(() => this.installGameLocked(options));
  }

  private async installGameLocked(
    options: {
      signal?: AbortSignal;
      onProgress?: (progress: ClientOperationProgress) => void;
    } = {},
  ): Promise<{ installed: boolean; processId?: number }> {
    options.signal?.throwIfAborted();
    const { gamePath, disableMapPatching } = await this.clientSettings();
    options.onProgress?.({ event: "install-status", status: "installing" });
    const installed = await this.options.bootstrap.ensure(
      gamePath,
      options.signal,
      { disableMapPatching },
    );
    options.signal?.throwIfAborted();
    options.onProgress?.({ event: "install-status", status: "launching" });
    const command = await this.bootstrapCommand(gamePath);
    const child = await this.spawnBootstrap(
      command.command,
      command.args,
      command.cwd,
      command.env,
    );
    options.onProgress?.({ event: "install-status", status: "complete" });
    return { installed: installed.installed, processId: child.pid };
  }

  async patchClient(
    options: {
      signal?: AbortSignal;
      onProgress?: (progress: ClientOperationProgress) => void;
    } = {},
  ): Promise<{ processId?: number }> {
    return this.withOperationLock(() => this.patchClientLocked(options));
  }

  private async patchClientLocked(
    options: {
      signal?: AbortSignal;
      onProgress?: (progress: ClientOperationProgress) => void;
    } = {},
  ): Promise<{ processId?: number }> {
    options.signal?.throwIfAborted();
    const { gamePath, disableMapPatching } = await this.clientSettings();
    await this.options.bootstrap.ensure(gamePath, options.signal, {
      disableMapPatching,
    });
    options.signal?.throwIfAborted();
    const command = await this.bootstrapCommand(gamePath);
    const child = await this.spawnBootstrap(
      command.command,
      command.args,
      command.cwd,
      command.env,
    );
    return { processId: child.pid };
  }

  async clientUpdate(
    options: {
      signal?: AbortSignal;
      onProgress?: (progress: ClientOperationProgress) => void;
      mode?: ClientUpdateMode;
      preparedPlanKey?: string;
      requirePreparedPlanIntegrity?: boolean;
    } = {},
  ): Promise<ClientUpdateResult> {
    return this.withOperationLock(() => this.clientUpdateLocked(options));
  }

  private async clientUpdateLocked(
    options: {
      signal?: AbortSignal;
      onProgress?: (progress: ClientOperationProgress) => void;
      mode?: ClientUpdateMode;
      preparedPlanKey?: string;
      requirePreparedPlanIntegrity?: boolean;
    } = {},
  ): Promise<ClientUpdateResult> {
    options.signal?.throwIfAborted();
    const { gamePath, disableMapPatching } = await this.clientSettings();
    const cachePath = this.clientCachePath(gamePath);
    const mode = options.mode ?? "installing";
    options.onProgress?.({ event: "stage", stage: "Installing" });

    let prepared: PreparedClientUpdate;
    let skipLiveClientUpdate = false;
    const persistedPrepared = await this.loadPreparedClientUpdate(
      cachePath,
      options.requirePreparedPlanIntegrity
        ? options.preparedPlanKey
        : undefined,
    );
    const cachedPrepared = persistedPrepared ?? this.preparedClientUpdate;
    if (persistedPrepared) this.preparedClientUpdate = persistedPrepared;
    const cachedMatchesSettings =
      cachedPrepared &&
      cachedPrepared.gamePath === gamePath &&
      cachedPrepared.disableMapPatching === disableMapPatching;
    if (mode === "entering-realm") {
      const completedRepair = this.completedLiveRepair;
      if (
        completedRepair &&
        completedRepair.gamePath === gamePath &&
        completedRepair.disableMapPatching === disableMapPatching
      ) {
        // A successful live-only repair already has an authoritative live
        // plan. Reuse it for launch so Enter the Realm does not immediately
        // verify the same live files a second time. Blackthorn patching still
        // uses the manifests captured by that preflight.
        prepared = completedRepair;
        skipLiveClientUpdate = true;
      } else {
        this.completedLiveRepair = undefined;
        if (cachedMatchesSettings) prepared = cachedPrepared;
        else {
          this.preparedClientUpdate = undefined;
          prepared = await this.prepareClientUpdate({
            gamePath,
            cachePath,
            disableMapPatching,
            signal: options.signal,
            onProgress: (progress) =>
              options.onProgress?.({ event: "verification", ...progress }),
          });
        }
      }
    } else if (cachedMatchesSettings) {
      prepared = cachedPrepared;
      this.completedLiveRepair = undefined;
    } else {
      this.preparedClientUpdate = undefined;
      this.completedLiveRepair = undefined;
      await this.clearPreparedClientUpdate(cachePath);
      prepared = await this.prepareClientUpdate({
        gamePath,
        cachePath,
        disableMapPatching,
        signal: options.signal,
        onProgress: (progress) =>
          options.onProgress?.({ event: "verification", ...progress }),
      });
    }

    // Keep freshly prepared plans available if the first protected write
    // fails and the caller has to continue in the elevated worker.
    const preparedForOperation = {
      ...prepared,
      gamePath,
      disableMapPatching,
    };
    prepared = preparedForOperation;
    this.preparedClientUpdate = preparedForOperation;
    await this.savePreparedClientUpdate(
      cachePath,
      preparedForOperation,
      options.preparedPlanKey,
    );
    let { patchManifest, deleteManifest, livePlan } = prepared;
    if (
      mode === "entering-realm" &&
      !skipLiveClientUpdate &&
      livePlan.downloads.length > 0
    ) {
      return {
        status: "live-repair-required",
        missingFiles: livePlan.downloads.length,
        presentFiles: livePlan.presentFiles,
        totalFiles: livePlan.totalFiles,
      };
    }
    if (!skipLiveClientUpdate) {
      await this.liveUpdater.update(livePlan, {
        gamePath,
        cachePath,
        signal: options.signal,
        onProgress: options.onProgress,
      });
      // The live files are now authoritative. Retain the rest of the plan so
      // a later Blackthorn patch retry does not trigger live verification or
      // downloads again after an access-denied/UAC transition.
      if (livePlan.downloads.length > 0) {
        livePlan = {
          ...livePlan,
          downloads: [],
          presentFiles: livePlan.totalFiles,
        };
        prepared = { ...prepared, livePlan };
        this.preparedClientUpdate = {
          ...prepared,
          gamePath,
          disableMapPatching,
        };
        await this.savePreparedClientUpdate(
          cachePath,
          this.preparedClientUpdate,
          options.preparedPlanKey,
        );
      }
    }

    const patchCustomUi = async () => {
      if (mode === "repairing") return;
      const result = await patchCustomUiRegions(gamePath, options.signal, {
        realmwarXmlDirectory: this.options.realmwarXmlDirectory,
      });
      if (result.changed.length > 0) {
        console.info("[ClientPatcher] patched custom UI regions.dat files", {
          files: result.changed,
        });
      }
    };

    // Repair Game Files is deliberately live-client-only. The preflight plan
    // already excludes Blackthorn-owned paths and delete.json paths from its
    // live download list. Do not apply delete.json or invoke the Blackthorn
    // patcher here; both belong to the normal launch/update path.
    if (mode === "repairing") {
      this.preparedClientUpdate = {
        ...prepared,
        gamePath,
        disableMapPatching,
      };
      this.completedLiveRepair = this.preparedClientUpdate;
      await this.savePreparedClientUpdate(
        cachePath,
        this.preparedClientUpdate,
        options.preparedPlanKey,
      );
      return {
        downloaded: [],
        unchanged: [],
        deleted: [],
        cacheHits: 0,
        filesHashed: 0,
      };
    }

    if (
      livePlan.blackthornMissingFiles === 0 &&
      livePlan.deletePendingFiles === 0
    ) {
      if (skipLiveClientUpdate) this.completedLiveRepair = undefined;
      this.preparedClientUpdate = undefined;
      await this.clearPreparedClientUpdate(cachePath);
      await patchCustomUi();
      return {
        downloaded: [],
        unchanged: [],
        deleted: [],
        cacheHits: 0,
        filesHashed: 0,
      };
    }
    // delete.json is read during preflight, but it is only applied once the
    // live files have passed (or have been repaired) and an actual patch is
    // about to start.
    await applyDeleteManifest(gamePath, deleteManifest, {
      disableMapPatching,
    });
    options.onProgress?.({ event: "stage", stage: "Patching" });
    const result = await this.patcher.update({
      gamePath,
      cachePath,
      manifest: patchManifest,
      deleteManifest,
      prevalidatedMissingEntries: livePlan.blackthornMissingEntries,
      disableMapPatching,
      signal: options.signal,
      onProgress: (progress) => options.onProgress?.(progress),
    });
    if (skipLiveClientUpdate) this.completedLiveRepair = undefined;
    this.preparedClientUpdate = undefined;
    await this.clearPreparedClientUpdate(cachePath);
    await patchCustomUi();
    return result;
  }

  private async prepareClientUpdate(options: {
    gamePath: string;
    cachePath: string;
    disableMapPatching: boolean;
    signal?: AbortSignal;
    onProgress?: (progress: LiveClientVerificationProgress) => void;
  }): Promise<PreparedClientUpdate> {
    const manifests = await fetchClientPatchManifests({
      baseUrl:
        this.options.patchBaseUrl ?? "https://client.blackthorn-daoc.com/",
      fetch: this.options.fetch,
      signal: options.signal,
    });
    const developmentBridgeActive = hasDevelopmentBridgeOverride(
      this.options.environment,
    );
    const clientManifest = filterClientManifest(
      manifests.client,
      options.disableMapPatching,
    );
    const patchManifest = developmentBridgeActive
      ? withoutDevelopmentBridge(clientManifest)
      : clientManifest;
    const baseDeleteManifest = developmentBridgeActive
      ? {
          ...manifests.delete,
          files: manifests.delete.files.filter(
            (file) => file.toLowerCase() !== DEVELOPMENT_BRIDGE_PATH,
          ),
        }
      : manifests.delete;
    const deleteManifest = filterDeleteManifest(
      baseDeleteManifest,
      options.disableMapPatching,
    );
    const livePlan = await this.liveUpdater.prepare({
      gamePath: options.gamePath,
      cachePath: options.cachePath,
      blackthornManifest: patchManifest,
      deleteManifest,
      disableMapPatching: options.disableMapPatching,
      signal: options.signal,
      blackthornHashFile: this.hashFile,
      onProgress: options.onProgress,
    });
    return { patchManifest, deleteManifest, livePlan };
  }

  async checkLiveClient(
    options: {
      signal?: AbortSignal;
      onProgress?: (progress: LiveClientVerificationProgress) => void;
    } = {},
  ): Promise<LiveClientStatus> {
    return this.withOperationLock(() => this.checkLiveClientLocked(options));
  }

  private async checkLiveClientLocked(
    options: {
      signal?: AbortSignal;
      onProgress?: (progress: LiveClientVerificationProgress) => void;
    } = {},
  ): Promise<LiveClientStatus> {
    const { gamePath, disableMapPatching } = await this.clientSettings();
    const cachePath = this.clientCachePath(gamePath);
    this.preparedClientUpdate = undefined;
    this.completedLiveRepair = undefined;
    await this.clearPreparedClientUpdate(cachePath);
    const prepared = await this.prepareClientUpdate({
      gamePath,
      cachePath,
      disableMapPatching,
      signal: options.signal,
      onProgress: options.onProgress,
    });
    const { livePlan } = prepared;
    this.preparedClientUpdate = {
      gamePath,
      disableMapPatching,
      patchManifest: prepared.patchManifest,
      deleteManifest: prepared.deleteManifest,
      livePlan,
    };
    await this.savePreparedClientUpdate(cachePath, this.preparedClientUpdate);
    const needsLiveRepair = livePlan.downloads.length > 0;
    const needsInstall = needsLiveRepair;
    const needsPatching =
      livePlan.blackthornMissingFiles > 0 || livePlan.deletePendingFiles > 0;
    return {
      needsInstall,
      needsLiveRepair,
      needsPatching,
      missingFiles: livePlan.downloads.length,
      blackthornMissingFiles: livePlan.blackthornMissingFiles,
      deletePendingFiles: livePlan.deletePendingFiles,
      presentFiles: livePlan.presentFiles,
      totalFiles: livePlan.totalFiles,
      cachedFiles: Object.keys(livePlan.newCache).length,
    };
  }

  private async clientSettings(): Promise<{
    gamePath: string;
    disableMapPatching: boolean;
  }> {
    const config = await this.options.config.load();
    const gamePath = config.gamePath.trim();
    if (!gamePath) throw new Error("Game path is empty.");
    if (
      (this.options.platform ?? process.platform) === "win32" &&
      !path.win32.isAbsolute(gamePath)
    ) {
      throw new Error(
        "The configured game path is not an absolute Windows folder path. Re-select the game folder in Launcher Settings.",
      );
    }
    return {
      gamePath,
      disableMapPatching: config.uiOptions.disableMapPatching,
    };
  }

  private async bootstrapCommand(gamePath: string) {
    const command = this.options.bootstrap.camelotLaunchCommand(gamePath);
    if ((this.options.platform ?? process.platform) !== "linux") return command;
    const config = await this.options.config.load();
    const runner =
      config.uiOptions.linuxWineExecutable?.trim() ||
      (await resolveLinuxGameRunner(
        this.options.processes,
        this.options.environment ?? process.env,
      ));
    return {
      command: runner,
      args: [command.command, ...command.args],
      cwd: command.cwd,
      env: {
        ...process.env,
        ...(this.options.environment ?? process.env),
        ...(config.uiOptions.linuxWinePrefix?.trim()
          ? { WINEPREFIX: config.uiOptions.linuxWinePrefix.trim() }
          : {}),
      },
    };
  }

  private async spawnBootstrap(
    command: string,
    args: readonly string[],
    cwd?: string,
    env?: SpawnOptions["env"],
  ): Promise<{ pid?: number }> {
    let lastError: unknown;
    for (let attempt = 1; attempt <= 3; attempt++) {
      // camelot.exe is an interactive patcher. Hiding the child process on
      // Windows also hides its patcher window, making Install Game appear to
      // do nothing.
      const child = this.options.processes.spawn(command, args, {
        cwd,
        env,
        windowsHide: false,
      });
      try {
        await new Promise<void>((resolve, reject) => {
          child.once("spawn", resolve);
          child.once("error", reject);
        });
        return child;
      } catch (error) {
        lastError = error;
        if ((error as NodeJS.ErrnoException).code !== "EACCES" || attempt === 3)
          break;
        await new Promise((resolve) =>
          setTimeout(resolve, this.options.bootstrapRetryDelayMs ?? 750),
        );
      }
    }
    if ((this.options.platform ?? process.platform) === "win32") {
      const shellResult = await this.launchWithWindowsShell(command, cwd);
      if (shellResult) return shellResult;
    }
    const detail =
      lastError instanceof Error ? lastError.message : String(lastError);
    const platform = this.options.platform ?? process.platform;
    const message =
      platform === "win32"
        ? `Windows denied access while starting '${command}'. Check the folder permissions and antivirus quarantine, then try again. (${detail})`
        : `Failed to start the client bootstrap with '${command}'. Check the configured Wine executable and folder permissions, then try again. (${detail})`;
    throw new Error(message, { cause: lastError });
  }

  private async launchWithWindowsShell(
    command: string,
    cwd?: string,
  ): Promise<{ pid?: number } | undefined> {
    const quote = (value: string) => `'${value.replace(/'/g, "''")}'`;
    const script = [
      `$process = Start-Process -FilePath ${quote(command)}`,
      cwd ? `-WorkingDirectory ${quote(cwd)}` : "",
      "-PassThru -ErrorAction Stop; [Console]::Out.Write($process.Id)",
    ]
      .filter(Boolean)
      .join(" ");
    const result = await this.options.processes.run(
      "powershell.exe",
      ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script],
      { windowsHide: true },
    );
    if (result.exitCode !== 0) return undefined;
    const pid = Number.parseInt(result.stdout.trim(), 10);
    return { pid: Number.isSafeInteger(pid) && pid > 0 ? pid : undefined };
  }
}
