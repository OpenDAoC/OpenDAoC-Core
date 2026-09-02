import { eObjectType, eProperty } from "../../util";

export const ALBION_CLASSES = [
  { id: 2, name: "Armsman", armorType: eObjectType.Plate, realm: 1 },
  { id: 13, name: "Cabalist", armorType: eObjectType.Cloth, realm: 1 },
  { id: 6, name: "Cleric", armorType: eObjectType.Chain, realm: 1 },
  { id: 10, name: "Friar", armorType: eObjectType.Leather, realm: 1 },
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

/** Skills affected by AllMeleeWeaponSkills bonus */
export const MELEE_WEAPON_SKILLS = new Set<number>([
  eProperty.Skill_Two_Handed,
  eProperty.Skill_Crushing,
  eProperty.Skill_Flexible_Weapon,
  eProperty.Skill_Polearms,
  eProperty.Skill_Slashing,
  eProperty.Skill_Staff,
  eProperty.Skill_Thrusting,
  eProperty.Skill_Sword,
  eProperty.Skill_Hammer,
  eProperty.Skill_Axe,
  eProperty.Skill_Spear,
  eProperty.Skill_Blades,
  eProperty.Skill_Blunt,
  eProperty.Skill_Piercing,
  eProperty.Skill_Large_Weapon,
  eProperty.Skill_Celtic_Spear,
  eProperty.Skill_Scythe,
  eProperty.Skill_HandToHand,
]);

/** Skills affected by AllDualWieldingSkills bonus */
export const DUAL_WIELDING_SKILLS = new Set<number>([
  eProperty.Skill_Dual_Wield,
  eProperty.Skill_Left_Axe,
  eProperty.Skill_Celtic_Dual,
]);

/** Skills affected by AllArcherySkills bonus */
export const ARCHERY_SKILLS = new Set<number>([
  eProperty.Skill_Long_bows,
  eProperty.Skill_Composite,
  eProperty.Skill_RecurvedBow,
  eProperty.Skill_Archery,
]);

/** Skills affected by AllMagicSkills bonus */
export const MAGIC_SKILLS = new Set<number>([
  eProperty.Skill_Body,
  eProperty.Skill_Chants,
  eProperty.Skill_Death_Servant,
  eProperty.Skill_DeathSight,
  eProperty.Skill_Earth,
  eProperty.Skill_Enhancement,
  eProperty.Skill_Fire,
  eProperty.Skill_Cold,
  eProperty.Skill_Instruments,
  eProperty.Skill_Matter,
  eProperty.Skill_Mind,
  eProperty.Skill_Pain_working,
  eProperty.Skill_Rejuvenation,
  eProperty.Skill_Smiting,
  eProperty.Skill_SoulRending,
  eProperty.Skill_Spirit,
  eProperty.Skill_Wind,
  eProperty.Skill_Mending,
  eProperty.Skill_Augmentation,
  eProperty.Skill_Darkness,
  eProperty.Skill_Suppression,
  eProperty.Skill_Runecarving,
  eProperty.Skill_Stormcalling,
  eProperty.Skill_BeastCraft,
  eProperty.Skill_Light,
  eProperty.Skill_Void,
  eProperty.Skill_Mana,
  eProperty.Skill_Battlesongs,
  eProperty.Skill_Enchantments,
  eProperty.Skill_Mentalism,
  eProperty.Skill_Regrowth,
  eProperty.Skill_Nurture,
  eProperty.Skill_Nature,
  eProperty.Skill_Music,
  eProperty.Skill_Valor,
  eProperty.Skill_Subterranean,
  eProperty.Skill_BoneArmy,
  eProperty.Skill_Verdant,
  eProperty.Skill_Creeping,
  eProperty.Skill_Arboreal,
  eProperty.Skill_Pacification,
  eProperty.Skill_Savagery,
  eProperty.Skill_Nightshade,
  eProperty.Skill_Pathfinding,
  eProperty.Skill_Summoning,
]);

/** Display labels for skills not present in the SC gem effects list */
export const SKILL_EXTRA_LABELS = new Map<number, string>([
  [eProperty.Skill_Death_Servant, "Death Servant"],
  [eProperty.Skill_DeathSight, "Deathsight"],
  [eProperty.Skill_Pain_working, "Painworking"],
  [eProperty.Skill_SoulRending, "Soul Rending"],
  [eProperty.Skill_Composite, "Composite Bow"],
  [eProperty.Skill_Subterranean, "Subterranean"],
  [eProperty.Skill_BoneArmy, "Bone Army"],
  [eProperty.Skill_Verdant, "Verdant Path"],
  [eProperty.Skill_Creeping, "Creeping Path"],
  [eProperty.Skill_Arboreal, "Arboreal Path"],
  [eProperty.Skill_HandToHand, "Hand to Hand"],
  [eProperty.Skill_ShortBow, "Short Bow"],
  [eProperty.Skill_Pacification, "Pacification"],
  [eProperty.Skill_Savagery, "Savagery"],
  [eProperty.Skill_Nightshade, "Nightshade"],
  [eProperty.Skill_Pathfinding, "Pathfinding"],
  [eProperty.Skill_Summoning, "Summoning"],
]);

/** Maps class ID to the ordered list of spec skill eProperty values for that class */
export const CLASS_SKILLS: Record<number, number[]> = {
  // Albion
  1: [
    eProperty.Skill_Crushing,
    eProperty.Skill_Slashing,
    eProperty.Skill_Thrusting,
    eProperty.Skill_Two_Handed,
    eProperty.Skill_Shields,
    eProperty.Skill_Parry,
    eProperty.Skill_Chants,
  ], // Paladin
  2: [
    eProperty.Skill_Crushing,
    eProperty.Skill_Slashing,
    eProperty.Skill_Thrusting,
    eProperty.Skill_Two_Handed,
    eProperty.Skill_Polearms,
    eProperty.Skill_Cross_Bows,
    eProperty.Skill_Shields,
    eProperty.Skill_Parry,
  ], // Armsman
  3: [
    eProperty.Skill_Stealth,
    eProperty.Skill_Slashing,
    eProperty.Skill_Thrusting,
    eProperty.Skill_Shields,
    eProperty.Skill_Long_bows,
  ], // Scout
  4: [
    eProperty.Skill_Stealth,
    eProperty.Skill_Slashing,
    eProperty.Skill_Thrusting,
    eProperty.Skill_Instruments,
  ], // Minstrel
  5: [eProperty.Skill_Earth, eProperty.Skill_Cold, eProperty.Skill_Wind], // Theurgist
  6: [
    eProperty.Skill_Rejuvenation,
    eProperty.Skill_Enhancement,
    eProperty.Skill_Smiting,
  ], // Cleric
  7: [eProperty.Skill_Earth, eProperty.Skill_Fire, eProperty.Skill_Cold], // Wizard
  8: [eProperty.Skill_Matter, eProperty.Skill_Mind, eProperty.Skill_Body], // Sorcerer
  9: [
    eProperty.Skill_Stealth,
    eProperty.Skill_Slashing,
    eProperty.Skill_Thrusting,
    eProperty.Skill_Critical_Strike,
    eProperty.Skill_Dual_Wield,
    eProperty.Skill_Envenom,
  ], // Infiltrator
  10: [
    eProperty.Skill_Rejuvenation,
    eProperty.Skill_Enhancement,
    eProperty.Skill_Parry,
    eProperty.Skill_Staff,
  ], // Friar
  11: [
    eProperty.Skill_Crushing,
    eProperty.Skill_Slashing,
    eProperty.Skill_Thrusting,
    eProperty.Skill_Dual_Wield,
    eProperty.Skill_Shields,
    eProperty.Skill_Parry,
  ], // Mercenary
  12: [
    eProperty.Skill_DeathSight,
    eProperty.Skill_Pain_working,
    eProperty.Skill_Death_Servant,
  ], // Necromancer
  13: [eProperty.Skill_Matter, eProperty.Skill_Body, eProperty.Skill_Spirit], // Cabalist
  19: [
    eProperty.Skill_Crushing,
    eProperty.Skill_Slashing,
    eProperty.Skill_Thrusting,
    eProperty.Skill_Flexible_Weapon,
    eProperty.Skill_Shields,
    eProperty.Skill_Parry,
    eProperty.Skill_SoulRending,
  ], // Reaver
  // Midgard
  21: [
    eProperty.Skill_Axe,
    eProperty.Skill_Hammer,
    eProperty.Skill_Sword,
    eProperty.Skill_Shields,
    eProperty.Skill_Parry,
    eProperty.Skill_Stormcalling,
  ], // Thane
  22: [
    eProperty.Skill_Axe,
    eProperty.Skill_Hammer,
    eProperty.Skill_Sword,
    eProperty.Skill_Shields,
    eProperty.Skill_Parry,
    eProperty.Skill_Thrown_Weapons,
  ], // Warrior
  23: [
    eProperty.Skill_Stealth,
    eProperty.Skill_Sword,
    eProperty.Skill_Axe,
    eProperty.Skill_Critical_Strike,
    eProperty.Skill_Envenom,
    eProperty.Skill_Left_Axe,
  ], // Shadowblade
  24: [
    eProperty.Skill_Hammer,
    eProperty.Skill_Sword,
    eProperty.Skill_Axe,
    eProperty.Skill_Battlesongs,
    eProperty.Skill_Parry,
  ], // Skald
  25: [
    eProperty.Skill_Stealth,
    eProperty.Skill_Sword,
    eProperty.Skill_Spear,
    eProperty.Skill_Composite,
    eProperty.Skill_BeastCraft,
  ], // Hunter
  26: [
    eProperty.Skill_Mending,
    eProperty.Skill_Pacification,
    eProperty.Skill_Augmentation,
  ], // Healer
  27: [
    eProperty.Skill_Darkness,
    eProperty.Skill_Suppression,
    eProperty.Skill_Summoning,
  ], // Spiritmaster
  28: [
    eProperty.Skill_Mending,
    eProperty.Skill_Subterranean,
    eProperty.Skill_Augmentation,
  ], // Shaman
  29: [
    eProperty.Skill_Darkness,
    eProperty.Skill_Suppression,
    eProperty.Skill_Runecarving,
  ], // Runemaster
  30: [
    eProperty.Skill_Darkness,
    eProperty.Skill_Suppression,
    eProperty.Skill_BoneArmy,
  ], // Bonedancer
  31: [
    eProperty.Skill_Axe,
    eProperty.Skill_Hammer,
    eProperty.Skill_Sword,
    eProperty.Skill_Left_Axe,
    eProperty.Skill_Parry,
  ], // Berserker
  32: [
    eProperty.Skill_Axe,
    eProperty.Skill_Hammer,
    eProperty.Skill_Sword,
    eProperty.Skill_HandToHand,
    eProperty.Skill_Parry,
    eProperty.Skill_Savagery,
  ], // Savage
  // Hibernia
  40: [eProperty.Skill_Light, eProperty.Skill_Void, eProperty.Skill_Mana], // Eldritch
  41: [
    eProperty.Skill_Light,
    eProperty.Skill_Mana,
    eProperty.Skill_Enchantments,
  ], // Enchanter
  42: [eProperty.Skill_Light, eProperty.Skill_Mentalism, eProperty.Skill_Mana], // Mentalist
  43: [
    eProperty.Skill_Blades,
    eProperty.Skill_Blunt,
    eProperty.Skill_Piercing,
    eProperty.Skill_Celtic_Dual,
    eProperty.Skill_Shields,
    eProperty.Skill_Parry,
  ], // Blademaster
  44: [
    eProperty.Skill_Blades,
    eProperty.Skill_Blunt,
    eProperty.Skill_Piercing,
    eProperty.Skill_Celtic_Spear,
    eProperty.Skill_Large_Weapon,
    eProperty.Skill_Shields,
    eProperty.Skill_Parry,
  ], // Hero
  45: [
    eProperty.Skill_Blades,
    eProperty.Skill_Blunt,
    eProperty.Skill_Piercing,
    eProperty.Skill_Large_Weapon,
    eProperty.Skill_Shields,
    eProperty.Skill_Parry,
    eProperty.Skill_Valor,
  ], // Champion
  46: [
    eProperty.Skill_Regrowth,
    eProperty.Skill_Nurture,
    eProperty.Skill_Blades,
    eProperty.Skill_Blunt,
    eProperty.Skill_Parry,
  ], // Warden
  47: [
    eProperty.Skill_Regrowth,
    eProperty.Skill_Nurture,
    eProperty.Skill_Nature,
  ], // Druid
  48: [
    eProperty.Skill_Regrowth,
    eProperty.Skill_Nurture,
    eProperty.Skill_Music,
    eProperty.Skill_Blades,
    eProperty.Skill_Blunt,
  ], // Bard
  49: [
    eProperty.Skill_Stealth,
    eProperty.Skill_Blades,
    eProperty.Skill_Piercing,
    eProperty.Skill_Celtic_Dual,
    eProperty.Skill_Critical_Strike,
    eProperty.Skill_Envenom,
    eProperty.Skill_Nightshade,
  ], // Nightshade
  50: [
    eProperty.Skill_Stealth,
    eProperty.Skill_Blades,
    eProperty.Skill_Piercing,
    eProperty.Skill_Celtic_Dual,
    eProperty.Skill_RecurvedBow,
    eProperty.Skill_Pathfinding,
  ], // Ranger
  55: [
    eProperty.Skill_Arboreal,
    eProperty.Skill_Creeping,
    eProperty.Skill_Verdant,
  ], // Animist
  56: [eProperty.Skill_Arboreal, eProperty.Skill_Parry, eProperty.Skill_Scythe], // Valewalker
};

/** Each group bonus paired with the skills it boosts. */
const SKILL_GROUP_BONUSES: Array<[number, Set<number>]> = [
  [eProperty.AllMeleeWeaponSkills, MELEE_WEAPON_SKILLS],
  [eProperty.AllDualWieldingSkills, DUAL_WIELDING_SKILLS],
  [eProperty.AllArcherySkills, ARCHERY_SKILLS],
  [eProperty.AllMagicSkills, MAGIC_SKILLS],
];

/**
 * The skill bonuses worth offering a class: its own spec skills, plus the group
 * bonuses that reach at least one of them. Null for an unknown class, meaning
 * there is no class filter to apply.
 */
export function getSelectableSkillProps(classId: number): Set<number> | null {
  const classSkills = CLASS_SKILLS[classId];
  if (!classSkills) return null;
  const props = new Set<number>(classSkills);
  for (const [bonus, group] of SKILL_GROUP_BONUSES) {
    if (classSkills.some((skill) => group.has(skill))) props.add(bonus);
  }
  props.add(eProperty.AllSkills);
  return props;
}
