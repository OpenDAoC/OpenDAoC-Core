import assert from "node:assert/strict";
import test from "node:test";
import {
  applyStatsPanelStartupPatch,
  buildStatsPanelStub,
  CHARACTER_SELECT_START_EXPORT,
  isSupportedEntryPrologue,
  STATS_PANEL_START_EXPORT,
} from "./stats-panel-patch.ts";
import type { Win32Api } from "./win32-types.ts";

const IMAGE_BASE = 0x00400000n;
const ENTRY = 0x0247c000n;
const CODE = 0x38000000n;
const BRIDGE_LOADER_PROLOGUE = Buffer.from("9c60682ac04702", "hex");

// A byte-addressed model of the suspended client: PE header, the two import
// names behind their IAT slots, and the entry point.
function fixture(prologue = BRIDGE_LOADER_PROLOGUE) {
  const bytes = new Map<bigint, number>();
  const put = (address: bigint, data: Buffer) =>
    data.forEach((value, i) => bytes.set(address + BigInt(i), value));
  const u32 = (value: number) => {
    const b = Buffer.alloc(4);
    b.writeUInt32LE(value);
    return b;
  };
  put(IMAGE_BASE + 0x3cn, u32(0x100));
  put(IMAGE_BASE + 0x128n, u32(Number(ENTRY - IMAGE_BASE)));
  put(0x0079c1fcn, u32(0x3a0000));
  put(
    IMAGE_BASE + 0x3a0000n,
    Buffer.from("\0\0LoadLibraryA\0\0\0\0", "latin1"),
  );
  put(0x0079c200n, u32(0x3a0020));
  put(IMAGE_BASE + 0x3a0020n, Buffer.from("\0\0GetProcAddress\0\0", "latin1"));
  put(ENTRY, prologue);
  const writes: bigint[] = [];
  const api = {
    openProcess: () => 1,
    closeHandle: () => {},
    readProcessMemory: (_handle: unknown, address: bigint, length: number) =>
      Buffer.from(
        Array.from({ length }, (_, i) => bytes.get(address + BigInt(i)) ?? 0),
      ),
    writeProcessMemory: (
      _handle: unknown,
      address: bigint,
      data: Uint8Array,
    ) => {
      writes.push(address);
      put(address, Buffer.from(data));
    },
    withWritableMemory: (
      _handle: unknown,
      _address: bigint,
      _length: number,
      action: () => unknown,
    ) => action(),
    allocateExecutableProcessMemory: () => CODE,
  } as unknown as Win32Api;
  const read = (address: bigint, length: number) =>
    api.readProcessMemory(1 as never, address, length);
  return { api, writes, read };
}

test("stats panel startup patch hooks the entry point after writing its stub", () => {
  const f = fixture();
  const dll = "C:\\Users\\Ünïcode\\btui-cef\\btui_stats_panel.dll";
  applyStatsPanelStartupPatch(f.api, 42, dll);

  assert.deepEqual(f.writes, [CODE, ENTRY]);
  // push stub; ret over the seven moved bytes.
  assert.equal(f.read(ENTRY, 7).toString("hex"), "68000000" + "38c390");
  const stub = buildStatsPanelStub(CODE, ENTRY, BRIDGE_LOADER_PROLOGUE, dll);
  const written = f.read(CODE, stub.length);
  assert.ok(written.equals(stub));
  // Saves every register and flag, and loads kernel32 through the client's
  // own LoadLibraryA slot.
  assert.equal(written.subarray(0, 2).toString("hex"), "9c60");
  assert.ok(written.includes(Buffer.from("ff15fcc17900", "hex")));
  // The moved prologue runs before control returns to entry + 7.
  const resume = Buffer.concat([
    Buffer.from("619d", "hex"),
    BRIDGE_LOADER_PROLOGUE,
    Buffer.from("6807c04702c3", "hex"),
  ]);
  assert.ok(written.includes(resume));
  assert.ok(written.includes(Buffer.from(`${dll}\0`, "utf16le")));
  assert.ok(
    written.includes(Buffer.from("_BtuiStartStatsPanel@0\0", "latin1")),
  );
});

test("the entry stub calls each start export the DLL has", () => {
  const exports = [STATS_PANEL_START_EXPORT, CHARACTER_SELECT_START_EXPORT];
  const dll = "C:\btui_stats_panel.dll";
  const f = fixture();
  applyStatsPanelStartupPatch(f.api, 42, dll, exports);
  const stub = buildStatsPanelStub(
    CODE,
    ENTRY,
    BRIDGE_LOADER_PROLOGUE,
    dll,
    exports,
  );
  assert.ok(f.read(CODE, stub.length).equals(stub));
  for (const name of exports)
    assert.ok(stub.includes(Buffer.from(`${name}\0`, "latin1")));
  // The DLL is kept in ESI; each export is looked up through the client's
  // GetProcAddress slot and called only when it exists.
  assert.ok(stub.includes(Buffer.from("8bf0", "hex")));
  const lookups = stub
    .toString("hex")
    .split("56ff1500c2790085c07402ffd0").length;
  assert.equal(lookups - 1, exports.length);
});

test("no start exports leaves the client untouched", () => {
  const f = fixture();
  applyStatsPanelStartupPatch(f.api, 42, "C:\btui_stats_panel.dll", []);
  assert.deepEqual(f.writes, []);
});

test("stats panel startup patch accepts only the known entry prologues", () => {
  assert.equal(isSupportedEntryPrologue(BRIDGE_LOADER_PROLOGUE), true);
  assert.equal(
    isSupportedEntryPrologue(Buffer.from("6a6068a8279200", "hex")),
    true,
  );
  assert.equal(
    isSupportedEntryPrologue(Buffer.from("e9000000009090", "hex")),
    false,
  );

  const f = fixture(Buffer.from("e9000000009090", "hex"));
  assert.throws(
    () => applyStatsPanelStartupPatch(f.api, 42, "C:\\btui_stats_panel.dll"),
    /does not recognise the entry point/,
  );
  assert.deepEqual(f.writes, []);
});
