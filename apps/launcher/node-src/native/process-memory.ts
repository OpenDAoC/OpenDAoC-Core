import {
  ProcessAccess,
  combineAccess,
  requireAddress,
  requirePid,
  type NativeHandle,
  type Win32Api,
} from "./win32-types.ts";

export type X86Relocation = readonly [
  offset: number,
  code: number,
  data: number,
];

export function relocateX86Bytes(
  hex: string,
  relocations: readonly X86Relocation[],
  codeDelta: bigint,
  dataDelta: bigint,
): Buffer {
  const bytes = Buffer.from(hex, "hex");
  for (const [offset, code, data] of relocations) {
    const value =
      BigInt(bytes.readUInt32LE(offset)) +
      BigInt(code) * codeDelta +
      BigInt(data) * dataDelta;
    bytes.writeUInt32LE(Number(BigInt.asUintN(32, value)), offset);
  }
  return bytes;
}

export class WindowsProcessMemory {
  private readonly api: Win32Api;

  public constructor(api: Win32Api) {
    this.api = api;
  }

  withProcess<T>(
    pid: number,
    access: number,
    action: (handle: NativeHandle) => T,
  ): T {
    requirePid(pid);
    const handle = this.api.openProcess(pid, access);
    try {
      return action(handle);
    } finally {
      this.api.closeHandle(handle);
    }
  }

  read(pid: number, address: bigint, length: number): Buffer {
    requireAddress(address);
    if (!Number.isSafeInteger(length) || length < 0)
      throw new Error(`Invalid memory read length: ${length}.`);
    return this.withProcess(
      pid,
      combineAccess(
        ProcessAccess.queryInformation,
        ProcessAccess.virtualMemoryRead,
      ),
      (handle) => this.api.readProcessMemory(handle, address, length),
    );
  }

  write(pid: number, address: bigint, bytes: Uint8Array): void {
    requireAddress(address);
    if (bytes.length === 0) return;
    this.withProcess(
      pid,
      combineAccess(
        ProcessAccess.queryInformation,
        ProcessAccess.virtualMemoryOperation,
        ProcessAccess.virtualMemoryWrite,
      ),
      (handle) =>
        this.api.withWritableMemory(handle, address, bytes.length, () =>
          this.api.writeProcessMemory(handle, address, bytes),
        ),
    );
  }

  findModule(pid: number, requestedName: string): bigint {
    requirePid(pid);
    const module = this.api.enumerateModules(pid).find(
      ({ name }) =>
        name.localeCompare(requestedName, undefined, {
          sensitivity: "accent",
        }) === 0,
    );
    if (!module)
      throw new Error(`Module '${requestedName}' was not found in PID ${pid}.`);
    return module.baseAddress;
  }
}
