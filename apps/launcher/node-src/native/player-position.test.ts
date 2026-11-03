import assert from "node:assert/strict";
import test from "node:test";
import {
  PLAYER_POSITION_OFFSETS,
  WindowsPlayerPositionReader,
} from "./player-position.ts";
import type { NativeHandle, Win32Api } from "./win32-types.ts";

const MODULE_BASE = 0x0040_0000n;
const MODULE_SIZE = 0x3000;
const POINTER_ADDRESS = 0x0104_a7fcn;
const STATE_ADDRESS = 0x04a1_0188n;

function fixtureApi(signatureOffset = 0x500): {
  api: Win32Api;
  closed: NativeHandle[];
  reads: number[];
} {
  const image = Buffer.alloc(MODULE_SIZE);
  image.writeUInt16LE(0x5a4d, 0);
  image.writeUInt32LE(0x80, 0x3c);
  image.writeUInt32LE(0x0000_4550, 0x80);
  image.writeUInt32LE(MODULE_SIZE, 0x80 + 0x50);
  Buffer.from("a1fca70401668b4004668945f474", "hex").copy(
    image,
    signatureOffset,
  );
  const reads: number[] = [];

  const statePointer = Buffer.alloc(4);
  statePointer.writeUInt32LE(Number(STATE_ADDRESS));
  const state = Buffer.alloc(0x68);
  state.writeUInt16LE(3273, PLAYER_POSITION_OFFSETS.heading);
  state.writeFloatLE(642204, PLAYER_POSITION_OFFSETS.x);
  state.writeFloatLE(307192.28125, PLAYER_POSITION_OFFSETS.y);
  state.writeFloatLE(2946.125, PLAYER_POSITION_OFFSETS.z);
  const closed: NativeHandle[] = [];
  const handle = { id: 1 };

  const read = (address: bigint, length: number) => {
    if (
      address >= MODULE_BASE &&
      address + BigInt(length) <= MODULE_BASE + BigInt(image.length)
    )
      return Buffer.from(
        image.subarray(
          Number(address - MODULE_BASE),
          Number(address - MODULE_BASE) + length,
        ),
      );
    if (address === POINTER_ADDRESS && length === 4)
      return Buffer.from(statePointer);
    if (address === STATE_ADDRESS && length === state.length)
      return Buffer.from(state);
    throw new Error(
      `Unexpected read at 0x${address.toString(16)} (${length}).`,
    );
  };

  return {
    closed,
    reads,
    api: {
      enumerateModules: () => [
        { name: "game1127.dll", baseAddress: MODULE_BASE },
      ],
      openProcess: () => handle,
      closeHandle: (value: NativeHandle) => void closed.push(value),
      readProcessMemory: (
        _handle: NativeHandle,
        address: bigint,
        length: number,
      ) => {
        reads.push(length);
        return read(address, length);
      },
    } as unknown as Win32Api,
  };
}

const EXPECTED_POSITION = {
  heading: 3273,
  x: 642204,
  y: 307192.28125,
  z: 2946.125,
};

test("resolves the player state signature and reads build 1411 coordinates", () => {
  const { api, closed } = fixtureApi();
  const reader = new WindowsPlayerPositionReader(api, 158240);

  assert.deepEqual(reader.read(), {
    heading: 3273,
    x: 642204,
    y: 307192.28125,
    z: 2946.125,
  });
  assert.deepEqual(reader.read(), {
    heading: 3273,
    x: 642204,
    y: 307192.28125,
    z: 2946.125,
  });
  assert.equal(closed.length, 0);

  reader.close();
  assert.equal(closed.length, 1);
});

test("attaching again does not scan the whole image a second time", () => {
  // Attach once so the offset is remembered, whatever any earlier attach left.
  new WindowsPlayerPositionReader(fixtureApi().api, 158240).read();

  const second = fixtureApi();
  assert.deepEqual(
    new WindowsPlayerPositionReader(second.api, 158240).read(),
    EXPECTED_POSITION,
  );
  assert.equal(second.reads.includes(MODULE_SIZE), false);
});

test("scans again when the game is not laid out as it was remembered", () => {
  new WindowsPlayerPositionReader(fixtureApi(0x500).api, 158240).read();

  // Same image size, signature somewhere else: the remembered offset no longer
  // holds it, so trusting it would read the player state through whatever those
  // bytes happen to be.
  const moved = fixtureApi(0x900);
  assert.deepEqual(
    new WindowsPlayerPositionReader(moved.api, 158240).read(),
    EXPECTED_POSITION,
  );
  assert.ok(moved.reads.includes(MODULE_SIZE));
});
