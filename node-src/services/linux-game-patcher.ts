import { open, readFile } from "node:fs/promises";
import { findSignature, type BytePatch } from "./memory-patch.ts";
import type { Logger } from "./types.ts";
import { silentLogger } from "./types.ts";

const GAME_MODULE = "game1127.dll";
const DEFAULT_SCAN_SIZE = 2 * 1024 * 1024;
const IMAGE_BASE = 0x00400000;
const TRAINER_MOVE_CLOSE_BRANCH_OFFSET = 0x3850f;
const TRAINER_MOVE_CLOSE_BRANCH_EXPECTED = 0x74;
const TRAINER_MOVE_CLOSE_BRANCH_PATCHED = 0xeb;

const VEHICLE_REMOVAL_BRANCH_VA = 0x0042f6ae;
const VEHICLE_REMOVAL_BRANCH = Uint8Array.of(0x75, 0x5c);
const LEGACY_BYPASS_BRANCH = Uint8Array.of(0xeb, 0x5c);
const SAMPLE_OFFSET_VAS = [0x0042f66f, 0x0042f68d] as const;
const SAMPLE_OFFSET_INSTRUCTION = Uint8Array.of(
  0xd8,
  0x05,
  0x24,
  0x76,
  0x96,
  0x00,
);
const RELAXED_SAMPLE_OFFSET = new Uint8Array(6).fill(0x90);

// The Linux/Wine process uses a code cave in the executable mapping because
// this patcher has no remote VirtualAllocEx equivalent.
const COLLISION_THRESHOLD_HOOK_VA = 0x00465b71;
const COLLISION_THRESHOLD_HOOK_ORIGINAL = Uint8Array.of(
  0xd9,
  0xee,
  0x50,
  0xd9,
  0x5d,
  0xfc,
);
const COLLISION_THRESHOLD_TOLERANCE_VA = 0x00967624;
const COLLISION_THRESHOLD_TOLERANCE_BYTES = Uint8Array.of(
  0x00,
  0x00,
  0x80,
  0x43,
); // 256.0f
const SIEGE_COLLISION_CALL_RETURN_VA = 0x00465f84;
const COLLISION_THRESHOLD_CONTINUATION_VA = 0x00465b77;
const COLLISION_THRESHOLD_HOOK_LENGTH = 6;
const COLLISION_CAVE_SIZE = 64;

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

export interface LinuxModuleExecutableRegion {
  start: number;
  end: number;
  fileOffset: number;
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

export function findLinuxModuleExecutableRegion(
  maps: string,
  moduleName = GAME_MODULE,
): LinuxModuleExecutableRegion {
  for (const line of maps.split(/\r?\n/)) {
    if (!line.includes(moduleName) || !/\sr-xp\s/.test(line)) continue;
    const fields = line.trim().split(/\s+/);
    const [startText, endText] = fields[0]?.split("-") ?? [];
    const start = Number.parseInt(startText ?? "", 16);
    const end = Number.parseInt(endText ?? "", 16);
    const fileOffset = Number.parseInt(fields[2] ?? "", 16);
    if (
      Number.isSafeInteger(start) &&
      Number.isSafeInteger(end) &&
      Number.isSafeInteger(fileOffset) &&
      start > 0 &&
      end > start
    )
      return { start, end, fileOffset };
  }
  throw new Error(`Module '${moduleName}' was not found in the process maps.`);
}

export function findLinuxModuleBase(
  maps: string,
  moduleName = GAME_MODULE,
): number {
  return findLinuxModuleExecutableRegion(maps, moduleName).start;
}

function linuxAddress(
  region: LinuxModuleExecutableRegion,
  virtualAddress: number,
): number {
  const imageBase = region.start - region.fileOffset;
  const address = imageBase + (virtualAddress - IMAGE_BASE);
  if (!Number.isSafeInteger(address) || address <= 0)
    throw new Error(
      `Invalid rebased Linux game address 0x${address.toString(16)}.`,
    );
  return address;
}

function sameBytes(left: Uint8Array, right: Uint8Array): boolean {
  return (
    left.length === right.length &&
    left.every((value, index) => value === right[index])
  );
}

function rel32(from: number, target: number, instructionLength = 5): number {
  const value = target - (from + instructionLength);
  if (value < -0x80000000 || value > 0x7fffffff)
    throw new Error("Linux siege collision trampoline is out of rel32 range.");
  return value;
}

function buildCollisionThresholdCave(
  caveAddress: number,
  toleranceAddress: number,
  siegeCallReturnAddress: number,
  continuationAddress: number,
): Uint8Array {
  const bytes = Buffer.alloc(COLLISION_CAVE_SIZE, 0xcc);
  let offset = 0;

  // Use the relaxed threshold only when the collision helper was called from
  // the siege vehicle path. All other callers retain the original zero.
  bytes.set([0x81, 0x7d, 0x04], offset);
  offset += 3;
  bytes.writeUInt32LE(siegeCallReturnAddress, offset);
  offset += 4;
  const jumpToNormalOffset = offset;
  bytes.set([0x0f, 0x85, 0, 0, 0, 0], offset);
  offset += 6;

  bytes.set([0xd9, 0x05], offset);
  offset += 2;
  bytes.writeUInt32LE(toleranceAddress, offset);
  offset += 4;
  bytes.set([0xd9, 0xe0, 0xd9, 0x5d, 0xfc, 0x50], offset);
  offset += 6;
  const relaxedJumpOffset = offset;
  bytes.set([0xe9, 0, 0, 0, 0], offset);
  offset += 5;

  const normalOffset = offset;
  bytes.set([0xd9, 0xee, 0xd9, 0x5d, 0xfc, 0x50], offset);
  offset += 6;
  const normalJumpOffset = offset;
  bytes.set([0xe9, 0, 0, 0, 0], offset);
  offset += 5;

  bytes.writeInt32LE(
    normalOffset - (jumpToNormalOffset + 6),
    jumpToNormalOffset + 2,
  );
  bytes.writeInt32LE(
    rel32(caveAddress + relaxedJumpOffset, continuationAddress),
    relaxedJumpOffset + 1,
  );
  bytes.writeInt32LE(
    rel32(caveAddress + normalJumpOffset, continuationAddress),
    normalJumpOffset + 1,
  );
  return bytes.subarray(0, offset);
}

function buildCollisionThresholdHook(
  hookAddress: number,
  caveAddress: number,
): Uint8Array {
  const hook = Buffer.from([0xe9, 0, 0, 0, 0, 0x90]);
  hook.writeInt32LE(rel32(hookAddress, caveAddress), 1);
  return hook;
}

function findLinuxCodeCave(data: Uint8Array, length: number): number {
  let run = 0;
  for (let index = 0; index < data.length; index++) {
    run = data[index] === 0xcc ? run + 1 : 0;
    if (run >= length) return index - length + 1;
  }
  throw new Error(
    "No executable Linux code cave was found for the siege patch.",
  );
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

  private async applySiegeVehiclePatch(
    pid: number,
    region: LinuxModuleExecutableRegion,
  ): Promise<void> {
    let stopped = false;
    try {
      await this.memory.signal(pid, "SIGSTOP");
      stopped = true;

      const branchAddress = linuxAddress(region, VEHICLE_REMOVAL_BRANCH_VA);
      const branch = await this.memory.read(pid, branchAddress, 2);
      const branchRestored = sameBytes(branch, LEGACY_BYPASS_BRANCH);
      if (!branchRestored && !sameBytes(branch, VEHICLE_REMOVAL_BRANCH))
        throw new Error(
          `Linux vehicle-removal branch at 0x${branchAddress.toString(16)} is unexpected.`,
        );

      const sampleAddresses = SAMPLE_OFFSET_VAS.map((value) =>
        linuxAddress(region, value),
      );
      const sampleOffsetsToPatch: number[] = [];
      for (const address of sampleAddresses) {
        const current = await this.memory.read(pid, address, 6);
        if (sameBytes(current, RELAXED_SAMPLE_OFFSET)) continue;
        if (!sameBytes(current, SAMPLE_OFFSET_INSTRUCTION))
          throw new Error(
            `Linux vehicle sample instruction at 0x${address.toString(16)} is unexpected.`,
          );
        sampleOffsetsToPatch.push(address);
      }

      const toleranceAddress = linuxAddress(
        region,
        COLLISION_THRESHOLD_TOLERANCE_VA,
      );
      const tolerance = await this.memory.read(pid, toleranceAddress, 4);
      if (!sameBytes(tolerance, COLLISION_THRESHOLD_TOLERANCE_BYTES))
        throw new Error(
          `Linux siege collision tolerance at 0x${toleranceAddress.toString(16)} is unexpected.`,
        );

      const hookAddress = linuxAddress(region, COLLISION_THRESHOLD_HOOK_VA);
      const hook = await this.memory.read(
        pid,
        hookAddress,
        COLLISION_THRESHOLD_HOOK_LENGTH,
      );
      let toleranceInstalled = false;

      if (sameBytes(hook, COLLISION_THRESHOLD_HOOK_ORIGINAL)) {
        const executableSize = region.end - region.start;
        const executable = await this.memory.read(
          pid,
          region.start,
          executableSize,
        );
        const caveOffset = findLinuxCodeCave(executable, COLLISION_CAVE_SIZE);
        const caveAddress = region.start + caveOffset;
        const cave = buildCollisionThresholdCave(
          caveAddress,
          toleranceAddress,
          linuxAddress(region, SIEGE_COLLISION_CALL_RETURN_VA),
          linuxAddress(region, COLLISION_THRESHOLD_CONTINUATION_VA),
        );
        await this.memory.write(pid, caveAddress, cave);
        await this.memory.write(
          pid,
          hookAddress,
          buildCollisionThresholdHook(hookAddress, caveAddress),
        );
        toleranceInstalled = true;
      } else if (hook[0] === 0xe9 && hook[5] === 0x90) {
        toleranceInstalled = true;
      } else {
        throw new Error(
          `Linux siege collision threshold hook at 0x${hookAddress.toString(16)} is unexpected.`,
        );
      }

      if (branchRestored)
        await this.memory.write(pid, branchAddress, VEHICLE_REMOVAL_BRANCH);
      for (const address of sampleOffsetsToPatch)
        await this.memory.write(pid, address, RELAXED_SAMPLE_OFFSET);

      this.logger.info("Linux siege vehicle collision patch applied", {
        pid,
        moduleBase: region.start - region.fileOffset,
        toleranceInstalled,
        sampleOffsetsRelaxed: sampleOffsetsToPatch.length,
      });
    } finally {
      if (stopped) await this.memory.signal(pid, "SIGCONT");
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
    const region = await this.waitForModuleRegion(pid);
    const base = region.start;
    try {
      await this.applySiegeVehiclePatch(pid, region);
    } catch (error) {
      // The siege adjustment is independent of the other Linux patches.
      this.logger.error("Linux siege vehicle collision patch failed", error);
    }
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
    return (await this.waitForModuleRegion(pid)).start;
  }

  private async waitForModuleRegion(
    pid: number,
  ): Promise<LinuxModuleExecutableRegion> {
    const deadline = Date.now() + this.postLoadTimeoutMs;
    let lastError: unknown;
    do {
      try {
        return findLinuxModuleExecutableRegion(await this.memory.readMaps(pid));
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
