import { eObjectType } from "../../util";

export const ALBION_CLASSES = [
  { id: 2, name: "Armsman", armorType: eObjectType.Plate, realm: 1 },
  { id: 13, name: "Cabalist", armorType: eObjectType.Cloth, realm: 1 },
  { id: 6, name: "Cleric", armorType: eObjectType.Chain, realm: 1 },
  { id: 10, name: "Friar", armorType: eObjectType.Cloth, realm: 1 },
  { id: 9, name: "Infiltrator", armorType: eObjectType.Leather, realm: 1 },
  { id: 11, name: "Mercenary", armorType: eObjectType.Chain, realm: 1 },
  { id: 4, name: "Minstrel", armorType: eObjectType.Chain, realm: 1 },
  { id: 12, name: "Necromancer", armorType: eObjectType.Cloth, realm: 1 },
  { id: 1, name: "Paladin", armorType: eObjectType.Plate, realm: 1 },
  { id: 19, name: "Reaver", armorType: eObjectType.Chain, realm: 1 },
  { id: 3, name: "Scout", armorType: eObjectType.Studded, realm: 1 },
  { id: 8, name: "Sorcerer", armorType: eObjectType.Cloth, realm: 1 },
  { id: 5, name: "Theurgist", armorType: eObjectType.Cloth, realm: 1 },
  { id: 7, name: "Wizard", armorType: eObjectType.Cloth, realm: 1 },
];

export const MIDGARD_CLASSES = [
  { id: 31, name: "Berserker", armorType: eObjectType.Studded, realm: 2 },
  { id: 30, name: "Bonedancer", armorType: eObjectType.Cloth, realm: 2 },
  { id: 26, name: "Healer", armorType: eObjectType.Chain, realm: 2 },
  { id: 25, name: "Hunter", armorType: eObjectType.Studded, realm: 2 },
  { id: 29, name: "Runemaster", armorType: eObjectType.Cloth, realm: 2 },
  { id: 32, name: "Savage", armorType: eObjectType.Studded, realm: 2 },
  { id: 23, name: "Shadowblade", armorType: eObjectType.Leather, realm: 2 },
  { id: 28, name: "Shaman", armorType: eObjectType.Chain, realm: 2 },
  { id: 24, name: "Skald", armorType: eObjectType.Chain, realm: 2 },
  { id: 27, name: "Spiritmaster", armorType: eObjectType.Cloth, realm: 2 },
  { id: 21, name: "Thane", armorType: eObjectType.Chain, realm: 2 },
  { id: 22, name: "Warrior", armorType: eObjectType.Chain, realm: 2 },
];

export const HIBERNIA_CLASSES = [
  { id: 55, name: "Animist", armorType: eObjectType.Cloth, realm: 3 },
  { id: 48, name: "Bard", armorType: eObjectType.Reinforced, realm: 3 },
  { id: 43, name: "Blademaster", armorType: eObjectType.Reinforced, realm: 3 },
  { id: 45, name: "Champion", armorType: eObjectType.Scale, realm: 3 },
  { id: 47, name: "Druid", armorType: eObjectType.Scale, realm: 3 },
  { id: 40, name: "Eldritch", armorType: eObjectType.Cloth, realm: 3 },
  { id: 41, name: "Enchanter", armorType: eObjectType.Cloth, realm: 3 },
  { id: 44, name: "Hero", armorType: eObjectType.Scale, realm: 3 },
  { id: 42, name: "Mentalist", armorType: eObjectType.Cloth, realm: 3 },
  { id: 49, name: "Nightshade", armorType: eObjectType.Leather, realm: 3 },
  { id: 50, name: "Ranger", armorType: eObjectType.Reinforced, realm: 3 },
  { id: 56, name: "Valewalker", armorType: eObjectType.Cloth, realm: 3 },
  { id: 46, name: "Warden", armorType: eObjectType.Scale, realm: 3 },
];

export const ALL_CLASSES = [
  ...ALBION_CLASSES,
  ...MIDGARD_CLASSES,
  ...HIBERNIA_CLASSES,
];

/** Returns the realm number (1=Albion, 2=Midgard, 3=Hibernia) for a class id, or 0 if unknown. */
export function getRealmForClass(classId: number): number {
  return ALL_CLASSES.find((c) => c.id === classId)?.realm ?? 0;
}
