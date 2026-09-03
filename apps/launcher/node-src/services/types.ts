import type { ChildProcess, SpawnOptions } from "node:child_process";

export type Platform = "win32" | "linux" | "darwin" | string;

export interface Environment {
  readonly [key: string]: string | undefined;
}

export interface ProcessRecord {
  pid: number;
  name: string;
  executable?: string;
  commandLine?: string;
}

export interface CommandResult {
  stdout: string;
  stderr: string;
  exitCode: number;
}

export interface ProcessAdapter {
  list(): Promise<ProcessRecord[]>;
  commandExists(command: string): Promise<boolean>;
  run(
    command: string,
    args: readonly string[],
    options?: SpawnOptions,
  ): Promise<CommandResult>;
  spawn(
    command: string,
    args: readonly string[],
    options?: SpawnOptions,
  ): ChildProcess;
}

export interface Logger {
  debug(message: string, details?: unknown): void;
  info(message: string, details?: unknown): void;
  warn(message: string, details?: unknown): void;
  error(message: string, details?: unknown): void;
}

export const silentLogger: Logger = {
  debug() {},
  info() {},
  warn() {},
  error() {},
};
