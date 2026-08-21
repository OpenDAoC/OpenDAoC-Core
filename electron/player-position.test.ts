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
