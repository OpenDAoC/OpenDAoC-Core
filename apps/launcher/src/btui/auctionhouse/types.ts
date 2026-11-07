import { eInventorySlot, eObjectType } from "../../util";
import type { ReforgeBase } from "../keepreforge/reforgeRules";

export interface MenuSearchData {
  name?: string;
  objectType?: number;
  itemType?: number;
  typeDamage?: number;
}

export interface Menu {
  name: string;
  value: string;
  children?: Menu[];
  key: string;
  searchData?: MenuSearchData;
}

export interface ItemTypeData {
  name: string;
  itemType: number;
}

export interface ObjectTypeData {
  name: string;
  objectType: number;
  itemTypes?: ItemTypeData[];
}

export interface ParentCategory {
  name: string;
  objectTypeDumps: ObjectTypeData[];
}

export type ItemTypesConfig = Record<string, ParentCategory[]>;

export class InventoryItem {
  id_nb!: string;
  objectId!: string;
  name!: string;
  model!: number;
  price!: number;
  secondsSinceList!: number;
  count!: number;
  level!: number;
  utility?: number;
  isTradable!: boolean;
  type_damage?: number;
  object_type!: number;
  item_type!: number;
  hand!: number;
  canUseInLeftHand?: boolean;
  dps_af!: number;
  spd_abs!: number;
  conditionPercent!: number;
  quality!: number;
  damage_type?: number;
  isTrash?: number;
  sellPrice?: number;

  bonus1?: number;
  bonus2?: number;
  bonus3?: number;
  bonus4?: number;
  bonus5?: number;
  bonus6?: number;
  bonus7?: number;
  bonus8?: number;
  bonus9?: number;
  bonus10?: number;
  bonus1Type?: number;
  bonus2Type?: number;
  bonus3Type?: number;
  bonus4Type?: number;
  bonus5Type?: number;
  bonus6Type?: number;
  bonus7Type?: number;
  bonus8Type?: number;
  bonus9Type?: number;
  bonus10Type?: number;

  unlockMessage?: string;
  salvage?: {
    id_nb: string;
    name: string;
    model: number;
    count: number;
  };
  isVaultItem?: boolean;
  slot?: number;
  isEmptySlot?: boolean;
  // Player-set lock guarding the item against selling, dropping, destroying,
  // trading, salvaging and moves into shared (house / consignment) storage.
  isLocked?: boolean;
  // How a worn item looks (InventoryUpdate): dye / colour, guild emblem, Catacombs cut.
  color?: number;
  emblem?: number;
  extension?: number;

  enhancedBy?: string;
  enchancementType?: number;
  craftedBy?: string;
  craftedIn?: string;

  // Set by the server when a keep forge reforged this exact item.
  reforged?: boolean;
  // Set by the server for a random generated drop: a one-of-a-kind item, even
  // after it is enhanced or reforged.
  unique?: boolean;
  // The item stacks (thrown weapons, say), so it can never be reforged.
  stackable?: boolean;
  // Template builder only: the original an item's stats were reforged from.
  reforgeBase?: ReforgeBase;

  enhancePointsNeeded?: number;

  questRewards?: { questId: string; questName: string }[];
  mobsThatDrop?: {
    zoneName: string;
    zoneID: number;
    name: string;
  }[];

  chargeType?: string;
  procType?: string;
  chargeValue?: number;
  procValue?: number;
}

export class SearchFilter {
  page!: number;
  sortBy!:
    | "name"
    | "level"
    | "utility"
    | "price"
    | "listed"
    | "zone"
    | "monster";
  sortByDirection!: "asc" | "desc";
  minLevel!: number;
  maxLevel!: number;
  minQuality!: number;
  searchTerm?: string;
  searchType?: string;
  zoneId?: number;
  zoneName?: string;

  minPrice!: number;
  maxPrice!: number;
  effects!: boolean;
  useableOnly!: boolean;
  handFilter?: number;
  useableInLeftHandOnly?: boolean;
  playerCrafted!: boolean;

  characterClass?: number;

  btBonus1Value?: number;
  btBonus1?: number;

  btBonus2Value?: number;
  btBonus2?: number;

  btBonus3Value?: number;
  btBonus3?: number;

  unlockedItems?: boolean;

  btProcType?: string;
  btChargeType?: string;
}

// "utility" is a client-only sort column: the server has no utility ordering, so
// it is asked for "level" and the fetched page is re-sorted by utility locally.
export const toServerSortBy = (
  sortBy: SearchFilter["sortBy"],
): Exclude<SearchFilter["sortBy"], "utility"> =>
  sortBy === "utility" ? "level" : sortBy;

export const DefaultSearchFilter: SearchFilter = {
  minLevel: 0,
  maxLevel: 90,
  minQuality: 90,
  searchTerm: "",
  searchType: "",
  minPrice: 0,
  maxPrice: 0,
  effects: false,
  useableOnly: false,
  playerCrafted: false,
  handFilter: 0,
  useableInLeftHandOnly: false,
  characterClass: 0,
  sortBy: "utility",
  sortByDirection: "desc",
  page: 1,
};

// Static jewelry menu items
export const JEWELRY_ITEMS: Menu[] = [
  {
    name: "Bracer",
    value: "Bracer",
    key: "Bracer",
    searchData: {
      objectType: eObjectType.Magical,
      itemType: eInventorySlot.LeftBracer,
    },
  },
  {
    name: "Cloak",
    value: "Cloak",
    key: "Cloak",
    searchData: {
      objectType: eObjectType.Magical,
      itemType: eInventorySlot.Cloak,
    },
  },
  {
    name: "Jewel",
    value: "Jewel",
    key: "Jewel",
    searchData: {
      objectType: eObjectType.Magical,
      itemType: eInventorySlot.Jewellery,
    },
  },
  {
    name: "Ring",
    value: "Ring",
    key: "ring",
    searchData: {
      objectType: eObjectType.Magical,
      itemType: eInventorySlot.LeftRing,
    },
  },
  {
    name: "Necklace",
    value: "Necklace",
    key: "Necklace",
    searchData: {
      objectType: eObjectType.Magical,
      itemType: eInventorySlot.Neck,
    },
  },
  {
    name: "Waist",
    value: "Waist",
    key: "Waist",
    searchData: {
      objectType: eObjectType.Magical,
      itemType: eInventorySlot.Waist,
    },
  },
];

// Static shield type menu items
export const SHIELD_TYPES: Menu[] = [
  {
    name: "Small Shield",
    value: "small shield",
    key: "small shield",
    searchData: { objectType: eObjectType.Shield, typeDamage: 1 },
  },
  {
    name: "Medium Shield",
    value: "medium shield",
    key: "medium shield",
    searchData: { objectType: eObjectType.Shield, typeDamage: 2 },
  },
  {
    name: "Large Shield",
    value: "Large shield",
    key: "Large shield",
    searchData: { objectType: eObjectType.Shield, typeDamage: 3 },
  },
];
