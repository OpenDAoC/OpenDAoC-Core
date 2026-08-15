import type { ProcessAdapter } from "./types.ts";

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
  if (cpuValues.length === 0)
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
  adapter: Pick<ProcessAdapter, "run">,
): Promise<HardwareInventory> {
  const [cpu, storage, network, machineId, productUuid] = await Promise.all([
    adapter.run("cat", ["/proc/cpuinfo"]),
    adapter.run("lsblk", ["-dno", "serial"]),
    adapter.run("ip", ["-br", "link"]),
    adapter.run("cat", ["/etc/machine-id"]),
    adapter.run("cat", ["/sys/class/dmi/id/product_uuid"]),
  ]);
  const cpuModels = [...cpu.stdout.matchAll(/^model name\s*:\s*(.*)$/gim)].map(
    (match) => match[1],
  );
  const serials = storage.stdout.split(/\r?\n/);
  if (serials.at(-1) === "") serials.pop();
  const macs = [
    ...network.stdout.matchAll(/[0-9a-f]{2}(?::[0-9a-f]{2}){5}/gi),
  ].map((match) => match[0]);
  const system = [machineId.stdout, productUuid.stdout]
    .map((value) => value.trim())
    .filter(Boolean);
  return {
    motherboard: [],
    cpu: cpuModels,
    ram: [],
    network: macs,
    storage: serials,
    system,
  };
}
