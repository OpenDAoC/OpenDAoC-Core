import { WindowsProcessMemory } from "./process-memory.ts";
import type { Win32Api } from "./win32-types.ts";

const IMAGE_BASE = 0x00400000n;
const MODULE_NAME = "game1127.dll";

// In the 1.127 client this is the conditional jump in the minimap position
// update routine. When the cached map state is not 3, it skips the code that
// resolves the current zone description and writes map_zone/map_info. The
// follow-location toggle sets the pending-refresh flag and bypasses this
// condition, which is why toggling it repairs the stale title.
export const MINIMAP_ZONE_TITLE_BRANCH_VA = 0x0053009an;
export const MINIMAP_ZONE_TITLE_BRANCH_EXPECTED = Buffer.from([
  0x0f, 0x85, 0x88, 0x01, 0x00, 0x00,
]);
export const MINIMAP_ZONE_TITLE_BRANCH_PATCHED = Buffer.alloc(6, 0x90);

export function applyMinimapZoneTitlePatch(
  api: Win32Api,
  processId: number,
  knownModuleBase?: bigint,
): { patched: boolean; address: bigint } {
  const memory = new WindowsProcessMemory(api);
  const moduleBase =
    knownModuleBase ?? memory.findModule(processId, MODULE_NAME);
  const address = moduleBase + MINIMAP_ZONE_TITLE_BRANCH_VA - IMAGE_BASE;
  const current = memory.read(
    processId,
    address,
    MINIMAP_ZONE_TITLE_BRANCH_EXPECTED.length,
  );

  if (current.equals(MINIMAP_ZONE_TITLE_BRANCH_PATCHED))
    return { patched: false, address };
  if (!current.equals(MINIMAP_ZONE_TITLE_BRANCH_EXPECTED))
    throw new Error(
      `Minimap zone-title branch at 0x${address.toString(16)} does not match the supported 1.127 client.`,
    );

  memory.write(processId, address, MINIMAP_ZONE_TITLE_BRANCH_PATCHED);
  return { patched: true, address };
}
