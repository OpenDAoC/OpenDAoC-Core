import assert from "node:assert/strict";
import test from "node:test";
import {
  DISABLE_ENCRYPTION_PATCH,
  findLinuxModuleBase,
  LinuxGamePatcher,
  type LinuxProcessMemory,
} from "./linux-game-patcher.ts";

const PID = 4242;
const BASE = 0x100000;

test("Linux module lookup selects the executable game1127.dll mapping", () => {
  const maps = [
    "000f0000-000f1000 r--p 00000000 08:01 1 /games/game1127.dll",
    "00100000-00300000 r-xp 00001000 08:01 1 /games/game1127.dll",
    "00400000-00401000 r-xp 00000000 08:01 2 /games/other.dll",
  ].join("\n");
  assert.equal(findLinuxModuleBase(maps), BASE);
  assert.throws(() => findLinuxModuleBase("00400000-00401000 r-xp other"));
});

test("Linux patching stops for encryption, always resumes, then applies offset patches", async () => {
  const events: string[] = [];
  const scan = new Uint8Array(128);
  const signatureOffset = 24;
  DISABLE_ENCRYPTION_PATCH.signature.forEach((value, index) => {
    scan[signatureOffset + index] = value ?? 0xaa;
  });

  const memory: LinuxProcessMemory = {
    async signal(_pid, signal) {
      events.push(signal);
    },
    async readMaps() {
      events.push("maps");
      return `${BASE.toString(16)}-300000 r-xp 00000000 08:01 1 /games/game1127.dll`;
    },
    async read(_pid, address, length) {
      events.push(`read:${address.toString(16)}:${length}`);
      if (address === BASE) return scan;
      if (address === BASE + 0x3850f) return Uint8Array.of(0x74);
      throw new Error("unexpected read");
    },
    async write(_pid, address, bytes) {
      events.push(
        `write:${address.toString(16)}:${Buffer.from(bytes).toString("hex")}`,
      );
    },
  };

  await new LinuxGamePatcher({ memory, scanSize: scan.length }).patchGame(PID, {
    charPatch: ["0x10"],
    buttonPatch: ["20"],
  });

  assert.deepEqual(events.slice(0, 2), ["SIGSTOP", "maps"]);
  assert.ok(
    events.includes(`write:${(BASE + signatureOffset + 7).toString(16)}:01`),
  );
  assert.ok(
    events.includes(`write:${(BASE + signatureOffset + 23).toString(16)}:01`),
  );
  const continued = events.indexOf("SIGCONT");
  const trainer = events.indexOf(`write:${(BASE + 0x3850f).toString(16)}:eb`);
  assert.ok(continued > 0 && trainer > continued);
  assert.ok(
    events.includes(`write:${(BASE + 0x10).toString(16)}:c745ec00000000`),
  );
  assert.ok(events.includes(`write:${(BASE + 0x20).toString(16)}:6a5a`));
});

test("Linux patch errors cannot leave the game suspended", async () => {
  const signals: string[] = [];
  const memory: LinuxProcessMemory = {
    async signal(_pid, signal) {
      signals.push(signal);
    },
    async readMaps() {
      throw new Error("fixture maps failure");
    },
    async read() {
      throw new Error("unreachable");
    },
    async write() {
      throw new Error("unreachable");
    },
  };

  await new LinuxGamePatcher({
    memory,
    scanSize: 64,
    postLoadTimeoutMs: 0,
  }).patchGame(PID, {});
  assert.deepEqual(signals, ["SIGSTOP", "SIGCONT"]);
});
