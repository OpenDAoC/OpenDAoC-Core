import {
  buildNameplatePatchPlan,
  normalizeNameplateOptions,
} from "../services/nameplate.ts";
import {
  ProcessAccess,
  combineAccess,
  requireDaocAddress,
  requirePid,
  type NativeHandle,
  type Win32Api,
} from "./win32-types.ts";

const MODULE_NAME = "game1127.dll";
const IMAGE_BASE = 0x00400000n;
const HOOK_VA = 0x00488ea1n;
const TABLE_BASE_REF_VA = 0x00489891n;
const TABLE_COUNT_REF_VA = 0x004898a5n;
const NAMEPLATE_ENTRY_STRIDE = 0x0334n;
const NAMEPLATE_FLAGS_OFFSET = 0x0028n;
const NAMEPLATE_MONSTER_FLAG = 0x0004;
const NAMEPLATE_CACHE_CHILD_OFFSET = 0x0118n;
const RANGE_ARRAY_PTR_OFFSET = 0x0028n;
const RANGE_SLOT0_MONSTER_OFFSET = 0x0004n;
const STOLEN_BYTES = Buffer.from([
  0xd9, 0x45, 0x28, 0x51, 0xd8, 0x0d, 0xac, 0x78, 0x96, 0x00, 0x51, 0xd9, 0x5c,
  0x24, 0x04, 0xd9, 0x05, 0x84, 0x76, 0x96, 0x00, 0xd9, 0x1c, 0x24, 0x6a, 0x00,
  0xe8, 0xeb, 0xb3, 0xfe, 0xff,
]);

export interface NameplatePatchResult {
  processId: number;
  moduleBase: bigint;
  hookAddress: bigint;
  caveAddress: bigint;
  status: "installed hook" | "refreshed existing hook";
  playerRange: number;
  monsterRange: number;
  refreshedMonsterEntries: number;
}

function readUInt32(
  api: Win32Api,
  handle: NativeHandle,
  address: bigint,
): number {
  return api.readProcessMemory(handle, address, 4).readUInt32LE(0);
}

/**
 * Existing nameplates cache their range in the live client. Rewriting the
 * hook/cave changes the value used for newly-created nameplates, but it does
 * not update entries that are already in the game's nameplate table. Refresh
 * those cached monster values too, otherwise the player has to relog before a
 * new slider value becomes visible.
 *
 * This is deliberately best-effort. The code-cave patch remains useful while
 * the table is being created (for example immediately after entering the
 * game), and individual stale/empty table entries should not make the whole
 * live setting change fail.
 */
function refreshExistingMonsterNameplates(
  api: Win32Api,
  handle: NativeHandle,
  moduleBase: bigint,
  monsterRange: number,
): number {
  const rebase = (virtualAddress: bigint) =>
    moduleBase + virtualAddress - IMAGE_BASE;
  let tableBase: number;
  let tableCount: number;
  try {
    tableBase = readUInt32(api, handle, rebase(TABLE_BASE_REF_VA));
    tableCount = readUInt32(api, handle, rebase(TABLE_COUNT_REF_VA));
  } catch {
    return 0;
  }

  if (tableBase === 0 || tableCount <= 1) return 0;

  const rangeBytes = Buffer.allocUnsafe(4);
  rangeBytes.writeFloatLE(monsterRange, 0);
  let refreshed = 0;
  for (let index = 1; index < tableCount; index++) {
    const entry = BigInt(tableBase) + BigInt(index) * NAMEPLATE_ENTRY_STRIDE;
    try {
      const flags = readUInt32(api, handle, entry + NAMEPLATE_FLAGS_OFFSET);
      if ((flags & NAMEPLATE_MONSTER_FLAG) === 0) continue;

      const rootObject = readUInt32(api, handle, entry);
      if (rootObject === 0) continue;
      const cacheChild = readUInt32(
        api,
        handle,
        BigInt(rootObject) + NAMEPLATE_CACHE_CHILD_OFFSET,
      );
      if (cacheChild === 0) continue;
      const rangeArray = readUInt32(
        api,
        handle,
        BigInt(cacheChild) + RANGE_ARRAY_PTR_OFFSET,
      );
      if (rangeArray === 0) continue;

      const rangeAddress = BigInt(rangeArray) + RANGE_SLOT0_MONSTER_OFFSET;
      // Confirm that the target is readable before changing it. This mirrors
      // the old native implementation and skips entries that disappeared
      // while the game was updating its table.
      api.readProcessMemory(handle, rangeAddress, 4);
      api.withWritableMemory(handle, rangeAddress, 4, () =>
        api.writeProcessMemory(handle, rangeAddress, rangeBytes),
      );
      refreshed += 1;
    } catch {
      // A table entry may be destroyed between two reads. Continue with the
      // remaining entries instead of turning a successful live patch into an
      // error.
    }
  }
  return refreshed;
}

export function applyNameplatePatch(
  api: Win32Api,
  processId: number,
  monsterRange?: number,
  knownModuleBase?: bigint,
): NameplatePatchResult {
  requirePid(processId);
  const options = normalizeNameplateOptions(monsterRange);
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

  // The patch VAs are for the fixed 1.127 image. Rebase them so ASLR is handled
  // correctly instead of accidentally writing into Electron's address space.
  const plan = buildNameplatePatchPlan(options.monsterRange);
  const rebase = (virtualAddress: number) =>
    moduleBase + BigInt(virtualAddress) - IMAGE_BASE;
  const writes = plan.writes.map((write) => ({
    address: rebase(write.address),
    bytes: write.bytes,
  }));
  for (const write of writes) requireDaocAddress(write.address);

  const access = combineAccess(
    ProcessAccess.queryInformation,
    ProcessAccess.virtualMemoryRead,
    ProcessAccess.virtualMemoryWrite,
    ProcessAccess.virtualMemoryOperation,
  );
  const handle = api.openProcess(processId, access);
  try {
    const hookAddress = rebase(plan.hookAddress);
    const current = api.readProcessMemory(
      handle,
      hookAddress,
      STOLEN_BYTES.length,
    );
    const expectedHook = Buffer.from(
      writes.find(({ address }) => address === hookAddress)!.bytes,
    );
    const status = current.equals(STOLEN_BYTES)
      ? "installed hook"
      : current.equals(expectedHook)
        ? "refreshed existing hook"
        : undefined;
    if (!status)
      throw new Error(
        `Unexpected nameplate hook bytes at 0x${hookAddress.toString(16)}: ${current.toString("hex").match(/../g)?.join(" ")}.`,
      );

    // Cave first, hook last: the game can never jump to a partially written cave.
    for (const { address, bytes } of writes)
      api.withWritableMemory(handle, address, bytes.length, () =>
        api.writeProcessMemory(handle, address, bytes),
      );
    const refreshedMonsterEntries = refreshExistingMonsterNameplates(
      api,
      handle,
      moduleBase,
      options.monsterRange,
    );
    return {
      processId,
      moduleBase,
      hookAddress,
      caveAddress: rebase(plan.caveAddress),
      status,
      playerRange: options.playerRange,
      monsterRange: options.monsterRange,
      refreshedMonsterEntries,
    };
  } finally {
    api.closeHandle(handle);
  }
}
