import assert from "node:assert/strict";
import test from "node:test";
import { applyWorldEntryAcceleration } from "./world-entry-acceleration.ts";
import { worldEntryPayload as payload } from "./world-entry-payload.ts";
import type { Win32Api } from "./win32-types.ts";

function fixture() {
  const code = 0x81000000n;
  const data = 0x82000000n;
  const memory = new Map(
    payload.writes.map((hook) => [
      BigInt(hook.address),
      Buffer.from(hook.expected, "hex"),
    ]),
  );
  const events: Array<readonly [string, bigint, number?]> = [];
  let allocations = 0;
  let closes = 0;
  const api = {
    openProcess: () => 1,
    closeHandle: () => {
      closes++;
    },
    readProcessMemory: (_handle: unknown, address: bigint, size: number) => {
      const bytes = memory.get(address);
      assert.equal(bytes?.length, size);
      return Buffer.from(bytes!);
    },
    allocateProcessMemory: () => (allocations++ === 0 ? code : data),
    writeProcessMemory: (_handle: unknown, address: bigint, bytes: Buffer) => {
      events.push(["write", address]);
      memory.set(address, Buffer.from(bytes));
    },
    withWritableMemory: (
      _handle: unknown,
      _address: bigint,
      _length: number,
      write: () => void,
    ) => write(),
    protectProcessMemory: (
      _handle: unknown,
      address: bigint,
      _size: number,
      protection: number,
    ) => events.push(["protect", address, protection]),
  } as unknown as Win32Api;
  return {
    api,
    code,
    data,
    memory,
    events,
    allocations: () => allocations,
    closes: () => closes,
  };
}

test("world-entry acceleration validates all hook sites before writing", () => {
  const f = fixture();
  const address = BigInt(payload.writes.at(-1)!.address);
  f.memory.get(address)![4] ^= 1;
  assert.equal(applyWorldEntryAcceleration(f.api, 42), false);
  assert.equal(f.allocations(), 0);
  assert.equal(f.closes(), 1);
  assert.deepEqual(f.events, []);
});

test("world-entry hooks target relocated executable sections after page protections", () => {
  const f = fixture();
  assert.equal(applyWorldEntryAcceleration(f.api, 42), true);
  assert.equal(f.allocations(), 2);
  assert.equal(f.closes(), 1);
  assert.deepEqual(f.events, [
    ["write", f.code],
    ...payload.regions.map(([offset, , protection]) => [
      "protect",
      f.code + BigInt(offset),
      protection,
    ]),
    ...payload.writes.map(({ address }) => ["write", BigInt(address)]),
  ]);
  for (const hook of payload.writes) {
    const address = BigInt(hook.address);
    const call = f.memory.get(address)!;
    assert.equal(call[0], 0xe8);
    const target = BigInt.asUintN(
      32,
      address + 5n + BigInt(call.readInt32LE(1)),
    );
    const originalTarget =
      address + 5n + BigInt(Buffer.from(hook.bytes, "hex").readInt32LE(1));
    assert.equal(target, f.code + originalTarget - BigInt(payload.codeBase));
  }
});
