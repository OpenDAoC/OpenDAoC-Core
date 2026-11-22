import { open, readFile } from "node:fs/promises";
import { findSignature, type BytePatch } from "./memory-patch.ts";
import { WORLD_ENTRY_DELAY_PATCH } from "../native/game-patches.ts";
import {
  buildMinimapZoneTitlePatchPlan,
  MINIMAP_ZONE_TITLE_CAVE_EXPECTED,
  MINIMAP_ZONE_TITLE_CAVE_VA,
  MINIMAP_ZONE_TITLE_HOOK_EXPECTED,
  MINIMAP_ZONE_TITLE_HOOK_VA,
  MINIMAP_ZONE_TITLE_REFRESH_CAVE_EXPECTED,
  MINIMAP_ZONE_TITLE_REFRESH_CAVE_VA,
  MINIMAP_ZONE_TITLE_REFRESH_HOOK_EXPECTED,
  MINIMAP_ZONE_TITLE_REFRESH_HOOK_VA,
} from "../native/minimap-zone-title-patch.ts";
import {
  buildNameplatePatchPlan,
  normalizeNameplateOptions,
} from "./nameplate.ts";
import {
  SPELL_EFFECTS_DISPLAY_MESSAGE_EXPECTED,
  SPELL_EFFECTS_DISPLAY_MESSAGE_PATCHED,
  SPELL_EFFECTS_DISPLAY_MESSAGE_VA,
} from "../native/spell-effects-display-patch.ts";
import type { Logger } from "./types.ts";
import { silentLogger } from "./types.ts";

const GAME_MODULE = "game1127.dll";
const DEFAULT_SCAN_SIZE = 2 * 1024 * 1024;
const IMAGE_BASE = 0x00400000;
const CAMERA_DISTANCE_VA = 0x004ac5e0;
// The INI loader uses this separate global upper bound when it imports a
// character's saved camera distance. Both limits must be raised together.
const CAMERA_DISTANCE_LIMIT_VA = 0x0096752c;
const CAMERA_DISTANCE_DEFAULT = Uint8Array.of(0x00, 0x00, 0xfa, 0x43);
// 600.0f (0x44160000, little-endian).
const CAMERA_DISTANCE_PATCHED = Uint8Array.of(0x00, 0x00, 0x16, 0x44);
const TRAINER_MOVE_CLOSE_BRANCH_OFFSET = 0x3850f;
const TRAINER_MOVE_CLOSE_BRANCH_EXPECTED = 0x74;
const TRAINER_MOVE_CLOSE_BRANCH_PATCHED = 0xeb;

const CLASSIC_ICONS_PATCHES = [
  {
    virtualAddress: 0x005dfb05,
    expected: Uint8Array.of(
      0xcc,
      0xcc,
      0xcc,
      0xcc,
      0xcc,
      0xcc,
      0xcc,
      0xcc,
      0xcc,
      0xcc,
      0xcc,
      0xcc,
    ),
    replacement: Uint8Array.of(
      0x57,
      0x6a,
      0x01,
      0x8d,
      0x45,
      0xf0,
      0x50,
      0xe9,
      0xe7,
      0xbb,
      0xf1,
      0xff,
    ),
    label: "Classic-icons runtime cave",
  },
  {
    virtualAddress: 0x004fb6f2,
    expected: Uint8Array.of(0x57, 0x57, 0x8d, 0x45, 0xf0, 0x50),
    replacement: Uint8Array.of(0xe9, 0x0e, 0x44, 0x0e, 0x00, 0x90),
    label: "Classic-icons runtime trampoline",
  },
  {
    virtualAddress: 0x005dfb20,
    expected: new Uint8Array(13).fill(0xcc),
    replacement: Uint8Array.of(
      0x33,
      0xc0,
      0x50,
      0x6a,
      0x01,
      0x89,
      0x45,
      0xe8,
      0xe9,
      0xd5,
      0xf9,
      0xf7,
      0xff,
    ),
    label: "Classic-icons options cave",
  },
  {
    virtualAddress: 0x0055f4fb,
    expected: Uint8Array.of(0x33, 0xc0, 0x50, 0x50, 0x89, 0x45, 0xe8),
    replacement: Uint8Array.of(0xe9, 0x20, 0x06, 0x08, 0x00, 0x90, 0x90),
    label: "Classic-icons options trampoline",
  },
] as const;

const NAMEPLATE_HOOK_VA = 0x00488ea1;
const NAMEPLATE_HOOK_ORIGINAL = Uint8Array.of(
  0xd9,
  0x45,
  0x28,
  0x51,
  0xd8,
  0x0d,
  0xac,
  0x78,
  0x96,
  0x00,
  0x51,
  0xd9,
  0x5c,
  0x24,
  0x04,
  0xd9,
  0x05,
  0x84,
  0x76,
  0x96,
  0x00,
  0xd9,
  0x1c,
  0x24,
  0x6a,
  0x00,
  0xe8,
  0xeb,
  0xb3,
  0xfe,
  0xff,
);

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

export function isLinuxProcessMemoryAccessError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const code = (error as { code?: unknown }).code;
  return code === "EACCES" || code === "EPERM";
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

interface LinuxRuntimeBytePatch {
  virtualAddress: number;
  expected: Uint8Array;
  replacement: Uint8Array;
  label: string;
}

function buildRuntimeBytePatch(
  region: LinuxModuleExecutableRegion,
  patch: LinuxRuntimeBytePatch,
): LinuxRuntimeBytePatch & { address: number } {
  return { ...patch, address: linuxAddress(region, patch.virtualAddress) };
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
  private memoryAccessWarningPid: number | undefined;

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
      monsterRange?: number;
      startupPatchApplied?: boolean;
      disableRuntimePatches?: boolean;
      runtimePatchesApplied?: boolean;
    },
  ): Promise<void> {
    validatePid(pid);
    if (!patches.startupPatchApplied) {
      let stopped = false;
      let memoryAccessDenied = false;
      try {
        await this.memory.signal(pid, "SIGSTOP");
        stopped = true;
        try {
          await this.applyDisableEncryption(pid);
        } catch (error) {
          // Legacy behavior treats this compatibility patch as best-effort.
          this.reportPatchFailure("DisableEncryption patch failed", pid, error);
          memoryAccessDenied = isLinuxProcessMemoryAccessError(error);
        }
      } finally {
        if (stopped) await this.memory.signal(pid, "SIGCONT");
      }
      if (memoryAccessDenied) return;
    }

    // The bundled Wine-side launcher can apply the complete runtime set while
    // DAoC is still suspended. That path avoids Linux /proc/<pid>/mem and is
    // required on systems where Yama blocks Electron from tracing Wine.
    if (patches.disableRuntimePatches || patches.runtimePatchesApplied) return;

    try {
      await this.applyPostLaunchPatches(
        pid,
        patches.charPatch ?? [],
        patches.buttonPatch ?? [],
        patches.monsterRange,
      );
    } catch (error) {
      // Match the launcher behavior: a patch mismatch must not terminate the game.
      this.reportPatchFailure("Post-launch DAoC patches failed", pid, error);
    }
  }

  private reportPatchFailure(label: string, pid: number, error: unknown): void {
    if (isLinuxProcessMemoryAccessError(error)) {
      if (this.memoryAccessWarningPid === pid) return;
      this.memoryAccessWarningPid = pid;
      this.logger.warn(
        "Linux runtime patches are blocked by process-memory permissions; set kernel.yama.ptrace_scope=0 or use an allowed Wine-side launcher",
        { pid, error },
      );
      return;
    }
    this.logger.error(label, error);
  }

  private async applyFixedRuntimePatches(
    pid: number,
    region: LinuxModuleExecutableRegion,
  ): Promise<void> {
    const imageBase = BigInt(region.start - region.fileOffset);
    const minimapPlan = buildMinimapZoneTitlePatchPlan(imageBase);
    const patches: Array<LinuxRuntimeBytePatch & { address: number }> = [
      buildRuntimeBytePatch(region, {
        virtualAddress: 0x00417e16,
        expected: Uint8Array.of(0xba, 0x10, 0x27, 0x00, 0x00),
        replacement: Uint8Array.of(0xba, 0x30, 0x75, 0x00, 0x00),
        label: "NPC update timeout",
      }),
      buildRuntimeBytePatch(region, WORLD_ENTRY_DELAY_PATCH),
      buildRuntimeBytePatch(region, {
        virtualAddress: CAMERA_DISTANCE_VA,
        expected: CAMERA_DISTANCE_DEFAULT,
        replacement: CAMERA_DISTANCE_PATCHED,
        label: "Normal camera distance",
      }),
      buildRuntimeBytePatch(region, {
        virtualAddress: CAMERA_DISTANCE_LIMIT_VA,
        expected: CAMERA_DISTANCE_DEFAULT,
        replacement: CAMERA_DISTANCE_PATCHED,
        label: "Persisted camera distance limit",
      }),
      buildRuntimeBytePatch(region, {
        virtualAddress: SPELL_EFFECTS_DISPLAY_MESSAGE_VA,
        expected: SPELL_EFFECTS_DISPLAY_MESSAGE_EXPECTED,
        replacement: SPELL_EFFECTS_DISPLAY_MESSAGE_PATCHED,
        label: "Spell-effects display message template",
      }),
      buildRuntimeBytePatch(region, {
        virtualAddress: Number(MINIMAP_ZONE_TITLE_CAVE_VA),
        expected: MINIMAP_ZONE_TITLE_CAVE_EXPECTED,
        replacement: minimapPlan.cave,
        label: "Minimap zone-title refresh cave",
      }),
      buildRuntimeBytePatch(region, {
        virtualAddress: Number(MINIMAP_ZONE_TITLE_HOOK_VA),
        expected: MINIMAP_ZONE_TITLE_HOOK_EXPECTED,
        replacement: minimapPlan.hook,
        label: "Minimap zone-title refresh hook",
      }),
      buildRuntimeBytePatch(region, {
        virtualAddress: Number(MINIMAP_ZONE_TITLE_REFRESH_CAVE_VA),
        expected: MINIMAP_ZONE_TITLE_REFRESH_CAVE_EXPECTED,
        replacement: minimapPlan.refreshCave,
        label: "Minimap zone-title area-refresh cave",
      }),
      buildRuntimeBytePatch(region, {
        virtualAddress: Number(MINIMAP_ZONE_TITLE_REFRESH_HOOK_VA),
        expected: MINIMAP_ZONE_TITLE_REFRESH_HOOK_EXPECTED,
        replacement: minimapPlan.refreshHook,
        label: "Minimap zone-title area-refresh hook",
      }),
      ...CLASSIC_ICONS_PATCHES.map((patch) =>
        buildRuntimeBytePatch(region, patch),
      ),
    ];

    let stopped = false;
    try {
      await this.memory.signal(pid, "SIGSTOP");
      stopped = true;

      const writes: Array<LinuxRuntimeBytePatch & { address: number }> = [];
      for (const patch of patches) {
        const current = await this.memory.read(
          pid,
          patch.address,
          patch.expected.length,
        );
        if (sameBytes(current, patch.replacement)) continue;
        if (!sameBytes(current, patch.expected))
          throw new Error(
            `${patch.label} at 0x${patch.address.toString(16)} is unexpected.`,
          );
        writes.push(patch);
      }
      for (const patch of writes)
        await this.memory.write(pid, patch.address, patch.replacement);

      this.logger.info("Linux fixed runtime patches applied", {
        pid,
        patchesWritten: writes.length,
      });
    } finally {
      if (stopped) await this.memory.signal(pid, "SIGCONT");
    }
  }

  private async applyNameplatePatch(
    pid: number,
    region: LinuxModuleExecutableRegion,
    monsterRange: number,
  ): Promise<void> {
    const options = normalizeNameplateOptions(monsterRange);
    const plan = buildNameplatePatchPlan(options.monsterRange);
    const hookAddress = linuxAddress(region, NAMEPLATE_HOOK_VA);
    const expectedPatchedHook = plan.writes.find(
      (write) => write.address === NAMEPLATE_HOOK_VA,
    )?.bytes;
    if (!expectedPatchedHook)
      throw new Error("Linux nameplate patch did not contain its hook write.");

    let stopped = false;
    try {
      await this.memory.signal(pid, "SIGSTOP");
      stopped = true;
      const current = await this.memory.read(
        pid,
        hookAddress,
        NAMEPLATE_HOOK_ORIGINAL.length,
      );
      if (
        !sameBytes(current, NAMEPLATE_HOOK_ORIGINAL) &&
        !sameBytes(current, expectedPatchedHook)
      )
        throw new Error(
          `Linux nameplate hook at 0x${hookAddress.toString(16)} is unexpected.`,
        );

      for (const write of plan.writes)
        await this.memory.write(
          pid,
          linuxAddress(region, write.address),
          write.bytes,
        );
      this.logger.info("Linux nameplate distance patch applied", {
        pid,
        monsterRange: options.monsterRange,
      });
    } finally {
      if (stopped) await this.memory.signal(pid, "SIGCONT");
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

      if (!branchRestored)
        await this.memory.write(pid, branchAddress, LEGACY_BYPASS_BRANCH);
      this.logger.info("Linux passenger collision-dismount patch applied", {
        pid,
        moduleBase: region.start - region.fileOffset,
        patched: !branchRestored,
      });
      return;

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
    monsterRange?: number,
  ): Promise<void> {
    const region = await this.waitForModuleRegion(pid);
    try {
      await this.applyFixedRuntimePatches(pid, region);
    } catch (error) {
      // A mismatch in one fixed patch must not prevent the independent
      // character-select or vehicle patches from being attempted.
      this.reportPatchFailure("Linux fixed runtime patches failed", pid, error);
      if (isLinuxProcessMemoryAccessError(error)) return;
    }
    try {
      await this.applySiegeVehiclePatch(pid, region);
    } catch (error) {
      // The siege adjustment is independent of the other Linux patches.
      this.reportPatchFailure(
        "Linux siege vehicle collision patch failed",
        pid,
        error,
      );
      if (isLinuxProcessMemoryAccessError(error)) return;
    }
    if (monsterRange !== undefined)
      try {
        await this.applyNameplatePatch(pid, region, monsterRange);
      } catch (error) {
        this.reportPatchFailure(
          "Linux nameplate distance patch failed",
          pid,
          error,
        );
        if (isLinuxProcessMemoryAccessError(error)) return;
      }
    const trainerAddress = linuxAddress(
      region,
      IMAGE_BASE + TRAINER_MOVE_CLOSE_BRANCH_OFFSET,
    );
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
      this.logger.info("Linux trainer movement patch applied", {
        pid,
        alreadyPatched: current[0] === TRAINER_MOVE_CLOSE_BRANCH_PATCHED,
      });
    } catch (error) {
      // The trainer tweak is independent of configured class-selection patches.
      this.reportPatchFailure(
        "Trainer window movement patch failed",
        pid,
        error,
      );
      if (isLinuxProcessMemoryAccessError(error)) return;
    }

    try {
      for (const value of charPatch) {
        await this.memory.write(
          pid,
          linuxAddress(region, IMAGE_BASE + parsePatchOffset("select", value)),
          Uint8Array.of(0xc7, 0x45, 0xec, 0x00, 0x00, 0x00, 0x00),
        );
      }
      for (const value of buttonPatch) {
        await this.memory.write(
          pid,
          linuxAddress(region, IMAGE_BASE + parsePatchOffset("button", value)),
          Uint8Array.of(0x6a, 0x5a),
        );
      }
      if (charPatch.length || buttonPatch.length)
        this.logger.info("Linux character-select patches applied", {
          pid,
          charPatches: charPatch.length,
          buttonPatches: buttonPatch.length,
        });
    } catch (error) {
      this.reportPatchFailure("Post-launch DAoC patches failed", pid, error);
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
