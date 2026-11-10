import { relocateX86Bytes } from "./process-memory.ts";
import { worldEntryPayload as payload } from "./world-entry-payload.ts";
import {
  combineAccess,
  ProcessAccess,
  requireDaocAddress,
  type Win32Api,
} from "./win32-types.ts";

/** Install only while the game is suspended. The caller owns failed children. */
export function applyWorldEntryAcceleration(
  api: Win32Api,
  pid: number,
): boolean {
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
    for (const hook of payload.writes) {
      const expected = Buffer.from(hook.expected, "hex");
      const actual = api.readProcessMemory(
        handle,
        BigInt(hook.address),
        expected.length,
      );
      if (!actual.equals(expected)) return false;
    }

    const codeSize = payload.code.length / 2;
    const code = api.allocateProcessMemory(handle, codeSize);
    const data = api.allocateProcessMemory(handle, payload.dataSize);
    requireDaocAddress(code);
    requireDaocAddress(code + BigInt(codeSize - 1));
    requireDaocAddress(data);
    requireDaocAddress(data + BigInt(payload.dataSize - 1));
    const codeDelta = code - BigInt(payload.codeBase);
    const dataDelta = data - BigInt(payload.dataBase);

    const verify = (address: bigint, bytes: Buffer) => {
      if (!api.readProcessMemory(handle, address, bytes.length).equals(bytes))
        throw new Error(
          `World-entry patch verification failed at 0x${address.toString(16)}.`,
        );
    };

    const bytes = relocateX86Bytes(
      payload.code,
      payload.relocations,
      codeDelta,
      dataDelta,
    );
    api.writeProcessMemory(handle, code, bytes);
    verify(code, bytes);
    for (const [offset, size, protection] of payload.regions)
      api.protectProcessMemory(handle, code + BigInt(offset), size, protection);
    // VirtualAllocEx has already zeroed the writable payload state.
    for (const hook of payload.writes) {
      const address = BigInt(hook.address);
      const jump = relocateX86Bytes(
        hook.bytes,
        hook.relocations,
        codeDelta,
        dataDelta,
      );
      api.withWritableMemory(handle, address, jump.length, () =>
        api.writeProcessMemory(handle, address, jump),
      );
      verify(address, jump);
    }
    return true;
  } finally {
    api.closeHandle(handle);
  }
}
