import { eObjectType } from "../../util";

export const ALBION_CLASSES = [
    { id: 2, name: "Armsman", armorType: eObjectType.Plate },
    { id: 13, name: "Cabalist", armorType: eObjectType.Cloth },
    { id: 6, name: "Cleric" , armorType: eObjectType.Chain },
    { id: 10, name: "Friar", armorType: eObjectType.Cloth },
    { id: 9, name: "Infiltrator", armorType: eObjectType.Leather },
    { id: 11, name: "Mercenary", armorType: eObjectType.Chain },
    { id: 4, name: "Minstrel", armorType: eObjectType.Chain },
    { id: 12, name: "Necromancer", armorType: eObjectType.Cloth },
    { id: 1, name: "Paladin", armorType: eObjectType.Plate },
    { id: 19, name: "Reaver", armorType: eObjectType.Chain },
    { id: 3, name: "Scout", armorType: eObjectType.Studded },
    { id: 8, name: "Sorcerer", armorType: eObjectType.Cloth },
    { id: 5, name: "Theurgist", armorType: eObjectType.Cloth },
    { id: 7, name: "Wizard", armorType: eObjectType.Cloth },
];

export const MIDGARD_CLASSES = [
    { id: 31, name: "Berserker", armorType: eObjectType.Studded },
    { id: 30, name: "Bonedancer", armorType: eObjectType.Cloth },
    { id: 26, name: "Healer", armorType: eObjectType.Chain },
    { id: 25, name: "Hunter", armorType: eObjectType.Studded },
    { id: 29, name: "Runemaster", armorType: eObjectType.Cloth },
    { id: 32, name: "Savage", armorType: eObjectType.Studded },
    { id: 23, name: "Shadowblade", armorType: eObjectType.Leather },
    { id: 28, name: "Shaman", armorType: eObjectType.Chain },
    { id: 24, name: "Skald", armorType: eObjectType.Chain },
    { id: 27, name: "Spiritmaster", armorType: eObjectType.Cloth },
    { id: 21, name: "Thane", armorType: eObjectType.Chain },
    { id: 22, name: "Warrior", armorType: eObjectType.Chain },
];

export const HIBERNIA_CLASSES = [
    { id: 55, name: "Animist", armorType: eObjectType.Cloth },
    { id: 48, name: "Bard", armorType: eObjectType.Reinforced },
    { id: 43, name: "Blademaster", armorType: eObjectType.Reinforced },
    { id: 45, name: "Champion", armorType: eObjectType.Scale },
    { id: 47, name: "Druid", armorType: eObjectType.Scale },
    { id: 40, name: "Eldritch", armorType: eObjectType.Cloth },
    { id: 41, name: "Enchanter", armorType: eObjectType.Cloth },
    { id: 44, name: "Hero", armorType: eObjectType.Scale },
    { id: 42, name: "Mentalist", armorType: eObjectType.Cloth },
    { id: 49, name: "Nightshade" , armorType: eObjectType.Leather },
    { id: 50, name: "Ranger", armorType: eObjectType.Reinforced },
    { id: 56, name: "Valewalker", armorType: eObjectType.Cloth },
    { id: 46, name: "Warden", armorType: eObjectType.Scale },
];

export const ALL_CLASSES = [...ALBION_CLASSES, ...MIDGARD_CLASSES, ...HIBERNIA_CLASSES];
