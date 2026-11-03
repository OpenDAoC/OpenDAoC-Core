import assert from "node:assert/strict";
import test from "node:test";
import { Win32Error, type Win32Api } from "../node-src/native/index.ts";
import { startPlayerPositionMonitor } from "./player-position.ts";

test("backs off and logs access-denied player-position attachment once", async () => {
  let enumerateAttempts = 0;
  const warnings: unknown[][] = [];
  const api = {
    enumerateModules() {
      enumerateAttempts++;
      throw new Win32Error("OpenProcess", 5);
    },
  } as unknown as Win32Api;
  const monitor = startPlayerPositionMonitor({
    api,
    processes: {
      list: async () => [{ name: "game1127.dll", pid: 42 }],
    },
    publish() {},
    logger: {
      info() {},
      warn(...args: unknown[]) {
        warnings.push(args);
      },
    },
  });

  try {
    await new Promise((resolve) => setTimeout(resolve, 1_100));
    assert.equal(enumerateAttempts, 1);
    assert.equal(warnings.length, 1);
    assert.match(String(warnings[0]?.[0]), /access denied/i);
    assert.deepEqual(warnings[0]?.[1], { processId: 42 });
  } finally {
    monitor.stop();
  }
});

test("reads only the launcher's own game when told to", async () => {
  const attached: number[] = [];
  const api = {
    enumerateModules(pid: number) {
      attached.push(pid);
      throw new Win32Error("OpenProcess", 5);
    },
  } as unknown as Win32Api;
  let ownPid: number | undefined;
  const monitor = startPlayerPositionMonitor({
    api,
    processes: {
      list: async () => [
        { name: "game1127.dll", pid: 7 },
        { name: "game1127.dll", pid: 42 },
      ],
    },
    publish() {},
    logger: { info() {}, warn() {} },
    onlyProcess: () => ownPid,
  });

  try {
    // before the launcher has started a game, other clients are left alone
    await new Promise((resolve) => setTimeout(resolve, 1_100));
    assert.deepEqual(attached, []);
  } finally {
    monitor.stop();
  }

  ownPid = 42;
  const second = startPlayerPositionMonitor({
    api,
    processes: {
      list: async () => [
        { name: "game1127.dll", pid: 7 },
        { name: "game1127.dll", pid: 42 },
      ],
    },
    publish() {},
    logger: { info() {}, warn() {} },
    onlyProcess: () => ownPid,
  });
  try {
    await new Promise((resolve) => setTimeout(resolve, 1_100));
    assert.deepEqual(attached, [42]);
  } finally {
    second.stop();
  }
});
