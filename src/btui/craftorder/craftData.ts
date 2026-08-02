import {
  canUseItemInLeftHand,
  eInventorySlot,
  eObjectType,
  eProperty,
  getItemConLevel,
} from "../../util";
import { scgems } from "../../data/scgems";
import {
  ALL_CLASSES,
  getRealmForClass,
  getSelectableSkillProps,
} from "../templatebuilder/ClassData";
import classWeaponSlots from "../../data/class_weapon_slots.json";
import { getClassManaStat } from "../templatebuilder/shared";
import armorCraftData from "../../data/crafting/craft_armorcraft.json";
import clothworkingData from "../../data/crafting/craft_clothworking.json";
import leathercraftingData from "../../data/crafting/craft_leathercrafting.json";
import tailoringData from "../../data/crafting/craft_tailoring.json";
import weaponCraftData from "../../data/crafting/craft_weaponcraft.json";
import fletchingData from "../../data/crafting/craft_fletching.json";
import spellcraftData from "../../data/crafting/craft_spellcraft.json";

/**
 * Craft-order domain data shared by the template builder and the standalone
 * New Order flow: recipe lookups, spellcraft imbue math, and the dropdown
 * option lists both screens build their pickers from.
 */

// A spellcrafted bonus line as the pickers edit it, before it resolves to a gem.
export interface CraftEffect {
  id: number;
  type: string; // "Stats", "Resists", "Hits", "Power", "Focus", "Skills"
  effect: number; // eProperty value
  value: number;
}

// Effect type categories for the type dropdown
export const EFFECT_TYPES = [
  { value: "Stats", label: "Stats" },
  { value: "Resists", label: "Resists" },
  { value: "Hits", label: "H.P." },
  { value: "Power", label: "Power" },
  { value: "Focus", label: "Focus" },
  { value: "Skills", label: "Skills" },
];

// Get effects based on type
export const getEffectsByType = (
  type: string,
): { value: number; label: string }[] => {
  switch (type) {
    case "Stats":
      return [
        { value: eProperty.Strength, label: "Strength" },
        { value: eProperty.Constitution, label: "Constitution" },
        { value: eProperty.Dexterity, label: "Dexterity" },
        { value: eProperty.Quickness, label: "Quickness" },
        { value: eProperty.Intelligence, label: "Intelligence" },
        { value: eProperty.Empathy, label: "Empathy" },
        { value: eProperty.Piety, label: "Piety" },
        { value: eProperty.Charisma, label: "Charisma" },
        { value: eProperty.Acuity, label: "Acuity" },
      ];
    case "Hits":
      return [{ value: eProperty.MaxHealth, label: "Hits" }];
    case "Power":
      return [{ value: eProperty.MaxMana, label: "Power" }];
    case "Resists":
      return [
        { value: eProperty.Resist_Thrust, label: "Thrust" },
        { value: eProperty.Resist_Crush, label: "Crush" },
        { value: eProperty.Resist_Slash, label: "Slash" },
        { value: eProperty.Resist_Heat, label: "Heat" },
        { value: eProperty.Resist_Cold, label: "Cold" },
        { value: eProperty.Resist_Matter, label: "Matter" },
        { value: eProperty.Resist_Energy, label: "Energy" },
        { value: eProperty.Resist_Spirit, label: "Spirit" },
        { value: eProperty.Resist_Body, label: "Body" },
      ];
    case "Skills":
      return [
        { value: eProperty.Skill_Two_Handed, label: "Two Handed" },
        { value: eProperty.Skill_Body, label: "Body Magic" },
        { value: eProperty.Skill_Chants, label: "Chants" },
        { value: eProperty.Skill_Critical_Strike, label: "Critical Strike" },
        { value: eProperty.Skill_Cross_Bows, label: "Crossbows" },
        { value: eProperty.Skill_Crushing, label: "Crush Skill" },
        { value: eProperty.Skill_Death_Servant, label: "Death Servant" },
        { value: eProperty.Skill_DeathSight, label: "Deathsight" },
        { value: eProperty.Skill_Dual_Wield, label: "Dual Wield" },
        { value: eProperty.Skill_Earth, label: "Earth Magic" },
        { value: eProperty.Skill_Enhancement, label: "Enhancement" },
        { value: eProperty.Skill_Envenom, label: "Envenom" },
        { value: eProperty.Skill_Fire, label: "Fire Magic" },
        { value: eProperty.Skill_Flexible_Weapon, label: "Flexible" },
        { value: eProperty.Skill_Cold, label: "Cold Magic" },
        { value: eProperty.Skill_Instruments, label: "Instruments" },
        { value: eProperty.Skill_Long_bows, label: "Longbows" },
        { value: eProperty.Skill_Matter, label: "Matter Magic" },
        { value: eProperty.Skill_Mind, label: "Mind Magic" },
        { value: eProperty.Skill_Pain_working, label: "Painworking" },
        { value: eProperty.Skill_Parry, label: "Parry" },
        { value: eProperty.Skill_Polearms, label: "Polearms" },
        { value: eProperty.Skill_Rejuvenation, label: "Rejuvenation" },
        { value: eProperty.Skill_Shields, label: "Shields" },
        { value: eProperty.Skill_Slashing, label: "Slash Skill" },
        { value: eProperty.Skill_Smiting, label: "Smiting" },
        { value: eProperty.Skill_SoulRending, label: "Soul Rending" },
        { value: eProperty.Skill_Spirit, label: "Spirit Magic" },
        { value: eProperty.Skill_Staff, label: "Staff" },
        { value: eProperty.Skill_Stealth, label: "Stealth" },
        { value: eProperty.Skill_Thrusting, label: "Thrust Skill" },
        { value: eProperty.Skill_Wind, label: "Wind Magic" },
        { value: eProperty.Skill_Sword, label: "Sword" },
        { value: eProperty.Skill_Hammer, label: "Hammer" },
        { value: eProperty.Skill_Axe, label: "Axe" },
        { value: eProperty.Skill_Left_Axe, label: "Left Axe" },
        { value: eProperty.Skill_Spear, label: "Spear" },
        { value: eProperty.Skill_Mending, label: "Mending" },
        { value: eProperty.Skill_Augmentation, label: "Augmentation" },
        { value: eProperty.Skill_Darkness, label: "Darkness" },
        { value: eProperty.Skill_Suppression, label: "Suppression" },
        { value: eProperty.Skill_Runecarving, label: "Runecarving" },
        { value: eProperty.Skill_Stormcalling, label: "Stormcalling" },
        { value: eProperty.Skill_BeastCraft, label: "Beastcraft" },
        { value: eProperty.Skill_Light, label: "Light" },
        { value: eProperty.Skill_Void, label: "Void" },
        { value: eProperty.Skill_Mana, label: "Mana" },
        { value: eProperty.Skill_Composite, label: "Composite Bow" },
        { value: eProperty.Skill_Battlesongs, label: "Battlesongs" },
        { value: eProperty.Skill_Enchantments, label: "Enchantments" },
        { value: eProperty.Skill_Blades, label: "Blades" },
        { value: eProperty.Skill_Blunt, label: "Blunt" },
        { value: eProperty.Skill_Piercing, label: "Piercing" },
        { value: eProperty.Skill_Large_Weapon, label: "Large Weapons" },
        { value: eProperty.Skill_Mentalism, label: "Mentalism" },
        { value: eProperty.Skill_Regrowth, label: "Regrowth" },
        { value: eProperty.Skill_Nurture, label: "Nurture" },
        { value: eProperty.Skill_Nature, label: "Nature" },
        { value: eProperty.Skill_Music, label: "Music" },
        { value: eProperty.Skill_Celtic_Dual, label: "Celtic Dual" },
        { value: eProperty.Skill_Celtic_Spear, label: "Celtic Spear" },
        { value: eProperty.Skill_RecurvedBow, label: "Recurve Bow" },
        { value: eProperty.Skill_Valor, label: "Valor" },
        { value: eProperty.Skill_Subterranean, label: "Subterranean" },
        { value: eProperty.Skill_BoneArmy, label: "Bone Army" },
        { value: eProperty.Skill_Verdant, label: "Verdant Path" },
        { value: eProperty.Skill_Creeping, label: "Creeping Path" },
        { value: eProperty.Skill_Arboreal, label: "Arboreal Path" },
        { value: eProperty.Skill_Scythe, label: "Scythe" },
        { value: eProperty.Skill_Thrown_Weapons, label: "Thrown Weapons" },
        { value: eProperty.Skill_HandToHand, label: "Hand to Hand" },
        { value: eProperty.Skill_Pacification, label: "Pacification" },
        { value: eProperty.Skill_Summoning, label: "Summoning" },
        { value: eProperty.Skill_Archery, label: "Archery" },
        { value: eProperty.AllMagicSkills, label: "All Magic Skills" },
        {
          value: eProperty.AllMeleeWeaponSkills,
          label: "All Melee Weapon Skills",
        },
        {
          value: eProperty.AllDualWieldingSkills,
          label: "All Dual Wielding Skills",
        },
        { value: eProperty.AllArcherySkills, label: "All Archery Skills" },
        { value: eProperty.AllSkills, label: "All Skills" },
      ];
    case "Focus":
      return [
        { value: eProperty.AllFocusLevels, label: "All Focus Spells" },
        { value: 120, label: "Darkness" },
        { value: 121, label: "Suppression" },
        { value: 122, label: "Runecarving" },
        { value: 123, label: "Spirit" },
        { value: 124, label: "Fire" },
        { value: 125, label: "Air" },
        { value: 126, label: "Cold" },
        { value: 127, label: "Earth" },
        { value: 128, label: "Light" },
        { value: 129, label: "Body" },
        { value: 130, label: "Matter" },
        { value: 132, label: "Mind" },
        { value: 133, label: "Void" },
        { value: 134, label: "Mana" },
        { value: 135, label: "Enchantments" },
        { value: 136, label: "Mentalism" },
        { value: eProperty.Focus_Summoning, label: "Summoning" },
        { value: eProperty.Focus_BoneArmy, label: "Bone Army" },
        { value: eProperty.Focus_PainWorking, label: "Pain Working" },
        { value: eProperty.Focus_DeathSight, label: "Death Sight" },
        { value: eProperty.Focus_DeathServant, label: "Death Servant" },
        { value: eProperty.Focus_Verdant, label: "Verdant" },
        { value: eProperty.Focus_CreepingPath, label: "Creeping Path" },
        { value: eProperty.Focus_Arboreal, label: "Arboreal" },
      ];
    default:
      return [];
  }
};

// Flat lookup: eProperty value → display label (built from getEffectsByType)
export const PROPERTY_LABEL: Record<number, string> = {};
for (const type of ["Stats", "Hits", "Power", "Resists", "Skills", "Focus"]) {
  for (const e of getEffectsByType(type)) PROPERTY_LABEL[e.value] = e.label;
}

// The four mana stats that "compete" — at most one applies per class.
// Used to hide the irrelevant three from the stats overview and craft dropdown.
export const COMPETING_MANA_STATS = new Set<number>([
  eProperty.Intelligence,
  eProperty.Piety,
  eProperty.Empathy,
  eProperty.Charisma,
]);

// Get value options based on effect type
export const getValueOptions = (effectType: number): number[] => {
  if (effectType >= eProperty.Stat_First && effectType <= eProperty.Stat_Last) {
    // Stats: 1-28 in increments
    return [1, 4, 7, 10, 13, 16, 19, 22, 25, 28];
  } else if (effectType === eProperty.MaxHealth) {
    // HP: 4-200 in increments
    return [
      4, 12, 20, 28, 36, 44, 52, 60, 68, 76, 84, 92, 100, 108, 116, 124, 132,
      140, 148, 156, 164, 172, 180, 188, 196, 200,
    ];
  } else if (effectType === eProperty.MaxMana) {
    // Power: 1-26
    return [1, 2, 3, 5, 6, 7, 9, 11, 13, 15, 17, 19, 21, 23, 25, 26];
  } else if (
    effectType >= eProperty.Resist_First &&
    effectType <= eProperty.Resist_Last
  ) {
    // Resists: 1-17
    return [1, 2, 3, 5, 7, 9, 11, 13, 15, 17];
  } else if (
    effectType >= eProperty.Skill_First &&
    effectType <= eProperty.Skill_Last
  ) {
    // Skills: 1-11
    return [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
  } else if (
    effectType === eProperty.AllMagicSkills ||
    effectType === eProperty.AllMeleeWeaponSkills ||
    effectType === eProperty.AllDualWieldingSkills ||
    effectType === eProperty.AllArcherySkills ||
    effectType === eProperty.AllSkills
  ) {
    // All X Skills bonuses: same range as individual skills
    return [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
  } else if (effectType >= 120) {
    // Focus: 5-50
    return [5, 10, 15, 20, 25, 30, 35, 40, 45, 50];
  }
  return [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
};

// Max imbue points based on item level (default to level 51)
// Banker's rounding (round half to even) — matches .NET Math.Round default.
const bankersRound = (x: number): number => {
  const floor = Math.floor(x);
  const diff = x - floor;
  if (diff !== 0.5) return Math.round(x);
  // Exactly halfway — round to nearest even
  return floor % 2 === 0 ? floor : floor + 1;
};

/**
 * Per-gem imbue cost, matching server-side C# behavior.
 * All integer arithmetic — truncate toward zero.
 */
export const gemCost = (bonusType: number, bonusValue: number): number => {
  let cost: number;
  if (bonusType >= eProperty.Stat_First && bonusType <= eProperty.Stat_Last) {
    // Stats: ((v-1)*2/3) + 1  e.g. +25 → 17
    cost = Math.trunc(((bonusValue - 1) * 2) / 3) + 1;
  } else if (bonusType === eProperty.MaxMana) {
    // Power pool: (v*2) - 2  e.g. +1 → 0 (clamped), +5 → 8
    cost = bonusValue * 2 - 2;
  } else if (bonusType === eProperty.MaxHealth) {
    // Hits: v/4  e.g. +60 → 15
    cost = Math.trunc(bonusValue / 4);
  } else if (
    bonusType >= eProperty.Resist_First &&
    bonusType <= eProperty.Resist_Last
  ) {
    // Resists: (v*2) - 2  e.g. +9 → 16
    cost = bonusValue * 2 - 2;
  } else if (
    bonusType >= eProperty.Skill_First &&
    bonusType <= eProperty.Skill_Last
  ) {
    // Skills: (v-1)*5  e.g. +11 → 50
    cost = (bonusValue - 1) * 5;
  } else {
    cost = 1;
  }
  return cost < 1 ? 1 : cost;
};

/**
 * Total imbue for a set of gem costs.
 *
 * Rules:
 * - The most expensive gem counts fully.
 * - All other gems count at half value.
 *
 * Equivalent to: (sum(costs) + max(costs)) / 2
 */
export const totalImbueCost = (costs: number[]): number => {
  if (costs.length === 0) return 0;
  const sum = costs.reduce((a, b) => a + b, 0);
  const max = Math.max(...costs);
  return (sum + max) / 2;
};

/** Formats imbue values without rounding away decimal precision. */
export const formatImbueValue = (value: number): string => {
  const normalized = Object.is(value, -0) ? 0 : value;
  return normalized.toString();
};

/**
 * Maximum imbue capacity for an item of the given level and quality.
 * Uses banker's rounding to match .NET behavior.
 */
export const maxImbue = (itemLevel: number, itemQuality: number): number => {
  if (itemLevel < 1) return 0;
  let multiplier: number;
  if (itemQuality >= 100) multiplier = 0.625;
  else if (itemQuality >= 99) multiplier = 0.55;
  else if (itemQuality >= 98) multiplier = 0.475;
  else if (itemQuality >= 97) multiplier = 0.42;
  else if (itemQuality >= 96) multiplier = 0.353;
  else if (itemQuality >= 95) multiplier = 0.295;
  else multiplier = 0.2;
  return bankersRound(multiplier * itemLevel);
};

// Alias kept so call sites referencing the old name continue to work.
export const getGemImbuePoints = gemCost;

/**
 * Per-effect imbue contribution, weighted the same way as the total:
 * the highest-cost effect at full value, every other at half.
 */
export const getImbueByEffectId = (
  effects: CraftEffect[],
): Map<number, number> => {
  const entries = effects
    .filter((e) => e.effect && e.value)
    .map((e) => ({ id: e.id, cost: gemCost(e.effect, e.value) }));

  const contributions = new Map<number, number>();
  if (entries.length === 0) return contributions;

  let maxIndex = 0;
  for (let i = 1; i < entries.length; i++) {
    if (entries[i].cost > entries[maxIndex].cost) {
      maxIndex = i;
    }
  }

  for (let i = 0; i < entries.length; i++) {
    const entry = entries[i];
    contributions.set(entry.id, i === maxIndex ? entry.cost : entry.cost / 2);
  }

  return contributions;
};

// Quality multipliers for DAoC crafted items — ordered lowest→highest so
// getMinCraftQuality returns the MINIMUM quality tier that can hold the imbue.
export const CRAFT_OVERCHARGE_MAX = 5.5;
// Max imbue points for a level 51 quality-100 item including full overcharge (32 + 5.5 = 37.5).
export const MAX_IMBUE_POINTS = maxImbue(51, 100) + CRAFT_OVERCHARGE_MAX;

/** The quality tiers a crafted item can be ordered at. */
export const CRAFT_QUALITY_TIERS = [94, 95, 96, 97, 98, 99, 100];

/**
 * Returns the minimum quality (94–100) needed to fit totalImbue points
 * at the given itemLevel (accounting for overcharging), or null if impossible.
 * Uses banker's rounding to match server-side .NET behavior.
 */
export const getMinCraftQuality = (
  totalImbue: number,
  itemLevel: number,
): number | null => {
  for (const quality of CRAFT_QUALITY_TIERS) {
    const baseMax = maxImbue(itemLevel, quality);
    if (totalImbue <= baseMax + CRAFT_OVERCHARGE_MAX) return quality;
  }
  return null;
};

/** The most SC gems one crafted item can hold. */
export const MAX_GEMS_PER_ITEM = 4;

/** A gem line reduced to what the spellcraft rules care about. */
export interface GemBonus {
  bonusType: number;
  bonusValue: number;
}

/**
 * The bonus types other rows already claim. A gem only applies once per item,
 * so a second gem of the same bonus type makes the piece uncraftable — the
 * pickers use this to leave those bonuses off their dropdowns.
 */
export const getUsedBonusTypes = (
  effects: CraftEffect[],
  exceptId?: number,
): Set<number> =>
  new Set(
    effects
      .filter((e) => e.id !== exceptId && e.effect > 0)
      .map((e) => e.effect),
  );

/** The first bonus type carried by two gems, or null when they're all distinct. */
export const findDuplicateBonusType = (gems: GemBonus[]): number | null => {
  const seen = new Set<number>();
  for (const gem of gems) {
    if (seen.has(gem.bonusType)) return gem.bonusType;
    seen.add(gem.bonusType);
  }
  return null;
};

/**
 * Why this set of gems can't all go on one item, or null when it can. The two
 * mistakes an order can't recover from: two gems of the same bonus type (only
 * one of them would ever apply) and more imbue than the piece can hold.
 */
export const validateGemSet = (
  gems: GemBonus[],
  itemLevel: number,
  quality: number,
): string | null => {
  const duplicate = findDuplicateBonusType(gems);
  if (duplicate !== null) {
    const label = PROPERTY_LABEL[duplicate] ?? "bonus";
    return `Two ${label} gems — an item can only take one gem per bonus.`;
  }
  if (gems.length > MAX_GEMS_PER_ITEM) {
    return `${gems.length} gems — an item can only take ${MAX_GEMS_PER_ITEM}.`;
  }
  const level = itemLevel > 0 ? itemLevel : 51;
  const imbue = totalImbueCost(
    gems.map((g) => gemCost(g.bonusType, g.bonusValue)),
  );
  const capacity = maxImbue(level, quality) + CRAFT_OVERCHARGE_MAX;
  if (imbue > capacity) {
    const best = getMinCraftQuality(imbue, level);
    return best === null
      ? `${formatImbueValue(imbue)} imbue — over what a level ${level} item can hold even at 100% quality.`
      : `${formatImbueValue(imbue)} imbue — over the ${formatImbueValue(
          capacity,
        )} a level ${level} ${quality}% item holds. Raise the quality to ${best}%.`;
  }
  return null;
};

/** The same check against the bonus rows a picker is editing. */
export const validateCraftEffects = (
  effects: CraftEffect[],
  itemLevel: number,
  quality: number,
): string | null =>
  validateGemSet(
    effects
      .filter((e) => e.effect > 0 && e.value > 0)
      .map((e) => ({ bonusType: e.effect, bonusValue: e.value })),
    itemLevel,
    quality,
  );

// All crafting recipes for armor pieces, merged from the local JSON data files
export const ALL_ARMOR_RECIPES: any[] = [
  ...(armorCraftData as any[]),
  ...(clothworkingData as any[]),
  ...(leathercraftingData as any[]),
  ...(tailoringData as any[]),
];

export const ALL_WEAPON_RECIPES: any[] = [
  ...(weaponCraftData as any[]),
  ...(fletchingData as any[]),
];

export const ALL_CRAFTED_ITEM_RECIPES: any[] = [
  ...ALL_ARMOR_RECIPES,
  ...ALL_WEAPON_RECIPES,
];

// Module-level map from lowercase id_nb → full recipe (with ingredient models) for spellcrafting
export const SC_RECIPE_MAP: Record<string, any> = {};
for (const r of spellcraftData as any[]) {
  if (r.id_nb) SC_RECIPE_MAP[r.id_nb.toLowerCase()] = r;
}

// Precompute which bonus types have SC gems per realm so skill/focus pickers
// can be realm-filtered.
const SCGEM_TYPES_BY_REALM: Record<number, Set<number>> = {
  1: new Set(),
  2: new Set(),
  3: new Set(),
};
for (const _gem of scgems) {
  SCGEM_TYPES_BY_REALM[_gem.Realm]?.add(_gem.Bonus1Type);
}

/** The SC gems that grant `bonusType`, limited to the realm when known. */
export const getScGemsForRealm = (bonusType: number, realm: number) =>
  scgems
    .filter(
      (gem) =>
        gem.Bonus1Type === bonusType && (realm === 0 || gem.Realm === realm),
    )
    .map((gem) => ({
      id: gem.Id_nb,
      name: gem.NAME,
      bonus: gem.Bonus1,
      realm: gem.Realm,
    }));

/** The gem that carries an exact bonus, preferring the realm's own version. */
export const findScGem = (
  bonusType: number,
  bonusValue: number,
  realm: number,
) => {
  const candidates = scgems.filter(
    (g) => g.Bonus1Type === bonusType && g.Bonus1 === bonusValue,
  );
  return realm > 0
    ? (candidates.find((g) => g.Realm === realm) ?? candidates[0])
    : candidates[0];
};

/**
 * Every bonus of this type the class's realm has an SC gem for. Stats drop the
 * three mana stats the class can't use; Focus is never filtered — all focus
 * schools stay selectable. A class of 0 means "unknown", which shows
 * everything.
 */
const getRealmEffects = (
  type: string,
  classId: number,
): { value: number; label: string }[] => {
  const effects = getEffectsByType(type);
  if (type === "Stats" && classId !== 0) {
    const manaStat = getClassManaStat(classId);
    return effects.filter(
      (e) => !COMPETING_MANA_STATS.has(e.value) || e.value === manaStat,
    );
  }
  if (type !== "Skills") return effects;
  const realm = getRealmForClass(classId);
  if (realm === 0) return effects;
  const realmTypes = SCGEM_TYPES_BY_REALM[realm] ?? new Set<number>();
  return effects.filter((e) => realmTypes.has(e.value));
};

/**
 * The same list narrowed to what the class can actually use: a gem boosting a
 * skill line it can't train is dead weight on the piece, so those never reach
 * a spellcraft picker.
 */
export const getEffectsForClassRealm = (
  type: string,
  classId: number,
): { value: number; label: string }[] => {
  const effects = getRealmEffects(type, classId);
  if (type !== "Skills") return effects;
  const classProps = getSelectableSkillProps(classId);
  return classProps ? effects.filter((e) => classProps.has(e.value)) : effects;
};

/**
 * The whole realm list, with the class's own skills first. Drop items aren't
 * built to order — one can carry any skill on it — so nothing is taken away
 * here; the lines the class cares about just sort to the top of the dropdown.
 */
export const getClassFirstEffects = (
  type: string,
  classId: number,
): { value: number; label: string }[] => {
  const effects = getRealmEffects(type, classId);
  if (type !== "Skills") return effects;
  const classProps = getSelectableSkillProps(classId);
  if (!classProps) return effects;
  return [
    ...effects.filter((e) => classProps.has(e.value)),
    ...effects.filter((e) => !classProps.has(e.value)),
  ];
};

/**
 * Same list, minus any bonus with no gem to buy in the class's realm — an
 * order can only ask for gems that actually exist.
 */
export const getGemBackedEffects = (
  type: string,
  classId: number,
): { value: number; label: string }[] => {
  const realm = getRealmForClass(classId);
  return getEffectsForClassRealm(type, classId).filter(
    (e) => getScGemsForRealm(e.value, realm).length > 0,
  );
};

export const ARMOR_SLOT_SET = new Set<eInventorySlot>([
  eInventorySlot.HeadArmor,
  eInventorySlot.TorsoArmor,
  eInventorySlot.ArmsArmor,
  eInventorySlot.HandsArmor,
  eInventorySlot.LegsArmor,
  eInventorySlot.FeetArmor,
]);

export const WEAPON_SLOT_SET = new Set<eInventorySlot>([
  eInventorySlot.RightHandWeapon,
  eInventorySlot.LeftHandWeapon,
  eInventorySlot.TwoHandWeapon,
  eInventorySlot.DistanceWeapon,
]);

/** Armor slots default to the highest armor type the class can wear; weapon
 *  slots have no sensible default. */
export const getDefaultArmorTypeForSlot = (
  slot: eInventorySlot | null,
  classId: number,
): number =>
  slot !== null && ARMOR_SLOT_SET.has(slot)
    ? (ALL_CLASSES.find((c) => c.id === classId)?.armorType ?? 0)
    : 0;

const ARMOR_TIER_LABELS: Array<{ value: number; label: string }> = [
  { value: eObjectType.Cloth, label: "Cloth" },
  { value: eObjectType.Leather, label: "Leather" },
  { value: eObjectType.Studded, label: "Studded" },
  { value: eObjectType.Reinforced, label: "Reinforced" },
  { value: eObjectType.Chain, label: "Chain" },
  { value: eObjectType.Scale, label: "Scale" },
  { value: eObjectType.Plate, label: "Plate" },
];

// Each realm wears its own ladder of armor tiers, lightest first. A class can
// wear everything up to its own tier, so the ladder doubles as the rank order.
const REALM_ARMOR_TIERS: Record<number, number[]> = {
  1: [
    eObjectType.Cloth,
    eObjectType.Leather,
    eObjectType.Studded,
    eObjectType.Chain,
    eObjectType.Plate,
  ],
  2: [
    eObjectType.Cloth,
    eObjectType.Leather,
    eObjectType.Studded,
    eObjectType.Chain,
  ],
  3: [
    eObjectType.Cloth,
    eObjectType.Leather,
    eObjectType.Reinforced,
    eObjectType.Scale,
  ],
};

/** Armor tiers the class can wear, lightest first. */
export const getArmorTypeOptionsForClass = (
  classId: number,
): Array<{ value: number; label: string }> => {
  const realm = getRealmForClass(classId);
  const maxArmor =
    ALL_CLASSES.find((c) => c.id === classId)?.armorType ?? eObjectType.Plate;
  const order =
    REALM_ARMOR_TIERS[realm] ?? ARMOR_TIER_LABELS.map((t) => t.value);
  const tiers = ARMOR_TIER_LABELS.filter((t) => order.includes(t.value));
  const maxRank = order.indexOf(maxArmor);
  return tiers.filter((t) => {
    const rank = order.indexOf(t.value);
    return rank === -1 || maxRank === -1 || rank <= maxRank;
  });
};

export const prettifyObjectTypeLabel = (objectType: number): string => {
  switch (objectType) {
    case eObjectType.ThrustWeapon:
      return "Thrust Weapon";
    case eObjectType.TwoHandedWeapon:
      return "Two-Handed Weapon";
    case eObjectType.PolearmWeapon:
      return "Polearm";
    case eObjectType.Piercing:
      return "Piercing Weapon";
    case eObjectType.LargeWeapons:
      return "Large Weapon";
    case eObjectType.CelticSpear:
      return "Celtic Spear";
    case eObjectType.RecurvedBow:
      return "Recurve Bow";
    case eObjectType.CompositeBow:
      return "Composite Bow";
    case eObjectType.MaulerStaff:
      return "Mauler Staff";
    default:
      return (
        eObjectType[objectType]
          ?.replace(/([a-z])([A-Z])/g, "$1 $2")
          .replace(/\bWeapon\b/g, "Weapon") ?? "Weapon"
      );
  }
};

export const getCraftRecipeVariantMeta = (
  recipe: any,
): { key: string; label: string } => {
  const objectType = recipe.item?.object_type ?? 0;
  const name = String(recipe.name ?? recipe.item?.name ?? "").toLowerCase();

  const namedVariant = (
    checks: Array<{ token: string; key: string; label: string }>,
  ) => {
    const found = checks.find((entry) => name.includes(entry.token));
    return found ? { key: found.key, label: found.label } : null;
  };

  // Shields group by the size the server gates them on, not by their name:
  // "heater shield" and "kite shield" recipes each come in more than one size.
  if (objectType === eObjectType.Shield) {
    const size = getShieldSize(recipe);
    const label = size ? SHIELD_SIZE_NAMES[size] : null;
    return label
      ? { key: `shield-${label.toLowerCase()}`, label: `${label} Shield` }
      : { key: "shield", label: "Shield" };
  }

  if (objectType === eObjectType.Instrument) {
    if (name.includes("harp")) {
      return { key: "harp", label: "Harp" };
    }
    return { key: "instrument", label: "Instrument" };
  }

  if (objectType === eObjectType.TwoHandedWeapon) {
    return (
      namedVariant([
        { token: "great sword", key: "great-sword", label: "Great Sword" },
        {
          token: "two handed sword",
          key: "two-handed-sword",
          label: "Two-Handed Sword",
        },
        {
          token: "two handed war hammer",
          key: "two-handed-war-hammer",
          label: "Two-Handed War Hammer",
        },
        {
          token: "great hammer",
          key: "great-hammer",
          label: "Great Hammer",
        },
        { token: "great axe", key: "great-axe", label: "Great Axe" },
      ]) ?? { key: "two-handed-weapon", label: "Two-Handed Weapon" }
    );
  }

  if (objectType === eObjectType.LargeWeapons) {
    return (
      namedVariant([
        { token: "great sword", key: "great-sword", label: "Great Sword" },
        {
          token: "two handed sword",
          key: "two-handed-sword",
          label: "Two-Handed Sword",
        },
        { token: "great hammer", key: "great-hammer", label: "Great Hammer" },
        {
          token: "big shillelagh",
          key: "big-shillelagh",
          label: "Big Shillelagh",
        },
        {
          token: "two-hand spiked mace",
          key: "two-hand-spiked-mace",
          label: "Two-Handed Spiked Mace",
        },
        { token: "large axe", key: "large-axe", label: "Large Axe" },
        { token: "great axe", key: "great-axe", label: "Great Axe" },
      ]) ?? { key: "large-weapons-family", label: "Large Weapons Family" }
    );
  }

  if (objectType === eObjectType.PolearmWeapon) {
    return (
      namedVariant([
        { token: "halberd", key: "halberd", label: "Halberd" },
      ]) ?? { key: "polearm", label: "Polearm" }
    );
  }

  if (objectType === eObjectType.Scythe) {
    return (
      namedVariant([
        {
          token: "great war scythe",
          key: "great-war-scythe",
          label: "Great War Scythe",
        },
        { token: "war scythe", key: "war-scythe", label: "War Scythe" },
        {
          token: "martial scythe",
          key: "martial-scythe",
          label: "Martial Scythe",
        },
        {
          token: "harvest scythe",
          key: "harvest-scythe",
          label: "Harvest Scythe",
        },
      ]) ?? { key: "scythe", label: "Scythe" }
    );
  }

  return {
    key: `obj-${objectType}`,
    label: prettifyObjectTypeLabel(objectType),
  };
};

/**
 * An item_type of 10 is a right-hand-only weapon and 11 one that either hand
 * can hold (`hand === 2`) — most one-handers are the former, so matching only
 * 11 would hide them from the main hand. Instruments are item_type 12 but
 * equip in the ranged slot, the way the server's class weapon table lists them.
 */
export const isCraftRecipeValidForSlot = (
  recipe: any,
  slot: eInventorySlot,
): boolean => {
  const item = recipe.item;
  if (!item) return false;

  if (ARMOR_SLOT_SET.has(slot)) {
    return (
      item.item_type === slot &&
      item.object_type >= eObjectType.GenericArmor &&
      item.object_type <= eObjectType.Scale
    );
  }

  if (!WEAPON_SLOT_SET.has(slot)) return false;

  switch (slot) {
    case eInventorySlot.RightHandWeapon:
      return (
        (item.item_type === 10 || item.item_type === 11) &&
        item.object_type !== eObjectType.Shield
      );
    case eInventorySlot.LeftHandWeapon:
      return (
        item.item_type === 11 &&
        (item.object_type === eObjectType.Shield ||
          canUseItemInLeftHand(item.hand))
      );
    case eInventorySlot.TwoHandWeapon:
      return (
        item.item_type === 12 && item.object_type !== eObjectType.Instrument
      );
    case eInventorySlot.DistanceWeapon:
      return (
        item.item_type === 13 || item.object_type === eObjectType.Instrument
      );
    default:
      return false;
  }
};

/**
 * Characters cap at level 50, but level-51 crafted gear is still the
 * best-in-slot piece they can wear. A level-50 reference level should look
 * up items as if it were 51, so that genuinely wearable level-51 pieces
 * don't get filtered out as "too high".
 */
export const effectiveCraftLevel = (level: number): number =>
  level >= 50 ? 51 : level;

export const getBestCraftRecipeForSelection = (
  objectType: number,
  variantKey: string,
  slot: eInventorySlot,
  level: number,
  realm: number,
): any | null => {
  const lookupLevel = effectiveCraftLevel(level);
  const candidates = ALL_CRAFTED_ITEM_RECIPES.filter((recipe) => {
    if (realm !== 0 && recipe.realm !== realm) return false;
    if (!isCraftRecipeValidForSlot(recipe, slot)) return false;
    if (objectType > 0 && recipe.item?.object_type !== objectType) return false;
    if (variantKey && getCraftRecipeVariantMeta(recipe).key !== variantKey) {
      return false;
    }
    return getItemConLevel(recipe.item?.level, lookupLevel) !== "daoc-purple";
  });

  if (candidates.length === 0) return null;
  candidates.sort((a, b) => b.item.level - a.item.level);
  return candidates[0];
};

/**
 * Every recipe matching a slot + type choice, lowest level first — the set the
 * New Order flow turns into its level dropdown. Unlike
 * getBestCraftRecipeForSelection this does not filter by con colour: the level
 * is the player's own pick, not something derived from a template level.
 */
export const getCraftRecipesForSelection = (
  objectType: number,
  variantKey: string,
  slot: eInventorySlot,
  realm: number,
  classId = 0,
): any[] => {
  if (objectType <= 0) return [];
  return ALL_CRAFTED_ITEM_RECIPES.filter((recipe) => {
    if (realm !== 0 && recipe.realm !== realm) return false;
    if (!isCraftRecipeValidForSlot(recipe, slot)) return false;
    if (recipe.item?.object_type !== objectType) return false;
    if (variantKey && getCraftRecipeVariantMeta(recipe).key !== variantKey) {
      return false;
    }
    return classId ? canClassUseShieldRecipe(recipe, classId) : true;
  }).sort((a, b) => (a.item?.level ?? 0) - (b.item?.level ?? 0));
};

/**
 * What each class may wield, per hand, straight from the server's loot
 * generator table (`class_weapon_slots.json`). Keyed by the numeric ids, which
 * match our enums exactly — only two names differ (the server's `Fired` is our
 * `Bow`, its `RecurveBow` our `RecurvedBow`).
 *
 * A class the table doesn't cover, or one that falls through to the server's
 * default branch, maps to nothing: callers treat that as "no data" and leave
 * their lists unfiltered rather than showing an empty one.
 */
const CLASS_WEAPONS_BY_SLOT = new Map<number, Map<number, Set<number>>>();
const CLASS_SHIELD_SIZES = new Map<number, Set<number>>();
for (const entry of Object.values(
  (classWeaponSlots as any).classes ?? {},
) as any[]) {
  if (entry.usesDefault || entry.id == null) continue;
  const bySlot = new Map<number, Set<number>>();
  const addType = (slotId: number, objectTypeId: number) => {
    const types = bySlot.get(slotId) ?? new Set<number>();
    types.add(objectTypeId);
    bySlot.set(slotId, types);
  };
  for (const weapon of entry.weapons ?? []) {
    if (weapon.slotId == null || weapon.objectTypeId == null) continue;
    addType(weapon.slotId, weapon.objectTypeId);
  }
  // The weapons list is what the loot generator rolls, which leaves a shield
  // off several classes that may still equip one — the shield block is the
  // entitlement, and ordering follows entitlement.
  if (entry.shield?.canUse && entry.shield.usableSizes?.length > 0) {
    CLASS_SHIELD_SIZES.set(entry.id, new Set<number>(entry.shield.usableSizes));
    addType(eInventorySlot.LeftHandWeapon, eObjectType.Shield);
  }
  if (bySlot.size > 0) CLASS_WEAPONS_BY_SLOT.set(entry.id, bySlot);
}

const SHIELD_SIZE_NAMES: Record<number, string> = {
  1: "Small",
  2: "Medium",
  3: "Large",
};

/**
 * A shield's size (1 small … 3 large), carried in the item's damage type. A
 * handful of Hibernian tower shields ship with it unset; those are large.
 */
export const getShieldSize = (recipe: any): number | null => {
  const size = recipe?.item?.damage_type;
  if (size >= 1 && size <= 3) return size;
  return String(recipe?.name ?? "")
    .toLowerCase()
    .includes("tower shield")
    ? 3
    : null;
};

/** The shield sizes a class may equip, or null when it may not equip one. */
export const getClassShieldSizes = (classId: number): Set<number> | null =>
  CLASS_SHIELD_SIZES.get(classId) ?? null;

/**
 * Whether a class may equip this recipe — a size check for shields, and true
 * for everything else, which the object-type filter already covers.
 */
export const canClassUseShieldRecipe = (
  recipe: any,
  classId: number,
): boolean => {
  if (recipe?.item?.object_type !== eObjectType.Shield) return true;
  const sizes = getClassShieldSizes(classId);
  if (!sizes) return !CLASS_WEAPONS_BY_SLOT.has(classId);
  const size = getShieldSize(recipe);
  return size !== null && sizes.has(size);
};

/** The weapon slots a class equips at all, or null when the table has no entry. */
export const getClassWeaponSlots = (
  classId: number,
): Set<eInventorySlot> | null => {
  const bySlot = CLASS_WEAPONS_BY_SLOT.get(classId);
  return bySlot ? new Set(bySlot.keys()) : null;
};

/** The weapon object types a class can put in one slot, or null when unknown. */
export const getClassWeaponObjectTypes = (
  classId: number,
  slot: eInventorySlot,
): Set<number> | null => CLASS_WEAPONS_BY_SLOT.get(classId)?.get(slot) ?? null;

export const getCraftTypeOptionsForSlot = (
  slot: eInventorySlot,
  realm: number,
  classId = 0,
): Array<{
  value: string;
  label: string;
  objectType: number;
  variantKey: string;
}> => {
  const options = new Map<
    string,
    { value: string; label: string; objectType: number; variantKey: string }
  >();
  const usableTypes = classId ? getClassWeaponObjectTypes(classId, slot) : null;

  for (const recipe of ALL_WEAPON_RECIPES) {
    if (realm !== 0 && recipe.realm !== realm) continue;
    if (!isCraftRecipeValidForSlot(recipe, slot)) continue;

    const objectType = recipe.item?.object_type ?? 0;
    if (objectType <= 0) continue;
    if (usableTypes && !usableTypes.has(objectType)) continue;
    if (classId && !canClassUseShieldRecipe(recipe, classId)) continue;

    const variant = getCraftRecipeVariantMeta(recipe);
    const value = `${objectType}:${variant.key}`;
    if (!options.has(value)) {
      options.set(value, {
        value,
        label: variant.label,
        objectType,
        variantKey: variant.key,
      });
    }
  }

  return [
    { value: "", label: "—", objectType: 0, variantKey: "" },
    ...Array.from(options.values()).sort((a, b) =>
      a.label.localeCompare(b.label),
    ),
  ];
};

/** Utility score for a single bonus line, used for the template builder's total-utility stat. */
export const calculateBonusTypeUtility = (
  bonusType: number,
  value: number,
): number => {
  if (bonusType >= eProperty.Stat_First && bonusType <= eProperty.Stat_Last)
    return (value * 2) / 3;
  if (bonusType === eProperty.MaxHealth) return value * 0.25;
  if (bonusType === eProperty.MaxMana) return value * 2;
  if (bonusType >= eProperty.Resist_First && bonusType <= eProperty.Resist_Last)
    return value * 2;
  if (bonusType >= eProperty.Skill_First && bonusType <= eProperty.Skill_Last)
    return value * 5;
  if (
    bonusType === eProperty.AllMagicSkills ||
    bonusType === eProperty.AllMeleeWeaponSkills ||
    bonusType === eProperty.AllDualWieldingSkills ||
    bonusType === eProperty.AllArcherySkills ||
    bonusType === eProperty.AllSkills
  )
    return value * 10;
  return 0;
};

export const getCraftPieceSectionLabel = (slot: eInventorySlot): string =>
  ARMOR_SLOT_SET.has(slot) ? "Armor Piece" : "Weapon Piece";

export const isCraftableEquipmentSlot = (slot: eInventorySlot): boolean =>
  ARMOR_SLOT_SET.has(slot) || WEAPON_SLOT_SET.has(slot);

/** Placeholder item model for an empty slot, so the icon still reads as the slot. */
export const getDefaultSlotModel = (slot: eInventorySlot): number => {
  switch (slot) {
    case eInventorySlot.HeadArmor:
      return 62;
    case eInventorySlot.TorsoArmor:
      return 31;
    case eInventorySlot.ArmsArmor:
      return 33;
    case eInventorySlot.HandsArmor:
      return 34;
    case eInventorySlot.LegsArmor:
      return 32;
    case eInventorySlot.FeetArmor:
      return 40;
    case eInventorySlot.Neck:
      return 101;
    case eInventorySlot.Cloak:
      return 57;
    case eInventorySlot.Jewellery:
      return 115;
    case eInventorySlot.RightBracer:
      return 619;
    case eInventorySlot.LeftBracer:
      return 619;
    case eInventorySlot.RightRing:
      return 103;
    case eInventorySlot.LeftRing:
      return 103;
    case eInventorySlot.Waist:
      return 597;
    case eInventorySlot.DistanceWeapon:
      return 471;
  }
  return 1;
};

/**
 * Slot icon for the order flow. Armor slots have a fixed placeholder model;
 * weapon slots have none, so borrow the model of a weapon the realm can
 * actually craft for that hand rather than showing the same blank four times.
 */
export const getSlotIconModel = (
  slot: eInventorySlot,
  realm: number,
): number => {
  if (!WEAPON_SLOT_SET.has(slot) || slot === eInventorySlot.DistanceWeapon) {
    return getDefaultSlotModel(slot);
  }
  const recipe = ALL_WEAPON_RECIPES.filter(
    (r) =>
      (realm === 0 || r.realm === realm) && isCraftRecipeValidForSlot(r, slot),
  ).sort((a, b) => (b.item?.level ?? 0) - (a.item?.level ?? 0))[0];
  return recipe?.item?.model ?? getDefaultSlotModel(slot);
};
