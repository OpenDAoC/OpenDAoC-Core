import { stat } from "node:fs/promises";
import path from "node:path";
import { blake3File } from "./blake3.ts";
import { ClientBootstrapInstaller } from "./client-bootstrap.ts";
import {
  ClientPatcher,
  fetchClientPatchManifests,
  HttpsClientFileSource,
  type ClientPatchProgress,
  type ClientPatchResult,
} from "./client-patcher.ts";
import type { ConfigStore } from "./config.ts";
import type { ProcessAdapter } from "./types.ts";
import type { ChildProcess } from "node:child_process";

export type ClientOperationProgress =
  | { event: "install-status"; status: "installing" | "launching" | "complete" }
  | ClientPatchProgress;

export class ClientOperations {
  private readonly patcher: ClientPatcher;
  private readonly options: {
    config: ConfigStore;
    bootstrap: ClientBootstrapInstaller;
    processes: ProcessAdapter;
    patchBaseUrl?: string;
    fetch?: typeof globalThis.fetch;
    patcher?: ClientPatcher;
    bootstrapRetryDelayMs?: number;
  };

  constructor(options: {
    config: ConfigStore;
    bootstrap: ClientBootstrapInstaller;
    processes: ProcessAdapter;
    patchBaseUrl?: string;
    fetch?: typeof globalThis.fetch;
    patcher?: ClientPatcher;
    bootstrapRetryDelayMs?: number;
  }) {
    this.options = options;
    this.patcher =
      options.patcher ??
      new ClientPatcher({
        hashFile: blake3File,
        source: new HttpsClientFileSource(
          options.patchBaseUrl ?? "https://client.blackthorn-daoc.com/",
          options.fetch,
        ),
      });
  }

  async installGame(
    options: {
      signal?: AbortSignal;
      onProgress?: (progress: ClientOperationProgress) => void;
    } = {},
  ): Promise<{ installed: boolean; processId?: number }> {
    options.signal?.throwIfAborted();
    const gamePath = await this.gamePath();
    options.onProgress?.({ event: "install-status", status: "installing" });
    const installed = await this.options.bootstrap.ensure(
      gamePath,
      options.signal,
    );
    options.signal?.throwIfAborted();
    options.onProgress?.({ event: "install-status", status: "launching" });
    const command = this.options.bootstrap.camelotLaunchCommand(gamePath);
    const child = await this.spawnBootstrap(
      command.command,
      command.args,
      command.cwd,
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
    options.signal?.throwIfAborted();
    const gamePath = await this.gamePath();
    await this.options.bootstrap.ensure(gamePath, options.signal);
    options.signal?.throwIfAborted();
    const command = this.options.bootstrap.camelotLaunchCommand(gamePath);
    const child = await this.spawnBootstrap(
      command.command,
      command.args,
      command.cwd,
    );
    return { processId: child.pid };
  }

  async clientUpdate(
    options: {
      signal?: AbortSignal;
      onProgress?: (progress: ClientOperationProgress) => void;
    } = {},
  ): Promise<ClientPatchResult> {
    options.signal?.throwIfAborted();
    const gamePath = await this.gamePath();
    if (
      !(await stat(path.join(gamePath, "camelot.exe")).then(
        (value) => value.isFile(),
        () => false,
      ))
    ) {
      throw new Error(
        `camelot.exe was not found in '${gamePath}'. Click Install Game first.`,
      );
    }
    const manifests = await fetchClientPatchManifests({
      baseUrl:
        this.options.patchBaseUrl ?? "https://client.blackthorn-daoc.com/",
      fetch: this.options.fetch,
      signal: options.signal,
    });
    return this.patcher.update({
      gamePath,
      manifest: manifests.client,
      deleteManifest: manifests.delete,
      signal: options.signal,
      onProgress: options.onProgress,
    });
  }

  private async gamePath(): Promise<string> {
    const gamePath = (await this.options.config.load()).gamePath.trim();
    if (!gamePath) throw new Error("Game path is empty.");
    return gamePath;
  }

  private async spawnBootstrap(
    command: string,
    args: readonly string[],
    cwd?: string,
  ): Promise<ChildProcess> {
    let lastError: unknown;
    for (let attempt = 1; attempt <= 3; attempt++) {
      // camelot.exe is an interactive patcher. Hiding the child process on
      // Windows also hides its patcher window, making Install Game appear to
      // do nothing.
      const child = this.options.processes.spawn(command, args, {
        cwd,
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
    const detail =
      lastError instanceof Error ? lastError.message : String(lastError);
    throw new Error(
      `Windows denied access while starting '${command}'. Check the folder permissions and antivirus quarantine, then try again. (${detail})`,
      { cause: lastError },
    );
  }
}
