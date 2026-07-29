import {
  ProcessAccess,
  combineAccess,
  requireDaocAddress,
  requirePid,
  type NativeHandle,
  type Win32Api,
} from "./win32-types.ts";

export type ChatTextEncoding = "latin1" | "utf16";
export interface MsvcStringInfo32 {
  bufferAddress: bigint;
  length: number;
  capacity: number;
  stringObjectAddress: bigint;
}
export interface ChatInputTextAddress {
  address: number;
  addressHex: string;
  encoding: ChatTextEncoding;
  currentText: string;
  adapterAddress: number | null;
  adapterAddressHex: string | null;
}

const TEXT_ADAPTER_STRING_OFFSET = 0x8n;
const TEXT_ADAPTER_VTABLE = 0x00952154;
const TEXT_ADAPTER_OBJECT_SIZE = 0x24;
const CHAT_ENTRY_ADAPTER_FIELD_OFFSET = 0x994;
const UI_ROOT_SCAN_BYTES = 0x1200;
const MIN_UI_ROOT_TEXT_ADAPTER_POINTERS = 40;
const MAX_32_BIT_USER_ADDRESS = 0x7fff0000n;
const MAX_CHUNK_BYTES = 1024 * 1024;
const MEM_COMMIT = 0x1000;
const PAGE_GUARD = 0x100;
const PAGE_NOACCESS = 0x01;
const READABLE_PROTECTIONS = new Set([0x02, 0x04, 0x08, 0x20, 0x40, 0x80]);

function findUtf16Terminator(bytes: Buffer): number {
  for (let index = 0; index + 1 < bytes.length; index += 2)
    if (bytes[index] === 0 && bytes[index + 1] === 0) return index;
  return -1;
}

function decode(bytes: Buffer, encoding: ChatTextEncoding): string {
  const terminator =
    encoding === "utf16" ? findUtf16Terminator(bytes) : bytes.indexOf(0);
  return bytes
    .subarray(0, terminator < 0 ? bytes.length : terminator)
    .toString(encoding === "utf16" ? "utf16le" : "latin1");
}

export class WindowsChatInput {
  private readonly api: Win32Api;

  public constructor(api: Win32Api) {
    this.api = api;
  }

  readText(
    pid: number,
    address: bigint,
    encoding: ChatTextEncoding,
    maxChars = 256,
  ): string {
    requirePid(pid);
    requireDaocAddress(address);
    if (!Number.isInteger(maxChars) || maxChars < 1 || maxChars > 4096)
      throw new Error("Chat maxChars must be between 1 and 4096.");
    const bytesPerCharacter = encoding === "utf16" ? 2 : 1;
    return this.withReadable(pid, (handle) =>
      decode(
        this.api.readProcessMemory(
          handle,
          address,
          maxChars * bytesPerCharacter,
        ),
        encoding,
      ),
    );
  }

  writeText(
    pid: number,
    address: bigint,
    text: string,
    encoding: ChatTextEncoding,
    capacityChars: number,
  ): void {
    requirePid(pid);
    requireDaocAddress(address);
    if (
      !Number.isInteger(capacityChars) ||
      capacityChars < 1 ||
      capacityChars > 0x10000
    )
      throw new Error("Chat capacity must be between 1 and 65536 characters.");
    const encoded = Buffer.from(
      text,
      encoding === "utf16" ? "utf16le" : "latin1",
    );
    const bytes = Buffer.concat([
      encoded,
      Buffer.alloc(encoding === "utf16" ? 2 : 1),
    ]);
    const capacityBytes = capacityChars * (encoding === "utf16" ? 2 : 1);
    if (bytes.length > capacityBytes)
      throw new Error(
        `Chat text requires ${bytes.length} bytes but capacity is ${capacityBytes}.`,
      );
    this.withWritable(pid, address, bytes);
  }

  readAdapterStringInfo(pid: number, adapterAddress: bigint): MsvcStringInfo32 {
    requirePid(pid);
    return this.withReadable(pid, (handle) =>
      this.readAdapterStringInfoHandle(handle, adapterAddress),
    );
  }

  readAdapterText(pid: number, adapterAddress: bigint, maxChars = 256): string {
    requirePid(pid);
    return this.withReadable(pid, (handle) => {
      const info = this.readAdapterStringInfoHandle(handle, adapterAddress);
      return info.length === 0
        ? ""
        : this.api
            .readProcessMemory(
              handle,
              info.bufferAddress,
              Math.min(info.length, maxChars),
            )
            .toString("latin1");
    });
  }

  /** Writes an existing MSVC std::string buffer and updates its 32-bit length field. */
  writeAdapterText(pid: number, adapterAddress: bigint, text: string): void {
    requirePid(pid);
    const access = combineAccess(
      ProcessAccess.queryInformation,
      ProcessAccess.virtualMemoryRead,
      ProcessAccess.virtualMemoryOperation,
      ProcessAccess.virtualMemoryWrite,
    );
    const handle = this.api.openProcess(pid, access);
    try {
      const info = this.readAdapterStringInfoHandle(handle, adapterAddress);
      const encoded = Buffer.from(text, "latin1");
      if (encoded.length > info.capacity)
        throw new Error(
          `Chat text length ${encoded.length} exceeds adapter capacity ${info.capacity}.`,
        );
      this.writeHandle(
        handle,
        info.bufferAddress,
        Buffer.concat([encoded, Buffer.from([0])]),
      );
      const length = Buffer.alloc(4);
      length.writeUInt32LE(encoded.length);
      this.writeHandle(handle, info.stringObjectAddress + 0x14n, length);
    } finally {
      this.api.closeHandle(handle);
    }
  }

  findTextAddress(pid: number, probe: string): ChatInputTextAddress | null {
    requirePid(pid);
    if (!probe) return null;
    const latin1 = Buffer.from(
      [...probe]
        .map((character) =>
          character.codePointAt(0)! <= 0xff ? character : "?",
        )
        .join(""),
      "latin1",
    );
    const needles: { encoding: ChatTextEncoding; bytes: Buffer }[] = [
      { encoding: "utf16", bytes: Buffer.from(probe, "utf16le") },
      { encoding: "latin1", bytes: latin1 },
    ];
    return this.withReadable(pid, (handle) => {
      const matches: ChatInputTextAddress[] = [];
      this.scanReadableMemory(
        handle,
        Math.max(...needles.map(({ bytes }) => bytes.length)) - 1,
        (bytes, base) => {
          for (const needle of needles) {
            let offset = -1;
            while ((offset = bytes.indexOf(needle.bytes, offset + 1)) >= 0) {
              const address = base + BigInt(offset);
              let currentText = "";
              try {
                currentText = decode(
                  this.api.readProcessMemory(
                    handle,
                    address,
                    256 * (needle.encoding === "utf16" ? 2 : 1),
                  ),
                  needle.encoding,
                );
              } catch {}
              matches.push({
                address: Number(address),
                addressHex: `0x${address.toString(16).toUpperCase()}`,
                encoding: needle.encoding,
                currentText,
                adapterAddress: null,
                adapterAddressHex: null,
              });
            }
          }
        },
      );
      matches.sort((a, b) =>
        a.encoding === b.encoding
          ? a.address - b.address
          : a.encoding === "utf16"
            ? -1
            : 1,
      );
      return matches[0] ?? null;
    });
  }

  getTextAddress(pid: number): ChatInputTextAddress | null {
    requirePid(pid);
    return this.withReadable(pid, (handle) => {
      const adapterAddress = this.findChatEntryTextAdapter(handle);
      if (adapterAddress === null) return null;
      const info = this.readAdapterStringInfoHandle(handle, adapterAddress);
      const currentText = info.length
        ? this.api
            .readProcessMemory(
              handle,
              info.bufferAddress,
              Math.min(info.length, 256),
            )
            .toString("latin1")
        : "";
      return {
        address: Number(info.bufferAddress),
        addressHex: `0x${info.bufferAddress.toString(16).toUpperCase()}`,
        encoding: "latin1",
        currentText,
        adapterAddress: Number(adapterAddress),
        adapterAddressHex: `0x${adapterAddress.toString(16).toUpperCase()}`,
      };
    });
  }

  getTopY(pid: number): number | null {
    requirePid(pid);
    return this.withReadable(pid, (handle) => {
      const candidates: { x: number; y: number }[] = [];
      this.scanReadableMemory(handle, 47, (bytes) => {
        for (let offset = 0; offset + 48 <= bytes.length; offset += 4) {
          const x = bytes.readInt32LE(offset);
          const y = bytes.readInt32LE(offset + 4);
          if (
            bytes.readInt32LE(offset + 16) === 350 &&
            bytes.readInt32LE(offset + 20) === 200 &&
            bytes.readInt32LE(offset + 40) === 312 &&
            x >= -100 &&
            x <= 4000 &&
            y >= -100 &&
            y <= 4000 &&
            bytes.readInt32LE(offset + 8) >= 300 &&
            bytes.readInt32LE(offset + 8) <= 2000 &&
            bytes.readInt32LE(offset + 12) >= 80 &&
            bytes.readInt32LE(offset + 12) <= 800
          )
            candidates.push({ x, y });
        }
      });
      candidates.sort((a, b) => a.y - b.y || a.x - b.x);
      return candidates[0]?.y ?? null;
    });
  }

  private findChatEntryTextAdapter(handle: NativeHandle): bigint | null {
    const adapters = new Set<number>();
    const vtable = Buffer.alloc(4);
    vtable.writeUInt32LE(TEXT_ADAPTER_VTABLE);
    this.scanReadableMemory(
      handle,
      TEXT_ADAPTER_OBJECT_SIZE - 1,
      (bytes, base) => {
        let offset = -1;
        while ((offset = bytes.indexOf(vtable, offset + 1)) >= 0) {
          const address = base + BigInt(offset);
          if (address < 0x01000000n || address % 4n !== 0n) continue;
          try {
            this.readAdapterStringInfoHandle(handle, address);
            adapters.add(Number(address));
          } catch {}
        }
      },
    );
    if (adapters.size === 0) return null;
    let best: { address: number; score: number } | null = null;
    this.scanReadableMemory(handle, UI_ROOT_SCAN_BYTES - 1, (bytes) => {
      for (
        let offset = 0;
        offset + UI_ROOT_SCAN_BYTES <= bytes.length;
        offset += 4
      ) {
        const address = bytes.readUInt32LE(
          offset + CHAT_ENTRY_ADAPTER_FIELD_OFFSET,
        );
        if (!adapters.has(address)) continue;
        let score = 0;
        for (
          let pointerOffset = offset;
          pointerOffset + 4 <= offset + UI_ROOT_SCAN_BYTES;
          pointerOffset += 4
        )
          if (adapters.has(bytes.readUInt32LE(pointerOffset))) score++;
        if (
          score >= MIN_UI_ROOT_TEXT_ADAPTER_POINTERS &&
          (!best || score > best.score)
        )
          best = { address, score };
      }
    });
    return best ? BigInt((best as { address: number }).address) : null;
  }

  private readAdapterStringInfoHandle(
    handle: NativeHandle,
    adapterAddress: bigint,
  ): MsvcStringInfo32 {
    requireDaocAddress(adapterAddress);
    const stringObjectAddress = adapterAddress + TEXT_ADAPTER_STRING_OFFSET;
    const object = this.api.readProcessMemory(
      handle,
      stringObjectAddress,
      0x1c,
    );
    const length = object.readUInt32LE(0x14);
    const capacity = object.readUInt32LE(0x18);
    if (length > capacity || capacity > 0x10000)
      throw new Error(
        `Invalid MSVC string metadata: length=${length}, capacity=${capacity}.`,
      );
    const bufferAddress =
      capacity < 16 ? stringObjectAddress + 4n : BigInt(object.readUInt32LE(4));
    requireDaocAddress(bufferAddress);
    return { bufferAddress, length, capacity, stringObjectAddress };
  }

  private scanReadableMemory(
    handle: NativeHandle,
    overlap: number,
    visit: (bytes: Buffer, baseAddress: bigint) => void,
  ): void {
    let cursor = 0x10000n;
    while (cursor < MAX_32_BIT_USER_ADDRESS) {
      const region = this.api.queryVirtualMemory(handle, cursor);
      if (!region) {
        cursor += 0x1000n;
        continue;
      }
      const regionEnd = region.baseAddress + region.size;
      if (
        region.size > 0n &&
        region.state === MEM_COMMIT &&
        (region.protection & (PAGE_GUARD | PAGE_NOACCESS)) === 0 &&
        READABLE_PROTECTIONS.has(region.protection & 0xff)
      ) {
        let address = region.baseAddress;
        let carry = Buffer.alloc(0);
        while (address < regionEnd && address < MAX_32_BIT_USER_ADDRESS) {
          const requested = Number(
            [
              BigInt(MAX_CHUNK_BYTES),
              regionEnd - address,
              MAX_32_BIT_USER_ADDRESS - address,
            ].reduce((smallest, value) =>
              value < smallest ? value : smallest,
            ),
          );
          if (requested <= 0) break;
          try {
            const chunk = this.api.readProcessMemory(
              handle,
              address,
              requested,
            );
            const combined = Buffer.concat([carry, chunk]);
            visit(combined, address - BigInt(carry.length));
            carry = combined.subarray(Math.max(0, combined.length - overlap));
          } catch {
            carry = Buffer.alloc(0);
          }
          address += BigInt(requested);
        }
      }
      cursor = regionEnd > cursor ? regionEnd : cursor + 0x1000n;
    }
  }

  private withReadable<T>(pid: number, action: (handle: NativeHandle) => T): T {
    const handle = this.api.openProcess(
      pid,
      combineAccess(
        ProcessAccess.queryInformation,
        ProcessAccess.virtualMemoryRead,
      ),
    );
    try {
      return action(handle);
    } finally {
      this.api.closeHandle(handle);
    }
  }

  private withWritable(pid: number, address: bigint, bytes: Buffer): void {
    const handle = this.api.openProcess(
      pid,
      combineAccess(
        ProcessAccess.queryInformation,
        ProcessAccess.virtualMemoryOperation,
        ProcessAccess.virtualMemoryWrite,
      ),
    );
    try {
      this.writeHandle(handle, address, bytes);
    } finally {
      this.api.closeHandle(handle);
    }
  }

  private writeHandle(
    handle: NativeHandle,
    address: bigint,
    bytes: Buffer,
  ): void {
    this.api.withWritableMemory(handle, address, bytes.length, () =>
      this.api.writeProcessMemory(handle, address, bytes),
    );
  }
}
