import { WindowsProcessMemory } from "./process-memory.ts";
import {
  SPELL_EFFECTS_DISPLAY_MESSAGE_EXPECTED,
  SPELL_EFFECTS_DISPLAY_MESSAGE_PATCHED,
  SPELL_EFFECTS_DISPLAY_MESSAGE_VA,
} from "./spell-effects-display-patch.ts";
import type { Win32Api } from "./win32-types.ts";

const GAME_MODULE = "game1127.dll";
const CAMERA_DISTANCE_OFFSET = 0xac5e0n;
// The persisted camera distance is clamped by a separate global limit used
// while loading the character INI. Patching only the setter default lets
// /setcamera reach 600, but the next login clamps the saved value back to 500.
const CAMERA_DISTANCE_LIMIT_OFFSET = 0x56752cn;
const CAMERA_DISTANCE_DEFAULT = Buffer.from([0x00, 0x00, 0xfa, 0x43]);
// 600.0f (0x44160000, little-endian). Keep the runtime patch aligned with
// the Linux and native in-game launcher implementations.
const CAMERA_DISTANCE_PATCHED = Buffer.from([0x00, 0x00, 0x16, 0x44]);

// The world-entry routine sleeps after loading the scene and clearing the
// object table. It still waits for both server acknowledgments before rendering.
export const WORLD_ENTRY_DELAY_PATCH = {
  virtualAddress: 0x004431dc,
  expected: Uint8Array.of(
    0x68,
    0xe8,
    0x03,
    0x00,
    0x00,
    0xff,
    0x15,
    0x64,
    0xc1,
    0x79,
    0x00,
  ),
  replacement: new Uint8Array(11).fill(0x90),
  label: "World entry delay",
};

// The 1.127 client suppresses repeated hotbar actions for roughly 250 ms
// before dispatching them to the spell handler. Keep the original debounce
// for non-spell actions, but let spell actions (type 3) reach the handler so
// the server can perform the actual spell-queue decision.
const SPELL_INPUT_DEBOUNCE_BRANCH_RVA = 0x79d9n;
const SPELL_INPUT_DEBOUNCE_CAVE_RVA = 0x1e1095n;
const SPELL_INPUT_DEBOUNCE_CONTINUE_RVA = 0x79dfn;
const SPELL_INPUT_DEBOUNCE_SUPPRESS_RVA = 0x7e20n;
const SPELL_INPUT_DEBOUNCE_BRANCH_EXPECTED = Buffer.from([
  0x0f, 0x82, 0x41, 0x04, 0x00, 0x00,
]);
const SPELL_INPUT_DEBOUNCE_CAVE_EXPECTED = Buffer.alloc(14, 0xcc);

const checked = (
  memory: WindowsProcessMemory,
  pid: number,
  address: bigint,
  expected: number[],
  replacement: number[],
  label: string,
) => {
  const current = memory.read(pid, address, expected.length);
  if (current.equals(Buffer.from(replacement))) return;
  if (!current.equals(Buffer.from(expected)))
    throw new Error(
      `${label} at 0x${address.toString(16)} does not match the supported 1.127 client.`,
    );
  memory.write(pid, address, Buffer.from(replacement));
};

function relativeInt32(
  fromAfterInstruction: bigint,
  target: bigint,
  label: string,
): Buffer {
  const displacement = target - fromAfterInstruction;
  if (displacement < -0x80000000n || displacement > 0x7fffffffn)
    throw new Error(
      `${label} target is outside the rel32 range: from=0x${fromAfterInstruction.toString(16)} target=0x${target.toString(16)}.`,
    );
  const bytes = Buffer.alloc(4);
  bytes.writeInt32LE(Number(displacement));
  return bytes;
}

function bytesToHex(bytes: Uint8Array): string {
  return (
    Buffer.from(bytes).toString("hex").match(/../g)?.join(" ").toUpperCase() ??
    ""
  );
}

function buildSpellInputDebouncePatch(moduleBase: bigint): {
  branchAddress: bigint;
  caveAddress: bigint;
  branch: Buffer;
  cave: Buffer;
} {
  const branchAddress = moduleBase + SPELL_INPUT_DEBOUNCE_BRANCH_RVA;
  const caveAddress = moduleBase + SPELL_INPUT_DEBOUNCE_CAVE_RVA;
  const continueAddress = moduleBase + SPELL_INPUT_DEBOUNCE_CONTINUE_RVA;
  const suppressAddress = moduleBase + SPELL_INPUT_DEBOUNCE_SUPPRESS_RVA;

  const branch = Buffer.from([0x0f, 0x82, 0, 0, 0, 0]);
  relativeInt32(
    branchAddress + 6n,
    caveAddress,
    "Spell input debounce branch",
  ).copy(branch, 2);

  // cmp edi, 3; je original spell path; jmp original suppression path
  const cave = Buffer.alloc(14, 0xcc);
  Buffer.from([0x83, 0xff, 0x03, 0x0f, 0x84]).copy(cave, 0);
  relativeInt32(
    caveAddress + 9n,
    continueAddress,
    "Spell input debounce spell continuation",
  ).copy(cave, 5);
  cave[9] = 0xe9;
  relativeInt32(
    caveAddress + 14n,
    suppressAddress,
    "Spell input debounce suppression continuation",
  ).copy(cave, 10);

  return { branchAddress, caveAddress, branch, cave };
}

export function applySpellInputDebouncePatch(
  api: Win32Api,
  pid: number,
  knownModuleBase?: bigint,
): void {
  const memory = new WindowsProcessMemory(api);
  const moduleBase = knownModuleBase ?? memory.findModule(pid, GAME_MODULE);
  const patch = buildSpellInputDebouncePatch(moduleBase);
  const currentBranch = memory.read(
    pid,
    patch.branchAddress,
    SPELL_INPUT_DEBOUNCE_BRANCH_EXPECTED.length,
  );
  const currentCave = memory.read(
    pid,
    patch.caveAddress,
    SPELL_INPUT_DEBOUNCE_CAVE_EXPECTED.length,
  );
  const branchAlreadyApplied = currentBranch.equals(patch.branch);
  const caveAlreadyApplied = currentCave.equals(patch.cave);

  if (
    !branchAlreadyApplied &&
    !currentBranch.equals(SPELL_INPUT_DEBOUNCE_BRANCH_EXPECTED)
  )
    throw new Error(
      `Spell input debounce branch at 0x${patch.branchAddress.toString(16)} does not match the supported 1.127 client. expected=[${bytesToHex(SPELL_INPUT_DEBOUNCE_BRANCH_EXPECTED)}] current=[${bytesToHex(currentBranch)}].`,
    );
  if (
    !caveAlreadyApplied &&
    !currentCave.equals(SPELL_INPUT_DEBOUNCE_CAVE_EXPECTED)
  )
    throw new Error(
      `Spell input debounce code cave at 0x${patch.caveAddress.toString(16)} is not unused. expected=[${bytesToHex(SPELL_INPUT_DEBOUNCE_CAVE_EXPECTED)}] current=[${bytesToHex(currentCave)}].`,
    );

  if (branchAlreadyApplied && caveAlreadyApplied) return;

  // Fill the cave first. The original branch remains safe until the cave is
  // fully written and verified.
  if (!caveAlreadyApplied) {
    memory.write(pid, patch.caveAddress, patch.cave);
    const writtenCave = memory.read(pid, patch.caveAddress, patch.cave.length);
    if (!writtenCave.equals(patch.cave))
      throw new Error(
        `Spell input debounce code cave verification failed at 0x${patch.caveAddress.toString(16)}. expected=[${bytesToHex(patch.cave)}] current=[${bytesToHex(writtenCave)}].`,
      );
  }

  if (!branchAlreadyApplied) {
    memory.write(pid, patch.branchAddress, patch.branch);
    const writtenBranch = memory.read(
      pid,
      patch.branchAddress,
      patch.branch.length,
    );
    if (!writtenBranch.equals(patch.branch))
      throw new Error(
        `Spell input debounce branch verification failed at 0x${patch.branchAddress.toString(16)}. expected=[${bytesToHex(patch.branch)}] current=[${bytesToHex(writtenBranch)}].`,
      );
  }

  console.info("[SpellInputDebouncePatch] applied", {
    pid,
    branchAddress: `0x${patch.branchAddress.toString(16)}`,
    caveAddress: `0x${patch.caveAddress.toString(16)}`,
  });
}

// The normal NPC expiry path uses elapsed milliseconds since entity +0x1724.
// Keep the adjacent player and special short-timeout paths unchanged.
export function applyNpcUpdateTimeoutPatch(
  api: Win32Api,
  pid: number,
  knownModuleBase?: bigint,
): void {
  const memory = new WindowsProcessMemory(api);
  const moduleBase = knownModuleBase ?? memory.findModule(pid, GAME_MODULE);
  checked(
    memory,
    pid,
    moduleBase + 0x17e16n,
    [0xba, 0x10, 0x27, 0x00, 0x00],
    [0xba, 0x30, 0x75, 0x00, 0x00],
    "NPC update timeout",
  );
}

export function applyWorldEntryDelayPatch(
  api: Win32Api,
  pid: number,
  moduleBase: bigint,
): void {
  const patch = WORLD_ENTRY_DELAY_PATCH;
  checked(
    new WindowsProcessMemory(api),
    pid,
    moduleBase + BigInt(patch.virtualAddress - 0x00400000),
    [...patch.expected],
    [...patch.replacement],
    patch.label,
  );
}

export function applyCameraDistancePatch(
  api: Win32Api,
  pid: number,
  knownModuleBase?: bigint,
): void {
  const memory = new WindowsProcessMemory(api);
  const moduleBase = knownModuleBase ?? memory.findModule(pid, GAME_MODULE);
  checked(
    memory,
    pid,
    moduleBase + CAMERA_DISTANCE_OFFSET,
    [...CAMERA_DISTANCE_DEFAULT],
    [...CAMERA_DISTANCE_PATCHED],
    "Normal camera distance",
  );
  checked(
    memory,
    pid,
    moduleBase + CAMERA_DISTANCE_LIMIT_OFFSET,
    [...CAMERA_DISTANCE_DEFAULT],
    [...CAMERA_DISTANCE_PATCHED],
    "Persisted camera distance limit",
  );
}

export function applySpellEffectsDisplayMessagePatch(
  api: Win32Api,
  pid: number,
  knownModuleBase?: bigint,
): void {
  const memory = new WindowsProcessMemory(api);
  const moduleBase = knownModuleBase ?? memory.findModule(pid, GAME_MODULE);
  checked(
    memory,
    pid,
    moduleBase + BigInt(SPELL_EFFECTS_DISPLAY_MESSAGE_VA - 0x00400000),
    [...SPELL_EFFECTS_DISPLAY_MESSAGE_EXPECTED],
    [...SPELL_EFFECTS_DISPLAY_MESSAGE_PATCHED],
    "Spell-effects display message template",
  );
}

/**
 * The client allows two copies at once: its startup check (cdecl, 0x4afb69)
 * takes the named mutexes DAoCi1 and DAoCi2 and returns 1 ("You may only run
 * two instances") when both are held. Returning 2, its "start" result, from
 * the first instruction lifts the limit: mov eax, 2; ret.
 */
export function applyMultipleInstancesPatch(api: Win32Api, pid: number): void {
  checked(
    new WindowsProcessMemory(api),
    pid,
    0x4afb69n,
    [0x53, 0x56, 0x57, 0x33, 0xff, 0x57],
    [0xb8, 0x02, 0x00, 0x00, 0x00, 0xc3],
    "Multiple-instance check",
  );
}

export function applyClassicIconsDefaultPatch(
  api: Win32Api,
  pid: number,
): void {
  const memory = new WindowsProcessMemory(api);
  checked(
    memory,
    pid,
    0x5dfb05n,
    Array(12).fill(0xcc),
    [0x57, 0x6a, 0x01, 0x8d, 0x45, 0xf0, 0x50, 0xe9, 0xe7, 0xbb, 0xf1, 0xff],
    "Classic-icons runtime cave",
  );
  checked(
    memory,
    pid,
    0x4fb6f2n,
    [0x57, 0x57, 0x8d, 0x45, 0xf0, 0x50],
    [0xe9, 0x0e, 0x44, 0x0e, 0x00, 0x90],
    "Classic-icons runtime trampoline",
  );
  checked(
    memory,
    pid,
    0x5dfb20n,
    Array(13).fill(0xcc),
    [
      0x33, 0xc0, 0x50, 0x6a, 0x01, 0x89, 0x45, 0xe8, 0xe9, 0xd5, 0xf9, 0xf7,
      0xff,
    ],
    "Classic-icons options cave",
  );
  checked(
    memory,
    pid,
    0x55f4fbn,
    [0x33, 0xc0, 0x50, 0x50, 0x89, 0x45, 0xe8],
    [0xe9, 0x20, 0x06, 0x08, 0x00, 0x90, 0x90],
    "Classic-icons options trampoline",
  );
}

function offset(value: unknown): bigint {
  if (typeof value !== "string" || !/^(?:0x)?[0-9a-f]+$/i.test(value))
    throw new Error(`Invalid character-select patch offset: ${String(value)}.`);
  return BigInt(value.startsWith("0x") ? value : `0x${value}`);
}

export function applyCharacterSelectPatches(
  api: Win32Api,
  pid: number,
  selectOffsets: readonly unknown[],
  buttonOffsets: readonly unknown[],
): void {
  const module = api
    .enumerateModules(pid)
    .find(({ name }) => name.toLowerCase() === "game1127.dll");
  if (!module) throw new Error(`game1127.dll was not found in PID ${pid}.`);
  const memory = new WindowsProcessMemory(api);
  try {
    applySpellInputDebouncePatch(api, pid, module.baseAddress);
  } catch (error) {
    // This patch is intentionally best-effort, matching the old launcher. A
    // changed client build should not prevent the regular character patches
    // from being applied or stop the game from launching.
    console.error("DAoC spell input debounce patch failed", error);
  }
  checked(
    memory,
    pid,
    module.baseAddress + 0x3850fn,
    [0x74],
    [0xeb],
    "Trainer move-close branch",
  );
  for (const value of selectOffsets)
    memory.write(
      pid,
      module.baseAddress + offset(value),
      Buffer.from([0xc7, 0x45, 0xec, 0, 0, 0, 0]),
    );
  for (const value of buttonOffsets)
    memory.write(
      pid,
      module.baseAddress + offset(value),
      Buffer.from([0x6a, 0x5a]),
    );
}
