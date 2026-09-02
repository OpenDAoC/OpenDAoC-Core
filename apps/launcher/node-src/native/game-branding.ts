import { readFile } from "node:fs/promises";
import type { Win32Api } from "./win32-types.ts";
import { WindowsProcessMemory } from "./process-memory.ts";

const BRANDED_TITLE = "Blackthorn DAoC";
const STARTUP_ICON_ADDRESS = 0x0247b0f0n;
const STARTUP_GROUP_ADDRESS = 0x0247b998n;
const STARTUP_TITLE_ADDRESS = 0x00941540n;
const STARTUP_ICON_SIZE = 2216;
const STARTUP_GROUP_SIZE = 20;
const STARTUP_TITLE_SIZE = 73;

interface IcoEntry {
  width: number;
  height: number;
  bitsPerPixel: number;
  bytes: Buffer;
}

export function parseIcoEntries(bytes: Buffer): IcoEntry[] {
  if (
    bytes.length < 6 ||
    bytes.readUInt16LE(0) !== 0 ||
    bytes.readUInt16LE(2) !== 1
  )
    throw new Error("Game icon has an invalid ICO header.");
  const entries: IcoEntry[] = [];
  for (let index = 0; index < bytes.readUInt16LE(4); index++) {
    const directory = 6 + index * 16;
    if (directory + 16 > bytes.length)
      throw new Error("Game icon directory is truncated.");
    const size = bytes.readUInt32LE(directory + 8);
    const offset = bytes.readUInt32LE(directory + 12);
    if (offset + size > bytes.length)
      throw new Error("Game icon image is truncated.");
    entries.push({
      width: bytes[directory] || 256,
      height: bytes[directory + 1] || 256,
      bitsPerPixel: bytes.readUInt16LE(directory + 6),
      bytes: bytes.subarray(offset, offset + size),
    });
  }
  return entries;
}

function startupIcon(entries: IcoEntry[]): IcoEntry | undefined {
  const candidates = entries
    .filter((entry) => entry.bytes.length <= STARTUP_ICON_SIZE)
    .sort(
      (left, right) =>
        right.width * right.height - left.width * left.height ||
        right.bitsPerPixel - left.bitsPerPixel,
    );
  return candidates[0];
}

function padded(bytes: Uint8Array, length: number): Buffer {
  if (bytes.length > length)
    throw new Error(`Branding payload ${bytes.length} exceeds slot ${length}.`);
  const result = Buffer.alloc(length);
  Buffer.from(bytes).copy(result);
  return result;
}

export async function applyGameStartupBranding(
  api: Win32Api,
  processId: number,
  iconPath: string,
): Promise<void> {
  const memory = new WindowsProcessMemory(api);
  const entry = startupIcon(parseIcoEntries(await readFile(iconPath)));
  if (entry) {
    const group = Buffer.alloc(STARTUP_GROUP_SIZE);
    group.writeUInt16LE(1, 2);
    group.writeUInt16LE(1, 4);
    group[6] = entry.width === 256 ? 0 : entry.width;
    group[7] = entry.height === 256 ? 0 : entry.height;
    group.writeUInt16LE(1, 10);
    group.writeUInt16LE(entry.bitsPerPixel, 12);
    group.writeUInt32LE(entry.bytes.length, 14);
    group.writeUInt16LE(1, 18);
    memory.write(
      processId,
      STARTUP_ICON_ADDRESS,
      padded(entry.bytes, STARTUP_ICON_SIZE),
    );
    memory.write(processId, STARTUP_GROUP_ADDRESS, group);
  }
  memory.write(
    processId,
    STARTUP_TITLE_ADDRESS,
    padded(Buffer.from(BRANDED_TITLE, "latin1"), STARTUP_TITLE_SIZE),
  );
}

export async function applyLiveGameBranding(
  api: Win32Api,
  processId: number,
  iconPath: string,
  options: { timeoutMs?: number; pollMs?: number } = {},
): Promise<void> {
  const deadline = Date.now() + (options.timeoutMs ?? 10_000);
  do {
    const hwnd = api.findTopLevelWindow(processId);
    if (hwnd !== null) {
      api.setWindowIconFromFile(hwnd, iconPath);
      api.setWindowTitle(hwnd, BRANDED_TITLE);
      return;
    }
    await new Promise((resolve) => setTimeout(resolve, options.pollMs ?? 50));
  } while (Date.now() < deadline);
  throw new Error(`No visible game window found for PID ${processId}.`);
}
