import {
  ProcessAccess,
  combineAccess,
  requireDaocAddress,
  type Win32Api,
} from "./win32-types.ts";

const IMAGE_BASE = 0x00400000n;

// The resource selector still recognizes the Old Frontiers pages through the
// New Frontiers region family. Alias only the selector's local result; the
// packet region passed to the coordinate resolver is never changed.
const REALMWAR_REGION_SELECTOR_HOOK_VA = 0x00406a82n;
const REALMWAR_REGION_SELECTOR_CONTINUATION_VA = 0x00406a87n;
const REALMWAR_REGION_LOOKUP_VA = 0x00457ba5n;
const REALMWAR_REGION_SELECTOR_ORIGINAL = Buffer.from([
  0xe8, 0x1e, 0x11, 0x05, 0x00,
]);
const NEW_FRONTIERS_MAP_REGION = 0x00a3;
const OLD_FRONTIERS_REGION_FIRST = 239;
const OLD_FRONTIERS_REGION_LAST = 241;
const REGION_SELECTOR_CAVE_SIZE = 0x40;

// 1.127 client: RealmWar marker rendering calls this function with:
//   EAX = RealmWar page/profile (0 Hibernia, 1 Midgard, 2 Albion, 3 Agramon)
//   ECX = map-data entry selected by the packet's region/x/y coordinates
// The stock function only maps New Frontiers entries (163, 167..178). The
// custom client data adds the four Old Frontiers entries for each realm page
// under the existing region IDs 239 (Albion), 240 (Midgard), and 241
// (Hibernia). Replace the small mapper with an equivalent table plus those
// custom entries. The normal-map path does not call this function.
const REALMWAR_MAP_INDEX_MAPPER_HOOK_VA = 0x00535afdn;
const REALMWAR_MAP_INDEX_MAPPER_ORIGINAL = Buffer.from([
  0x83, 0xe8, 0x00, 0x74, 0x3f,
]);
const CODE_CAVE_SIZE = 0x300;

type MapEntry = readonly [index: number, control: number];

const MAP_ENTRIES_BY_PROFILE: readonly MapEntry[][] = [
  // Hibernia: Cruachan, Emain, Breifine, Collory.
  [
    [210, 3],
    [211, 0],
    [212, 2],
    [214, 1],
    [171, 1],
    [172, 2],
    [173, 0],
    [174, 3],
  ],
  // Midgard: Uppland, Yggdra, Jamtland, Odin's Gate.
  [
    [111, 1],
    [112, 3],
    [113, 2],
    [115, 0],
    [167, 0],
    [168, 2],
    [169, 3],
    [170, 1],
  ],
  // Albion: Pennine, Hadrian's Wall, Forest Sauvage, Snowdonia.
  [
    [14, 0],
    [15, 1],
    [11, 2],
    [12, 3],
    [175, 3],
    [176, 2],
    [177, 0],
    [178, 1],
  ],
  // Agramon has no Old Frontiers replacement.
  [[163, 0]],
];

export const REALMWAR_RELIC_PATCH_ADDRESSES = {
  regionSelectorHook: REALMWAR_REGION_SELECTOR_HOOK_VA,
  mapIndexMapperHook: REALMWAR_MAP_INDEX_MAPPER_HOOK_VA,
} as const;

function rebase(virtualAddress: bigint, moduleBase: bigint): bigint {
  return moduleBase + virtualAddress - IMAGE_BASE;
}

function relativeDisplacement(
  from: bigint,
  target: bigint,
  instructionLength: bigint,
): number {
  const displacement = target - (from + instructionLength);
  if (displacement < -0x80000000n || displacement > 0x7fffffffn)
    throw new Error("RealmWar relic patch branch is outside the x86 range.");
  return Number(displacement);
}

function relativeJump(from: bigint, target: bigint): number {
  return relativeDisplacement(from, target, 5n);
}

function appendJump(
  bytes: Buffer,
  offset: number,
  from: bigint,
  target: bigint,
): number {
  bytes[offset] = 0xe9;
  bytes.writeInt32LE(relativeJump(from, target), offset + 1);
  return offset + 5;
}

function appendCall(
  bytes: Buffer,
  offset: number,
  from: bigint,
  target: bigint,
): number {
  bytes[offset] = 0xe8;
  bytes.writeInt32LE(relativeJump(from, target), offset + 1);
  return offset + 5;
}

function buildRegionSelectorCave(
  caveAddress: bigint,
  moduleBase: bigint,
): Buffer {
  const bytes = Buffer.alloc(REGION_SELECTOR_CAVE_SIZE, 0xcc);
  let offset = 0;

  // Replay the GetCurrentRegion call overwritten by the trampoline.
  offset = appendCall(
    bytes,
    offset,
    caveAddress + BigInt(offset),
    rebase(REALMWAR_REGION_LOOKUP_VA, moduleBase),
  );

  bytes[offset++] = 0x3d; // cmp eax, 239
  bytes.writeUInt32LE(OLD_FRONTIERS_REGION_FIRST, offset);
  offset += 4;
  const belowRangeJump = offset;
  bytes.set([0x72, 0x00], offset); // jb continue_without_alias
  offset += 2;

  bytes[offset++] = 0x3d; // cmp eax, 241
  bytes.writeUInt32LE(OLD_FRONTIERS_REGION_LAST, offset);
  offset += 4;
  const aboveRangeJump = offset;
  bytes.set([0x77, 0x00], offset); // ja continue_without_alias
  offset += 2;

  bytes[offset++] = 0xb8; // mov eax, 163
  bytes.writeUInt32LE(NEW_FRONTIERS_MAP_REGION, offset);
  offset += 4;

  const continueWithoutAlias = offset;
  offset = appendJump(
    bytes,
    offset,
    caveAddress + BigInt(offset),
    rebase(REALMWAR_REGION_SELECTOR_CONTINUATION_VA, moduleBase),
  );

  for (const jumpOffset of [belowRangeJump, aboveRangeJump]) {
    const displacement = continueWithoutAlias - (jumpOffset + 2);
    if (displacement < -128 || displacement > 127)
      throw new Error(
        "RealmWar region selector branch is outside the x86 range.",
      );
    bytes[jumpOffset + 1] = displacement;
  }

  return bytes.subarray(0, offset);
}

function appendProfileDispatch(
  bytes: Buffer,
  offset: number,
  profile: number,
): { nextOffset: number; branchOffset: number } {
  bytes[offset++] = 0x83; // cmp eax, profile
  bytes[offset++] = 0xf8;
  bytes[offset++] = profile;
  bytes[offset++] = 0x0f; // je profile_block
  bytes[offset++] = 0x84;
  const branchOffset = offset;
  bytes.writeInt32LE(0, offset);
  offset += 4;
  return { nextOffset: offset, branchOffset };
}

function appendProfileBlock(
  bytes: Buffer,
  offset: number,
  entries: readonly MapEntry[],
): number {
  for (const [index, control] of entries) {
    bytes[offset++] = 0x81; // cmp ecx, index
    bytes[offset++] = 0xf9;
    bytes.writeUInt32LE(index, offset);
    offset += 4;
    bytes[offset++] = 0x75; // jne next_entry
    bytes[offset++] = 0x06; // skip mov eax,control; ret
    bytes[offset++] = 0xb8; // mov eax, control
    bytes.writeUInt32LE(control, offset);
    offset += 4;
    bytes[offset++] = 0xc3; // ret
  }

  bytes[offset++] = 0xb8; // mov eax, -1
  bytes.writeInt32LE(-1, offset);
  offset += 4;
  bytes[offset++] = 0xc3;
  return offset;
}

function buildMapIndexMapperCave(caveAddress: bigint): Buffer {
  const bytes = Buffer.alloc(CODE_CAVE_SIZE, 0xcc);
  let offset = 0;
  const dispatchBranches: number[] = [];

  for (let profile = 0; profile < MAP_ENTRIES_BY_PROFILE.length; profile++) {
    const dispatch = appendProfileDispatch(bytes, offset, profile);
    offset = dispatch.nextOffset;
    dispatchBranches.push(dispatch.branchOffset);
  }

  // Unknown profiles and all unmatched entries return the stock failure value.
  bytes[offset++] = 0xb8;
  bytes.writeInt32LE(-1, offset);
  offset += 4;
  bytes[offset++] = 0xc3;

  const profileOffsets: number[] = [];
  for (const entries of MAP_ENTRIES_BY_PROFILE) {
    profileOffsets.push(offset);
    offset = appendProfileBlock(bytes, offset, entries);
  }

  for (let profile = 0; profile < dispatchBranches.length; profile++) {
    const branchOffset = dispatchBranches[profile];
    const targetOffset = profileOffsets[profile];
    const displacement = relativeDisplacement(
      caveAddress + BigInt(branchOffset - 2),
      caveAddress + BigInt(targetOffset),
      6n,
    );
    bytes.writeInt32LE(displacement, branchOffset);
  }

  return bytes.subarray(0, offset);
}

function writeHook(
  api: Win32Api,
  handle: unknown,
  hookAddress: bigint,
  caveAddress: bigint,
): void {
  const hook = Buffer.alloc(5);
  appendJump(hook, 0, hookAddress, caveAddress);
  api.withWritableMemory(handle, hookAddress, hook.length, () =>
    api.writeProcessMemory(handle, hookAddress, hook),
  );
}

export function applyRealmWarRelicMapPatch(
  api: Win32Api,
  processId: number,
  moduleBase = IMAGE_BASE,
): { processId: number; moduleBase: bigint; patched: boolean } {
  requireDaocAddress(moduleBase);
  const access = combineAccess(
    ProcessAccess.queryInformation,
    ProcessAccess.virtualMemoryOperation,
    ProcessAccess.virtualMemoryRead,
    ProcessAccess.virtualMemoryWrite,
  );
  const handle = api.openProcess(processId, access);
  try {
    const selectorHook = rebase(REALMWAR_REGION_SELECTOR_HOOK_VA, moduleBase);
    const selectorCurrent = api.readProcessMemory(
      handle,
      selectorHook,
      REALMWAR_REGION_SELECTOR_ORIGINAL.length,
    );
    if (!selectorCurrent.equals(REALMWAR_REGION_SELECTOR_ORIGINAL))
      throw new Error(
        `RealmWar region selector at 0x${selectorHook.toString(16)} does not match the supported 1.127 client.`,
      );

    const mapperHook = rebase(REALMWAR_MAP_INDEX_MAPPER_HOOK_VA, moduleBase);
    const mapperCurrent = api.readProcessMemory(
      handle,
      mapperHook,
      REALMWAR_MAP_INDEX_MAPPER_ORIGINAL.length,
    );
    if (!mapperCurrent.equals(REALMWAR_MAP_INDEX_MAPPER_ORIGINAL))
      throw new Error(
        `RealmWar map-index mapper at 0x${mapperHook.toString(16)} does not match the supported 1.127 client.`,
      );

    const selectorCaveAddress = api.allocateExecutableProcessMemory(
      handle,
      REGION_SELECTOR_CAVE_SIZE,
    );
    const selectorCave = buildRegionSelectorCave(
      selectorCaveAddress,
      moduleBase,
    );
    api.writeProcessMemory(handle, selectorCaveAddress, selectorCave);
    writeHook(api, handle, selectorHook, selectorCaveAddress);

    const mapperCaveAddress = api.allocateExecutableProcessMemory(
      handle,
      CODE_CAVE_SIZE,
    );
    const mapperCave = buildMapIndexMapperCave(mapperCaveAddress);
    api.writeProcessMemory(handle, mapperCaveAddress, mapperCave);
    writeHook(api, handle, mapperHook, mapperCaveAddress);

    return { processId, moduleBase, patched: true };
  } finally {
    api.closeHandle(handle);
  }
}
