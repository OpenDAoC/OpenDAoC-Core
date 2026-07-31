import { eInventorySlot } from "../../util";

export function inventorySlotToName(slot: eInventorySlot): string {
  switch (slot) {
    case eInventorySlot.HeadArmor:
      return "Helm";
    case eInventorySlot.TorsoArmor:
      return "Torso";
    case eInventorySlot.ArmsArmor:
      return "Arms";
    case eInventorySlot.HandsArmor:
      return "Hands";
    case eInventorySlot.LegsArmor:
      return "Legs";
    case eInventorySlot.FeetArmor:
      return "Boots";
    case eInventorySlot.Cloak:
      return "Cloak";
    case eInventorySlot.RightHandWeapon:
      return "Right Hand";
    case eInventorySlot.LeftHandWeapon:
      return "Left Hand";
    case eInventorySlot.TwoHandWeapon:
      return "Two Hand";
    case eInventorySlot.DistanceWeapon:
      return "Distance";
    case eInventorySlot.RightRing:
      return "Ring";
    case eInventorySlot.LeftRing:
      return "Ring";
    case eInventorySlot.RightBracer:
      return "Bracer";
    case eInventorySlot.LeftBracer:
      return "Bracer";
    case eInventorySlot.Jewellery:
      return "Jewel";
  }
  return eInventorySlot[slot];
}
