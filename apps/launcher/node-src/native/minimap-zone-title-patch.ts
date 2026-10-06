import { WindowsProcessMemory } from "./process-memory.ts";
import type { Win32Api } from "./win32-types.ts";

const IMAGE_BASE = 0x00400000n;
const MODULE_NAME = "game1127.dll";

// The stock position update has already calculated the active map/sub-zone at
// this point. The values are cached immediately before the function epilogue
// in the controller fields used by the follow-location toggle:
//   [controller + 0x169d4] = zone id
//   [controller + 0x169d8] = active sub-zone index
export const MINIMAP_ZONE_TITLE_HOOK_VA = 0x005302c0n;
export const MINIMAP_ZONE_TITLE_CAVE_VA = 0x005e06f5n;
export const MINIMAP_ZONE_TITLE_RESOLVER_VA = 0x0052fe33n;
export const MINIMAP_ZONE_TITLE_CAVE_SIZE = 32;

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

export interface MinimapZoneTitlePatchPlan {
  hookAddress: bigint;
  caveAddress: bigint;
  hook: Buffer;
  cave: Buffer;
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
  const resolverAddress = rebase(
    MINIMAP_ZONE_TITLE_RESOLVER_VA,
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

  // push [edi+0x169d8] (the computed sub-zone index)
  Buffer.from([0xff, 0xb7, 0xd8, 0x69, 0x01, 0x00]).copy(cave, offset);
  offset += 6;
  // mov eax,[edi+0x169d4] (the computed zone id)
  Buffer.from([0x8b, 0x87, 0xd4, 0x69, 0x01, 0x00]).copy(cave, offset);
  offset += 6;
  // mov ecx,edi (the map controller expected by the resolver)
  Buffer.from([0x8b, 0xcf]).copy(cave, offset);
  offset += 2;
  // call 0x52fe33
  cave[offset++] = 0xe8;
  relativeInt32(
    caveAddress + BigInt(offset + 4),
    resolverAddress,
    "Minimap zone-title resolver",
  ).copy(cave, offset);
  offset += 4;

  // Replay the original epilogue. The hook replaces these bytes in the
  // original function, and the resolver restores the caller-visible state.
  Buffer.from([0x5f, 0x5e, 0x5b, 0xc9, 0xc2, 0x18, 0x00]).copy(cave, offset);

  return { hookAddress, caveAddress, hook, cave };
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
  const hookAlreadyApplied = currentHook.equals(plan.hook);
  const caveAlreadyApplied = currentCave.equals(plan.cave);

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

  if (hookAlreadyApplied && caveAlreadyApplied)
    return {
      patched: false,
      hookAddress: plan.hookAddress,
      caveAddress: plan.caveAddress,
    };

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

  return {
    patched: true,
    hookAddress: plan.hookAddress,
    caveAddress: plan.caveAddress,
  };
}
