import {
  ProcessAccess,
  combineAccess,
  requireDaocAddress,
  requirePid,
  type Win32Api,
} from "./win32-types.ts";

const MODULE_NAME = "game1127.dll";
const IMAGE_BASE = 0x00400000n;
const PASSENGER_COLLISION_DISMOUNT_VA = 0x0042f6aen;
const EXPECTED_BRANCH = Buffer.from([0x75, 0x5c]);
const BYPASS_BRANCH = Buffer.from([0xeb, 0x5c]);

export interface SiegeVehiclePatchResult {
  processId: number;
  moduleBase: bigint;
  patched: boolean;
}

/** Bypasses only the 1.127 client's collision-triggered forced vehicle removal. */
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

  const address = moduleBase + PASSENGER_COLLISION_DISMOUNT_VA - IMAGE_BASE;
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
    const current = api.readProcessMemory(
      handle,
      address,
      EXPECTED_BRANCH.length,
    );
    if (current.equals(BYPASS_BRANCH))
      return { processId, moduleBase, patched: false };
    if (!current.equals(EXPECTED_BRANCH))
      throw new Error(
        `Passenger collision-dismount branch at 0x${address.toString(16)} does not match the supported 1.127 client.`,
      );
    api.withWritableMemory(handle, address, BYPASS_BRANCH.length, () =>
      api.writeProcessMemory(handle, address, BYPASS_BRANCH),
    );
    return { processId, moduleBase, patched: true };
  } finally {
    api.closeHandle(handle);
  }
}
