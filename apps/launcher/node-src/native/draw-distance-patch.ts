import { drawDistancePayload as payload } from "./draw-distance-payload.ts";
import {
  combineAccess,
  ProcessAccess,
  requireDaocAddress,
  requirePid,
  type Win32Api,
} from "./win32-types.ts";

type Relocation = readonly [number, number, number];

export function relocateDrawDistanceBytes(
  hex: string,
  relocations: readonly Relocation[],
  codeBase: bigint,
  dataBase: bigint,
): Buffer {
  const bytes = Buffer.from(hex, "hex");
  for (const [offset, code, data] of relocations) {
    const value =
      BigInt(bytes.readUInt32LE(offset)) +
      BigInt(code) * (codeBase - BigInt(payload.codeBase)) +
      BigInt(data) * (dataBase - BigInt(payload.dataBase));
    // The client is fixed-base x86; rel32 arithmetic wraps at 32 bits.
    bytes.writeUInt32LE(Number(BigInt.asUintN(32, value)), offset);
  }
  return bytes;
}

/** Startup only: caller MUST hold the original process suspended until this
 * succeeds, and terminate it on any failure. Never attach to a running game:
 * the client's C++ constructors must initialize the relocated pools themselves.
 * No PE headers or files on disk are modified. */
export function applyDrawDistanceStartupPatch(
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
    // Validate EVERYTHING before allocating or changing even one hook. In
    // particular, reject the old permanently patched DLL rather than stack
    // another set of pools over its already modified constructors.
    for (const write of payload.writes) {
      const expected = Buffer.from(write.expected, "hex");
      if (
        !api
          .readProcessMemory(handle, BigInt(write.address), expected.length)
          .equals(expected)
      )
        throw new Error(
          `Draw-distance startup patch requires an unmodified compatible 1.127 client (mismatch at 0x${write.address.toString(16)}). Restore the client without the old draw-distance DLL patch.`,
        );
    }
    const codeBase = api.allocateExecutableProcessMemory(
      handle,
      payload.code.length / 2,
    );
    const dataBase = api.allocateProcessMemory(handle, payload.dataSize);
    requireDaocAddress(codeBase);
    requireDaocAddress(dataBase);
    requireDaocAddress(codeBase + BigInt(payload.code.length / 2) - 1n);
    requireDaocAddress(dataBase + BigInt(payload.dataSize) - 1n);
    const writeVerified = (address: bigint, bytes: Buffer) => {
      api.withWritableMemory(handle, address, bytes.length, () =>
        api.writeProcessMemory(handle, address, bytes),
      );
      if (!api.readProcessMemory(handle, address, bytes.length).equals(bytes))
        throw new Error(
          `Draw-distance patch verification failed at 0x${address.toString(16)}.`,
        );
    };
    // Zeroed private data, immutable code/labels first, original entry hooks
    // last. The process is not resumed if any write or verification fails.
    writeVerified(dataBase, Buffer.alloc(payload.dataSize));
    writeVerified(
      codeBase,
      relocateDrawDistanceBytes(
        payload.code,
        payload.relocations,
        codeBase,
        dataBase,
      ),
    );
    for (const write of payload.writes)
      writeVerified(
        BigInt(write.address),
        relocateDrawDistanceBytes(
          write.bytes,
          write.relocations,
          codeBase,
          dataBase,
        ),
      );
  } finally {
    // Remote allocations live exactly as long as the child process, including
    // a failed startup (the launcher's catch terminates that child).
    api.closeHandle(handle);
  }
}
