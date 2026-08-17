import {
  ProcessAccess,
  combineAccess,
  requireDaocAddress,
  requirePid,
  type Win32Api,
} from "./win32-types.ts";

const MODULE_NAME = "game1127.dll";
const IMAGE_BASE = 0x00400000n;

// The vehicle-removal check itself. Keep the conditional branch: it still
// protects against a genuinely blocked path.
const VEHICLE_REMOVAL_BRANCH_VA = 0x0042f6aen;
const VEHICLE_REMOVAL_BRANCH = Buffer.from([0x75, 0x5c]);
const LEGACY_BYPASS_BRANCH = Buffer.from([0xeb, 0x5c]);

// The existing sample adjustment is deliberately kept. Removing these two
// additions is the original, conservative door/tunnel relaxation.
const SAMPLE_OFFSET_VAS = [0x0042f66fn, 0x0042f68dn] as const;
const SAMPLE_OFFSET_INSTRUCTION = Buffer.from([
  0xd8, 0x05, 0x24, 0x76, 0x96, 0x00,
]);
const RELAXED_SAMPLE_OFFSET = Buffer.alloc(6, 0x90);

// 00465B71 is inside the generic collision-result routine. Its caller at
// 00465F84 is the siege-only IsPositionNearAndPathClear path. We redirect
// just this small setup block to a cave that uses -256 instead of 0 as the
// collision threshold for that caller. Other callers still use zero.
const COLLISION_THRESHOLD_HOOK_VA = 0x00465b71n;
const COLLISION_THRESHOLD_HOOK_LENGTH = 6;
const COLLISION_THRESHOLD_HOOK_ORIGINAL = Buffer.from([
  0xd9, 0xee, 0x50, 0xd9, 0x5d, 0xfc,
]);
const COLLISION_THRESHOLD_TOLERANCE_VA = 0x00967624n;
const COLLISION_THRESHOLD_TOLERANCE_BYTES = Buffer.from([
  0x00, 0x00, 0x80, 0x43,
]); // 256.0f
const SIEGE_COLLISION_CALL_RETURN_VA = 0x00465f84n;
const COLLISION_THRESHOLD_CONTINUATION_VA = 0x00465b77n;
const CAVE_SIZE = 64;

export interface SiegeVehiclePatchResult {
  processId: number;
  moduleBase: bigint;
  caveAddress: bigint | null;
  branchRestored: boolean;
  sampleOffsetsRelaxed: number;
  collisionToleranceInstalled: boolean;
}

function rebase(moduleBase: bigint, virtualAddress: bigint): bigint {
  return moduleBase + virtualAddress - IMAGE_BASE;
}

function rel32(from: bigint, target: bigint, instructionLength = 5): number {
  const value = target - (from + BigInt(instructionLength));
  if (value < -0x80000000n || value > 0x7fffffffn)
    throw new Error("Siege collision trampoline is out of rel32 range.");
  return Number(value);
}

function writeRel32(
  bytes: Buffer,
  offset: number,
  from: bigint,
  target: bigint,
): void {
  bytes.writeInt32LE(rel32(from, target), offset);
}

function buildCollisionThresholdCave(
  caveAddress: bigint,
  toleranceAddress: bigint,
  siegeCallReturnAddress: bigint,
  continuationAddress: bigint,
): Buffer {
  const bytes = Buffer.alloc(CAVE_SIZE, 0xcc);
  let offset = 0;

  // Only the siege call gets the relaxed threshold. The return address is
  // stable because this is the supported 1.127 game build.
  bytes.set([0x81, 0x7d, 0x04], offset);
  offset += 3;
  bytes.writeUInt32LE(Number(siegeCallReturnAddress), offset);
  offset += 4;

  const jumpToNormalOffset = offset;
  bytes.set([0x0f, 0x85, 0, 0, 0, 0], offset);
  offset += 6;

  // Siege path: local threshold = -256.0f.
  bytes.set([0xd9, 0x05], offset);
  offset += 2;
  bytes.writeUInt32LE(Number(toleranceAddress), offset);
  offset += 4;
  bytes.set([0xd9, 0xe0, 0xd9, 0x5d, 0xfc, 0x50], offset);
  offset += 6;

  const relaxedJumpOffset = offset;
  bytes.set([0xe9, 0, 0, 0, 0], offset);
  offset += 5;

  const normalOffset = offset;
  // All non-siege callers retain the original threshold of 0.0f.
  bytes.set([0xd9, 0xee, 0xd9, 0x5d, 0xfc, 0x50], offset);
  offset += 6;

  const normalJumpOffset = offset;
  bytes.set([0xe9, 0, 0, 0, 0], offset);
  offset += 5;

  bytes.writeInt32LE(
    normalOffset - (jumpToNormalOffset + 6),
    jumpToNormalOffset + 2,
  );
  writeRel32(
    bytes,
    relaxedJumpOffset + 1,
    caveAddress + BigInt(relaxedJumpOffset),
    continuationAddress,
  );
  writeRel32(
    bytes,
    normalJumpOffset + 1,
    caveAddress + BigInt(normalJumpOffset),
    continuationAddress,
  );

  return bytes.subarray(0, offset);
}

function buildHook(hookAddress: bigint, caveAddress: bigint): Buffer {
  const hook = Buffer.from([0xe9, 0, 0, 0, 0, 0x90]);
  writeRel32(hook, 1, hookAddress, caveAddress);
  return hook;
}

function patchBytes(
  api: Win32Api,
  handle: unknown,
  address: bigint,
  expected: Buffer,
  replacement: Buffer,
  label: string,
): boolean {
  const current = api.readProcessMemory(handle, address, expected.length);
  if (current.equals(replacement)) return false;
  if (!current.equals(expected))
    throw new Error(
      `${label} at 0x${address.toString(16)} does not match the supported 1.127 client.`,
    );
  api.withWritableMemory(handle, address, replacement.length, () =>
    api.writeProcessMemory(handle, address, replacement),
  );
  return true;
}

/**
 * Makes only the siege-vehicle wall check tolerant of a small collision
 * margin. The normal collision path and vehicle-removal branch remain intact.
 */
export function applySiegeVehiclePatch(
  api: Win32Api,
  processId: number,
  knownModuleBase?: bigint,
): SiegeVehiclePatchResult {
  requirePid(processId);
  const moduleBase =
    knownModuleBase ??
    api
      .enumerateModules(processId)
      .find(({ name }) => name.toLowerCase() === MODULE_NAME)?.baseAddress;
  if (moduleBase === undefined)
    throw new Error(
      `${MODULE_NAME} module base not found for PID ${processId}.`,
    );
  requireDaocAddress(moduleBase);

  const access = combineAccess(
    ProcessAccess.queryInformation,
    ProcessAccess.virtualMemoryRead,
    ProcessAccess.virtualMemoryWrite,
    ProcessAccess.virtualMemoryOperation,
  );
  const handle = api.openProcess(processId, access);
  try {
    const branchAddress = rebase(moduleBase, VEHICLE_REMOVAL_BRANCH_VA);
    const branch = api.readProcessMemory(handle, branchAddress, 2);
    const branchRestored = branch.equals(LEGACY_BYPASS_BRANCH);
    if (!branchRestored && !branch.equals(VEHICLE_REMOVAL_BRANCH))
      throw new Error(
        `Vehicle-removal branch at 0x${branchAddress.toString(16)} is unexpected.`,
      );

    const sampleAddresses = SAMPLE_OFFSET_VAS.map((value) =>
      rebase(moduleBase, value),
    );
    const sampleOffsetsToPatch = sampleAddresses.filter((address) => {
      const current = api.readProcessMemory(handle, address, 6);
      if (current.equals(RELAXED_SAMPLE_OFFSET)) return false;
      if (!current.equals(SAMPLE_OFFSET_INSTRUCTION))
        throw new Error(
          `Vehicle sample instruction at 0x${address.toString(16)} is unexpected.`,
        );
      return true;
    });

    const toleranceAddress = rebase(
      moduleBase,
      COLLISION_THRESHOLD_TOLERANCE_VA,
    );
    const tolerance = api.readProcessMemory(handle, toleranceAddress, 4);
    if (!tolerance.equals(COLLISION_THRESHOLD_TOLERANCE_BYTES))
      throw new Error(
        `Siege collision tolerance at 0x${toleranceAddress.toString(16)} is unexpected.`,
      );

    const hookAddress = rebase(moduleBase, COLLISION_THRESHOLD_HOOK_VA);
    const hook = api.readProcessMemory(
      handle,
      hookAddress,
      COLLISION_THRESHOLD_HOOK_LENGTH,
    );
    let caveAddress: bigint | null = null;
    let toleranceInstalled = false;

    if (hook.equals(COLLISION_THRESHOLD_HOOK_ORIGINAL)) {
      caveAddress = api.allocateExecutableProcessMemory(handle, CAVE_SIZE);
      requireDaocAddress(caveAddress);
      const cave = buildCollisionThresholdCave(
        caveAddress,
        toleranceAddress,
        rebase(moduleBase, SIEGE_COLLISION_CALL_RETURN_VA),
        rebase(moduleBase, COLLISION_THRESHOLD_CONTINUATION_VA),
      );
      api.withWritableMemory(handle, caveAddress, cave.length, () =>
        api.writeProcessMemory(handle, caveAddress!, cave),
      );
      const replacementHook = buildHook(hookAddress, caveAddress);
      api.withWritableMemory(handle, hookAddress, replacementHook.length, () =>
        api.writeProcessMemory(handle, hookAddress, replacementHook),
      );
      toleranceInstalled = true;
    } else if (hook[0] === 0xe9 && hook[5] === 0x90) {
      // The startup path normally applies this once. Treat an existing jump
      // as already installed so retries do not allocate another cave.
      toleranceInstalled = true;
    } else {
      throw new Error(
        `Siege collision threshold hook at 0x${hookAddress.toString(16)} is unexpected.`,
      );
    }

    if (branchRestored)
      patchBytes(
        api,
        handle,
        branchAddress,
        LEGACY_BYPASS_BRANCH,
        VEHICLE_REMOVAL_BRANCH,
        "Vehicle-removal branch",
      );
    for (const address of sampleOffsetsToPatch)
      patchBytes(
        api,
        handle,
        address,
        SAMPLE_OFFSET_INSTRUCTION,
        RELAXED_SAMPLE_OFFSET,
        "Vehicle sample instruction",
      );

    return {
      processId,
      moduleBase,
      caveAddress,
      branchRestored,
      sampleOffsetsRelaxed: sampleOffsetsToPatch.length,
      collisionToleranceInstalled: toleranceInstalled,
    };
  } finally {
    api.closeHandle(handle);
  }
}
