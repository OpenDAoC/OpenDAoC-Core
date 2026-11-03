import {
  ProcessAccess,
  combineAccess,
  requireDaocAddress,
  requirePid,
  type Win32Api,
} from "./win32-types.ts";

const IMAGE_BASE = 0x00400000n;
const OLD_TABLE_BASE = 0x02090d30;
const OLD_TABLE_COUNT = 0x015e;
const TABLE_STRIDE = 0x0334;
const OLD_TABLE_END = OLD_TABLE_BASE + OLD_TABLE_COUNT * TABLE_STRIDE;
const NEW_TABLE_COUNT = 0x0400;
export const NAMEPLATE_TABLE_BYTES = NEW_TABLE_COUNT * TABLE_STRIDE;

export interface DwordPatch {
  address: bigint;
  expected: number;
  replacement: number;
  label: string;
}

export function buildNameplateTablePatchPlan(
  newTableBase: number,
): DwordPatch[] {
  if (
    !Number.isInteger(newTableBase) ||
    newTableBase <= 0 ||
    newTableBase > 0xffffffff
  )
    throw new Error(
      "Nameplate table allocation must fit in the 32-bit game address space.",
    );
  const newEnd = newTableBase + NEW_TABLE_COUNT * TABLE_STRIDE;
  if (newEnd > 0xffffffff)
    throw new Error("Expanded nameplate table exceeds 32-bit range.");
  const patches: DwordPatch[] = [];
  const add = (
    addresses: number[],
    expected: number,
    replacement: number,
    label: string,
  ) =>
    patches.push(
      ...addresses.map((address) => ({
        address: BigInt(address),
        expected,
        replacement,
        label,
      })),
    );
  add(
    [
      0x00489891, 0x004898b2, 0x00489967, 0x004899a9, 0x004899cf, 0x004899f1,
      0x00489a12, 0x00489a3a, 0x00489ab0, 0x00797499, 0x0079a980,
    ],
    OLD_TABLE_BASE,
    newTableBase,
    "nameplate table base",
  );
  add(
    [0x004897f8, 0x004898c5],
    OLD_TABLE_BASE + TABLE_STRIDE,
    newTableBase + TABLE_STRIDE,
    "slot-one base",
  );
  add(
    [0x004897d7],
    OLD_TABLE_BASE + TABLE_STRIDE + 0x10,
    newTableBase + TABLE_STRIDE + 0x10,
    "slot-one plus 0x10",
  );
  add(
    [0x00489920],
    OLD_TABLE_BASE + 2 * TABLE_STRIDE - 4,
    newTableBase + 2 * TABLE_STRIDE - 4,
    "slot-two cursor",
  );
  add([0x00489816, 0x004898d6], OLD_TABLE_END, newEnd, "table end");
  add([0x004897ee], OLD_TABLE_END + 0x10, newEnd + 0x10, "table end plus 0x10");
  add(
    [0x00489949],
    OLD_TABLE_END + 0x330,
    newEnd + 0x330,
    "table end plus 0x330",
  );
  add(
    [0x00489839, 0x0048984d, 0x00489861, 0x00489875, 0x00489a7c, 0x00489a96],
    OLD_TABLE_BASE + 0x28,
    newTableBase + 0x28,
    "table base plus 0x28",
  );
  add(
    [
      0x004898a5, 0x00489957, 0x0048999b, 0x004899b9, 0x004899df, 0x00489a04,
      0x00489a27, 0x00489a6b, 0x00489a88, 0x0079748f, 0x0079a976,
    ],
    OLD_TABLE_COUNT,
    NEW_TABLE_COUNT,
    "table count",
  );
  return patches;
}

export interface NameplateTablePatchResult {
  processId: number;
  moduleBase: bigint;
  tableBase: number;
  tableCount: number;
  usableSlots: number;
  patchesWritten: number;
  status: "installed";
}

export function applyNameplateTablePatch(
  api: Win32Api,
  processId: number,
  knownModuleBase?: bigint,
): NameplateTablePatchResult {
  requirePid(processId);
  const moduleBase =
    knownModuleBase ??
    api
      .enumerateModules(processId)
      .find(({ name }) => name.toLowerCase() === "game1127.dll")?.baseAddress;
  if (moduleBase === undefined)
    throw new Error(`game1127.dll module base not found for PID ${processId}.`);
  requireDaocAddress(moduleBase);
  const handle = api.openProcess(
    processId,
    combineAccess(
      ProcessAccess.queryInformation,
      ProcessAccess.virtualMemoryRead,
      ProcessAccess.virtualMemoryWrite,
      ProcessAccess.virtualMemoryOperation,
    ),
  );
  try {
    const allocation = api.allocateProcessMemory(handle, NAMEPLATE_TABLE_BYTES);
    requireDaocAddress(allocation + BigInt(NAMEPLATE_TABLE_BYTES - 1));
    const plan = buildNameplateTablePatchPlan(Number(allocation)).map(
      (patch) => ({
        ...patch,
        address: moduleBase + patch.address - IMAGE_BASE,
      }),
    );
    // Validate the complete target build before the first mutation. This avoids
    // leaving a partially redirected global table on an unknown client build.
    for (const patch of plan) {
      const current = api
        .readProcessMemory(handle, patch.address, 4)
        .readUInt32LE();
      if (current !== patch.expected)
        throw new Error(
          `Unexpected ${patch.label} at 0x${patch.address.toString(16)}: expected 0x${patch.expected.toString(16)}, found 0x${current.toString(16)}.`,
        );
    }
    for (const patch of plan) {
      const bytes = Buffer.alloc(4);
      bytes.writeUInt32LE(patch.replacement);
      api.withWritableMemory(handle, patch.address, 4, () =>
        api.writeProcessMemory(handle, patch.address, bytes),
      );
    }
    return {
      processId,
      moduleBase,
      tableBase: Number(allocation),
      tableCount: NEW_TABLE_COUNT,
      usableSlots: NEW_TABLE_COUNT - 1,
      patchesWritten: plan.length,
      status: "installed",
    };
  } finally {
    api.closeHandle(handle);
  }
}
