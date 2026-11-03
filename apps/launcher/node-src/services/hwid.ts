import { readdir, readFile } from "node:fs/promises";
import { cpus, networkInterfaces } from "node:os";

export interface HardwareInventory {
  motherboard: string[];
  cpu: string[];
  ram: string[];
  network: string[];
  storage: string[];
  /** Stable OS/device identifiers available on Linux when hardware is sandboxed. */
  system?: string[];
}
export interface HwidHashes {
  hashText(value: string): string | Promise<string>;
  keyedHashText(key: Uint8Array, value: string): string | Promise<string>;
}
export interface WindowsInventoryQuery {
  query(wql: string): Promise<Record<string, unknown>[]>;
}

export interface LinuxInventorySources {
  cpuModels(): string[];
  networkMacs(): string[];
  listBlockDevices(): Promise<string[]>;
  readText(path: string): Promise<string>;
}

const systemLinuxInventorySources: LinuxInventorySources = {
  cpuModels: () => cpus().map((cpu) => cpu.model),
  networkMacs: () => {
    const macs: string[] = [];
    for (const addresses of Object.values(networkInterfaces())) {
      if (!addresses) continue;
      for (const address of addresses) {
        if (!address.internal && address.mac !== "00:00:00:00:00:00")
          macs.push(address.mac);
      }
    }
    return macs;
  },
  listBlockDevices: () => readdir("/sys/block"),
  readText: (path) => readFile(path, "utf8"),
};

export async function deriveHwid(
  key: string,
  inventory: HardwareInventory,
  hashes: HwidHashes,
  platform: "win32" | "linux",
): Promise<string> {
  const keyBytes = new TextEncoder().encode(key);
  if (keyBytes.length < 32)
    throw new Error("HWID key must contain at least 32 UTF-8 bytes.");
  // Hardware inventory providers do not promise row order. Trim and sort each component before
  // hashing so the same machine does not receive a different HWID merely
  // because Windows enumerated devices in a different order.
  const stableValues = (values: string[]) =>
    values
      .map((value) => value.trim())
      .filter(Boolean)
      .sort();
  const hashAll = async (values: string[]) =>
    (
      await Promise.all(
        stableValues(values).map((value) => hashes.hashText(value)),
      )
    ).join("");
  const cpuValues = stableValues(inventory.cpu);
  const systemValues = stableValues(inventory.system ?? []);
  const otherStableValues = [
    inventory.motherboard,
    inventory.storage,
    inventory.network,
    systemValues,
  ].filter((values) => stableValues(values).length > 0);
  const linuxSourceCount =
    (cpuValues.length > 0 ? 1 : 0) +
    (stableValues(inventory.storage).length > 0 ? 1 : 0) +
    (stableValues(inventory.network).length > 0 ? 1 : 0) +
    systemValues.length;
  if (platform === "linux" && linuxSourceCount < 2) {
    const available = [
      cpuValues.length > 0 ? "cpu" : undefined,
      stableValues(inventory.storage).length > 0 ? "storage" : undefined,
      stableValues(inventory.network).length > 0 ? "network" : undefined,
      systemValues.length > 0 ? "system" : undefined,
    ].filter(Boolean);
    throw new Error(
      `Linux hardware inventory did not return enough stable identifiers (available: ${available.join(", ") || "none"}).`,
    );
  }
  if (platform === "win32" && cpuValues.length === 0)
    throw new Error(
      "No usable CPU identifier was returned by hardware inventory.",
    );
  if (platform === "win32" && otherStableValues.length === 0)
    throw new Error(
      "Hardware inventory returned only a CPU identifier; refusing to create an unreliable HWID.",
    );
  const [motherboard, cpu, ram, network, storage, system] = await Promise.all([
    hashAll(inventory.motherboard),
    hashAll(inventory.cpu),
    hashAll(inventory.ram),
    hashAll(inventory.network),
    hashAll(inventory.storage),
    hashAll(systemValues),
  ]);
  const fingerprint =
    platform === "win32"
      ? `${motherboard}-${cpu}-${ram}-${network}-${storage}`
      : `-${cpu}-${network}-${storage}-${system}`;
  return hashes.keyedHashText(keyBytes.slice(0, 32), fingerprint);
}

export async function getWindowsHardwareInventory(
  adapter: WindowsInventoryQuery,
): Promise<HardwareInventory> {
  const values = async (query: string, field: string) =>
    (await adapter.query(query)).flatMap((row) =>
      typeof row[field] === "string" ? [row[field] as string] : [],
    );
  const [cpu, ram, storage, motherboard, network] = await Promise.all([
    values("Select * From Win32_processor", "ProcessorId"),
    values("Select * From Win32_PhysicalMemory", "PartNumber"),
    values("Select * From Win32_PhysicalMedia", "SerialNumber"),
    values("SELECT * FROM Win32_BaseBoard", "SerialNumber"),
    values(
      "SELECT * FROM Win32_NetworkAdapter WHERE PhysicalAdapter = TRUE AND MACAddress IS NOT NULL",
      "MACAddress",
    ),
  ]);
  return { motherboard, cpu, ram, network, storage };
}

export async function getLinuxHardwareInventory(
  sources: LinuxInventorySources = systemLinuxInventorySources,
): Promise<HardwareInventory> {
  const optionalText = (path: string) => sources.readText(path).catch(() => "");
  const optionalValues = (read: () => string[]) => {
    try {
      return read();
    } catch {
      return [];
    }
  };
  const blockDevices = await Promise.resolve()
    .then(() => sources.listBlockDevices())
    .catch(() => []);
  const [serials, machineId, productUuid] = await Promise.all([
    Promise.all(
      blockDevices.map((device) =>
        optionalText(`/sys/block/${device}/device/serial`),
      ),
    ),
    optionalText("/etc/machine-id"),
    optionalText("/sys/class/dmi/id/product_uuid"),
  ]);
  const system = [machineId, productUuid]
    .map((value) => value.trim())
    .filter(Boolean);
  return {
    motherboard: [],
    cpu: optionalValues(() => sources.cpuModels())
      .map((value) => value.trim())
      .filter(Boolean),
    ram: [],
    network: optionalValues(() => sources.networkMacs()),
    storage: serials.map((value) => value.trim()).filter(Boolean),
    system,
  };
}
