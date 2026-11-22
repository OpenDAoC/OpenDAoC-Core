import assert from "node:assert/strict";
import test from "node:test";
import {
  DISABLE_ENCRYPTION_PATCH,
  findLinuxModuleBase,
  LinuxGamePatcher,
  type LinuxProcessMemory,
} from "./linux-game-patcher.ts";
import { buildNameplatePatchPlan } from "./nameplate.ts";
import {
  buildMinimapZoneTitlePatchPlan,
  MINIMAP_ZONE_TITLE_CAVE_EXPECTED,
  MINIMAP_ZONE_TITLE_CAVE_VA,
  MINIMAP_ZONE_TITLE_HOOK_EXPECTED,
  MINIMAP_ZONE_TITLE_HOOK_VA,
  MINIMAP_ZONE_TITLE_REFRESH_CAVE_EXPECTED,
  MINIMAP_ZONE_TITLE_REFRESH_CAVE_VA,
  MINIMAP_ZONE_TITLE_REFRESH_HOOK_EXPECTED,
  MINIMAP_ZONE_TITLE_REFRESH_HOOK_VA,
} from "../native/minimap-zone-title-patch.ts";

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

test("Linux siege patch bypasses the passenger collision dismount branch", async () => {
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

  put(0x0042f6ae, [0x75, 0x5c]);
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

  assert.deepEqual(values.get(address(0x0042f6ae)), Uint8Array.of(0xeb, 0x5c));
  assert.deepEqual(
    values.get(address(0x0042f66f)),
    Uint8Array.of(0xd8, 0x05, 0x24, 0x76, 0x96, 0x00),
  );
  assert.deepEqual(
    values.get(address(0x0042f68d)),
    Uint8Array.of(0xd8, 0x05, 0x24, 0x76, 0x96, 0x00),
  );
  assert.deepEqual(
    values.get(address(0x00465b71)),
    Uint8Array.of(0xd9, 0xee, 0x50, 0xd9, 0x5d, 0xfc),
  );
  assert.ok(
    writes.some(
      ({ address: writeAddress, bytes }) =>
        writeAddress === address(0x0042f6ae) &&
        Buffer.from(bytes).equals(Buffer.from([0xeb, 0x5c])),
    ),
  );
  assert.deepEqual(events, ["SIGSTOP", "SIGCONT", "SIGSTOP", "SIGCONT"]);
});

test("Linux runtime patching covers camera, classic icons, and nameplates", async () => {
  const base = 0x00400000;
  const values = new Map<number, Uint8Array>();
  const writes: { address: number; bytes: Uint8Array }[] = [];
  const address = (virtualAddress: number) =>
    base + virtualAddress - 0x00400000;
  const put = (virtualAddress: number, bytes: number[]) =>
    values.set(address(virtualAddress), Uint8Array.from(bytes));
  const putFill = (virtualAddress: number, length: number) =>
    put(virtualAddress, new Array(length).fill(0xcc));
  const minimapPlan = buildMinimapZoneTitlePatchPlan(BigInt(base));

  put(0x00417e16, [0xba, 0x10, 0x27, 0, 0]);
  put(0x004431dc, [0x68, 0xe8, 0x03, 0, 0, 0xff, 0x15, 0x64, 0xc1, 0x79, 0]);
  put(0x004ac5e0, [0x00, 0x00, 0xfa, 0x43]);
  put(0x0096752c, [0x00, 0x00, 0xfa, 0x43]);
  put(0x0093ff7d, [0x73, 0x65, 0x74, 0x47, 0x72, 0x6f, 0x75, 0x70]);
  put(
    Number(MINIMAP_ZONE_TITLE_CAVE_VA),
    Array.from(MINIMAP_ZONE_TITLE_CAVE_EXPECTED),
  );
  put(
    Number(MINIMAP_ZONE_TITLE_HOOK_VA),
    Array.from(MINIMAP_ZONE_TITLE_HOOK_EXPECTED),
  );
  put(
    Number(MINIMAP_ZONE_TITLE_REFRESH_CAVE_VA),
    Array.from(MINIMAP_ZONE_TITLE_REFRESH_CAVE_EXPECTED),
  );
  put(
    Number(MINIMAP_ZONE_TITLE_REFRESH_HOOK_VA),
    Array.from(MINIMAP_ZONE_TITLE_REFRESH_HOOK_EXPECTED),
  );
  putFill(0x005dfb05, 12);
  put(0x004fb6f2, [0x57, 0x57, 0x8d, 0x45, 0xf0, 0x50]);
  putFill(0x005dfb20, 13);
  put(0x0055f4fb, [0x33, 0xc0, 0x50, 0x50, 0x89, 0x45, 0xe8]);
  put(
    0x00488ea1,
    [
      0xd9, 0x45, 0x28, 0x51, 0xd8, 0x0d, 0xac, 0x78, 0x96, 0x00, 0x51, 0xd9,
      0x5c, 0x24, 0x04, 0xd9, 0x05, 0x84, 0x76, 0x96, 0x00, 0xd9, 0x1c, 0x24,
      0x6a, 0x00, 0xe8, 0xeb, 0xb3, 0xfe, 0xff,
    ],
  );
  put(0x0043850f, [0x74]);

  const memory: LinuxProcessMemory = {
    async signal() {},
    async readMaps() {
      return `${base.toString(16)}-1000000 r-xp 00000000 08:01 1 /games/game1127.dll`;
    },
    async read(_pid, readAddress, length) {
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

  await new LinuxGamePatcher({ memory }).patchGame(4242, {
    startupPatchApplied: true,
    monsterRange: 2500,
  });

  assert.deepEqual(
    values.get(address(0x00417e16)),
    Uint8Array.of(0xba, 0x30, 0x75, 0, 0),
  );
  assert.deepEqual(
    values.get(address(0x004431dc)),
    new Uint8Array(11).fill(0x90),
  );
  assert.deepEqual(
    values.get(address(0x004ac5e0)),
    Uint8Array.of(0x00, 0x00, 0x16, 0x44),
  );
  assert.deepEqual(
    values.get(address(0x0096752c)),
    Uint8Array.of(0x00, 0x00, 0x16, 0x44),
  );
  assert.deepEqual(
    values.get(address(0x0093ff7d)),
    Uint8Array.of(0x25, 0x73, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00),
  );
  assert.deepEqual(
    Buffer.from(values.get(address(Number(MINIMAP_ZONE_TITLE_CAVE_VA))) ?? []),
    minimapPlan.cave,
  );
  assert.deepEqual(
    Buffer.from(values.get(address(Number(MINIMAP_ZONE_TITLE_HOOK_VA))) ?? []),
    minimapPlan.hook,
  );
  assert.deepEqual(
    Buffer.from(
      values.get(address(Number(MINIMAP_ZONE_TITLE_REFRESH_CAVE_VA))) ?? [],
    ),
    minimapPlan.refreshCave,
  );
  assert.deepEqual(
    Buffer.from(
      values.get(address(Number(MINIMAP_ZONE_TITLE_REFRESH_HOOK_VA))) ?? [],
    ),
    minimapPlan.refreshHook,
  );
  assert.ok(writes.some(({ address: value }) => value === address(0x005dfb05)));
  assert.ok(writes.some(({ address: value }) => value === address(0x005dfb20)));
  assert.ok(writes.some(({ address: value }) => value === address(0x00488ea1)));
  assert.equal(
    writes.filter(({ address: value }) =>
      buildNameplatePatchPlan(2500).writes.some(
        (write) => address(write.address) === value,
      ),
    ).length >= 2,
    true,
  );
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

test("Linux ptrace permission failures resume the game and log one actionable warning", async () => {
  const signals: string[] = [];
  const warnings: string[] = [];
  const memory: LinuxProcessMemory = {
    async signal(_pid, signal) {
      signals.push(signal);
    },
    async readMaps() {
      return "00400000-00600000 r-xp 00000000 08:01 1 /games/game1127.dll";
    },
    async read() {
      throw Object.assign(new Error("permission denied"), { code: "EACCES" });
    },
    async write() {
      throw new Error("unreachable");
    },
  };
  const logger = {
    debug() {},
    info() {},
    warn(message: string) {
      warnings.push(message);
    },
    error() {
      throw new Error("unexpected error log");
    },
  };

  await new LinuxGamePatcher({ memory, logger, scanSize: 64 }).patchGame(
    PID,
    {},
  );

  assert.deepEqual(signals, ["SIGSTOP", "SIGCONT"]);
  assert.equal(warnings.length, 1);
  assert.match(warnings[0], /ptrace_scope=0/);
});

test("Wine-side runtime patching skips the Linux /proc memory pass", async () => {
  const memory: LinuxProcessMemory = {
    async signal() {
      throw new Error("unexpected Linux signal");
    },
    async readMaps() {
      throw new Error("unexpected Linux maps read");
    },
    async read() {
      throw new Error("unexpected Linux memory read");
    },
    async write() {
      throw new Error("unexpected Linux memory write");
    },
  };

  await new LinuxGamePatcher({ memory }).patchGame(PID, {
    startupPatchApplied: true,
    runtimePatchesApplied: true,
  });
  await new LinuxGamePatcher({ memory }).patchGame(PID, {
    startupPatchApplied: true,
    disableRuntimePatches: true,
    monsterRange: 1200,
  });
});
