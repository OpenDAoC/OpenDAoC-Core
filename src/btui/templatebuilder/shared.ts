import { eProperty } from "../../util";
import classDataJson from "../../data/class_data.json";

// Minimum equipped items required to save a template, and to share it publicly.
export const MIN_ITEMS_TO_SAVE = 2;
export const MIN_ITEMS_TO_PUBLISH = 12;

export type StatImportance = "primary" | "secondary" | "tertiary";

export type CharacterAttributeKey =
  | "strength"
  | "constitution"
  | "dexterity"
  | "quickness"
  | "intelligence"
  | "piety"
  | "empathy"
  | "charisma";

export interface CharacterAttributeDefinition {
  key: CharacterAttributeKey;
  name: string;
  property: eProperty;
  max: number;
}

export interface TemplateStatDefinition {
  name: string;
  property: eProperty;
  max: number;
}

export function clampTemplateLevel(level: number): number {
  if (!Number.isFinite(level)) return 50;
  return Math.min(50, Math.max(1, Math.floor(level)));
}

export function getTemplateStatCap(level: number): number {
  return Math.floor(clampTemplateLevel(level) * 1.5);
}

export function getTemplateHitsCap(level: number): number {
  return clampTemplateLevel(level) * 4;
}

export function getTemplateResistOrPowerCap(level: number): number {
  return Math.floor(clampTemplateLevel(level) / 2) + 1;
}

export function getTemplateSkillCap(level: number): number {
  return Math.floor(clampTemplateLevel(level) / 5) + 1;
}

export function getTemplateCapForProperty(
  property: number,
  level: number,
): number | null {
  if (property >= eProperty.Stat_First && property <= eProperty.Stat_Last) {
    return getTemplateStatCap(level);
  }

  if (property === eProperty.MaxHealth) {
    return getTemplateHitsCap(level);
  }

  if (property === eProperty.MaxMana) {
    return getTemplateResistOrPowerCap(level);
  }

  if (property >= eProperty.Resist_First && property <= eProperty.Resist_Last) {
    return getTemplateResistOrPowerCap(level);
  }

  if (property >= eProperty.Skill_First && property <= eProperty.Skill_Last) {
    return getTemplateSkillCap(level);
  }

  return null;
}

export const CHARACTER_ATTRIBUTE_DEFINITIONS: CharacterAttributeDefinition[] = [
  {
    key: "strength",
    name: "Strength",
    property: eProperty.Strength,
    max: 75,
  },
  {
    key: "constitution",
    name: "Constitution",
    property: eProperty.Constitution,
    max: 75,
  },
  {
    key: "dexterity",
    name: "Dexterity",
    property: eProperty.Dexterity,
    max: 75,
  },
  {
    key: "quickness",
    name: "Quickness",
    property: eProperty.Quickness,
    max: 75,
  },
  {
    key: "intelligence",
    name: "Intelligence",
    property: eProperty.Intelligence,
    max: 75,
  },
  {
    key: "piety",
    name: "Piety",
    property: eProperty.Piety,
    max: 75,
  },
  {
    key: "empathy",
    name: "Empathy",
    property: eProperty.Empathy,
    max: 75,
  },
  {
    key: "charisma",
    name: "Charisma",
    property: eProperty.Charisma,
    max: 75,
  },
];

export const TEMPLATE_STAT_DEFINITIONS: {
  left: TemplateStatDefinition[];
  right: TemplateStatDefinition[];
} = {
  left: [
    {
      name: "Strength",
      property: eProperty.Strength,
      max: 75,
    },
    {
      name: "Constitution",
      property: eProperty.Constitution,
      max: 75,
    },
    {
      name: "Dexterity",
      property: eProperty.Dexterity,
      max: 75,
    },
    {
      name: "Quickness",
      property: eProperty.Quickness,
      max: 75,
    },
    {
      name: "Hits",
      property: eProperty.MaxHealth,
      max: 200,
    },
  ],
  right: [
    {
      name: "Intelligence",
      property: eProperty.Intelligence,
      max: 75,
    },
    {
      name: "Empathy",
      property: eProperty.Empathy,
      max: 75,
    },
    {
      name: "Piety",
      property: eProperty.Piety,
      max: 75,
    },
    {
      name: "Charisma",
      property: eProperty.Charisma,
      max: 75,
    },
    {
      name: "Power",
      property: eProperty.MaxMana,
      max: 26,
    },
  ],
};

// 1=Strength, 2=Dexterity, 3=Constitution, 4=Quickness, 5=Intelligence, 6=Piety, 7=Empathy, 8=Charisma
const STAT_PROPERTY_TO_ID: Partial<Record<eProperty, number>> = {
  [eProperty.Strength]: 1,
  [eProperty.Dexterity]: 2,
  [eProperty.Constitution]: 3,
  [eProperty.Quickness]: 4,
  [eProperty.Intelligence]: 5,
  [eProperty.Piety]: 6,
  [eProperty.Empathy]: 7,
  [eProperty.Charisma]: 8,
};

export const getClassStatImportance = (
  property: eProperty,
  classId: number,
): StatImportance | null => {
  const statId = STAT_PROPERTY_TO_ID[property];
  if (!statId || classId === 0) {
    return null;
  }

  const classInfo = classDataJson.find((entry: any) => entry.id === classId);
  if (!classInfo) {
    return null;
  }

  if (classInfo.primaryStat === statId) {
    return "primary";
  }

  if (classInfo.secondaryStat === statId) {
    return "secondary";
  }

  if (classInfo.tertiaryStat === statId) {
    return "tertiary";
  }

  return null;
};

export const getStatImportancePresentation = (
  importance: StatImportance | null,
) => {
  if (importance === "primary") {
    return {
      label: "Primary",
      shortLabel: "P",
      rowClass: "bg-yellow-500/10 border-l-2 border-yellow-500/50 pl-2 -ml-2",
      labelClass: "text-yellow-300 ysabeauBold",
      badgeClass: "border-yellow-500/50 bg-yellow-500/15 text-yellow-200",
    };
  }

  if (importance === "secondary") {
    return {
      label: "Secondary",
      shortLabel: "S",
      rowClass: "bg-cyan-500/10 border-l-2 border-cyan-500/50 pl-2 -ml-2",
      labelClass: "text-cyan-300 ysabeauBold",
      badgeClass: "border-cyan-500/50 bg-cyan-500/15 text-cyan-200",
    };
  }

  if (importance === "tertiary") {
    return {
      label: "Tertiary",
      shortLabel: "T",
      rowClass: "bg-purple-500/10 border-l-2 border-purple-500/50 pl-2 -ml-2",
      labelClass: "text-purple-300",
      badgeClass: "border-purple-500/50 bg-purple-500/15 text-purple-200",
    };
  }

  return {
    label: "",
    shortLabel: "",
    rowClass: "",
    labelClass: "text-neutral-300",
    badgeClass: "",
  };
};

// ─── Mana-stat mapping ────────────────────────────────────────────────────────
// Maps class ID → the eProperty that is that class's casting (mana) stat.
// Classes with no mana stat are omitted.
// Source: DOL playerclass definitions.
export const CLASS_MANA_STAT: Readonly<Partial<Record<number, eProperty>>> = {
  // Albion
  1: eProperty.Piety, // Paladin
  3: eProperty.Dexterity, // Scout       (Acuity-excluded)
  4: eProperty.Charisma, // Minstrel
  5: eProperty.Intelligence, // Theurgist
  6: eProperty.Piety, // Cleric
  7: eProperty.Intelligence, // Wizard
  8: eProperty.Intelligence, // Sorcerer
  10: eProperty.Piety, // Friar
  12: eProperty.Intelligence, // Necromancer
  13: eProperty.Intelligence, // Cabalist
  19: eProperty.Piety, // Reaver
  34: eProperty.Piety, // Heretic
  60: eProperty.Strength, // MaulerAlb
  // Midgard
  21: eProperty.Piety, // Thane
  24: eProperty.Charisma, // Skald
  25: eProperty.Dexterity, // Hunter      (Acuity-excluded)
  26: eProperty.Piety, // Healer
  27: eProperty.Piety, // Spiritmaster
  28: eProperty.Piety, // Shaman
  29: eProperty.Piety, // Runemaster
  30: eProperty.Piety, // Bonedancer
  33: eProperty.Piety, // Valkyrie
  59: eProperty.Piety, // Warlock
  61: eProperty.Strength, // MaulerMid
  // Hibernia
  40: eProperty.Intelligence, // Eldritch
  41: eProperty.Intelligence, // Enchanter
  42: eProperty.Intelligence, // Mentalist
  45: eProperty.Intelligence, // Champion
  46: eProperty.Empathy, // Warden
  47: eProperty.Empathy, // Druid
  48: eProperty.Charisma, // Bard
  49: eProperty.Dexterity, // Nightshade  (Acuity-excluded)
  50: eProperty.Dexterity, // Ranger      (Acuity-excluded)
  55: eProperty.Intelligence, // Animist
  56: eProperty.Intelligence, // Valewalker
  62: eProperty.Strength, // MaulerHib
  63: eProperty.Intelligence, // Bainshee
  // Vampiir (64) intentionally omitted — no mana stat, no Acuity alias
};

// Classes whose mana stat is Dexterity but whose DEX score must NOT receive
// the Acuity item bonus (Scout, Hunter, Ranger, Nightshade).
export const ACUITY_EXCLUDED_CLASS_IDS = new Set<number>([3, 25, 49, 50]);

/**
 * Returns the eProperty for the given class's mana stat, or null if the class
 * has no mana stat (pure melee, Vampiir, unknown class).
 */
export function getClassManaStat(classId: number): eProperty | null {
  return CLASS_MANA_STAT[classId] ?? null;
}

// Scout carries a mana stat for stat-table purposes but has no spell lines and
// therefore no power pool to fill.
const POWERLESS_CLASS_IDS_WITH_MANA_STAT = new Set<number>([3]);

/**
 * Whether the class has a power pool worth itemizing for. False for pure melee
 * classes and for Scout.
 */
export function classUsesPower(classId: number): boolean {
  if (POWERLESS_CLASS_IDS_WITH_MANA_STAT.has(classId)) return false;
  return getClassManaStat(classId) !== null;
}

// Classes that fight purely through spells, so Quickness buys them nothing.
// Melee-capable hybrids (Friar, Warden, Skald, Thane, Champion, Valewalker,
// Reaver, Paladin, ...) are deliberately absent — they swing weapons.
const QUICKNESS_IRRELEVANT_CLASS_IDS = new Set<number>([
  5, // Theurgist
  6, // Cleric
  7, // Wizard
  8, // Sorcerer
  13, // Cabalist
  26, // Healer
  27, // Spiritmaster
  28, // Shaman
  29, // Runemaster
  30, // Bonedancer
  40, // Eldritch
  41, // Enchanter
  42, // Mentalist
  47, // Druid
  55, // Animist
]);

/**
 * Whether Quickness is worth itemizing for the class. False for pure casters,
 * where the Auto Spellcraft window starts with Quickness excluded — the player
 * can still re-enable it.
 */
export function classBenefitsFromQuickness(classId: number): boolean {
  return !QUICKNESS_IRRELEVANT_CLASS_IDS.has(classId);
}
