import assert from "node:assert/strict";
import test from "node:test";
import { drawDistancePayload as payload } from "./draw-distance-payload.ts";
import { tooltipPayload } from "./tooltip-payload.ts";
import {
  applyDrawDistanceStartupPatch,
  relocateDrawDistanceBytes,
} from "./draw-distance-patch.ts";
import { launchWindowsGameSuspended } from "./windows-game-launch.ts";
import type { Win32Api } from "./win32-types.ts";

function fixture(code = 0x38000000n, data = 0x39000000n) {
  const memory = new Map(
    payload.writes.map((w) => [
      BigInt(w.address),
      Buffer.from(w.expected, "hex"),
    ]),
  );
  const writes: bigint[] = [];
  let allocations = 0,
    closed = 0;
  const api = {
    openProcess: () => 1,
    closeHandle: () => {
      closed++;
    },
    readProcessMemory: (_h: unknown, address: bigint, size: number) => {
      assert.equal(memory.get(address)?.length, size);
      return Buffer.from(memory.get(address)!);
    },
    writeProcessMemory: (_h: unknown, address: bigint, bytes: Uint8Array) => {
      writes.push(address);
      memory.set(address, Buffer.from(bytes));
    },
    withWritableMemory: (
      _h: unknown,
      _a: bigint,
      _n: number,
      action: () => unknown,
    ) => action(),
    allocateProcessMemory: () => {
      allocations++;
      return data;
    },
    allocateExecutableProcessMemory: () => {
      allocations++;
      return code;
    },
  } as unknown as Win32Api;
  return {
    api,
    memory,
    writes,
    allocations: () => allocations,
    closed: () => closed,
  };
}

test("draw distance validates all sites before allocations or writes", () => {
  const f = fixture();
  const last = payload.writes.at(-1)!;
  f.memory.set(
    BigInt(last.address),
    Buffer.alloc(last.expected.length / 2, 0xcc),
  );
  assert.throws(
    () => applyDrawDistanceStartupPatch(f.api, 42),
    /unmodified compatible/,
  );
  assert.equal(f.allocations(), 0);
  assert.deepEqual(f.writes, []);
  assert.equal(f.closed(), 1);
});

test("draw distance initializes private allocations before installing hooks", () => {
  assert.equal(
    payload.sourceSha256,
    "1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb",
  );
  for (const [code, data] of [
    [0x38000000n, 0x39000000n],
    [0x90000000n, 0xa0000000n],
  ]) {
    const f = fixture(code, data);
    applyDrawDistanceStartupPatch(f.api, 42);
    assert.deepEqual(f.writes.slice(0, 2), [data, code]);
    assert.equal(f.writes.length, payload.writes.length + 2);
    assert.equal(
      f.memory.get(data)!.every((byte) => byte === 0),
      true,
    );
    // Original setter hook must jump to the freshly allocated code, not
    // the offline DLL section or an address in the launcher process.
    const hook = f.memory.get(0x4516b6n)!;
    const destination = BigInt.asUintN(
      32,
      0x4516bbn + BigInt(hook.readInt32LE(1)),
    );
    assert.ok(
      destination >= code &&
        destination < code + BigInt(payload.code.length / 2),
    );
    // Fixture array constructor points into the separate writable allocation.
    const constructor = f.memory.get(0x7971b3n)!;
    const pool = BigInt(constructor.readUInt32LE(1));
    assert.ok(pool >= data && pool < data + BigInt(payload.dataSize));
    // Class-1 trees use a second relocated instance array; its constructor
    // must receive the expanded count and this process's writable allocation.
    const treeCount = f.memory.get(0x797a0an)!;
    const treeConstructor = f.memory.get(0x797a11n)!;
    assert.equal(treeCount.readUInt32LE(1), 32768);
    const treePool = BigInt(treeConstructor.readUInt32LE(1));
    assert.ok(treePool >= data && treePool < data + BigInt(payload.dataSize));
    // Verify the scheduler, consumer commit/retry, and fixture-allocation
    // hooks all target this process's relocated executable payload.
    for (const address of [
      0x48ff66n,
      0x48ffb1n,
      0x48ffdcn,
      0x496eebn,
      0x496feen,
    ]) {
      const bytes = f.memory.get(address)!;
      assert.equal(bytes[0], 0xe9);
      const target = BigInt.asUintN(
        32,
        address + 5n + BigInt(bytes.readInt32LE(1)),
      );
      assert.ok(
        target >= code && target < code + BigInt(payload.code.length / 2),
      );
    }
    assert.equal(f.closed(), 1);
    assert.throws(
      () => applyDrawDistanceStartupPatch(f.api, 42),
      /unmodified compatible/,
    );
  }
});

test("draw distance rejects addresses above x86 and read-back corruption", () => {
  const wide = fixture(0x100000000n);
  assert.throws(() => applyDrawDistanceStartupPatch(wide.api, 42), /32-bit/);
  assert.equal(wide.writes.length, 0);
  const broken = fixture();
  broken.api.writeProcessMemory = (_handle, address, bytes) => {
    broken.memory.set(address, Buffer.alloc(bytes.length, 0xcc));
  };
  assert.throws(
    () => applyDrawDistanceStartupPatch(broken.api, 42),
    /verification failed/,
  );
  assert.equal(broken.closed(), 1);
});

test("draw distance relocation preserves bytes at original assembly bases", () => {
  assert.equal(
    relocateDrawDistanceBytes(
      payload.code,
      payload.relocations,
      BigInt(payload.codeBase),
      BigInt(payload.dataBase),
    ).toString("hex"),
    payload.code,
  );
});

test("a failed draw distance startup terminates the suspended child without resuming", async () => {
  const f = fixture();
  for (const hook of tooltipPayload.hooks)
    f.memory.set(BigInt(hook.address), Buffer.from(hook.expected, "hex"));
  f.api.allocateProcessMemory = (_handle, _size, address) => {
    assert.equal(address, BigInt(tooltipPayload.base));
    return address!;
  };
  f.api.protectProcessMemory = () => 0x04;
  const first = payload.writes[0];
  f.memory.set(
    BigInt(first.address),
    Buffer.alloc(first.expected.length / 2, 0xcc),
  );
  let resumed = false,
    terminated = false;
  f.api.createSuspendedProcess = () => ({
    processId: 42,
    processHandle: 2,
    threadHandle: 3,
  });
  f.api.resumeThread = () => {
    resumed = true;
  };
  f.api.terminateProcess = () => {
    terminated = true;
  };
  const old = process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH;
  delete process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH;
  try {
    await assert.rejects(
      launchWindowsGameSuspended(f.api, {
        gamePath: "C:\\game1127.dll",
        ip: "127.0.0.1",
        port: 10300,
        account: "test",
        password: "test",
        iconPath: "",
      }),
      /unmodified compatible/,
    );
  } finally {
    if (old === undefined)
      delete process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH;
    else process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH = old;
  }
  assert.equal(terminated, true);
  assert.equal(resumed, false);
});
