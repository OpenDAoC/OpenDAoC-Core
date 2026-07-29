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
  };

  constructor(options: {
    config: ConfigStore;
    bootstrap: ClientBootstrapInstaller;
    processes: ProcessAdapter;
    patchBaseUrl?: string;
    fetch?: typeof globalThis.fetch;
    patcher?: ClientPatcher;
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
    const child = this.options.processes.spawn(command.command, command.args, {
      cwd: command.cwd,
    });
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
    const child = this.options.processes.spawn(command.command, command.args, {
      cwd: command.cwd,
    });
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
}
