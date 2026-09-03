import { WindowsProcessMemory } from "./process-memory.ts";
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
