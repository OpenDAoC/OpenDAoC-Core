import assert from "node:assert/strict";
import { mkdtemp, readFile, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { ChatLogWatcher, extractItemBlock } from "./chat-log.ts";
import {
  deriveHwid,
  getLinuxHardwareInventory,
  getWindowsHardwareInventory,
} from "./hwid.ts";
import {
  buildNameplatePatchPlan,
  normalizeNameplateOptions,
  shouldApplyNameplateForClientState,
} from "./nameplate.ts";
import {
  handleSpecSwapIni,
  resetSpecSwapStateForTests,
  resolveSpecSwapDirectory,
} from "./spec-swap.ts";
import { ZoneBoundsCache } from "./zone-bounds.ts";

test("zone bounds parses multiple zones and skips incomplete entries", () => {
  const cache = new ZoneBoundsCache();
  cache.loadText(
    "[region1]\nzone0_number=10\nzone0_offsetx=1\nzone0_offsety=2\nzone0_width=3\nzone0_height=4\nzone1_number=11\nzone1_offsetx=5\nzone1_offsety=6\nzone1_width=7\nzone1_height=8\nzone2_number=12\n",
  );
  assert.deepEqual(cache.get(11), {
    zoneId: 11,
    offsetX: 5,
    offsetY: 6,
    width: 7,
    height: 8,
  });
  assert.equal(cache.all().length, 2);
});

test("spec swap preserves outgoing slot and handles first-time and returning layouts", async () => {
  resetSpecSwapStateForTests();
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-spec-"));
  const stable = async () => {};
  await writeFile(path.join(directory, "Hero-5.ini"), "spec-one");
  const first = await handleSpecSwapIni({
    directory,
    characterName: "Hero",
    previousSpecSwapId: 1,
    newSpecSwapId: 2,
    waitForStable: stable,
  });
  assert.equal(first.firstTime, true);
  assert.equal(
    await readFile(path.join(directory, "Hero-5-1.ini"), "utf8"),
    "spec-one",
  );
  await writeFile(path.join(directory, "Hero-5.ini"), "spec-two-new");
  const returning = await handleSpecSwapIni({
    directory,
    characterName: "Hero",
    previousSpecSwapId: 2,
    newSpecSwapId: 1,
    waitForStable: stable,
  });
  assert.equal(returning.firstTime, false);
  assert.equal(
    await readFile(path.join(directory, "Hero-5.ini"), "utf8"),
    "spec-one",
  );
  assert.equal(
    await readFile(path.join(directory, "Hero-5-2.ini"), "utf8"),
    "spec-two-new",
  );
  await assert.rejects(
    () =>
      handleSpecSwapIni({
        directory,
        characterName: "../Hero",
        previousSpecSwapId: 1,
        newSpecSwapId: 2,
      }),
    /invalid/,
  );
});

test("live spec swap saves and reloads through the game bridge and ignores duplicates", async () => {
  resetSpecSwapStateForTests();
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-spec-live-"));
  const calls: string[] = [];
  await writeFile(path.join(directory, "Hero-5.ini"), "spec-one");
  await writeFile(path.join(directory, "Hero-5-2.ini"), "spec-two");
  const options = {
    directory,
    characterName: "Hero",
    previousSpecSwapId: 1,
    newSpecSwapId: 2,
    processId: 42,
    saveActiveIni: async (name: string) => {
      calls.push(`save:${name}`);
    },
    reloadActiveIni: async (name: string) => {
      calls.push(`reload:${name}`);
    },
  };
  const result = await handleSpecSwapIni(options);
  assert.deepEqual(calls, ["save:Hero", "reload:Hero"]);
  assert.equal(result.processId, 42);
  assert.equal(
    await readFile(path.join(directory, "Hero-5.ini"), "utf8"),
    "spec-two",
  );
  const duplicate = await handleSpecSwapIni(options);
  assert.equal(duplicate.ignoredDuplicate, true);
  assert.deepEqual(calls, ["save:Hero", "reload:Hero"]);
});

test("spec swap resolves Linux character INIs inside the selected Wine prefix", () => {
  assert.equal(
    resolveSpecSwapDirectory({
      platform: "linux",
      environment: {
        HOME: "/home/tester",
        USER: "tester",
        WINEPREFIX: "/prefix/from-environment",
        APPDATA: "/must/not/be/used",
      },
      winePrefix: "/prefix/from-settings",
    }),
    path.join(
      "/prefix/from-settings",
      "drive_c",
      "users",
      "tester",
      "AppData",
      "Roaming",
      "Electronic Arts",
      "Dark Age of Camelot",
      "Blackthorn",
    ),
  );

  assert.equal(
    resolveSpecSwapDirectory({
      platform: "linux",
      environment: { HOME: "/home/tester", USER: "tester" },
    }),
    path.join(
      "/home/tester",
      ".wine",
      "drive_c",
      "users",
      "tester",
      "AppData",
      "Roaming",
      "Electronic Arts",
      "Dark Age of Camelot",
      "Blackthorn",
    ),
  );
});

test("HWID inventory adapters and composition retain platform semantics", async () => {
  const windows = await getWindowsHardwareInventory({
    query: async (query) => [
      {
        [query.includes("processor")
          ? "ProcessorId"
          : query.includes("PhysicalMemory")
            ? "PartNumber"
            : query.includes("PhysicalMedia")
              ? "SerialNumber"
              : query.includes("BaseBoard")
                ? "SerialNumber"
                : "MACAddress"]: query,
      },
    ],
  });
  assert.equal(windows.cpu.length, 1);
  const linux = await getLinuxHardwareInventory({
    cpuModels: () => ["CPU", "CPU"],
    networkMacs: () => ["aa:bb:cc:dd:ee:ff"],
    listBlockDevices: async () => ["sda"],
    readText: async (path) =>
      path === "/etc/machine-id"
        ? "machine-id\n"
        : path.endsWith("product_uuid")
          ? "product-uuid\n"
          : "DISK\n",
  });
  assert.deepEqual(linux.cpu, ["CPU", "CPU"]);
  const seen: string[] = [];
  const result = await deriveHwid(
    "12345678901234567890123456789012",
    linux,
    {
      hashText(value) {
        return `<${value}>`;
      },
      keyedHashText(key, value) {
        assert.equal(key.length, 32);
        seen.push(value);
        return "final";
      },
    },
    "linux",
  );
  assert.equal(result, "final");
  assert.equal(
    seen[0],
    "-<CPU><CPU>-<aa:bb:cc:dd:ee:ff>-<DISK>-<machine-id><product-uuid>",
  );
});

test("Linux HWID remains usable when sandboxing hides storage and network identifiers", async () => {
  const inventory = await getLinuxHardwareInventory({
    cpuModels: () => ["CPU"],
    networkMacs: () => [],
    listBlockDevices: async () => {
      throw new Error("sysfs unavailable");
    },
    readText: async (path) => {
      if (path === "/etc/machine-id") return "sandbox-machine-id\n";
      throw new Error("unavailable");
    },
  });
  assert.deepEqual(inventory.storage, []);
  assert.deepEqual(inventory.network, []);
  assert.deepEqual(inventory.system, ["sandbox-machine-id"]);
  await assert.doesNotReject(() =>
    deriveHwid(
      "12345678901234567890123456789012",
      inventory,
      {
        hashText: (value) => value,
        keyedHashText: () => "usable",
      },
      "linux",
    ),
  );
});

test("Linux HWID rejects an inventory with only one stable identifier", async () => {
  await assert.rejects(
    () =>
      deriveHwid(
        "12345678901234567890123456789012",
        {
          motherboard: [],
          cpu: ["sandbox-cpu"],
          ram: [],
          network: [],
          storage: [],
        },
        {
          hashText: (value) => value,
          keyedHashText: () => "cpu-only-linux-hwid",
        },
        "linux",
      ),
    /enough stable identifiers/,
  );
});

test("Linux HWID works without cat, lsblk, or ip commands", async () => {
  const requestedPaths: string[] = [];
  const inventory = await getLinuxHardwareInventory({
    cpuModels: () => [],
    networkMacs: () => [],
    listBlockDevices: async () => ["nvme0n1", "loop0"],
    readText: async (path) => {
      requestedPaths.push(path);
      if (path.endsWith("nvme0n1/device/serial")) return "NVME-SERIAL\n";
      if (path === "/etc/machine-id") return "machine-id\n";
      throw new Error("unavailable");
    },
  });
  assert.deepEqual(inventory.storage, ["NVME-SERIAL"]);
  assert.deepEqual(inventory.system, ["machine-id"]);
  assert.ok(requestedPaths.every((path) => path.startsWith("/")));
  await assert.doesNotReject(() =>
    deriveHwid(
      "12345678901234567890123456789012",
      inventory,
      {
        hashText: (value) => value,
        keyedHashText: () => "command-free-linux-hwid",
      },
      "linux",
    ),
  );
});

test("Linux HWID tolerates each unavailable native inventory source", async () => {
  const inventory = await getLinuxHardwareInventory({
    cpuModels: () => {
      throw new Error("CPU inventory unavailable");
    },
    networkMacs: () => {
      throw new Error("network inventory unavailable");
    },
    listBlockDevices: async () => {
      throw new Error("block inventory unavailable");
    },
    readText: async (path) => {
      if (path === "/etc/machine-id") return "machine-id\n";
      if (path.endsWith("product_uuid")) return "product-uuid\n";
      throw new Error("file unavailable");
    },
  });
  assert.deepEqual(inventory.cpu, []);
  assert.deepEqual(inventory.network, []);
  assert.deepEqual(inventory.storage, []);
  assert.deepEqual(inventory.system, ["machine-id", "product-uuid"]);
  await assert.doesNotReject(() =>
    deriveHwid(
      "12345678901234567890123456789012",
      inventory,
      {
        hashText: (value) => value,
        keyedHashText: () => "system-identifiers-hwid",
      },
      "linux",
    ),
  );
});

test("HWID composition is independent of WMI enumeration order", async () => {
  const hashes = {
    hashText(value: string) {
      return `<${value}>`;
    },
    keyedHashText(_key: Uint8Array, value: string) {
      return value;
    },
  };
  const first = await deriveHwid(
    "12345678901234567890123456789012",
    {
      motherboard: ["board-b", "board-a"],
      cpu: ["cpu-2", "cpu-1"],
      ram: ["ram-b", "ram-a"],
      network: ["mac-b", "mac-a"],
      storage: ["disk-b", "disk-a"],
    },
    hashes,
    "win32",
  );
  const second = await deriveHwid(
    "12345678901234567890123456789012",
    {
      motherboard: ["board-a", "board-b"],
      cpu: ["cpu-1", "cpu-2"],
      ram: ["ram-a", "ram-b"],
      network: ["mac-a", "mac-b"],
      storage: ["disk-a", "disk-b"],
    },
    hashes,
    "win32",
  );
  assert.equal(first, second);
});

test("HWID composition rejects an unusable Windows inventory", async () => {
  await assert.rejects(
    () =>
      deriveHwid(
        "12345678901234567890123456789012",
        {
          motherboard: [],
          cpu: [],
          ram: [],
          network: [],
          storage: [],
        },
        {
          hashText: (value) => value,
          keyedHashText: () => "unused",
        },
        "win32",
      ),
    /No usable CPU identifier/,
  );
});

test("nameplate calculations clamp state options and reproduce hook/cave layout", () => {
  assert.deepEqual(normalizeNameplateOptions(9999), {
    playerRange: 1550,
    monsterRange: 4000,
  });
  const plan = buildNameplatePatchPlan(1500);
  assert.equal(plan.writes[0].bytes.length, 0x50);
  assert.equal(plan.writes[1].bytes.length, 31);
  assert.equal(Buffer.from(plan.writes[0].bytes).readFloatLE(0x3a), 1550);
  assert.equal(Buffer.from(plan.writes[0].bytes).readFloatLE(0x3e), 1500);
  assert.equal(shouldApplyNameplateForClientState(2), true);
  assert.equal(shouldApplyNameplateForClientState(1), false);
});

test("chat log watcher reads only appended item blocks and supports cancellation", async () => {
  assert.equal(
    extractItemBlock("noise <Begin Info: Sword>stats<End Info> trailing"),
    "<Begin Info: Sword>stats<End Info>",
  );
  const directory = await mkdtemp(path.join(os.tmpdir(), "bt-chat-"));
  const file = path.join(directory, "chat.log");
  await writeFile(file, "old");
  const watcher = new ChatLogWatcher();
  let polls = 0;
  const found = await watcher.watch(file, {
    timeoutMs: 1000,
    delay: async () => {
      if (++polls === 1)
        await writeFile(file, "old\n<Begin Info: Axe>damage<End Info>");
    },
  });
  assert.equal(found, "<Begin Info: Axe>damage<End Info>");
  const cancelled = watcher.watch(file, {
    timeoutMs: 1000,
    delay: async () => watcher.cancel(),
  });
  await assert.rejects(cancelled, /Cancelled/);
});
