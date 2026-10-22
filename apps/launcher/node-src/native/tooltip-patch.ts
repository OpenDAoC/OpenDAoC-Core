import { tooltipPayload as payload } from "./tooltip-payload.ts";
import {
  combineAccess,
  ProcessAccess,
  requirePid,
  type Win32Api,
} from "./win32-types.ts";

/** Only for a new suspended child. The launcher must terminate on failure. */
export function applyTooltipStartupPatch(api: Win32Api, pid: number): void {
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
    if (api.allocateProcessMemory(handle, payload.size, base) !== base)
      throw new Error("Native tooltip payload address is unavailable.");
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
  } finally {
    api.closeHandle(handle);
  }
}
