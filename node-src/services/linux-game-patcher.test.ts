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

test("Linux siege patch restores the safety branch and installs a local tolerance cave", async () => {
  const events: string[] = [];
  const writes: { address: number; bytes: Uint8Array }[] = [];
  const executableSize = 0x600000;
  const executable = new Uint8Array(executableSize);
  executable.fill(0xcc, 0x100, 0x140);
  const values = new Map<number, Uint8Array>();
  const imageBase = BASE - 0x1000;
  const address = (virtualAddress: number) =>
    imageBase + (virtualAddress - 0x00400000);
  const put = (virtualAddress: number, bytes: number[]) =>
    values.set(address(virtualAddress), Uint8Array.from(bytes));

  put(0x0042f6ae, [0xeb, 0x5c]);
  put(0x0042f66f, [0xd8, 0x05, 0x24, 0x76, 0x96, 0x00]);
  put(0x0042f68d, [0xd8, 0x05, 0x24, 0x76, 0x96, 0x00]);
  put(0x00465b71, [0xd9, 0xee, 0x50, 0xd9, 0x5d, 0xfc]);
  const tolerance = new Uint8Array(4);
  new DataView(tolerance.buffer).setFloat32(0, 256, true);
  values.set(address(0x00967624), tolerance);
  values.set(BASE + 0x3850f, Uint8Array.of(0x74));

  const memory: LinuxProcessMemory = {
    async signal(_pid, signal) {
      events.push(signal);
    },
    async readMaps() {
      return `${BASE.toString(16)}-${(BASE + executableSize).toString(16)} r-xp 00001000 08:01 1 /games/game1127.dll`;
    },
    async read(_pid, readAddress, length) {
      if (readAddress === BASE && length === executableSize) return executable;
      const value = values.get(readAddress);
      if (!value || value.length < length)
        throw new Error(
          `unexpected read:${readAddress.toString(16)}:${length}`,
        );
      return value.slice(0, length);
    },
    async write(_pid, writeAddress, bytes) {
      const copy = Uint8Array.from(bytes);
      writes.push({ address: writeAddress, bytes: copy });
      values.set(writeAddress, copy);
    },
  };

  await new LinuxGamePatcher({ memory }).patchGame(PID, {
    startupPatchApplied: true,
  });

  assert.deepEqual(values.get(address(0x0042f6ae)), Uint8Array.of(0x75, 0x5c));
  assert.deepEqual(
    values.get(address(0x0042f66f)),
    new Uint8Array(6).fill(0x90),
  );
  assert.deepEqual(
    values.get(address(0x0042f68d)),
    new Uint8Array(6).fill(0x90),
  );
  assert.equal(values.get(address(0x00465b71))?.[0], 0xe9);
  assert.ok(
    writes.some(({ address: writeAddress }) => writeAddress === BASE + 0x100),
  );
  assert.deepEqual(events, ["SIGSTOP", "SIGCONT"]);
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
