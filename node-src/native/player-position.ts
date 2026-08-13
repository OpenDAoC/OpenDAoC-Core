import {
  ProcessAccess,
  combineAccess,
  requireDaocAddress,
  requirePid,
  type NativeHandle,
  type Win32Api,
} from "./win32-types.ts";

const MODULE_NAME = "game1127.dll";
const MIN_IMAGE_SIZE = 0x1000;
const MAX_IMAGE_SIZE = 0x1000_0000;
const PLAYER_STATE_SIGNATURE = [
  0xa1,
  null,
  null,
  null,
  null,
  0x66,
  0x8b,
  0x40,
  null,
  0x66,
  0x89,
  0x45,
  0xf4,
  0x74,
] as const;

// DAoC 1.127 build 1411 player-state layout. Coordinates are floats.
export const PLAYER_POSITION_OFFSETS = {
  heading: 0x04,
  x: 0x18,
  y: 0x64,
  z: 0x30,
} as const;

const PLAYER_STATE_READ_SIZE =
  Math.max(...Object.values(PLAYER_POSITION_OFFSETS)) + 4;

export interface PlayerPosition {
  heading: number;
  x: number;
  y: number;
  z: number;
}

function findSignature(image: Buffer): number[] {
  const matches: number[] = [];
  outer: for (
    let offset = 0;
    offset <= image.length - PLAYER_STATE_SIGNATURE.length;
    offset++
  ) {
    for (let index = 0; index < PLAYER_STATE_SIGNATURE.length; index++) {
      const expected = PLAYER_STATE_SIGNATURE[index];
      if (expected !== null && image[offset + index] !== expected)
        continue outer;
    }
    matches.push(offset);
  }
  return matches;
}

function imageSize(headers: Buffer): number {
  if (headers.length < MIN_IMAGE_SIZE || headers.readUInt16LE(0) !== 0x5a4d)
    throw new Error(`${MODULE_NAME} does not have a valid DOS header.`);
  const peOffset = headers.readUInt32LE(0x3c);
  if (
    peOffset + 0x54 > headers.length ||
    headers.readUInt32LE(peOffset) !== 0x0000_4550
  )
    throw new Error(`${MODULE_NAME} does not have a valid PE header.`);
  const size = headers.readUInt32LE(peOffset + 0x50);
  if (size < MIN_IMAGE_SIZE || size > MAX_IMAGE_SIZE)
    throw new Error(
      `Unexpected ${MODULE_NAME} image size: 0x${size.toString(16)}.`,
    );
  return size;
}

/**
 * Maintains one read-only process handle and resolves the ASLR-safe player
 * state pointer once. Create a fresh reader when the game PID changes.
 */
export class WindowsPlayerPositionReader {
  private readonly api: Win32Api;
  public readonly processId: number;
  private handle: NativeHandle | undefined;
  private playerStatePointerAddress: bigint | undefined;

  public constructor(api: Win32Api, processId: number) {
    requirePid(processId);
    this.api = api;
    this.processId = processId;
  }

  connect(): void {
    if (this.handle !== undefined) return;
    const moduleBase = this.api
      .enumerateModules(this.processId)
      .find(({ name }) => name.toLowerCase() === MODULE_NAME)?.baseAddress;
    if (moduleBase === undefined)
      throw new Error(
        `${MODULE_NAME} module base not found for PID ${this.processId}.`,
      );
    requireDaocAddress(moduleBase);

    const handle = this.api.openProcess(
      this.processId,
      combineAccess(
        ProcessAccess.queryInformation,
        ProcessAccess.virtualMemoryRead,
      ),
    );
    try {
      const headers = this.api.readProcessMemory(
        handle,
        moduleBase,
        MIN_IMAGE_SIZE,
      );
      const image = this.api.readProcessMemory(
        handle,
        moduleBase,
        imageSize(headers),
      );
      const matches = findSignature(image);
      if (matches.length !== 1)
        throw new Error(
          `Expected one ${MODULE_NAME} player-state signature, found ${matches.length}.`,
        );

      // A1 <imm32> is mov eax,[absoluteAddress]. The immediate is the global
      // variable that directly contains the current player-state pointer.
      const pointerAddress = BigInt(image.readUInt32LE(matches[0] + 1));
      requireDaocAddress(pointerAddress);
      this.handle = handle;
      this.playerStatePointerAddress = pointerAddress;
    } catch (error) {
      this.api.closeHandle(handle);
      throw error;
    }
  }

  read(): PlayerPosition | null {
    this.connect();
    const handle = this.handle!;
    const pointerAddress = this.playerStatePointerAddress!;
    const stateAddress = BigInt(
      this.api.readProcessMemory(handle, pointerAddress, 4).readUInt32LE(),
    );
    if (stateAddress === 0n) return null;
    requireDaocAddress(stateAddress);
    const state = this.api.readProcessMemory(
      handle,
      stateAddress,
      PLAYER_STATE_READ_SIZE,
    );
    const position = {
      heading: state.readUInt16LE(PLAYER_POSITION_OFFSETS.heading),
      x: state.readFloatLE(PLAYER_POSITION_OFFSETS.x),
      y: state.readFloatLE(PLAYER_POSITION_OFFSETS.y),
      z: state.readFloatLE(PLAYER_POSITION_OFFSETS.z),
    };
    if (
      !Object.values(position).every(Number.isFinite) ||
      position.heading < 0 ||
      position.heading >= 4096
    )
      throw new Error(
        `Invalid player position read from PID ${this.processId}.`,
      );
    return position;
  }

  close(): void {
    if (this.handle !== undefined) this.api.closeHandle(this.handle);
    this.handle = undefined;
    this.playerStatePointerAddress = undefined;
  }
}
