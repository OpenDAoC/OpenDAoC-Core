import assert from "node:assert/strict";
import test from "node:test";
import {
  applyInstrumentScaleStartupPatch,
  buildInstrumentScaleCode,
  INSTRUMENT_SCALE_HOOK_EXPECTED,
  INSTRUMENT_SCALE_OBJECT_TABLE,
} from "./instrument-scale-patch.ts";
import type { Win32Api } from "./win32-types.ts";

const HOOK = 0x00422889n;
const CONTINUATION = 0x00422890n;

function fixture(code = 0x38000000n) {
  const memory = new Map<bigint, Buffer>([
    [HOOK, Buffer.from(INSTRUMENT_SCALE_HOOK_EXPECTED)],
  ]);
  const writes: bigint[] = [];
  let allocations = 0;
  const api = {
    openProcess: () => 1,
    closeHandle: () => {},
    readProcessMemory: (_handle: unknown, address: bigint, length: number) => {
      const bytes = memory.get(address);
      assert.ok(bytes, `missing fixture memory at 0x${address.toString(16)}`);
      assert.equal(bytes.length, length);
      return Buffer.from(bytes);
    },
    writeProcessMemory: (
      _handle: unknown,
      address: bigint,
      bytes: Uint8Array,
    ) => {
      writes.push(address);
      memory.set(address, Buffer.from(bytes));
    },
    withWritableMemory: (
      _handle: unknown,
      _address: bigint,
      _length: number,
      action: () => unknown,
    ) => action(),
    allocateExecutableProcessMemory: () => {
      allocations++;
      return code;
    },
  } as unknown as Win32Api;
  return { api, memory, writes, allocations: () => allocations };
}

test("instrument scale startup patch preserves the original hook and relocates its jump", () => {
  const f = fixture();
  applyInstrumentScaleStartupPatch(f.api, 42);

  assert.equal(f.allocations(), 1);
  assert.deepEqual(f.writes, [0x38000000n, HOOK]);
  const stub = f.memory.get(0x38000000n)!;
  assert.equal(stub.subarray(0, 7).toString("hex"), "c745646666663f");
  assert.equal(stub[7], 0x9c); // pushfd: original mov did not change flags.
  assert.equal(
    stub.readUInt32LE(11),
    INSTRUMENT_SCALE_OBJECT_TABLE.equipmentFlagsAddress,
  );
  assert.equal(
    stub.readUInt16LE(15),
    INSTRUMENT_SCALE_OBJECT_TABLE.instrumentEquipmentFlags,
  );
  assert.equal(stub[26], 0x9d); // popfd before returning to the client.
  assert.equal(stub[27], 0x68); // absolute push/ret tail jump.
  assert.equal(stub.readUInt32LE(28), Number(CONTINUATION));
  assert.equal(stub[32], 0xc3);

  const hook = f.memory.get(HOOK)!;
  assert.equal(hook[0], 0x68);
  const destination = BigInt(hook.readUInt32LE(1));
  assert.equal(destination, 0x38000000n);
});

test("instrument scale validates the original client before allocation", () => {
  const f = fixture();
  f.memory.set(HOOK, Buffer.alloc(INSTRUMENT_SCALE_HOOK_EXPECTED.length, 0xcc));
  assert.throws(
    () => applyInstrumentScaleStartupPatch(f.api, 42),
    /unmodified compatible/,
  );
  assert.equal(f.allocations(), 0);
  assert.deepEqual(f.writes, []);
});

test("instrument scale stub keeps its rel32 target valid at another x86 address", () => {
  const code = buildInstrumentScaleCode(0x90000000n);
  assert.equal(code[0], 0xc7);
  assert.equal(code[7], 0x9c);
  assert.equal(code[26], 0x9d);
  assert.equal(code[27], 0x68);
  assert.equal(code.readUInt32LE(28), Number(CONTINUATION));
});
