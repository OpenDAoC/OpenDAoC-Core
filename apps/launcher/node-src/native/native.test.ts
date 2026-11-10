import assert from "node:assert/strict";
import test from "node:test";
import { WindowsChatInput } from "./chat-input.ts";
import { applyLiveGameBranding } from "./game-branding.ts";
import {
  applyCameraDistancePatch,
  applyNpcUpdateTimeoutPatch,
  applyCharacterSelectPatches,
  applySpellInputDebouncePatch,
  applySpellEffectsDisplayMessagePatch,
  applyWorldEntryDelayPatch,
} from "./game-patches.ts";
import { applyNameplatePatch } from "./nameplate-patch.ts";
import { applySiegeVehiclePatch } from "./siege-vehicle-patch.ts";
import {
  applyMinimapZoneTitlePatch,
  buildMinimapZoneTitlePatchPlan,
  MINIMAP_ZONE_TITLE_CAVE_EXPECTED,
  MINIMAP_ZONE_TITLE_HOOK_EXPECTED,
  MINIMAP_ZONE_TITLE_REFRESH_CAVE_EXPECTED,
  MINIMAP_ZONE_TITLE_REFRESH_HOOK_EXPECTED,
} from "./minimap-zone-title-patch.ts";
import {
  applyNameplateTablePatch,
  buildNameplateTablePatchPlan,
  NAMEPLATE_TABLE_BYTES,
} from "./nameplate-table-patch.ts";
import { WindowsProcessMemory } from "./process-memory.ts";
import {
  applyRealmWarRelicMapPatch,
  REALMWAR_RELIC_PATCH_ADDRESSES,
} from "./realmwar-relic-patch.ts";
import { buildWindowsDaocCommandLine } from "./windows-game-launch.ts";
import type {
  NativeHandle,
  ProcessModule,
  VirtualMemoryRegion,
  Win32Api,
  WindowRect,
} from "./win32-types.ts";
import {
  WindowsWindowControl,
  WS_EX_NOACTIVATE,
  WS_EX_TRANSPARENT,
} from "./window-control.ts";
import { PowerShellWmiQuery, type CommandExecutor } from "./wmi.ts";

test("world entry delay patch removes the matched call and rejects other code", () => {
  const fake = new FakeWin32();
  const address = 0x004431dcn;
  fake.memory.set(address, Buffer.from("68e8030000ff1564c17900", "hex"));

  applyWorldEntryDelayPatch(fake, 42, 0x00400000n);
  applyWorldEntryDelayPatch(fake, 42, 0x00400000n);
  assert.deepEqual(fake.writes, [{ address, bytes: Buffer.alloc(11, 0x90) }]);

  fake.memory.set(address, Buffer.from("68e8030000ff1560c17900", "hex"));
  assert.throws(
    () => applyWorldEntryDelayPatch(fake, 42, 0x00400000n),
    /World entry delay.*does not match/,
  );
  assert.equal(fake.writes.length, 1);
});

test("Windows DAoC command line omits an unset quick-select pair", () => {
  const base = {
    gamePath: "C:\\Dark Age of Camelot\\game1127.dll",
    ip: "1.2.3.4",
    port: 10300,
    account: "user",
    password: "secret",
    iconPath: "C:\\icon.ico",
  };
  assert.equal(
    buildWindowsDaocCommandLine(base),
    '"C:\\Dark Age of Camelot\\game1127.dll" 1.2.3.4 10300 42 user secret',
  );
  assert.equal(
    buildWindowsDaocCommandLine({
      ...base,
      character: "Hero",
      realm: "Albion",
    }).endsWith(" Hero Albion"),
    true,
  );
});

class FakeWin32 implements Win32Api {
  readonly handle = {};
  readonly memory = new Map<bigint, Buffer>();
  readonly writes: { address: bigint; bytes: Buffer }[] = [];
  readonly protections: bigint[] = [];
  modules: ProcessModule[] = [{ name: "game1127.dll", baseAddress: 0x400000n }];
  foreground: bigint | null = 7n;
  windowPid = 42;
  style = WS_EX_TRANSPARENT;
  clearMouseTransparentChildrenCount = 0;
  closeCount = 0;
  shiftPressed = false;
  leftButtonPressed = false;
  captionDragCount = 0;
  disabledTransitionCount = 0;
  topmostCount = 0;
  allocatedAddress = 0x3000000n;
  executableAllocationCount = 0;
  title = "";
  iconPath = "";

  openProcess(): NativeHandle {
    return this.handle;
  }
  closeHandle(): void {
    this.closeCount++;
  }
  readProcessMemory(
    _handle: NativeHandle,
    address: bigint,
    length: number,
  ): Buffer {
    const value = this.memory.get(address);
    if (!value) throw new Error(`No fake memory at ${address.toString(16)}`);
    return Buffer.from(value.subarray(0, length));
  }
  writeProcessMemory(
    _handle: NativeHandle,
    address: bigint,
    bytes: Uint8Array,
  ): void {
    const value = Buffer.from(bytes);
    this.writes.push({ address, bytes: value });
    this.memory.set(address, value);
  }
  withWritableMemory<T>(
    _h: NativeHandle,
    address: bigint,
    _length: number,
    action: () => T,
  ): T {
    this.protections.push(address);
    return action();
  }
  enumerateModules(): ProcessModule[] {
    return this.modules;
  }
  queryVirtualMemory(
    _handle: NativeHandle,
    _address: bigint,
  ): VirtualMemoryRegion | null {
    return null;
  }
  protectProcessMemory(): void {}
  allocateProcessMemory(): bigint {
    return this.allocatedAddress;
  }
  allocateExecutableProcessMemory(): bigint {
    this.executableAllocationCount++;
    const address = this.allocatedAddress;
    this.allocatedAddress += 0x1000n;
    return address;
  }
  getForegroundWindow(): bigint | null {
    return this.foreground;
  }
  getWindowProcessId(): number {
    return this.windowPid;
  }
  findTopLevelWindow(): bigint | null {
    return 7n;
  }
  setForegroundWindow(hwnd: bigint): boolean {
    this.foreground = hwnd;
    return true;
  }
  getWindowRect(): WindowRect {
    return { left: 1, top: 2, right: 101, bottom: 202 };
  }
  getExtendedWindowStyle(): bigint {
    return this.style;
  }
  setExtendedWindowStyle(_hwnd: bigint, style: bigint): void {
    this.style = style;
  }
  belowRequests: {
    hwnd: bigint;
    insertAfter: bigint;
    noActivate: boolean;
  }[] = [];
  clearMouseTransparentChildren(): void {
    this.clearMouseTransparentChildrenCount++;
  }
  showChildWindowsNoActivate(): void {}
  installNoActivateMousePolicy(): void {}
  removeNoActivateMousePolicy(): void {}
  setWindowPosition(): void {}
  setWindowBelow(hwnd: bigint, insertAfter: bigint, noActivate: boolean): void {
    this.belowRequests.push({ hwnd, insertAfter, noActivate });
  }
  setWindowTopmost(): void {
    this.topmostCount++;
  }
  isShiftPressed(): boolean {
    return this.shiftPressed;
  }
  isLeftButtonPressed(): boolean {
    return this.leftButtonPressed;
  }
  disableWindowTransitions(): void {
    this.disabledTransitionCount++;
  }
  startCaptionDrag(): void {
    this.captionDragCount++;
  }
  setWindowTitle(_hwnd: bigint, title: string): void {
    this.title = title;
  }
  setWindowIconFromFile(_hwnd: bigint, iconPath: string): void {
    this.iconPath = iconPath;
  }
  createSuspendedProcess(): never {
    throw new Error("unused fake");
  }
  resumeThread(): void {}
  pollProcessExit(): number | null {
    return null;
  }
  terminateProcess(): void {}
}

test("camera distance patch raises both runtime 500 limits to 600", () => {
  const fake = new FakeWin32();
  const cameraDistance = Buffer.alloc(4);
  cameraDistance.writeFloatLE(500);
  const persistedDistanceLimit = Buffer.alloc(4);
  persistedDistanceLimit.writeFloatLE(500);
  const gmDistance = Buffer.alloc(4);
  gmDistance.writeFloatLE(1500);
  fake.memory.set(0x4ac5e0n, cameraDistance);
  fake.memory.set(0x96752cn, persistedDistanceLimit);
  fake.memory.set(0x4ac5f9n, gmDistance);

  applyCameraDistancePatch(fake, 42, 0x00400000n);

  const patched = fake.memory.get(0x4ac5e0n);
  assert.equal(patched?.readFloatLE(0), 600);
  assert.equal(fake.memory.get(0x96752cn)?.readFloatLE(0), 600);
  assert.equal(fake.memory.get(0x4ac5f9n)?.readFloatLE(0), 1500);
  assert.deepEqual(
    fake.writes.map(({ address }) => address),
    [0x4ac5e0n, 0x96752cn],
  );
});

test("spell-effects display message uses the selected dynamic label", () => {
  const fake = new FakeWin32();
  fake.memory.set(0x93ff7dn, Buffer.from("setGroup", "ascii"));

  applySpellEffectsDisplayMessagePatch(fake, 42, 0x00400000n);

  assert.deepEqual(
    fake.memory.get(0x93ff7dn),
    Buffer.from("%s\0\0\0\0\0\0", "ascii"),
  );
  const writesAfterFirstApplication = fake.writes.length;
  applySpellEffectsDisplayMessagePatch(fake, 42, 0x00400000n);
  assert.equal(fake.writes.length, writesAfterFirstApplication);
});

test("minimap zone-title patch synchronizes existing map controls", () => {
  const fake = new FakeWin32();
  const plan = buildMinimapZoneTitlePatchPlan(0x00400000n);
  fake.memory.set(plan.hookAddress, MINIMAP_ZONE_TITLE_HOOK_EXPECTED);
  fake.memory.set(plan.caveAddress, MINIMAP_ZONE_TITLE_CAVE_EXPECTED);
  fake.memory.set(
    plan.refreshHookAddress,
    MINIMAP_ZONE_TITLE_REFRESH_HOOK_EXPECTED,
  );
  fake.memory.set(
    plan.refreshCaveAddress,
    MINIMAP_ZONE_TITLE_REFRESH_CAVE_EXPECTED,
  );

  const result = applyMinimapZoneTitlePatch(fake, 42, 0x00400000n);

  assert.equal(result.patched, true);
  assert.deepEqual(fake.memory.get(plan.hookAddress), plan.hook);
  assert.deepEqual(fake.memory.get(plan.caveAddress), plan.cave);
  assert.deepEqual(plan.cave.subarray(0, 2), Buffer.from([0x8b, 0xf7]));
  assert.equal(plan.cave[2], 0xe8);
  assert.deepEqual(
    plan.cave.subarray(7, 14),
    Buffer.from([0x5f, 0x5e, 0x5b, 0xc9, 0xc2, 0x18, 0x00]),
  );
  assert.deepEqual(fake.memory.get(plan.refreshHookAddress), plan.refreshHook);
  assert.deepEqual(fake.memory.get(plan.refreshCaveAddress), plan.refreshCave);
  assert.deepEqual(plan.refreshCave.subarray(0, 1), Buffer.from([0xe8]));
  assert.deepEqual(
    plan.refreshCave.subarray(5, 10),
    Buffer.from([0x5e, 0x5b, 0xc2, 0x08, 0x00]),
  );
  assert.deepEqual(
    fake.writes.map(({ address: value }) => value),
    [
      plan.caveAddress,
      plan.hookAddress,
      plan.refreshCaveAddress,
      plan.refreshHookAddress,
    ],
  );

  const writesAfterFirstApplication = fake.writes.length;
  const second = applyMinimapZoneTitlePatch(fake, 42, 0x00400000n);
  assert.equal(second.patched, false);
  assert.equal(fake.writes.length, writesAfterFirstApplication);
});

test("spell input debounce patch lets rapid spell actions reach the handler", () => {
  const fake = new FakeWin32();
  const branchAddress = 0x4079d9n;
  const caveAddress = 0x5e1095n;
  fake.memory.set(
    branchAddress,
    Buffer.from([0x0f, 0x82, 0x41, 0x04, 0x00, 0x00]),
  );
  fake.memory.set(caveAddress, Buffer.alloc(14, 0xcc));

  applySpellInputDebouncePatch(fake, 42, 0x00400000n);

  assert.deepEqual(
    fake.memory.get(branchAddress),
    Buffer.from([0x0f, 0x82, 0xb6, 0x96, 0x1d, 0x00]),
  );
  assert.deepEqual(
    fake.memory.get(caveAddress),
    Buffer.from([
      0x83, 0xff, 0x03, 0x0f, 0x84, 0x41, 0x69, 0xe2, 0xff, 0xe9, 0x7d, 0x6d,
      0xe2, 0xff,
    ]),
  );
  assert.deepEqual(
    fake.writes.map(({ address }) => address),
    [caveAddress, branchAddress],
  );

  const writesAfterFirstApplication = fake.writes.length;
  applySpellInputDebouncePatch(fake, 42, 0x00400000n);
  assert.equal(fake.writes.length, writesAfterFirstApplication);
});

test("post-launch character patch pass applies the spell debounce patch", () => {
  const fake = new FakeWin32();
  const branchAddress = 0x4079d9n;
  const caveAddress = 0x5e1095n;
  fake.memory.set(
    branchAddress,
    Buffer.from([0x0f, 0x82, 0x41, 0x04, 0x00, 0x00]),
  );
  fake.memory.set(caveAddress, Buffer.alloc(14, 0xcc));
  fake.memory.set(0x43850fn, Buffer.from([0x74]));

  applyCharacterSelectPatches(fake, 42, [], []);

  assert.deepEqual(
    fake.writes.map(({ address }) => address),
    [caveAddress, branchAddress, 0x43850fn],
  );
});

test("RealmWar relic patch installs the profile-aware Old Frontiers mapper", () => {
  const fake = new FakeWin32();
  fake.memory.set(
    REALMWAR_RELIC_PATCH_ADDRESSES.regionSelectorHook,
    Buffer.from([0xe8, 0x1e, 0x11, 0x05, 0x00]),
  );
  fake.memory.set(
    REALMWAR_RELIC_PATCH_ADDRESSES.mapIndexMapperHook,
    Buffer.from([0x83, 0xe8, 0x00, 0x74, 0x3f]),
  );

  const result = applyRealmWarRelicMapPatch(fake, 42, 0x00400000n);

  assert.equal(result.patched, true);
  assert.equal(fake.executableAllocationCount, 2);
  assert.equal(
    fake.memory.get(REALMWAR_RELIC_PATCH_ADDRESSES.regionSelectorHook)?.[0],
    0xe9,
  );
  assert.equal(
    fake.memory.get(REALMWAR_RELIC_PATCH_ADDRESSES.mapIndexMapperHook)?.[0],
    0xe9,
  );
  assert.equal(
    fake.memory
      .get(0x3000000n)
      ?.includes(Buffer.from([0xb8, 0xa3, 0x00, 0x00, 0x00])),
    true,
  );
  assert.equal(
    fake.memory
      .get(0x3001000n)
      ?.includes(Buffer.from([0x81, 0xf9, 0xd3, 0x00, 0x00, 0x00])),
    true,
  );
  assert.equal(
    fake.memory
      .get(0x3001000n)
      ?.includes(Buffer.from([0x81, 0xf9, 0xd3, 0x00, 0x00, 0x00, 0x75, 0x06])),
    true,
  );
  assert.equal(
    fake.memory
      .get(0x3001000n)
      ?.includes(Buffer.from([0xb8, 0x00, 0x00, 0x00, 0x00, 0xc3])),
    true,
  );
});

class ScanningFakeWin32 extends FakeWin32 {
  readonly block = Buffer.alloc(1024);

  override queryVirtualMemory(
    _handle: NativeHandle,
    address: bigint,
  ): VirtualMemoryRegion | null {
    if (address === 0x10000n)
      return {
        baseAddress: 0x10000n,
        size: BigInt(this.block.length),
        state: 0x1000,
        protection: 0x04,
      };
    return {
      baseAddress: address,
      size: 0x7fff0000n - address,
      state: 0x10000,
      protection: 0x01,
    };
  }

  override readProcessMemory(
    _handle: NativeHandle,
    address: bigint,
    length: number,
  ): Buffer {
    const offset = Number(address - 0x10000n);
    if (offset < 0 || offset + length > this.block.length)
      throw new Error("outside fake region");
    return Buffer.from(this.block.subarray(offset, offset + length));
  }
}

test("process memory always closes a handle when native reads fail", () => {
  const fake = new FakeWin32();
  const memory = new WindowsProcessMemory(fake);
  assert.throws(() => memory.read(42, 0x1234n, 4), /No fake memory/);
  assert.equal(fake.closeCount, 1);
});

test("nameplate patch validates original hook and writes cave before hook", () => {
  const fake = new FakeWin32();
  fake.memory.set(
    0x488ea1n,
    Buffer.from([
      0xd9, 0x45, 0x28, 0x51, 0xd8, 0x0d, 0xac, 0x78, 0x96, 0x00, 0x51, 0xd9,
      0x5c, 0x24, 0x04, 0xd9, 0x05, 0x84, 0x76, 0x96, 0x00, 0xd9, 0x1c, 0x24,
      0x6a, 0x00, 0xe8, 0xeb, 0xb3, 0xfe, 0xff,
    ]),
  );
  const result = applyNameplatePatch(fake, 42, 2500);
  assert.equal(result.status, "installed hook");
  assert.deepEqual(
    fake.writes.map(({ address }) => address),
    [0x5dfbaen, 0x488ea1n],
  );
  assert.equal(fake.writes[0].bytes.readFloatLE(0x3e), 2500);
  assert.equal(fake.closeCount, 1);
});

test("siege vehicle patch bypasses the passenger collision dismount branch", () => {
  const fake = new FakeWin32();
  fake.memory.set(0x42f6aen, Buffer.from([0x75, 0x5c]));

  const result = applySiegeVehiclePatch(fake, 42, 0x00400000n);

  assert.equal(result.patched, true);
  assert.equal(
    fake.memory.get(0x42f6aen)?.equals(Buffer.from([0xeb, 0x5c])),
    true,
  );
  assert.equal(fake.writes[0].address, 0x42f6aen);
  assert.equal(fake.closeCount, 1);
});

test("nameplate patch refreshes already-created monster entries", () => {
  const fake = new FakeWin32();
  fake.memory.set(
    0x488ea1n,
    Buffer.from([
      0xd9, 0x45, 0x28, 0x51, 0xd8, 0x0d, 0xac, 0x78, 0x96, 0x00, 0x51, 0xd9,
      0x5c, 0x24, 0x04, 0xd9, 0x05, 0x84, 0x76, 0x96, 0x00, 0xd9, 0x1c, 0x24,
      0x6a, 0x00, 0xe8, 0xeb, 0xb3, 0xfe, 0xff,
    ]),
  );
  const tableBase = 0x100000;
  const entry = BigInt(tableBase + 0x334);
  const rootObject = 0x300000n;
  const cacheChild = 0x300000n;
  const rangeArray = 0x400000n;
  const dword = (value: number) => {
    const bytes = Buffer.alloc(4);
    bytes.writeUInt32LE(value);
    return bytes;
  };
  fake.memory.set(0x489891n, dword(tableBase));
  fake.memory.set(0x4898a5n, dword(2));
  fake.memory.set(entry, dword(Number(rootObject)));
  fake.memory.set(entry + 0x28n, dword(0x04));
  fake.memory.set(rootObject + 0x118n, dword(Number(cacheChild)));
  fake.memory.set(cacheChild + 0x28n, dword(Number(rangeArray)));
  const rangeAddress = rangeArray + 0x04n;
  const oldRange = Buffer.alloc(4);
  oldRange.writeFloatLE(1200);
  fake.memory.set(rangeAddress, oldRange);

  const result = applyNameplatePatch(fake, 42, 2500);

  assert.equal(result.refreshedMonsterEntries, 1);
  assert.equal(fake.memory.get(rangeAddress)?.readFloatLE(0), 2500);
});

test("nameplate patch refuses unknown hook bytes without writing", () => {
  const fake = new FakeWin32();
  fake.memory.set(0x488ea1n, Buffer.alloc(31));
  assert.throws(
    () => applyNameplatePatch(fake, 42),
    /Unexpected nameplate hook bytes/,
  );
  assert.equal(fake.writes.length, 0);
  assert.equal(fake.closeCount, 1);
});

test("expanded nameplate table plan ports every validated Rust redirect", () => {
  const plan = buildNameplateTablePatchPlan(0x3000000);
  assert.equal(NAMEPLATE_TABLE_BYTES, 0xcd000);
  assert.equal(plan.length, 36);
  assert.equal(
    plan.filter(({ label }) => label === "nameplate table base").length,
    11,
  );
  assert.equal(plan.filter(({ label }) => label === "table count").length, 11);
  assert.equal(
    plan.find(({ address }) => address === 0x004898a5n)?.replacement,
    0x400,
  );
});

test("suspended startup patches use the known fixed image base before module enumeration", () => {
  const fake = new FakeWin32();
  fake.modules = [];
  const plan = buildNameplateTablePatchPlan(Number(fake.allocatedAddress));
  for (const patch of plan) {
    const bytes = Buffer.alloc(4);
    bytes.writeUInt32LE(patch.expected);
    fake.memory.set(patch.address, bytes);
  }
  const result = applyNameplateTablePatch(fake, 42, 0x00400000n);
  assert.equal(result.moduleBase, 0x00400000n);
  assert.equal(result.patchesWritten, plan.length);
});

test("chat adapter honors MSVC small-string layout and updates length", () => {
  const fake = new FakeWin32();
  const adapter = 0x1000n;
  const objectAddress = adapter + 8n;
  const object = Buffer.alloc(0x1c);
  Buffer.from("hello\0", "latin1").copy(object, 4);
  object.writeUInt32LE(5, 0x14);
  object.writeUInt32LE(15, 0x18);
  fake.memory.set(objectAddress, object);
  fake.memory.set(objectAddress + 4n, Buffer.from("hello\0padding", "latin1"));
  const chat = new WindowsChatInput(fake);
  assert.equal(chat.readAdapterText(42, adapter), "hello");
  chat.writeAdapterText(42, adapter, "hi");
  assert.deepEqual(
    fake.writes.map(({ address }) => address),
    [objectAddress + 4n, objectAddress + 0x14n],
  );
  assert.deepEqual(fake.writes[0].bytes, Buffer.from("hi\0", "latin1"));
  assert.equal(fake.writes[1].bytes.readUInt32LE(), 2);
  assert.equal(fake.closeCount, 2);
});

test("chat discovery scans committed readable regions for text and layout", () => {
  const fake = new ScanningFakeWin32();
  fake.block.writeInt32LE(30, 0);
  fake.block.writeInt32LE(120, 4);
  fake.block.writeInt32LE(350, 8);
  fake.block.writeInt32LE(200, 12);
  fake.block.writeInt32LE(350, 16);
  fake.block.writeInt32LE(200, 20);
  fake.block.writeInt32LE(312, 40);
  Buffer.from("needle\0", "latin1").copy(fake.block, 100);
  const chat = new WindowsChatInput(fake);
  assert.equal(chat.getTopY(42), 120);
  const found = chat.findTextAddress(42, "needle");
  assert.equal(found?.address, 0x10000 + 100);
  assert.equal(found?.encoding, "latin1");
});

test("window helpers preserve unrelated extended styles", () => {
  const fake = new FakeWin32();
  const windows = new WindowsWindowControl(fake);
  windows.applyNoActivate(7n);
  assert.equal(fake.style, WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
  windows.makeInteractive(7n);
  assert.equal(fake.style, 0n);
  assert.equal(windows.isProcessForeground(42), true);
});

test("window helpers restore an exact foreground HWND", () => {
  const fake = new FakeWin32();
  const windows = new WindowsWindowControl(fake);
  fake.foreground = 0xabcn;
  assert.equal(windows.getForegroundWindow(), 0xabcn);
  assert.equal(windows.focusWindow(0xdefn), true);
  assert.equal(fake.foreground, 0xdefn);
});

test("window helpers match the foreground against any game process identity", () => {
  const fake = new FakeWin32();
  const windows = new WindowsWindowControl(fake);
  assert.equal(windows.isAnyProcessForeground([100, 42]), true);
  assert.equal(windows.isAnyProcessForeground([100, 101]), false);
  fake.foreground = null;
  assert.equal(windows.isAnyProcessForeground([42]), false);
});

test("window helper restores mouse hit-testing without dropping no-activate", () => {
  const fake = new FakeWin32();
  fake.style = WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | 0x100n;
  const windows = new WindowsWindowControl(fake);
  windows.makeMouseInteractive(7n);
  assert.equal(fake.style, WS_EX_NOACTIVATE | 0x100n);
  assert.equal(fake.clearMouseTransparentChildrenCount, 1);
});

test("window helpers permanently combine click-through and no-activate styles", () => {
  const fake = new FakeWin32();
  fake.style = 0x100n;
  const windows = new WindowsWindowControl(fake);
  windows.applyClickThrough(7n);
  assert.equal(fake.style, 0x100n | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
});

test("window drag requires the physical Shift state before sending a caption drag", () => {
  const fake = new FakeWin32();
  const windows = new WindowsWindowControl(fake);
  assert.equal(windows.startShiftDrag(7n), false);
  assert.equal(fake.captionDragCount, 0);
  fake.shiftPressed = true;
  assert.equal(windows.startShiftDrag(7n), true);
  assert.equal(fake.captionDragCount, 1);
});

test("window drag button starts a caption drag without requiring Shift", () => {
  const fake = new FakeWin32();
  const windows = new WindowsWindowControl(fake);
  windows.startDrag(7n);
  assert.equal(fake.captionDragCount, 1);
});

test("window drag polling reads the physical left mouse button state", () => {
  const fake = new FakeWin32();
  const windows = new WindowsWindowControl(fake);
  assert.equal(windows.isLeftButtonPressed(), false);
  fake.leftButtonPressed = true;
  assert.equal(windows.isLeftButtonPressed(), true);
});

test("window helpers disable DWM show and hide transitions", () => {
  const fake = new FakeWin32();
  const windows = new WindowsWindowControl(fake);
  windows.disableTransitions(7n);
  assert.equal(fake.disabledTransitionCount, 1);
});

test("window helpers reassert the native topmost band without activation", () => {
  const fake = new FakeWin32();
  const windows = new WindowsWindowControl(fake);
  windows.makeTopmostNoActivate(7n);
  assert.equal(fake.topmostCount, 1);
});

test("window helpers insert a window directly below another without activation", () => {
  const fake = new FakeWin32();
  const windows = new WindowsWindowControl(fake);
  windows.placeBelowNoActivate(7n, 9n);
  assert.deepEqual(fake.belowRequests, [
    { hwnd: 7n, insertAfter: 9n, noActivate: true },
  ]);
  assert.throws(() => windows.placeBelowNoActivate(0n, 9n), /non-zero HWND/);
  assert.throws(() => windows.placeBelowNoActivate(7n, 0n), /non-zero HWND/);
  assert.equal(fake.belowRequests.length, 1);
});

test("live game branding applies icon and title to the discovered game HWND", async () => {
  const fake = new FakeWin32();
  await applyLiveGameBranding(fake, 42, "C:\\icons\\game.ico", {
    timeoutMs: 1,
  });
  assert.equal(fake.iconPath, "C:\\icons\\game.ico");
  assert.equal(fake.title, "Blackthorn DAoC");
});

test("WMI adapter parses single-object and array JSON without interpolating WQL", async () => {
  const calls: { file: string; args: readonly string[] }[] = [];
  const executor: CommandExecutor = {
    async run(file, args) {
      calls.push({ file, args });
      return { stdout: '{"ProcessorId":"cpu-1"}', stderr: "" };
    },
  };
  const rows = await new PowerShellWmiQuery(executor).query(
    "Select * From Win32_processor",
  );
  assert.deepEqual(rows, [{ ProcessorId: "cpu-1" }]);
  assert.equal(calls[0].file, "powershell.exe");
  assert.equal(calls[0].args.includes("Select * From Win32_processor"), false);
});

test("NPC update timeout accepts stock bytes, is idempotent, and rejects unknown code", () => {
  const fake = new FakeWin32();
  const address = 0x417e16n;
  fake.memory.set(address, Buffer.from([0xba, 0x10, 0x27, 0, 0]));
  applyNpcUpdateTimeoutPatch(fake, 42, 0x400000n);
  assert.deepEqual(
    fake.memory.get(address),
    Buffer.from([0xba, 0x30, 0x75, 0, 0]),
  );
  applyNpcUpdateTimeoutPatch(fake, 42, 0x400000n);
  assert.equal(fake.writes.length, 1);
  fake.memory.set(address, Buffer.alloc(5));
  assert.throws(
    () => applyNpcUpdateTimeoutPatch(fake, 42, 0x400000n),
    /supported 1.127/,
  );
});
