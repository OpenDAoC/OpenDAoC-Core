import { eInventorySlot } from "../../util";
import { getDefaultSlotModel } from "../craftorder/craftData";

export const FIRST_BACKPACK_SLOT = eInventorySlot.FirstBackpack;
export const BACKPACK_SLOT_COUNT = 40;
export const BACKPACK_COLUMNS = 8;

export const isBackpackSlot = (slot: number) =>
  slot >= FIRST_BACKPACK_SLOT &&
  slot < FIRST_BACKPACK_SLOT + BACKPACK_SLOT_COUNT;

export const isEquipSlot = (slot: number) =>
  slot >= eInventorySlot.MinEquipable && slot <= eInventorySlot.MaxEquipable;

export type DollSlotSize = "large" | "small";

export interface DollSlot {
  slot: eInventorySlot;
  label: string;
  size: DollSlotSize;
  /** Top-left corner inside the doll area, in px. */
  x: number;
  y: number;
  /** Where the label sits: under the slot (default) or to its right. */
  labelSide?: "below" | "right";
}

// Sizes and positions follow the game's own inventory doll (the Inventory
// page of the classic stats window): large wells for armour pieces and
// weapons, small ones for jewellery, the same labels, the same places.
export const DOLL_LARGE = 46;
export const DOLL_SMALL = 30;
export const DOLL_WIDTH = 318;
export const DOLL_LABEL_HEIGHT = 17;

const L = DOLL_LARGE;
const S = DOLL_SMALL;
const LEFT = 0;
const RIGHT = DOLL_WIDTH - L;
const LARGE_STEP = L + DOLL_LABEL_HEIGHT + 9;
const SMALL_STEP = S + DOLL_LABEL_HEIGHT + 5;

const ROW_ARMS = LARGE_STEP;
const ROW_JEWEL = ROW_ARMS + LARGE_STEP;
const ROW_RING = ROW_JEWEL + SMALL_STEP;
const ROW_WRIST = ROW_RING + SMALL_STEP;
const ROW_LEGS = ROW_WRIST + SMALL_STEP;
export const DOLL_WEAPON_ROW = ROW_LEGS + LARGE_STEP + 4;
export const DOLL_HEIGHT = DOLL_WEAPON_ROW + L + DOLL_LABEL_HEIGHT;

// The figure well between the two columns, under the neck/mythical/cloak row.
export const DOLL_FIGURE = {
  x: L + 14,
  y: S + DOLL_LABEL_HEIGHT + 10,
  width: DOLL_WIDTH - 2 * (L + 14),
  height: ROW_LEGS + L + DOLL_LABEL_HEIGHT - (S + DOLL_LABEL_HEIGHT + 10),
};

const weaponX = (index: number) =>
  Math.round(index * ((DOLL_WIDTH - L) / 3));

export const DOLL_SLOTS: DollSlot[] = [
  // Left column.
  { slot: eInventorySlot.TorsoArmor, label: "Torso", size: "large", x: LEFT, y: 0 },
  { slot: eInventorySlot.ArmsArmor, label: "Arms", size: "large", x: LEFT, y: ROW_ARMS },
  { slot: eInventorySlot.Jewellery, label: "Jwlry", size: "small", x: LEFT, y: ROW_JEWEL },
  { slot: eInventorySlot.LeftRing, label: "L Ring", size: "small", x: LEFT, y: ROW_RING },
  { slot: eInventorySlot.LeftBracer, label: "L Wrist", size: "small", x: LEFT, y: ROW_WRIST },
  { slot: eInventorySlot.LegsArmor, label: "Legs", size: "large", x: LEFT, y: ROW_LEGS },
  // Top row between the columns.
  { slot: eInventorySlot.Neck, label: "Neck", size: "small", x: L + 10, y: 0 },
  {
    slot: eInventorySlot.Mythical,
    label: "Mythical",
    size: "small",
    x: Math.round(DOLL_WIDTH / 2 - S - 6),
    y: 0,
    labelSide: "right",
  },
  { slot: eInventorySlot.Cloak, label: "Cloak", size: "small", x: RIGHT - 10 - S, y: 0 },
  // Right column.
  { slot: eInventorySlot.HeadArmor, label: "Helm", size: "large", x: RIGHT, y: 0 },
  { slot: eInventorySlot.HandsArmor, label: "Hands", size: "large", x: RIGHT, y: ROW_ARMS },
  { slot: eInventorySlot.Waist, label: "Waist", size: "small", x: DOLL_WIDTH - S, y: ROW_JEWEL },
  { slot: eInventorySlot.RightRing, label: "R Ring", size: "small", x: DOLL_WIDTH - S, y: ROW_RING },
  { slot: eInventorySlot.RightBracer, label: "R Wrist", size: "small", x: DOLL_WIDTH - S, y: ROW_WRIST },
  { slot: eInventorySlot.FeetArmor, label: "Feet", size: "large", x: RIGHT, y: ROW_LEGS },
  // Weapons along the bottom.
  { slot: eInventorySlot.RightHandWeapon, label: "R Hand", size: "large", x: weaponX(0), y: DOLL_WEAPON_ROW },
  { slot: eInventorySlot.LeftHandWeapon, label: "L Hand", size: "large", x: weaponX(1), y: DOLL_WEAPON_ROW },
  { slot: eInventorySlot.TwoHandWeapon, label: "2-Hand", size: "large", x: weaponX(2), y: DOLL_WEAPON_ROW },
  { slot: eInventorySlot.DistanceWeapon, label: "Ranged", size: "large", x: weaponX(3), y: DOLL_WEAPON_ROW },
];

/** The grey outline shown in an empty well, as the game shows one per slot. */
export const placeholderModel = (slot: eInventorySlot) => {
  switch (slot) {
    case eInventorySlot.Mythical:
      return 115;
    case eInventorySlot.RightHandWeapon:
    case eInventorySlot.LeftHandWeapon:
    case eInventorySlot.TwoHandWeapon:
      return 1;
    default:
      return getDefaultSlotModel(slot);
  }
};
