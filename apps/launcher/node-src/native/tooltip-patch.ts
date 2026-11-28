import { tooltipPayload as payload } from "./tooltip-payload.ts";
import {
  combineAccess,
  ProcessAccess,
  requirePid,
  type Win32Api,
} from "./win32-types.ts";

/**
 * Only for a new suspended child. The launcher must terminate when this
 * throws. Returns false, having written nothing, when the payload's fixed
 * address is already in use: x86 emulation on Windows on ARM (Parallels on
 * Apple Silicon) can reserve it. The game then keeps its stock tooltips.
 */
export function applyTooltipStartupPatch(api: Win32Api, pid: number): boolean {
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
    for (const hook of payload.hooks) {
      const expected = Buffer.from(hook.expected, "hex");
      if (
        !api
          .readProcessMemory(handle, BigInt(hook.address), expected.length)
          .equals(expected)
      )
        throw new Error(
          "Native item tooltips require a compatible game1127.dll without the old on-disk tooltip patch.",
        );
    }
    const base = BigInt(payload.base);
    let allocated: bigint | null = null;
    let allocationError: unknown = null;
    try {
      allocated = api.allocateProcessMemory(handle, payload.size, base);
    } catch (error) {
      allocationError = error;
    }
    if (allocated !== base) {
      let region: unknown = null;
      try {
        region = api.queryVirtualMemory(handle, base);
      } catch {
        // Diagnostics only.
      }
      console.warn(
        "Native tooltip patch skipped: its fixed payload address is unavailable",
        {
          base: `0x${base.toString(16)}`,
          size: payload.size,
          allocated: allocated === null ? null : `0x${allocated.toString(16)}`,
          region,
          error:
            allocationError instanceof Error
              ? allocationError.message
              : allocationError,
        },
      );
      return false;
    }
    const write = (address: bigint, hex: string) => {
      const bytes = Buffer.from(hex, "hex");
      api.withWritableMemory(handle, address, bytes.length, () =>
        api.writeProcessMemory(handle, address, bytes),
      );
      if (!api.readProcessMemory(handle, address, bytes.length).equals(bytes))
        throw new Error("Native tooltip memory verification failed.");
    };
    for (const section of payload.sections) {
      write(base + BigInt(section.rva), section.hex);
      api.protectProcessMemory(
        handle,
        base + BigInt(section.rva),
        section.size,
        section.protection,
      );
    }
    for (const hook of payload.hooks)
      write(BigInt(hook.address), hook.replacement);
    return true;
  } finally {
    api.closeHandle(handle);
  }
}
