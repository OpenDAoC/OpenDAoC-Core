import { open, readFile } from "node:fs/promises";
import { findSignature, type BytePatch } from "./memory-patch.ts";
import type { Logger } from "./types.ts";
import { silentLogger } from "./types.ts";

const GAME_MODULE = "game1127.dll";
const DEFAULT_SCAN_SIZE = 2 * 1024 * 1024;
const TRAINER_MOVE_CLOSE_BRANCH_OFFSET = 0x3850f;
const TRAINER_MOVE_CLOSE_BRANCH_EXPECTED = 0x74;
const TRAINER_MOVE_CLOSE_BRANCH_PATCHED = 0xeb;

export const DISABLE_ENCRYPTION_PATCH: BytePatch = {
  name: "DisableEncryption",
  signature: [
    0x50,
    0xc7,
    0x05,
    null,
    null,
    null,
    null,
    0x02,
    0x00,
    0x00,
    0x00,
    0xe8,
    null,
    null,
    null,
    null,
    0x59,
    0xc7,
    0x05,
    null,
    null,
    null,
    null,
    0x03,
    0x00,
    0x00,
    0x00,
  ],
  changes: new Map([
    [7, 0x01],
    [23, 0x01],
  ]),
};

export interface LinuxProcessMemory {
  signal(pid: number, signal: "SIGSTOP" | "SIGCONT"): Promise<void>;
  readMaps(pid: number): Promise<string>;
  read(pid: number, address: number, length: number): Promise<Uint8Array>;
  write(pid: number, address: number, bytes: Uint8Array): Promise<void>;
}

function validatePid(pid: number): void {
  if (!Number.isSafeInteger(pid) || pid <= 0)
    throw new TypeError("Linux process PID must be a positive safe integer.");
}

function validateMemoryRange(address: number, length: number): void {
  if (!Number.isSafeInteger(address) || address <= 0)
    throw new TypeError(
      "Linux process memory address must be a positive safe integer.",
    );
  if (!Number.isSafeInteger(length) || length < 0)
    throw new TypeError(
      "Linux process memory length must be a non-negative safe integer.",
    );
  if (!Number.isSafeInteger(address + length))
    throw new RangeError(
      "Linux process memory range exceeds safe integer bounds.",
    );
}

/** /proc implementation used by Electron on Linux; injectable for deterministic tests. */
export class ProcLinuxProcessMemory implements LinuxProcessMemory {
  async signal(pid: number, signal: "SIGSTOP" | "SIGCONT"): Promise<void> {
    validatePid(pid);
    process.kill(pid, signal);
  }

  async readMaps(pid: number): Promise<string> {
    validatePid(pid);
    return readFile(`/proc/${pid}/maps`, "utf8");
  }

  async read(
    pid: number,
    address: number,
    length: number,
  ): Promise<Uint8Array> {
    validatePid(pid);
    validateMemoryRange(address, length);
    const handle = await open(`/proc/${pid}/mem`, "r");
    try {
      const buffer = Buffer.alloc(length);
      let completed = 0;
      while (completed < length) {
        const { bytesRead } = await handle.read(
          buffer,
          completed,
          length - completed,
          address + completed,
        );
        if (bytesRead === 0)
          throw new Error(
            `Short read from /proc/${pid}/mem at 0x${(address + completed).toString(16)}.`,
          );
        completed += bytesRead;
      }
      return buffer;
    } finally {
      await handle.close();
    }
  }

  async write(pid: number, address: number, bytes: Uint8Array): Promise<void> {
    validatePid(pid);
    validateMemoryRange(address, bytes.length);
    const handle = await open(`/proc/${pid}/mem`, "r+");
    try {
      let completed = 0;
      while (completed < bytes.length) {
        const { bytesWritten } = await handle.write(
          bytes,
          completed,
          bytes.length - completed,
          address + completed,
        );
        if (bytesWritten === 0)
          throw new Error(
            `Short write to /proc/${pid}/mem at 0x${(address + completed).toString(16)}.`,
          );
        completed += bytesWritten;
      }
    } finally {
      await handle.close();
    }
  }
}

export function findLinuxModuleBase(
  maps: string,
  moduleName = GAME_MODULE,
): number {
  for (const line of maps.split(/\r?\n/)) {
    if (!line.includes(moduleName) || !/\sr-xp\s/.test(line)) continue;
    const range = line.trim().split(/\s+/, 1)[0];
    const start = Number.parseInt(range?.split("-", 1)[0] ?? "", 16);
    if (Number.isSafeInteger(start) && start > 0) return start;
  }
  throw new Error(`Module '${moduleName}' was not found in the process maps.`);
}

function parsePatchOffset(kind: string, value: string): number {
  const trimmed = value.trim();
  const digits = trimmed.replace(/^0x/i, "");
  if (!/^[0-9a-f]+$/i.test(digits))
    throw new Error(`Failed to parse ${kind} patch offset '${value}'.`);
  const offset = Number.parseInt(digits, 16);
  if (!Number.isSafeInteger(offset) || offset < 0)
    throw new Error(`Failed to parse ${kind} patch offset '${value}'.`);
  return offset;
}

export class LinuxGamePatcher {
  private readonly memory: LinuxProcessMemory;
  private readonly logger: Logger;
  private readonly scanSize: number;
  private readonly postLoadTimeoutMs: number;
  private readonly pollMs: number;
  private readonly delay: (ms: number) => Promise<void>;

  constructor(
    options: {
      memory?: LinuxProcessMemory;
      logger?: Logger;
      scanSize?: number;
      postLoadTimeoutMs?: number;
      pollMs?: number;
      delay?: (ms: number) => Promise<void>;
    } = {},
  ) {
    this.memory = options.memory ?? new ProcLinuxProcessMemory();
    this.logger = options.logger ?? silentLogger;
    this.scanSize = options.scanSize ?? DEFAULT_SCAN_SIZE;
    this.postLoadTimeoutMs = options.postLoadTimeoutMs ?? 30_000;
    this.pollMs = options.pollMs ?? 1_000;
    this.delay =
      options.delay ??
      ((ms) => new Promise<void>((resolve) => setTimeout(resolve, ms)));
  }

  async patchGame(
    pid: number,
    patches: {
      charPatch?: readonly string[];
      buttonPatch?: readonly string[];
      startupPatchApplied?: boolean;
    },
  ): Promise<void> {
    validatePid(pid);
    if (!patches.startupPatchApplied) {
      let stopped = false;
      try {
        await this.memory.signal(pid, "SIGSTOP");
        stopped = true;
        try {
          await this.applyDisableEncryption(pid);
        } catch (error) {
          // Legacy behavior treats this compatibility patch as best-effort.
          this.logger.error("DisableEncryption patch failed", error);
        }
      } finally {
        if (stopped) await this.memory.signal(pid, "SIGCONT");
      }
    }

    try {
      await this.applyPostLaunchPatches(
        pid,
        patches.charPatch ?? [],
        patches.buttonPatch ?? [],
      );
    } catch (error) {
      // Match the launcher behavior: a patch mismatch must not terminate the game.
      this.logger.error("Post-launch DAoC patches failed", error);
    }
  }

  private async applyDisableEncryption(pid: number): Promise<void> {
    const base = findLinuxModuleBase(await this.memory.readMaps(pid));
    const data = await this.memory.read(pid, base, this.scanSize);
    const matches = findSignature(data, DISABLE_ENCRYPTION_PATCH.signature);
    if (matches.length === 0)
      throw new Error("Signature not found for patch 'DisableEncryption'.");
    if (matches.length > 1)
      throw new Error(
        "Multiple signatures found for patch 'DisableEncryption'.",
      );
    const foundAt = base + matches[0];
    for (const [
      offset,
      value,
    ] of DISABLE_ENCRYPTION_PATCH.changes as ReadonlyMap<number, number>) {
      await this.memory.write(pid, foundAt + offset, Uint8Array.of(value));
    }
    this.logger.info("DisableEncryption patch applied", { pid, foundAt });
  }

  private async applyPostLaunchPatches(
    pid: number,
    charPatch: readonly string[],
    buttonPatch: readonly string[],
  ): Promise<void> {
    const base = await this.waitForModuleBase(pid);
    const trainerAddress = base + TRAINER_MOVE_CLOSE_BRANCH_OFFSET;
    try {
      const current = await this.memory.read(pid, trainerAddress, 1);
      if (current[0] === TRAINER_MOVE_CLOSE_BRANCH_EXPECTED) {
        await this.memory.write(
          pid,
          trainerAddress,
          Uint8Array.of(TRAINER_MOVE_CLOSE_BRANCH_PATCHED),
        );
      } else if (current[0] !== TRAINER_MOVE_CLOSE_BRANCH_PATCHED) {
        throw new Error(
          `Trainer move-close branch at 0x${trainerAddress.toString(16)} did not match expected 74 or patched EB.`,
        );
      }
    } catch (error) {
      // The trainer tweak is independent of configured class-selection patches.
      this.logger.error("Trainer window movement patch failed", error);
    }

    for (const value of charPatch) {
      await this.memory.write(
        pid,
        base + parsePatchOffset("select", value),
        Uint8Array.of(0xc7, 0x45, 0xec, 0x00, 0x00, 0x00, 0x00),
      );
    }
    for (const value of buttonPatch) {
      await this.memory.write(
        pid,
        base + parsePatchOffset("button", value),
        Uint8Array.of(0x6a, 0x5a),
      );
    }
  }

  private async waitForModuleBase(pid: number): Promise<number> {
    const deadline = Date.now() + this.postLoadTimeoutMs;
    let lastError: unknown;
    do {
      try {
        return findLinuxModuleBase(await this.memory.readMaps(pid));
      } catch (error) {
        lastError = error;
      }
      if (Date.now() >= deadline) break;
      await this.delay(this.pollMs);
    } while (Date.now() < deadline);
    throw new Error(
      `Timed out waiting for '${GAME_MODULE}' to load for post-launch patches.`,
      { cause: lastError },
    );
  }
}
