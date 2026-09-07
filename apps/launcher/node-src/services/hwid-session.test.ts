import assert from "node:assert/strict";
import { mkdtemp } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import {
  createLauncherServiceContext,
  createLauncherServiceHandlers,
} from "../integration.ts";

test("HWID requests share successful derivation and retry failures", async () => {
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-hwid-session-"));
  const context = await createLauncherServiceContext({
    executableDirectory: directory,
    platform: "win32",
    environment: {},
  });
  let calls = 0;
  let fail = true;
  const handlers = createLauncherServiceHandlers(context, {
    hwid: {
      inventory: async () => {
        calls++;
        if (fail) throw new Error("Inventory unavailable");
        return {
          cpu: ["cpu"],
          motherboard: ["board"],
          ram: [],
          storage: [],
          network: [],
        };
      },
      hashes: {
        hashText: (value) => value,
        keyedHashText: (key, value) => `${key[0]}:${value}`,
      },
    },
  });
  const key = "a".repeat(32);
  await assert.rejects(handlers.getHwid(key), /Inventory unavailable/);
  fail = false;
  const values = await Promise.all([
    handlers.getHwid(key),
    handlers.getHwid(key),
  ]);
  assert.equal(values[0], values[1]);
  assert.equal(calls, 2);
  assert.equal(await handlers.getHwid(key), values[0]);
  assert.equal(calls, 2);
  assert.notEqual(await handlers.getHwid("b".repeat(32)), values[0]);
  assert.equal(calls, 3);
});
