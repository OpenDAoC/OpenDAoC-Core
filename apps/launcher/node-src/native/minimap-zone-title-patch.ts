import { WindowsProcessMemory } from "./process-memory.ts";
import type { Win32Api } from "./win32-types.ts";

const IMAGE_BASE = 0x00400000n;
const MODULE_NAME = "game1127.dll";

export const MINIMAP_ZONE_TITLE_HOOK_VA = 0x005302c0n;
export const MINIMAP_ZONE_TITLE_CAVE_VA = 0x005e06f5n;
// Map-area refreshes can reset the map selection during login or a region
// transition. Hook its return as well, so the title is repaired after that
// reset without touching an already selected TMap.
export const MINIMAP_ZONE_TITLE_REFRESH_HOOK_VA = 0x0052f88an;
export const MINIMAP_ZONE_TITLE_REFRESH_CAVE_VA = 0x005e0730n;
export const MINIMAP_ZONE_TITLE_CAVE_SIZE = 16;
export const MINIMAP_ZONE_TITLE_REFRESH_SYNC_VA = 0x005306ebn;
export const MINIMAP_ZONE_TITLE_REFRESH_CAVE_SIZE = 12;

export const MINIMAP_ZONE_TITLE_HOOK_EXPECTED = Buffer.from([
  0x5f, // pop edi
  0x5e, // pop esi
  0x5b, // pop ebx
  0xc9, // leave
  0xc2, // ret 0x18 (remaining 0x18 0x00 stays in the image)
]);
export const MINIMAP_ZONE_TITLE_CAVE_EXPECTED = Buffer.alloc(
  MINIMAP_ZONE_TITLE_CAVE_SIZE,
  0xcc,
);
export const MINIMAP_ZONE_TITLE_REFRESH_HOOK_EXPECTED = Buffer.from([
  0x5e, // pop esi
  0x5b, // pop ebx
  0xc2, // ret 0x8
  0x08,
  0x00,
]);
export const MINIMAP_ZONE_TITLE_REFRESH_CAVE_EXPECTED = Buffer.alloc(
  MINIMAP_ZONE_TITLE_REFRESH_CAVE_SIZE,
  0xcc,
);

export interface MinimapZoneTitlePatchPlan {
  hookAddress: bigint;
  caveAddress: bigint;
  hook: Buffer;
  cave: Buffer;
  refreshHookAddress: bigint;
  refreshCaveAddress: bigint;
  refreshHook: Buffer;
  refreshCave: Buffer;
}

function relativeInt32(
  fromAfterInstruction: bigint,
  target: bigint,
  label: string,
): Buffer {
  const displacement = target - fromAfterInstruction;
  if (displacement < -0x80000000n || displacement > 0x7fffffffn)
    throw new Error(
      `${label} target is outside the x86 rel32 range: from=0x${fromAfterInstruction.toString(16)} target=0x${target.toString(16)}.`,
    );
  const bytes = Buffer.alloc(4);
  bytes.writeInt32LE(Number(displacement));
  return bytes;
}

function rebase(virtualAddress: bigint, moduleBase: bigint): bigint {
  return moduleBase + virtualAddress - IMAGE_BASE;
}

export function buildMinimapZoneTitlePatchPlan(
  moduleBase: bigint,
): MinimapZoneTitlePatchPlan {
  const hookAddress = rebase(MINIMAP_ZONE_TITLE_HOOK_VA, moduleBase);
  const caveAddress = rebase(MINIMAP_ZONE_TITLE_CAVE_VA, moduleBase);
  const refreshHookAddress = rebase(
    MINIMAP_ZONE_TITLE_REFRESH_HOOK_VA,
    moduleBase,
  );
  const refreshCaveAddress = rebase(
    MINIMAP_ZONE_TITLE_REFRESH_CAVE_VA,
    moduleBase,
  );
  const hook = Buffer.from([0xe9, 0, 0, 0, 0]);
  relativeInt32(
    hookAddress + 5n,
    caveAddress,
    "Minimap zone-title hook",
  ).copy(hook, 1);

  const cave = Buffer.alloc(MINIMAP_ZONE_TITLE_CAVE_SIZE, 0xcc);
  let offset = 0;

  // 0x5306eb synchronizes the existing map controls from the client's current
  // TMap selection. It does not resolve or select the player's zone, so this
  // remains safe when Follow Location is disabled.
  // ESI is the controller register expected by 0x5306eb.
  Buffer.from([0x8b, 0xf7]).copy(cave, offset);
  offset += 2;
  cave[offset++] = 0xe8;
  relativeInt32(
    caveAddress + BigInt(offset + 4),
    rebase(MINIMAP_ZONE_TITLE_REFRESH_SYNC_VA, moduleBase),
    "Minimap zone-title control synchronizer",
  ).copy(cave, offset);
  offset += 4;

  // Replay the original epilogue. The hook replaces these bytes in the
  // original function, so the cave must return through the original cleanup.
  Buffer.from([0x5f, 0x5e, 0x5b, 0xc9, 0xc2, 0x18, 0x00]).copy(cave, offset);

  const refreshHook = Buffer.from([0xe9, 0, 0, 0, 0]);
  relativeInt32(
    refreshHookAddress + 5n,
    refreshCaveAddress,
    "Minimap zone-title refresh hook",
  ).copy(refreshHook, 1);

  const refreshCave = Buffer.alloc(
    MINIMAP_ZONE_TITLE_REFRESH_CAVE_SIZE,
    0xcc,
  );
  offset = 0;
  // Refresh-map returns happen after login, region changes, character-screen
  // re-entry, and manual map changes. Re-synchronize unconditionally here so
  // a client-side control reset cannot leave a stale title behind.
  refreshCave[offset++] = 0xe8;
  relativeInt32(
    refreshCaveAddress + BigInt(offset + 4),
    rebase(MINIMAP_ZONE_TITLE_REFRESH_SYNC_VA, moduleBase),
    "Minimap zone-title control synchronizer",
  ).copy(refreshCave, offset);
  offset += 4;
  // Replay the original refresh-function epilogue.
  Buffer.from([0x5e, 0x5b, 0xc2, 0x08, 0x00]).copy(refreshCave, offset);

  return {
    hookAddress,
    caveAddress,
    hook,
    cave,
    refreshHookAddress,
    refreshCaveAddress,
    refreshHook,
    refreshCave,
  };
}

function bytesToHex(bytes: Uint8Array): string {
  return (
    Buffer.from(bytes).toString("hex").match(/../g)?.join(" ").toUpperCase() ??
    ""
  );
}

export function applyMinimapZoneTitlePatch(
  api: Win32Api,
  processId: number,
  knownModuleBase?: bigint,
): { patched: boolean; hookAddress: bigint; caveAddress: bigint } {
  const memory = new WindowsProcessMemory(api);
  const moduleBase =
    knownModuleBase ?? memory.findModule(processId, MODULE_NAME);
  const plan = buildMinimapZoneTitlePatchPlan(moduleBase);
  const currentHook = memory.read(
    processId,
    plan.hookAddress,
    MINIMAP_ZONE_TITLE_HOOK_EXPECTED.length,
  );
  const currentCave = memory.read(
    processId,
    plan.caveAddress,
    MINIMAP_ZONE_TITLE_CAVE_SIZE,
  );
  const currentRefreshHook = memory.read(
    processId,
    plan.refreshHookAddress,
    MINIMAP_ZONE_TITLE_REFRESH_HOOK_EXPECTED.length,
  );
  const currentRefreshCave = memory.read(
    processId,
    plan.refreshCaveAddress,
    MINIMAP_ZONE_TITLE_REFRESH_CAVE_SIZE,
  );
  const hookAlreadyApplied = currentHook.equals(plan.hook);
  const caveAlreadyApplied = currentCave.equals(plan.cave);
  const refreshHookAlreadyApplied = currentRefreshHook.equals(
    plan.refreshHook,
  );
  const refreshCaveAlreadyApplied = currentRefreshCave.equals(
    plan.refreshCave,
  );

  if (
    !hookAlreadyApplied &&
    !currentHook.equals(MINIMAP_ZONE_TITLE_HOOK_EXPECTED)
  )
    throw new Error(
      `Minimap zone-title hook at 0x${plan.hookAddress.toString(16)} does not match the supported 1.127 client. expected=[${bytesToHex(MINIMAP_ZONE_TITLE_HOOK_EXPECTED)}] current=[${bytesToHex(currentHook)}].`,
    );
  if (
    !caveAlreadyApplied &&
    !currentCave.equals(MINIMAP_ZONE_TITLE_CAVE_EXPECTED)
  )
    throw new Error(
      `Minimap zone-title code cave at 0x${plan.caveAddress.toString(16)} is not unused. expected=${MINIMAP_ZONE_TITLE_CAVE_SIZE} bytes of CC, current=[${bytesToHex(currentCave)}].`,
    );
  if (
    !refreshHookAlreadyApplied &&
    !currentRefreshHook.equals(MINIMAP_ZONE_TITLE_REFRESH_HOOK_EXPECTED)
  )
    throw new Error(
      `Minimap zone-title refresh hook at 0x${plan.refreshHookAddress.toString(16)} does not match the supported 1.127 client. expected=[${bytesToHex(MINIMAP_ZONE_TITLE_REFRESH_HOOK_EXPECTED)}] current=[${bytesToHex(currentRefreshHook)}].`,
    );
  if (
    !refreshCaveAlreadyApplied &&
    !currentRefreshCave.equals(MINIMAP_ZONE_TITLE_REFRESH_CAVE_EXPECTED)
  )
    throw new Error(
      `Minimap zone-title refresh cave at 0x${plan.refreshCaveAddress.toString(16)} is not unused. expected=${MINIMAP_ZONE_TITLE_REFRESH_CAVE_SIZE} bytes of CC, current=[${bytesToHex(currentRefreshCave)}].`,
    );
  if (
    hookAlreadyApplied &&
    caveAlreadyApplied &&
    refreshHookAlreadyApplied &&
    refreshCaveAlreadyApplied
  )
  {
    console.info("[MinimapZoneTitlePatch] already installed", {
      processId,
      hookAddress: `0x${plan.hookAddress.toString(16)}`,
      caveAddress: `0x${plan.caveAddress.toString(16)}`,
      refreshHookAddress: `0x${plan.refreshHookAddress.toString(16)}`,
      refreshCaveAddress: `0x${plan.refreshCaveAddress.toString(16)}`,
    });
    return {
      patched: false,
      hookAddress: plan.hookAddress,
      caveAddress: plan.caveAddress,
    };
  }

  // Install and verify the cave before redirecting the live code path.
  if (!caveAlreadyApplied) {
    memory.write(processId, plan.caveAddress, plan.cave);
    const writtenCave = memory.read(
      processId,
      plan.caveAddress,
      plan.cave.length,
    );
    if (!writtenCave.equals(plan.cave))
      throw new Error(
        `Minimap zone-title code cave verification failed at 0x${plan.caveAddress.toString(16)}.`,
      );
  }

  if (!hookAlreadyApplied) {
    memory.write(processId, plan.hookAddress, plan.hook);
    const writtenHook = memory.read(
      processId,
      plan.hookAddress,
      plan.hook.length,
    );
    if (!writtenHook.equals(plan.hook))
      throw new Error(
        `Minimap zone-title hook verification failed at 0x${plan.hookAddress.toString(16)}.`,
      );
  }

  if (!refreshCaveAlreadyApplied) {
    memory.write(processId, plan.refreshCaveAddress, plan.refreshCave);
    const writtenRefreshCave = memory.read(
      processId,
      plan.refreshCaveAddress,
      plan.refreshCave.length,
    );
    if (!writtenRefreshCave.equals(plan.refreshCave))
      throw new Error(
        `Minimap zone-title refresh cave verification failed at 0x${plan.refreshCaveAddress.toString(16)}.`,
      );
  }

  if (!refreshHookAlreadyApplied) {
    memory.write(processId, plan.refreshHookAddress, plan.refreshHook);
    const writtenRefreshHook = memory.read(
      processId,
      plan.refreshHookAddress,
      plan.refreshHook.length,
    );
    if (!writtenRefreshHook.equals(plan.refreshHook))
      throw new Error(
        `Minimap zone-title refresh hook verification failed at 0x${plan.refreshHookAddress.toString(16)}.`,
      );
  }

  console.info("[MinimapZoneTitlePatch] applied", {
    processId,
    hookAddress: `0x${plan.hookAddress.toString(16)}`,
    caveAddress: `0x${plan.caveAddress.toString(16)}`,
    refreshHookAddress: `0x${plan.refreshHookAddress.toString(16)}`,
    refreshCaveAddress: `0x${plan.refreshCaveAddress.toString(16)}`,
  });

  return {
    patched: true,
    hookAddress: plan.hookAddress,
    caveAddress: plan.caveAddress,
  };
}
