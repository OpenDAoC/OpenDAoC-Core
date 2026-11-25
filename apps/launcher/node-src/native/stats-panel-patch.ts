import {
  combineAccess,
  ProcessAccess,
  requireDaocAddress,
  requirePid,
  type Win32Api,
} from "./win32-types.ts";

// Client 1.127 is a fixed-base image. Its only loader imports are these two;
// before the loader runs, each IAT slot still holds the RVA of its
// IMAGE_IMPORT_BY_NAME, which is how they are checked.
const IMAGE_BASE = 0x00400000n;
const LOAD_LIBRARY_A_SLOT = 0x0079c1fcn;
const GET_PROC_ADDRESS_SLOT = 0x0079c200n;
const ENTRY_HOOK_LENGTH = 7;

/** Start exports of btui_stats_panel.dll, one per runtime patch it carries. */
export const STATS_PANEL_START_EXPORT = "_BtuiStartStatsPanel@0";
export const CHARACTER_SELECT_START_EXPORT = "_BtuiStartCharacterSelect@0";
export const LEGACY_ICONS_START_EXPORT = "_BtuiStartLegacyIcons@0";
export const WEATHER_START_EXPORT = "_BtuiStartWeather@0";
export const WEATHER_COMMANDS_EXPORT = "_BtuiAllowWeatherCommands@0";
export const MONSTER_CORPSES_START_EXPORT = "_BtuiStartMonsterCorpses@0";

/**
 * The entry point's first seven bytes, which the hook moves into the stub:
 * the stock CRT entry (`push imm8; push imm32`) and the Blackthorn bridge
 * loader stub (`pushfd; pushad; push imm32`). Both are position independent.
 */
export function isSupportedEntryPrologue(bytes: Buffer): boolean {
  if (bytes.length !== ENTRY_HOOK_LENGTH) return false;
  const stock = bytes[0] === 0x6a && bytes[2] === 0x68;
  const bridgeLoader =
    bytes[0] === 0x9c && bytes[1] === 0x60 && bytes[2] === 0x68;
  return stock || bridgeLoader;
}

function utf16z(text: string): Buffer {
  return Buffer.from(`${text}\0`, "utf16le");
}

function asciiz(text: string): Buffer {
  return Buffer.from(`${text}\0`, "latin1");
}

/**
 * The code and strings for the entry stub: load kernel32 through the client's
 * LoadLibraryA, resolve LoadLibraryW (the runtime path need not be ANSI), load
 * the DLL, call each start export it has, then run the moved prologue and
 * continue. Every register and flag is preserved, and any failure simply
 * continues into the stock entry point.
 */
export function buildStatsPanelStub(
  codeAddress: bigint,
  entryAddress: bigint,
  prologue: Buffer,
  dllPath: string,
  startExports: readonly string[] = [STATS_PANEL_START_EXPORT],
): Buffer {
  const strings = [
    asciiz("kernel32.dll"),
    asciiz("LoadLibraryW"),
    utf16z(dllPath),
    ...startExports.map(asciiz),
  ];
  const code: number[] = [];
  const u32 = (value: bigint | number) => {
    const bytes = Buffer.alloc(4);
    bytes.writeUInt32LE(Number(value));
    code.push(...bytes);
  };
  const failJumps: number[] = [];
  const jumpIfZero = () => {
    code.push(0x85, 0xc0, 0x0f, 0x84); // test eax, eax; jz done
    failJumps.push(code.length);
    u32(0);
  };
  // String addresses are filled in once the code length is known.
  const stringRefs: Array<{ at: number; index: number }> = [];
  const pushString = (index: number) => {
    code.push(0x68);
    stringRefs.push({ at: code.length, index });
    u32(0);
  };
  const callSlot = (slot: bigint) => {
    code.push(0xff, 0x15);
    u32(slot);
  };

  code.push(0x9c, 0x60); // pushfd; pushad
  pushString(0);
  callSlot(LOAD_LIBRARY_A_SLOT);
  jumpIfZero();
  pushString(1);
  code.push(0x50); // push eax (kernel32)
  callSlot(GET_PROC_ADDRESS_SLOT);
  jumpIfZero();
  pushString(2);
  code.push(0xff, 0xd0); // call eax (LoadLibraryW)
  jumpIfZero();
  code.push(0x8b, 0xf0); // mov esi, eax (the DLL)
  startExports.forEach((_, index) => {
    pushString(3 + index);
    code.push(0x56); // push esi
    callSlot(GET_PROC_ADDRESS_SLOT);
    // test eax, eax; jz past the call; call eax (stdcall, no arguments)
    code.push(0x85, 0xc0, 0x74, 0x02, 0xff, 0xd0);
  });
  const done = code.length;
  for (const at of failJumps) {
    const relative = Buffer.alloc(4);
    relative.writeInt32LE(done - (at + 4));
    code.splice(at, 4, ...relative);
  }
  code.push(0x61, 0x9d); // popad; popfd
  code.push(...prologue);
  code.push(0x68); // push continuation; ret
  u32(entryAddress + BigInt(ENTRY_HOOK_LENGTH));
  code.push(0xc3);

  let offset = code.length;
  const addresses = strings.map((value) => {
    const address = codeAddress + BigInt(offset);
    offset += value.length;
    return address;
  });
  for (const { at, index } of stringRefs) {
    const address = Buffer.alloc(4);
    address.writeUInt32LE(Number(addresses[index]));
    code.splice(at, 4, ...address);
  }
  return Buffer.concat([Buffer.from(code), ...strings]);
}

function readImport(api: Win32Api, handle: unknown, slot: bigint): string {
  const rva = api.readProcessMemory(handle as never, slot, 4).readUInt32LE(0);
  const name = api.readProcessMemory(
    handle as never,
    IMAGE_BASE + BigInt(rva) + 2n,
    16,
  );
  const end = name.indexOf(0);
  return name.subarray(0, end < 0 ? name.length : end).toString("latin1");
}

/**
 * Loads the launcher's btui_stats_panel.dll into a suspended 1.127 client by
 * hooking its entry point, and starts the runtime patches named by
 * `startExports`. Apply before the child is resumed; nothing on disk is
 * changed.
 */
export function applyStatsPanelStartupPatch(
  api: Win32Api,
  pid: number,
  dllPath: string,
  startExports: readonly string[] = [STATS_PANEL_START_EXPORT],
): void {
  if (startExports.length === 0) return;
  requirePid(pid);
  const handle = api.openProcess(
    pid,
    combineAccess(
      ProcessAccess.queryInformation,
      ProcessAccess.virtualMemoryRead,
      ProcessAccess.virtualMemoryWrite,
      ProcessAccess.virtualMemoryOperation,
    ),
  );
  try {
    if (
      readImport(api, handle, LOAD_LIBRARY_A_SLOT) !== "LoadLibraryA" ||
      readImport(api, handle, GET_PROC_ADDRESS_SLOT) !== "GetProcAddress"
    )
      throw new Error(
        "Stats panel startup patch requires a compatible 1.127 client.",
      );
    const headerOffset = api
      .readProcessMemory(handle, IMAGE_BASE + 0x3cn, 4)
      .readUInt32LE(0);
    const entryRva = api
      .readProcessMemory(handle, IMAGE_BASE + BigInt(headerOffset) + 0x28n, 4)
      .readUInt32LE(0);
    const entryAddress = IMAGE_BASE + BigInt(entryRva);
    const prologue = api.readProcessMemory(
      handle,
      entryAddress,
      ENTRY_HOOK_LENGTH,
    );
    if (!isSupportedEntryPrologue(prologue))
      throw new Error(
        `Stats panel startup patch does not recognise the entry point at 0x${entryAddress.toString(16)}.`,
      );

    const probe = buildStatsPanelStub(
      0x10000000n,
      entryAddress,
      prologue,
      dllPath,
      startExports,
    );
    const codeAddress = api.allocateExecutableProcessMemory(
      handle,
      probe.length,
    );
    requireDaocAddress(codeAddress);
    requireDaocAddress(codeAddress + BigInt(probe.length - 1));
    const code = buildStatsPanelStub(
      codeAddress,
      entryAddress,
      prologue,
      dllPath,
      startExports,
    );
    // push stub; ret, padded to the seven moved bytes.
    const hook = Buffer.from([0x68, 0, 0, 0, 0, 0xc3, 0x90]);
    hook.writeUInt32LE(Number(codeAddress), 1);
    const writeVerified = (address: bigint, bytes: Buffer) => {
      api.withWritableMemory(handle, address, bytes.length, () =>
        api.writeProcessMemory(handle, address, bytes),
      );
      if (!api.readProcessMemory(handle, address, bytes.length).equals(bytes))
        throw new Error(
          `Stats panel patch verification failed at 0x${address.toString(16)}.`,
        );
    };
    writeVerified(codeAddress, code);
    writeVerified(entryAddress, hook);
  } finally {
    api.closeHandle(handle);
  }
}
