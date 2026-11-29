import assert from "node:assert/strict";
import test from "node:test";
import { tooltipPayload as payload } from "./tooltip-payload.ts";
import { drawDistancePayload } from "./draw-distance-payload.ts";
import { applyTooltipStartupPatch } from "./tooltip-patch.ts";
import { launchWindowsGameSuspended } from "./windows-game-launch.ts";
import type { Win32Api } from "./win32-types.ts";

function fixture() {
  const memory = new Map(
    payload.hooks.map((h) => [
      BigInt(h.address),
      Buffer.from(h.expected, "hex"),
    ]),
  );
  const writes: bigint[] = [],
    protections: number[] = [];
  let allocated = 0,
    closed = 0;
  const api = {
    openProcess: () => 1,
    closeHandle: () => {
      closed++;
    },
    readProcessMemory: (_h: unknown, a: bigint, n: number) => {
      assert.equal(memory.get(a)?.length, n);
      return Buffer.from(memory.get(a)!);
    },
    writeProcessMemory: (_h: unknown, a: bigint, b: Buffer) => {
      writes.push(a);
      memory.set(a, Buffer.from(b));
    },
    withWritableMemory: (_h: unknown, _a: bigint, _n: number, f: () => void) =>
      f(),
    allocateProcessMemory: (_h: unknown, n: number, a: bigint) => {
      assert.equal(n, payload.size);
      assert.equal(a, BigInt(payload.base));
      allocated++;
      return a;
    },
    protectProcessMemory: (_h: unknown, _a: bigint, _n: number, p: number) => {
      protections.push(p);
    },
    queryVirtualMemory: () => null,
  } as unknown as Win32Api;
  return {
    api,
    memory,
    writes,
    protections,
    allocated: () => allocated,
    closed: () => closed,
  };
}
test("startup reserves tooltip memory before relocatable draw-distance allocations", async () => {
  const f = fixture();
  for (const write of drawDistancePayload.writes)
    f.memory.set(BigInt(write.address), Buffer.from(write.expected, "hex"));
  let drawDistanceReached = false;
  f.api.createSuspendedProcess = () => ({
    processId: 42,
    processHandle: 2,
    threadHandle: 3,
  });
  f.api.terminateProcess = () => {};
  f.api.allocateExecutableProcessMemory = () => {
    drawDistanceReached = true;
    assert.equal(f.allocated(), 1, "tooltip address must already be reserved");
    throw new Error("stop after allocation ordering check");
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
      /stop after allocation ordering check/,
    );
    assert.equal(drawDistanceReached, true);
  } finally {
    if (old === undefined)
      delete process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH;
    else process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH = old;
  }
});
test("tooltip sections precede hooks and use final non-RWX protections", () => {
  const f = fixture();
  assert.equal(applyTooltipStartupPatch(f.api, 42), true);
  assert.deepEqual(
    f.writes.slice(-payload.hooks.length),
    payload.hooks.map((h) => BigInt(h.address)),
  );
  assert.deepEqual(
    f.protections,
    payload.sections.map((s) => s.protection),
  );
  assert.ok(f.protections.every((p) => Number(p) !== 0x40));
  assert.equal(f.closed(), 1);
  assert.throws(() => applyTooltipStartupPatch(f.api, 42), /old on-disk/);
  assert.equal(f.allocated(), 1);
});
test("tooltip mismatch fails before allocation and writes", () => {
  const f = fixture();
  f.memory.set(BigInt(payload.hooks[0].address), Buffer.alloc(5));
  assert.throws(() => applyTooltipStartupPatch(f.api, 42), /old on-disk/);
  assert.equal(f.allocated(), 0);
  assert.equal(f.writes.length, 0);
  assert.equal(f.closed(), 1);
});
test("failed tooltip verification never installs hooks", () => {
  const f = fixture();
  f.api.writeProcessMemory = () => {};
  assert.throws(() => applyTooltipStartupPatch(f.api, 42));
  for (const h of payload.hooks)
    assert.equal(f.memory.get(BigInt(h.address))!.toString("hex"), h.expected);
  assert.equal(f.closed(), 1);
});
test("an unavailable tooltip address skips the patch without writes", () => {
  // Windows on ARM x86 emulation can hold the fixed base: VirtualAllocEx
  // fails with ERROR_INVALID_ADDRESS (487).
  for (const allocate of [
    () => 0x3000000n,
    () => {
      throw new Error("VirtualAllocEx failed with Win32 error 487.");
    },
  ]) {
    const f = fixture();
    f.api.allocateProcessMemory = allocate;
    const warn = console.warn;
    console.warn = () => {};
    try {
      assert.equal(applyTooltipStartupPatch(f.api, 42), false);
    } finally {
      console.warn = warn;
    }
    assert.deepEqual(f.writes, []);
    assert.equal(f.closed(), 1);
  }
});
test("an unavailable tooltip address still launches the game", async () => {
  const f = fixture();
  f.api.allocateProcessMemory = () => {
    throw new Error("VirtualAllocEx failed with Win32 error 487.");
  };
  let drawDistanceReached = false;
  f.api.createSuspendedProcess = () => ({
    processId: 42,
    processHandle: 2,
    threadHandle: 3,
  });
  f.api.terminateProcess = () => {};
  f.api.allocateExecutableProcessMemory = () => {
    drawDistanceReached = true;
    throw new Error("stop after tooltip fallback");
  };
  for (const write of drawDistancePayload.writes)
    f.memory.set(BigInt(write.address), Buffer.from(write.expected, "hex"));
  const old = process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH;
  delete process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH;
  const warn = console.warn;
  console.warn = () => {};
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
      /stop after tooltip fallback/,
    );
    assert.equal(drawDistanceReached, true);
  } finally {
    console.warn = warn;
    if (old === undefined)
      delete process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH;
    else process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH = old;
  }
});
test("tooltip startup failure terminates child without resuming", async () => {
  const f = fixture();
  let resumed = false,
    terminated = false;
  f.memory.set(BigInt(payload.hooks[0].address), Buffer.alloc(5));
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
  process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH = "1";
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
      /old on-disk/,
    );
  } finally {
    if (old === undefined)
      delete process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH;
    else process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH = old;
  }
  assert.equal(resumed, false);
  assert.equal(terminated, true);
});

test("a server-disabled launch resumes the game without opening it for patches", async () => {
  const f = fixture();
  let resumed = false;
  let opened = 0;
  f.api.createSuspendedProcess = () => ({
    processId: 42,
    processHandle: 2,
    threadHandle: 3,
  });
  f.api.openProcess = () => ++opened;
  f.api.resumeThread = () => {
    resumed = true;
  };
  f.api.pollProcessExit = () => 0;
  const launch = await launchWindowsGameSuspended(f.api, {
    gamePath: "game1127.dll",
    ip: "127.0.0.1",
    port: 10300,
    account: "test",
    password: "test",
    iconPath: "",
    disableRuntimePatches: true,
    statsPanelDllPath: "btui_stats_panel.dll",
    monsterRange: 1200,
  });
  assert.equal(await launch.exit, 0);
  assert.equal(resumed, true);
  assert.equal(opened, 0);
  assert.deepEqual(f.writes, []);
});

test("item tooltips off keeps the stock tooltip and still patches the rest", async () => {
  const f = fixture();
  for (const write of drawDistancePayload.writes)
    f.memory.set(BigInt(write.address), Buffer.from(write.expected, "hex"));
  let drawDistanceReached = false;
  f.api.createSuspendedProcess = () => ({
    processId: 42,
    processHandle: 2,
    threadHandle: 3,
  });
  f.api.terminateProcess = () => {};
  f.api.allocateExecutableProcessMemory = () => {
    drawDistanceReached = true;
    throw new Error("stop after the tooltip step");
  };
  const old = process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH;
  delete process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH;
  try {
    await assert.rejects(
      launchWindowsGameSuspended(f.api, {
        gamePath: "C:\game1127.dll",
        ip: "127.0.0.1",
        port: 10300,
        account: "test",
        password: "test",
        iconPath: "",
        itemTooltipsEnabled: false,
      }),
      /stop after the tooltip step/,
    );
    assert.equal(drawDistanceReached, true);
    assert.equal(f.allocated(), 0);
    for (const hook of payload.hooks)
      assert.ok(!f.writes.includes(BigInt(hook.address)));
  } finally {
    if (old === undefined)
      delete process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH;
    else process.env.BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH = old;
  }
});
