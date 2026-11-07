export type VaultTab = "P" | "A1" | "A2" | "H" | "C";

export interface VaultTabConfig {
  key: VaultTab;
  label: string;
  title: string;
  // Server-side vault identifier passed to the vault fetch endpoint.
  type: string;
  // Inventory slot range backing this vault, or null until it is wired up.
  slotRange: { first: number; last: number } | null;
}

export const VAULT_TABS: VaultTabConfig[] = [
  {
    key: "P",
    label: "Personal",
    title: "Personal Vault",
    type: "personal",
    slotRange: { first: 110, last: 149 },
  },
  {
    key: "A1",
    label: "Account 1",
    title: "Account Vault 1",
    type: "account1",
    slotRange: { first: 2500, last: 2599 },
  },
  {
    key: "A2",
    label: "Account 2",
    title: "Account Vault 2",
    type: "account2",
    slotRange: { first: 2600, last: 2699 },
  },
  {
    key: "H",
    label: "House",
    title: "House Vault",
    type: "house",
    slotRange: null,
  },
  {
    key: "C",
    label: "Consignment",
    title: "Consignment Merchant",
    type: "consignment",
    slotRange: null,
  },
];

export const EMPTY_VAULT_SELECTION: Record<VaultTab, string[]> = {
  P: [],
  A1: [],
  A2: [],
  H: [],
  C: [],
};

/**
 * The horse's saddlebags (four bags of four, slots 80-95). Loaded and kept in
 * step like a vault, but not one of the Inventory window's vault tabs: the
 * Character window's Bags tab shows them.
 */
export const SADDLEBAG_VAULT: VaultTabConfig = {
  key: "P",
  label: "Saddlebags",
  title: "Saddlebags",
  type: "saddlebags",
  slotRange: { first: 80, last: 95 },
};

const SLOT_RANGED_VAULTS = [...VAULT_TABS, SADDLEBAG_VAULT];

export const vaultSlotRangeForType = (type: string | null) =>
  type
    ? (SLOT_RANGED_VAULTS.find((tab) => tab.type === type)?.slotRange ?? null)
    : null;

export const vaultTypeForSlot = (slot: number): string | null => {
  for (const tab of SLOT_RANGED_VAULTS) {
    if (
      tab.slotRange &&
      slot >= tab.slotRange.first &&
      slot <= tab.slotRange.last
    ) {
      return tab.type;
    }
  }
  return null;
};
