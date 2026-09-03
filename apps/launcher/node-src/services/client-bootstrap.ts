import { cp, mkdir, readdir, rm, stat } from "node:fs/promises";
import path from "node:path";
import type { CommandSpec } from "./cef-coordinator.ts";
import { isMapPath } from "./client-patcher.ts";

export interface ClientBootstrapResult {
  targetPath: string;
  camelotPath: string;
  installed: boolean;
}

export class ClientBootstrapInstaller {
  private readonly resourcesRoot: string;

  constructor(resourcesRoot: string) {
    this.resourcesRoot = resourcesRoot;
  }

  async ensure(
    targetPath: string,
    signal?: AbortSignal,
    options: { disableMapPatching?: boolean } = {},
  ): Promise<ClientBootstrapResult> {
    if (!targetPath.trim()) throw new Error("Game path is empty.");
    signal?.throwIfAborted();
    await mkdir(targetPath, { recursive: true });
    await this.normalizeLegacyDirectory(
      targetPath,
      signal,
      options.disableMapPatching,
    );
    const camelotPath = path.join(targetPath, "camelot.exe");
    if (
      await stat(camelotPath).then(
        (value) => value.isFile(),
        () => false,
      )
    )
      return { targetPath, camelotPath, installed: false };
    const source = path.join(this.resourcesRoot, "client-installer");
    if (
      !(await stat(path.join(source, "camelot.exe")).then(
        (value) => value.isFile(),
        () => false,
      ))
    )
      throw new Error(`Bundled client installer is missing from '${source}'.`);
    await cp(source, targetPath, {
      recursive: true,
      force: true,
      errorOnExist: false,
      filter: (sourcePath) => {
        if (!options.disableMapPatching) return true;
        const relative = path.relative(source, sourcePath);
        return !relative || !isMapPath(relative.replaceAll(path.sep, "/"));
      },
    });
    signal?.throwIfAborted();
    if (
      !(await stat(camelotPath).then(
        (value) => value.isFile(),
        () => false,
      ))
    )
      throw new Error("Bundled client bootstrap did not install camelot.exe.");
    return { targetPath, camelotPath, installed: true };
  }

  camelotLaunchCommand(targetPath: string): CommandSpec {
    return {
      command: path.join(targetPath, "camelot.exe"),
      args: [],
      cwd: targetPath,
    };
  }
  private async normalizeLegacyDirectory(
    targetPath: string,
    signal?: AbortSignal,
    disableMapPatching = false,
  ): Promise<void> {
    const electronicArts = path.join(targetPath, "Electronic Arts");
    const nested = path.join(electronicArts, "Dark Age of Camelot");
    if (
      !(await stat(path.join(nested, "camelot.exe")).then(
        (value) => value.isFile(),
        () => false,
      ))
    )
      return;
    for (const entry of await readdir(nested, { withFileTypes: true })) {
      signal?.throwIfAborted();
      if (entry.isSymbolicLink())
        throw new Error(
          `Legacy game directory contains symbolic link '${entry.name}'.`,
        );
      await cp(
        path.join(nested, entry.name),
        path.join(targetPath, entry.name),
        {
          recursive: entry.isDirectory(),
          force: true,
          filter: (sourcePath) => {
            if (!disableMapPatching) return true;
            const relative = path.relative(nested, sourcePath);
            return !relative || !isMapPath(relative.replaceAll(path.sep, "/"));
          },
        },
      );
    }
    await rm(electronicArts, { recursive: true });
  }
}
