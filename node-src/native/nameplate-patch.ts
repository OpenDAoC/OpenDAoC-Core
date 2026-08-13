import {
  buildNameplatePatchPlan,
  normalizeNameplateOptions,
} from "../services/nameplate.ts";
import {
  ProcessAccess,
  combineAccess,
  requireDaocAddress,
  requirePid,
  type Win32Api,
} from "./win32-types.ts";

const MODULE_NAME = "game1127.dll";
const IMAGE_BASE = 0x00400000n;
const HOOK_VA = 0x00488ea1n;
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
    return {
      processId,
      moduleBase,
      hookAddress,
      caveAddress: rebase(plan.caveAddress),
      status,
      playerRange: options.playerRange,
      monsterRange: options.monsterRange,
    };
  } finally {
    api.closeHandle(handle);
  }
}
