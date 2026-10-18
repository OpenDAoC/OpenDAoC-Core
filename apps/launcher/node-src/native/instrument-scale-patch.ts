import {
  combineAccess,
  ProcessAccess,
  requireDaocAddress,
  requirePid,
  type Win32Api,
} from "./win32-types.ts";

const HOOK_ADDRESS = 0x00422889n;
const CONTINUATION_ADDRESS = 0x00422890n;
// The loaded object table packs Hand in the high byte and Stance in the low
// byte of the word at record offset +0x20.
const OBJECT_TABLE_EQUIPMENT_FLAGS_ADDRESS = 0x0106a810;
const INSTRUMENT_EQUIPMENT_FLAGS = 0x0100;
const CODE_SIZE = 33;
const CONTINUATION_ADDRESS_OFFSET = 28;

export const INSTRUMENT_SCALE_HOOK_EXPECTED = Buffer.from(
  "c745646666663f",
  "hex",
);

/**
 * The renderer's stock scale setter changes no flags. Keep that behavior while
 * checking the model's packed object-table signature (Stance=0, Hand=1).
 *
 * EBX is the object-table record offset at this renderer site. The hook keeps
 * all slot/mask and equipment packet data untouched; it only changes the
 * renderer-local scale from 0.9 to 1.0 for instruments.
 */
export function buildInstrumentScaleCode(codeAddress: bigint): Buffer {
  requireDaocAddress(codeAddress);
  requireDaocAddress(codeAddress + BigInt(CODE_SIZE - 1));

  const code = Buffer.from(
    "c745646666663f" +
      "9c" +
      "6681bb10a806010001" +
      "7507" +
      "c745640000803f" +
      "9d" +
      "6890284200c3",
    "hex",
  );
  if (code.length !== CODE_SIZE)
    throw new Error(`Instrument scale stub has ${code.length} bytes.`);

  // push/ret is an absolute, register- and flag-preserving tail jump. A
  // VirtualAllocEx result is not guaranteed to be within rel32 of the image.
  code.writeUInt32LE(Number(CONTINUATION_ADDRESS), CONTINUATION_ADDRESS_OFFSET);
  return code;
}

function buildHook(codeAddress: bigint): Buffer {
  // The hook has seven audited bytes. push/ret reaches any 32-bit allocation
  // without clobbering a renderer register or changing EFLAGS.
  const hook = Buffer.from([0x68, 0, 0, 0, 0, 0xc3, 0x90]);
  hook.writeUInt32LE(Number(codeAddress), 1);
  return hook;
}

/** Apply before the suspended 1.127 client is resumed. */
export function applyInstrumentScaleStartupPatch(
  api: Win32Api,
  pid: number,
): void {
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
    const current = api.readProcessMemory(
      handle,
      HOOK_ADDRESS,
      INSTRUMENT_SCALE_HOOK_EXPECTED.length,
    );
    if (!current.equals(INSTRUMENT_SCALE_HOOK_EXPECTED))
      throw new Error(
        "Instrument scale startup patch requires an unmodified compatible 1.127 client.",
      );

    const codeAddress = api.allocateExecutableProcessMemory(handle, CODE_SIZE);
    requireDaocAddress(codeAddress);
    requireDaocAddress(codeAddress + BigInt(CODE_SIZE - 1));
    const code = buildInstrumentScaleCode(codeAddress);
    const hook = buildHook(codeAddress);
    const writeVerified = (address: bigint, bytes: Buffer) => {
      api.withWritableMemory(handle, address, bytes.length, () =>
        api.writeProcessMemory(handle, address, bytes),
      );
      if (!api.readProcessMemory(handle, address, bytes.length).equals(bytes))
        throw new Error(
          `Instrument scale patch verification failed at 0x${address.toString(16)}.`,
        );
    };

    // Populate the stub before installing its hook. The child remains
    // suspended until the caller has completed every startup patch.
    writeVerified(codeAddress, code);
    writeVerified(HOOK_ADDRESS, hook);
  } finally {
    api.closeHandle(handle);
  }
}

export const INSTRUMENT_SCALE_OBJECT_TABLE = {
  equipmentFlagsAddress: OBJECT_TABLE_EQUIPMENT_FLAGS_ADDRESS,
  instrumentEquipmentFlags: INSTRUMENT_EQUIPMENT_FLAGS,
} as const;
