import { useMemo, useState, useEffect, useRef, Fragment } from "react";
import { createPortal } from "react-dom";
import { FaSyncAlt } from "react-icons/fa";
import Tooltip from "rc-tooltip";
import { BTIconTextButton, BTTextButton } from "../design-system";
import "./../shared.css";
import "./../components/tooltip.css";
import { InventoryItem } from "../auctionhouse/types";
import {
  eInventorySlot,
  eObjectType,
  eProperty,
  getItemImageUrl2,
  eCraftingSkill,
  canUseItemInLeftHand,
  getItemConLevel,
  getPropertyName,
} from "../../util";
import { inventorySlotToName } from "./inventorySlotToName";
import DAoCGold from "../components/DAoCGold";
import { useIconVersion } from "../hooks/useIconVersion";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import ItemTooltip from "../components/ItemTooltip";
import { useListen } from "../../hooks/useListen";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import {
  saveTemplate,
  getTemplates,
  getTemplatesByClass,
  getTemplateCreatorDisplayName,
  Template,
  toggleTemplateFavourite,
  getFavouriteTemplates,
  getTemplateById,
  deleteTemplate,
} from "../api/template";
import {
  getEquippedGear,
  getInventoryItems,
  buyIngredients,
  craftItem,
  normalizeEquippedGearResponse,
} from "../api/inventory";
// toast notifications are intentionally disabled in the template builder
const toast = {
  success: (_: string) => {},
  error: (_: string) => {},
  info: (_: string) => {},
};
import BTInput from "../components/BTInput";
import DAoCButton from "../components/DAoCButton";
import DAoCCheckbox from "../components/DAoCCheckbox";
import { getCharacterClassName } from "../../data/CharacterClasses";
import { scgems } from "../../data/scgems";
import {
  ALL_CLASSES,
  ALBION_CLASSES,
  MIDGARD_CLASSES,
  HIBERNIA_CLASSES,
  getRealmForClass,
  CLASS_SKILLS,
  MELEE_WEAPON_SKILLS,
  MAGIC_SKILLS,
  DUAL_WIELDING_SKILLS,
  ARCHERY_SKILLS,
  SKILL_EXTRA_LABELS,
} from "./ClassData";
import { SelectClassView } from "./SelectClassView";
import { BrowseByClassView } from "./BrowseByClassView";
import {
  TEMPLATE_STAT_DEFINITIONS,
  getClassManaStat,
  ACUITY_EXCLUDED_CLASS_IDS,
  getTemplateCapForProperty,
  getTemplateSkillCap,
  MIN_ITEMS_TO_SAVE,
  MIN_ITEMS_TO_PUBLISH,
} from "./shared";
import { AutoSpellcraft } from "./AutoSpellcraft";
import { type PieceResult } from "./autoSpellcraftAlgo";
import ItemDatabase from "../itemdatabase/itemdatabase";
import { isTauri, httpPost } from "../../http/http";
import { invoke } from "@tauri-apps/api/core";
import propertyData from "../../data/property_data.json";
import armorCraftData from "../../data/crafting/craft_armorcraft.json";
import clothworkingData from "../../data/crafting/craft_clothworking.json";
import leathercraftingData from "../../data/crafting/craft_leathercrafting.json";
import tailoringData from "../../data/crafting/craft_tailoring.json";
import weaponCraftData from "../../data/crafting/craft_weaponcraft.json";
import fletchingData from "../../data/crafting/craft_fletching.json";
import spellcraftData from "../../data/crafting/craft_spellcraft.json";

// Left column equipment slots
const EQUIPMENT_SLOTS_LEFT = [
  eInventorySlot.HeadArmor,
  eInventorySlot.TorsoArmor,
  eInventorySlot.ArmsArmor,
  eInventorySlot.HandsArmor,
  eInventorySlot.LegsArmor,
  eInventorySlot.FeetArmor,

  eInventorySlot.Neck,
  eInventorySlot.Cloak,
  eInventorySlot.Jewellery,
];

// Right column equipment slots
const EQUIPMENT_SLOTS_RIGHT = [
  eInventorySlot.Waist,
  eInventorySlot.LeftRing,
  eInventorySlot.RightRing,
  eInventorySlot.LeftBracer,
  eInventorySlot.RightBracer,
  eInventorySlot.RightHandWeapon,
  eInventorySlot.LeftHandWeapon,
  eInventorySlot.TwoHandWeapon,
  eInventorySlot.DistanceWeapon,
];

const TEMPLATE_EQUIPMENT_SLOTS = new Set<eInventorySlot>([
  ...EQUIPMENT_SLOTS_LEFT,
  ...EQUIPMENT_SLOTS_RIGHT,
]);

// Resist definitions with their eProperty mappings
const RESIST_DEFINITIONS = {
  left: [
    { name: "Thrust", property: eProperty.Resist_Thrust, max: 26 },
    { name: "Crush", property: eProperty.Resist_Crush, max: 26 },
    { name: "Slash", property: eProperty.Resist_Slash, max: 26 },
    { name: "Heat", property: eProperty.Resist_Heat, max: 26 },
  ],
  right: [
    { name: "Cold", property: eProperty.Resist_Cold, max: 26 },
    { name: "Matter", property: eProperty.Resist_Matter, max: 26 },
    { name: "Energy", property: eProperty.Resist_Energy, max: 26 },
    { name: "Spirit", property: eProperty.Resist_Spirit, max: 26 },
    { name: "Body", property: eProperty.Resist_Body, max: 26 },
  ],
};

// Utility bonus definitions (caps vary, some are percentage based)
const UTILITY_DEFINITIONS = [
  { name: "AF Bonus", property: 148, max: 50, suffix: "" }, // ArmorFactor
  { name: "Melee Damage", property: 173, max: 10, suffix: "%" }, // MeleeDamage
  { name: "Melee Speed", property: 155, max: 10, suffix: "%" }, // MeleeSpeed
  { name: "Style Damage", property: 200, max: 10, suffix: "%" }, // StyleDamage
  { name: "Spell Damage", property: 198, max: 10, suffix: "%" }, // SpellDamage
  { name: "Spell Range", property: 153, max: 10, suffix: "%" }, // SpellRange
  { name: "Casting Speed", property: 191, max: 10, suffix: "%" }, // CastingSpeed
  { name: "Heal Bonus", property: 195, max: 25, suffix: "%" }, // HealingEffectiveness
  { name: "Archery Range", property: 154, max: 10, suffix: "%" }, // ArcheryRange
  { name: "Fatigue", property: 194, max: 25, suffix: "%" }, // Fatigue
];

// Calculate total bonuses from all equipped items, respecting the active weapon set
function calculateBonuses(
  items: Record<string, InventoryItem | null>,
  activeWeaponSet: "dual" | "twohand" | "ranged",
  disabledSlots?: Set<eInventorySlot>,
): Record<number, number> {
  const bonuses: Record<number, number> = {};

  const ignoredSlots: eInventorySlot[] = [];
  if (activeWeaponSet === "dual") {
    ignoredSlots.push(eInventorySlot.TwoHandWeapon);
    ignoredSlots.push(eInventorySlot.DistanceWeapon);
  } else if (activeWeaponSet === "twohand") {
    ignoredSlots.push(eInventorySlot.RightHandWeapon);
    ignoredSlots.push(eInventorySlot.LeftHandWeapon);
    ignoredSlots.push(eInventorySlot.DistanceWeapon);
  } else if (activeWeaponSet === "ranged") {
    ignoredSlots.push(eInventorySlot.RightHandWeapon);
    ignoredSlots.push(eInventorySlot.LeftHandWeapon);
    ignoredSlots.push(eInventorySlot.TwoHandWeapon);
  }

  Object.entries(items).forEach(([slotKey, item]) => {
    if (!item) return;

    // Skip if item is in an inactive weapon slot or manually disabled
    const slot = Number(slotKey) as eInventorySlot;
    if (ignoredSlots.includes(slot)) return;
    if (disabledSlots?.has(slot)) return;

    // Iterate through bonus1-10 (skip duplicates within same item)
    const seenTypes = new Set<number>();
    for (let i = 1; i <= 10; i++) {
      const bonusType = item[`bonus${i}Type` as keyof InventoryItem] as
        | number
        | undefined;
      const bonusValue = item[`bonus${i}` as keyof InventoryItem] as
        | number
        | undefined;

      if (bonusType && bonusValue && !seenTypes.has(bonusType)) {
        seenTypes.add(bonusType);
        bonuses[bonusType] = (bonuses[bonusType] || 0) + bonusValue;
      }
    }
  });

  return bonuses;
}

const getValueColor = (val: number, max: number) => {
  if (val > max) return "text-red-400";
  if (val === max) return "text-emerald-400";
  if (val > 0) return "text-amber-400";
  return "text-neutral-500";
};

interface BonusTooltipProps {
  title: string;
  value: number;
  max: number;
  breakdown: Array<{
    itemName: string;
    value: number;
    slot?: eInventorySlot | number;
  }>;
  suffix?: string;
}

const BonusTooltip = ({
  title,
  value,
  max,
  breakdown,
  suffix = "",
}: BonusTooltipProps) => {
  return (
    <div className="bg-neutral-900 border border-neutral-700 p-2 text-sm max-w-[200px]">
      <div className="ysabeauBold text-neutral-200 mb-1 border-b border-neutral-700 pb-1">
        {title}
      </div>
      {breakdown.map((item, idx) => (
        <div key={idx} className="flex justify-between text-neutral-300 py-0.5">
          <span className="truncate mr-2">{item.itemName}</span>
          <span className="text-cyan-400 flex-shrink-0">
            +{item.value}
            {suffix} {item.slot ? `(${inventorySlotToName(item.slot)})` : ""}
          </span>
        </div>
      ))}
      <div className="border-t border-neutral-700 mt-1 pt-1 flex justify-between ysabeauBold">
        <span>Total</span>
        <span className={getValueColor(value, max)}>
          {value}
          {suffix}
        </span>
      </div>
      {value < max && (
        <div className="text-red-400 text-[13px] mt-1">
          Need {max - value}
          {suffix} more to cap
        </div>
      )}
      {value > max && (
        <div className="text-orange-400 text-[13px] mt-1">
          ⚠ Overcapped by {value - max}
          {suffix} (wasted)
        </div>
      )}
    </div>
  );
};

type ViewState =
  | "landing"
  | "select_class"
  | "load_template"
  | "browse_by_class"
  | "builder"
  | "favourites"
  | "my_orders";

// Craft effect type
interface CraftEffect {
  id: number;
  type: string; // "Stats", "Resists", "Skills", "Focus", "Unused"
  effect: number; // eProperty value
  value: number;
}

// Effect type categories for dropdown
const EFFECT_TYPES = [
  { value: "Stats", label: "Stats" },
  { value: "Resists", label: "Resists" },
  { value: "Hits", label: "H.P." },
  { value: "Power", label: "Power" },
  { value: "Focus", label: "Focus" },
  { value: "Skills", label: "Skills" },
];

// Get effects based on type
const getEffectsByType = (type: string): { value: number; label: string }[] => {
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
        { value: eProperty.Skill_Parry, label: "Parry" },
        { value: eProperty.Skill_Polearms, label: "Polearms" },
        { value: eProperty.Skill_Rejuvenation, label: "Rejuvenation" },
        { value: eProperty.Skill_Shields, label: "Shields" },
        { value: eProperty.Skill_Slashing, label: "Slash Skill" },
        { value: eProperty.Skill_Smiting, label: "Smiting" },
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
        { value: eProperty.Skill_Scythe, label: "Scythe" },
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
const PROPERTY_LABEL: Record<number, string> = {};
for (const type of ["Stats", "Hits", "Power", "Resists", "Skills", "Focus"]) {
  for (const e of getEffectsByType(type)) PROPERTY_LABEL[e.value] = e.label;
}

// The four mana stats that "compete" — at most one applies per class.
// Used to hide the irrelevant three from the stats overview and craft dropdown.
const COMPETING_MANA_STATS = new Set<number>([
  eProperty.Intelligence,
  eProperty.Piety,
  eProperty.Empathy,
  eProperty.Charisma,
]);

// Get value options based on effect type
const getValueOptions = (effectType: number): number[] => {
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
const gemCost = (bonusType: number, bonusValue: number): number => {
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
const totalImbueCost = (costs: number[]): number => {
  if (costs.length === 0) return 0;
  const sum = costs.reduce((a, b) => a + b, 0);
  const max = Math.max(...costs);
  return (sum + max) / 2;
};

/** Formats imbue values without rounding away decimal precision. */
const formatImbueValue = (value: number): string => {
  const normalized = Object.is(value, -0) ? 0 : value;
  return normalized.toString();
};

/**
 * Maximum imbue capacity for an item of the given level and quality.
 * Uses banker's rounding to match .NET behavior.
 */
const maxImbue = (itemLevel: number, itemQuality: number): number => {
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

// Kept for backward compatibility with calculateBonusTypeUtility (utility display, not gem cost)
const calculateBonusTypeUtility = (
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

// Alias kept so call sites referencing the old name continue to work.
const getGemImbuePoints = gemCost;

// ─── Class dropdown for the paper doll silhouette ───────────────────────────
function ClassDropdown({
  selectedLabel,
  options,
  onSelect,
}: {
  selectedLabel: string;
  options: {
    type: "realm" | "class";
    label: string;
    id?: number;
    realmColor?: string;
  }[];
  onSelect: (id: number) => void;
}) {
  const [open, setOpen] = useState(false);
  const [rect, setRect] = useState<DOMRect | null>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const listRef = useRef<HTMLDivElement>(null);

  const toggle = () => {
    setRect(triggerRef.current?.getBoundingClientRect() ?? null);
    setOpen((v) => !v);
  };

  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent) => {
      if (
        !listRef.current?.contains(e.target as Node) &&
        !triggerRef.current?.contains(e.target as Node)
      )
        setOpen(false);
    };
    document.addEventListener("mousedown", close);
    return () => document.removeEventListener("mousedown", close);
  }, [open]);

  return (
    <>
      <button
        ref={triggerRef}
        type="button"
        onClick={toggle}
        className={`flex items-center justify-between gap-1 pl-2 pr-1.5 py-1.5 text-[13px] transition-colors ${
          open
            ? "bg-neutral-700 border border-neutral-600 text-neutral-100"
            : "bg-neutral-800 border border-neutral-700/60 text-neutral-300 hover:bg-neutral-700/60 hover:border-neutral-600"
        }`}
        style={{ minWidth: "7rem" }}
      >
        <span className="truncate">{selectedLabel}</span>
        <svg
          className={`w-3 h-3 flex-shrink-0 text-neutral-400 transition-transform duration-150 ${open ? "rotate-180" : ""}`}
          fill="none"
          viewBox="0 0 24 24"
          stroke="currentColor"
          strokeWidth={2}
        >
          <path
            strokeLinecap="round"
            strokeLinejoin="round"
            d="M19 9l-7 7-7-7"
          />
        </svg>
      </button>
      {open &&
        rect &&
        createPortal(
          <div
            ref={listRef}
            style={{
              position: "fixed",
              top: rect.bottom + 2,
              left: rect.left,
              width: Math.max(rect.width, 130),
              zIndex: 99999,
              maxHeight: 250,
            }}
            className="bg-neutral-800 border border-neutral-600/80 shadow-xl shadow-black/60 overflow-y-auto py-0.5"
          >
            {options.map((opt, i) =>
              opt.type === "realm" ? (
                <div
                  key={`realm-${i}`}
                  className={`px-2.5 pt-2 pb-0.5 text-[13px] ysabeauBold uppercase select-none ${opt.realmColor}`}
                >
                  {opt.label}
                </div>
              ) : (
                <div
                  key={opt.id}
                  onMouseDown={(e) => {
                    e.preventDefault();
                    onSelect(opt.id!);
                    setOpen(false);
                  }}
                  className="px-2.5 py-1.5 pl-4 text-[13px] cursor-pointer whitespace-nowrap text-neutral-300 hover:bg-neutral-700 hover:text-neutral-100"
                >
                  {opt.label}
                </div>
              ),
            )}
          </div>,
          document.body,
        )}
    </>
  );
}
// ─────────────────────────────────────────────────────────────────────────────

// ─── Custom dropdown for the inline craft slot editor ───────────────────────
function CraftSelect({
  value,
  options,
  onChange,
  placeholder = "—",
  disabled = false,
  className = "",
  upward = false,
}: {
  value: string | number;
  options: { value: string | number; label: string }[];
  onChange: (v: string | number) => void;
  placeholder?: string;
  disabled?: boolean;
  className?: string;
  upward?: boolean;
}) {
  const [open, setOpen] = useState(false);
  const [rect, setRect] = useState<DOMRect | null>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const listRef = useRef<HTMLDivElement>(null);

  const selectedLabel =
    options.find((o) => String(o.value) === String(value))?.label ??
    (value !== "" && value !== 0 ? String(value) : placeholder);

  const toggle = () => {
    if (disabled) return;
    setRect(triggerRef.current?.getBoundingClientRect() ?? null);
    setOpen((v) => !v);
  };

  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent) => {
      if (
        !listRef.current?.contains(e.target as Node) &&
        !triggerRef.current?.contains(e.target as Node)
      )
        setOpen(false);
    };
    document.addEventListener("mousedown", close);
    return () => document.removeEventListener("mousedown", close);
  }, [open]);

  return (
    <>
      <button
        ref={triggerRef}
        type="button"
        disabled={disabled}
        onClick={toggle}
        className={`flex items-center justify-between gap-1 pl-2 pr-1.5 py-1 text-[13px] transition-colors disabled:opacity-40 disabled:cursor-not-allowed ${
          open
            ? "bg-neutral-700 border border-neutral-600 text-neutral-100"
            : "bg-neutral-800 border border-neutral-700/60 text-neutral-300 hover:bg-neutral-700/60 hover:border-neutral-600"
        } ${className}`}
      >
        <span className="truncate">{selectedLabel}</span>
        <svg
          className={`w-3 h-3 flex-shrink-0 text-neutral-400 transition-transform duration-150 ${
            open ? (upward ? "" : "rotate-180") : upward ? "rotate-180" : ""
          }`}
          fill="none"
          viewBox="0 0 24 24"
          stroke="currentColor"
          strokeWidth={2}
        >
          <path
            strokeLinecap="round"
            strokeLinejoin="round"
            d="M19 9l-7 7-7-7"
          />
        </svg>
      </button>
      {open &&
        rect &&
        createPortal(
          <div
            ref={listRef}
            style={{
              position: "fixed",
              ...(upward
                ? { bottom: window.innerHeight - rect.top + 2 }
                : { top: rect.bottom + 2 }),
              left: rect.left,
              width: rect.width,
              zIndex: 99999,
              maxHeight: 250,
            }}
            className="bg-neutral-800 border border-neutral-600/80 shadow-xl shadow-black/60 overflow-y-auto py-0.5"
          >
            {options.map((opt) => (
              <div
                key={opt.value}
                onMouseDown={(e) => {
                  e.preventDefault();
                  onChange(opt.value);
                  setOpen(false);
                }}
                className="px-2.5 py-0.5 text-[13px] cursor-pointer whitespace-nowrap truncate text-neutral-300 hover:bg-neutral-700 hover:text-neutral-100"
              >
                {opt.label}
              </div>
            ))}
          </div>,
          document.body,
        )}
    </>
  );
}
// ─────────────────────────────────────────────────────────────────────────────

// Quality multipliers for DAoC crafted items — ordered lowest→highest so
// getMinCraftQuality returns the MINIMUM quality tier that can hold the imbue.
const CRAFT_OVERCHARGE_MAX = 5.5;
// Max imbue points for a level 51 quality-100 item including full overcharge (32 + 5.5 = 37.5).
const MAX_IMBUE_POINTS = maxImbue(51, 100) + CRAFT_OVERCHARGE_MAX;

/**
 * Returns the minimum quality (94–100) needed to fit totalImbue points
 * at the given itemLevel (accounting for overcharging), or null if impossible.
 * Uses banker's rounding to match server-side .NET behavior.
 */
const getMinCraftQuality = (
  totalImbue: number,
  itemLevel: number,
): number | null => {
  const qualities = [94, 95, 96, 97, 98, 99, 100];
  for (const quality of qualities) {
    const baseMax = maxImbue(itemLevel, quality);
    if (totalImbue <= baseMax + CRAFT_OVERCHARGE_MAX) return quality;
  }
  return null;
};

/**
 * Returns the minimum item level (1–51) needed to fit totalImbue points
 * at the given quality tier (accounting for overcharging).
 * Uses banker's rounding to match server-side .NET behavior.
 */
const getMinCraftLevel = (totalImbue: number, quality: number): number => {
  const needed = totalImbue - CRAFT_OVERCHARGE_MAX;
  if (needed <= 0) return 1;
  for (let l = 1; l <= 51; l++) {
    if (maxImbue(l, quality) >= needed) return l;
  }
  return 51;
};

const countTemplateItems = (
  items: Record<string, InventoryItem | null>,
): number => Object.values(items).filter((v) => v !== null).length;

// ── localStorage helpers for classId/level (server ignores these on updates) ──
const TML_META_KEY = (id: string) => `btui_tpl_meta_${id}`;
function saveLocalMeta(id: string, classId: number, level: number) {
  try {
    localStorage.setItem(TML_META_KEY(id), JSON.stringify({ classId, level }));
  } catch {
    /* ignore */
  }
}
function loadLocalMeta(id: string): { classId?: number; level?: number } {
  try {
    const raw = localStorage.getItem(TML_META_KEY(id));
    return raw ? JSON.parse(raw) : {};
  } catch {
    return {};
  }
}
function clearLocalMeta(id: string) {
  try {
    localStorage.removeItem(TML_META_KEY(id));
  } catch {
    /* ignore */
  }
}

// Precompute which bonus types have SC gems per realm so skill/focus pickers can be realm-filtered
// All crafting recipes for armor pieces, merged from the local JSON data files
const ALL_ARMOR_RECIPES: any[] = [
  ...(armorCraftData as any[]),
  ...(clothworkingData as any[]),
  ...(leathercraftingData as any[]),
  ...(tailoringData as any[]),
];

const ALL_WEAPON_RECIPES: any[] = [
  ...(weaponCraftData as any[]),
  ...(fletchingData as any[]),
];

const ALL_CRAFTED_ITEM_RECIPES: any[] = [
  ...ALL_ARMOR_RECIPES,
  ...ALL_WEAPON_RECIPES,
];

// Module-level map from lowercase id_nb → full recipe (with ingredient models) for spellcrafting
const SC_RECIPE_MAP: Record<string, any> = {};
for (const r of spellcraftData as any[]) {
  if (r.id_nb) SC_RECIPE_MAP[r.id_nb.toLowerCase()] = r;
}

/** Returns the name of the highest-level crafted armor piece that is wearable
 *  (item con color is not purple = equippable at templateLevel) for the given
 *  objectType + itemType + realm. Uses the item con color table (getItemConLevel),
 *  not the mob con table. */
const ARMOR_TYPE_NAMES: Record<number, string> = {
  32: "Cloth",
  33: "Leather",
  34: "Studded",
  35: "Chain",
  36: "Plate",
  37: "Reinforced",
  38: "Scale",
};

function getBestArmorCraftName(
  objectType: number,
  itemType: number,
  level: number,
  realm: number,
): string | null {
  const candidates = ALL_ARMOR_RECIPES.filter(
    (r) =>
      (realm === 0 || r.realm === realm) &&
      r.item?.object_type === objectType &&
      r.item?.item_type === itemType &&
      getItemConLevel(r.item.level, level) !== "daoc-purple",
  );
  if (candidates.length === 0) return null;
  candidates.sort((a, b) => b.item.level - a.item.level);
  return candidates[0].name;
}

function getBestArmorCraftRecipe(
  objectType: number,
  itemType: number,
  level: number,
  realm: number,
): any | null {
  const candidates = ALL_ARMOR_RECIPES.filter(
    (r) =>
      (realm === 0 || r.realm === realm) &&
      r.item?.object_type === objectType &&
      r.item?.item_type === itemType &&
      getItemConLevel(r.item.level, level) !== "daoc-purple",
  );
  if (candidates.length === 0) return null;
  candidates.sort((a, b) => b.item.level - a.item.level);
  return candidates[0];
}

const ARMOR_SLOT_SET = new Set<eInventorySlot>([
  eInventorySlot.HeadArmor,
  eInventorySlot.TorsoArmor,
  eInventorySlot.ArmsArmor,
  eInventorySlot.HandsArmor,
  eInventorySlot.LegsArmor,
  eInventorySlot.FeetArmor,
]);

const WEAPON_SLOT_SET = new Set<eInventorySlot>([
  eInventorySlot.RightHandWeapon,
  eInventorySlot.LeftHandWeapon,
  eInventorySlot.TwoHandWeapon,
  eInventorySlot.DistanceWeapon,
]);

const prettifyObjectTypeLabel = (objectType: number): string => {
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

const getCraftRecipeVariantMeta = (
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

  if (objectType === eObjectType.Shield) {
    if (name.includes("tower shield")) {
      return { key: "tower-shield", label: "Tower Shield" };
    }
    if (name.includes("kite shield") || name.includes("large round shield")) {
      return { key: "large-shield", label: "Large Shield" };
    }
    if (name.includes("heater shield") || name.includes("block shield")) {
      return { key: "medium-shield", label: "Medium Shield" };
    }
    return { key: "shield", label: "Shield" };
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

const isCraftRecipeValidForSlot = (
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
      return item.item_type === 11 && item.object_type !== eObjectType.Shield;
    case eInventorySlot.LeftHandWeapon:
      return (
        item.item_type === 11 &&
        (item.object_type === eObjectType.Shield ||
          canUseItemInLeftHand(item.hand))
      );
    case eInventorySlot.TwoHandWeapon:
      return item.item_type === 12;
    case eInventorySlot.DistanceWeapon:
      return item.item_type === 13;
    default:
      return false;
  }
};

const getBestCraftRecipeForSelection = (
  objectType: number,
  variantKey: string,
  slot: eInventorySlot,
  level: number,
  realm: number,
): any | null => {
  const candidates = ALL_CRAFTED_ITEM_RECIPES.filter((recipe) => {
    if (realm !== 0 && recipe.realm !== realm) return false;
    if (!isCraftRecipeValidForSlot(recipe, slot)) return false;
    if (objectType > 0 && recipe.item?.object_type !== objectType) return false;
    if (variantKey && getCraftRecipeVariantMeta(recipe).key !== variantKey) {
      return false;
    }
    return getItemConLevel(recipe.item?.level, level) !== "daoc-purple";
  });

  if (candidates.length === 0) return null;
  candidates.sort((a, b) => b.item.level - a.item.level);
  return candidates[0];
};

const getCraftTypeOptionsForSlot = (
  slot: eInventorySlot,
  realm: number,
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

  for (const recipe of ALL_WEAPON_RECIPES) {
    if (realm !== 0 && recipe.realm !== realm) continue;
    if (!isCraftRecipeValidForSlot(recipe, slot)) continue;

    const objectType = recipe.item?.object_type ?? 0;
    if (objectType <= 0) continue;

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

const getBestMatchingCraftRecipeForItem = (
  item: InventoryItem,
  slot: eInventorySlot,
  level: number,
  realm: number,
): any | null => {
  const candidates = ALL_CRAFTED_ITEM_RECIPES.filter((recipe) => {
    if (realm !== 0 && recipe.realm !== realm) return false;
    if (!isCraftRecipeValidForSlot(recipe, slot)) return false;
    if (recipe.item?.object_type !== item.object_type) return false;
    if (item.item_type && recipe.item?.item_type !== item.item_type)
      return false;
    return true;
  });

  if (candidates.length === 0) return null;

  candidates.sort((a, b) => {
    const aModelMatch = a.item?.model === item.model ? 1 : 0;
    const bModelMatch = b.item?.model === item.model ? 1 : 0;
    if (aModelMatch !== bModelMatch) return bModelMatch - aModelMatch;
    const aWearable =
      getItemConLevel(a.item?.level, level) !== "daoc-purple" ? 1 : 0;
    const bWearable =
      getItemConLevel(b.item?.level, level) !== "daoc-purple" ? 1 : 0;
    if (aWearable !== bWearable) return bWearable - aWearable;
    return (b.item?.level ?? 0) - (a.item?.level ?? 0);
  });

  return candidates[0];
};

const getCraftPieceSectionLabel = (slot: eInventorySlot): string =>
  ARMOR_SLOT_SET.has(slot) ? "Armor Piece" : "Weapon Piece";

const isCraftableEquipmentSlot = (slot: eInventorySlot): boolean =>
  ARMOR_SLOT_SET.has(slot) || WEAPON_SLOT_SET.has(slot);

const SCGEM_TYPES_BY_REALM: Record<number, Set<number>> = {
  1: new Set(),
  2: new Set(),
  3: new Set(),
};
for (const _gem of scgems) {
  SCGEM_TYPES_BY_REALM[_gem.Realm]?.add(_gem.Bonus1Type);
}

function TemplateBuilder() {
  const { iconVersion } = useIconVersion();
  const [view, setView] = useState<ViewState>("landing");
  const [builderClassId, setBuilderClassId] = useState<number>(0);
  const [selectedSlot, setSelectedSlot] = useState<eInventorySlot | null>(null);
  const [items, setItems] = useState<Record<string, InventoryItem | null>>({});
  const [disabledSlots, setDisabledSlots] = useState<Set<eInventorySlot>>(
    new Set(),
  );
  const [slotContextMenu, setSlotContextMenu] = useState<{
    slot: eInventorySlot;
    x: number;
    y: number;
  } | null>(null);
  const itemsHistoryRef = useRef<Record<string, InventoryItem | null>[]>([]);
  const itemsFutureRef = useRef<Record<string, InventoryItem | null>[]>([]);
  const suppressAutoApplyRef = useRef(false);
  const urlLoadCancelledRef = useRef(false);
  const [canUndo, setCanUndo] = useState(false);
  const [canRedo, setCanRedo] = useState(false);

  const setItemsWithHistory = (
    updater:
      | Record<string, InventoryItem | null>
      | ((
          prev: Record<string, InventoryItem | null>,
        ) => Record<string, InventoryItem | null>),
  ) => {
    setItems((prev) => {
      const next = typeof updater === "function" ? updater(prev) : updater;
      itemsHistoryRef.current = [...itemsHistoryRef.current.slice(-49), prev];
      itemsFutureRef.current = [];
      return next;
    });
    setCanUndo(true);
    setCanRedo(false);
  };

  const syncEditorFromSlot = (
    slot: eInventorySlot,
    newItems: Record<string, InventoryItem | null>,
  ) => {
    suppressAutoApplyRef.current = true;
    const item = newItems[slot];
    if (item) {
      const isDropItem =
        !item.id_nb?.startsWith("crafted_") ||
        item.craftedBy === "Chatlog Import";
      setIsEditingDropItem(isDropItem);
      setCraftItemName(item.name || "");
      const effects: CraftEffect[] = [];
      for (let i = 1; i <= 10; i++) {
        const bType = item[`bonus${i}Type` as keyof InventoryItem] as
          | number
          | undefined;
        const bVal = item[`bonus${i}` as keyof InventoryItem] as
          | number
          | undefined;
        if (bType && bVal) {
          effects.push({
            id: Date.now() + i,
            type: getEffectTypeFromBonusType(bType),
            effect: bType,
            value: bVal,
          });
        }
      }
      if (effects.length === 0)
        effects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
      else if (effects.length < 4)
        effects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
      const matchedRecipe = getBestMatchingCraftRecipeForItem(
        item,
        slot,
        templateLevel,
        getRealmForClass(builderClassId),
      );
      setCraftArmorType(item.object_type || 0);
      setCraftRecipeVariantKey(
        matchedRecipe ? getCraftRecipeVariantMeta(matchedRecipe).key : "",
      );
      setCraftProcType(item.procType || "");
      setCraftProcValue(item.procValue ?? undefined);
      setCraftChargeType(item.chargeType || "");
      setCraftChargeValue(item.chargeValue ?? undefined);
      setCraftEffects(effects);
    } else {
      setIsEditingDropItem(false);
      setCraftItemName("");
      setCraftArmorType(0);
      setCraftRecipeVariantKey("");
      setCraftProcType("");
      setCraftProcValue(undefined);
      setCraftChargeType("");
      setCraftChargeValue(undefined);
      setCraftEffects([{ id: Date.now(), type: "", effect: 0, value: 0 }]);
    }
  };

  const handleUndo = () => {
    const history = itemsHistoryRef.current;
    if (history.length === 0) return;
    const prev = history[history.length - 1];
    itemsHistoryRef.current = history.slice(0, -1);
    itemsFutureRef.current = [items, ...itemsFutureRef.current];
    setItems(prev);
    setCanUndo(itemsHistoryRef.current.length > 0);
    setCanRedo(true);
    if (selectedDollSlot !== null) syncEditorFromSlot(selectedDollSlot, prev);
  };

  const handleRedo = () => {
    const future = itemsFutureRef.current;
    if (future.length === 0) return;
    const next = future[0];
    itemsFutureRef.current = future.slice(1);
    itemsHistoryRef.current = [...itemsHistoryRef.current, items];
    setItems(next);
    setCanUndo(true);
    setCanRedo(itemsFutureRef.current.length > 0);
    if (selectedDollSlot !== null) syncEditorFromSlot(selectedDollSlot, next);
  };
  const [activeWeaponSet, setActiveWeaponSet] = useState<
    "dual" | "twohand" | "ranged"
  >(() => {
    const stored = localStorage.getItem("templateBuilder_activeWeaponSet");
    if (stored === "dual" || stored === "twohand" || stored === "ranged") {
      return stored;
    }
    return "dual";
  });
  const [templateLevel, setTemplateLevel] = useState<number>(50);
  const [levelInputStr, setLevelInputStr] = useState<string>("50");

  const [showMenu, setShowMenu] = useState(false);
  const [showAutoSpellcraft, setShowAutoSpellcraft] = useState(false);
  const [showSaveModal, setShowSaveModal] = useState(false);
  const [deleteConfirmTemplate, setDeleteConfirmTemplate] =
    useState<Template | null>(null);
  const [templateName, setTemplateName] = useState("");
  const [templates, setTemplates] = useState<Template[]>([]);
  const [browseClassId, setBrowseClassId] = useState<number>(0);
  const [loadedTemplateId, setLoadedTemplateId] = useState<string | null>(null);
  const [isTemplateOwner, setIsTemplateOwner] = useState<boolean>(true);
  const [isBrowseMode, setIsBrowseMode] = useState<boolean>(false);

  // Craft item state
  const [showCraftModal, setShowCraftModal] = useState(false);
  const [craftSlot, setCraftSlot] = useState<eInventorySlot | null>(null);
  const [craftItemName, setCraftItemName] = useState("");
  const [craftEffects, setCraftEffects] = useState<CraftEffect[]>([
    { id: Date.now(), type: "", effect: 0, value: 0 },
  ]);
  const [craftArmorType, setCraftArmorType] = useState<number>(0);
  const [craftRecipeVariantKey, setCraftRecipeVariantKey] = useState("");
  const [craftProcType, setCraftProcType] = useState<string>("");
  const [craftProcValue, setCraftProcValue] = useState<number | undefined>(
    undefined,
  );
  const [craftChargeType, setCraftChargeType] = useState<string>("");
  const [craftChargeValue, setCraftChargeValue] = useState<number | undefined>(
    undefined,
  );
  // True when the editor is showing a DB drop item (not a crafted item)
  const [isEditingDropItem, setIsEditingDropItem] = useState(false);

  // Template description
  const [templateDescription, setTemplateDescription] = useState("");
  const [showDescriptionEditor, setShowDescriptionEditor] = useState(false);
  // Whether the loaded template is shared publicly (owner-only toggle)
  const [templateIsPublic, setTemplateIsPublic] = useState(false);

  // SC Gems popup (all slots)
  const [showScGemsModal, setShowScGemsModal] = useState(false);
  // SC Gems popup (single slot)
  const [showSlotGemsModal, setShowSlotGemsModal] = useState(false);
  // Make Order popup (single slot)
  const [showMakeOrderModal, setShowMakeOrderModal] = useState(false);
  const [makeOrderSelected, setMakeOrderSelected] = useState<Set<string>>(
    new Set(),
  );
  const [makeOrderPrice, setMakeOrderPrice] = useState("");
  const [makeOrderLoading, setMakeOrderLoading] = useState(false);
  const [gemActionState, setGemActionState] = useState<
    Record<string, "idle" | "buying" | "crafting">
  >({});
  // Ingredient prices fetched from the API (id_nb lowercase -> price in copper)
  const [craftIngredientPrices, setCraftIngredientPrices] = useState<
    Record<string, number>
  >({});

  // AutoSave
  const [autoSave, setAutoSave] = useState(false);
  const [lastAutoSave, setLastAutoSave] = useState<Date | null>(null);
  const [isAutoSaving, setIsAutoSaving] = useState(false);

  // Inline Item DB (browser mode — no separate Tauri window)
  const [showInlineItemDB, setShowInlineItemDB] = useState(false);
  const [inlineItemDBFilter, setInlineItemDBFilter] = useState<{
    itemTypeToFind: eInventorySlot | null;
    objectTypeToFind: eObjectType | null;
    defaultMenuName: string | undefined;
    templateRealm?: number;
    characterClass?: number;
  } | null>(null);

  // Chatlog import
  const [chatlogImportState, setChatlogImportState] = useState<
    "idle" | "waiting" | "error"
  >("idle");
  const [chatlogImportError, setChatlogImportError] = useState<string>("");

  // Inline slot editor (replaces modal)
  const [selectedDollSlot, setSelectedDollSlot] =
    useState<eInventorySlot | null>(null);
  const [hoveredDollSlot, setHoveredDollSlot] = useState<eInventorySlot | null>(
    null,
  );
  const [hoveredDollTooltip, setHoveredDollTooltip] = useState<{
    slot: eInventorySlot;
    rect: DOMRect;
    placement: "left" | "right";
  } | null>(null);

  // Property hovered in the stat/resist panel — highlights per-slot contribution on the doll
  const [hoveredStatProperty, setHoveredStatProperty] =
    useState<eProperty | null>(null);

  // Item hovered in the standalone Item DB window — used for stat preview
  const [hoveredPreviewItem, setHoveredPreviewItem] =
    useState<InventoryItem | null>(null);

  let { playerInfo } = usePlayerInfo();

  // Prevent native browser context menu globally (we use a custom one)
  useEffect(() => {
    const prevent = (e: MouseEvent) => e.preventDefault();
    document.addEventListener("contextmenu", prevent);
    return () => document.removeEventListener("contextmenu", prevent);
  }, []);

  // Check for templateId in URL on mount
  useEffect(() => {
    const loadFromUrl = async () => {
      const params = new URLSearchParams(window.location.search);
      const templateId = params.get("templateId");
      if (templateId) {
        try {
          const result = await getTemplateById(templateId);
          // If the user started creating a new template while this was in flight, abort
          if (urlLoadCancelledRef.current) return;
          if (result.success && result.template) {
            applyTemplate(result.template);
          } else {
            toast.error("Template not found or could not be loaded");
          }
        } catch (e) {
          console.error(e);
          toast.error("Failed to load shared template");
        }
      }
    };

    if (view === "landing") {
      loadFromUrl();
    }
  }, []);

  // Load templates when entering load view
  useEffect(() => {
    if (view === "load_template") {
      handleLoadTemplates();
    }
  }, [view]);

  // Load templates by class when entering browse view
  useEffect(() => {
    if (view === "browse_by_class" && browseClassId > 0) {
      handleLoadTemplatesByClass(browseClassId);
    }
  }, [view, browseClassId]);

  // Load favourite templates
  useEffect(() => {
    if (view === "favourites") {
      handleLoadFavouriteTemplates();
    }
  }, [view]);

  // Load my orders when entering my_orders view
  useEffect(() => {
    if (view === "my_orders") {
      fetchMyPlacedOrders();
    }
  }, [view]);

  // AutoSave — always-current callback ref so the interval captures latest state
  const autoSaveCallbackRef = useRef<(() => Promise<void>) | undefined>(
    undefined,
  );
  // Snapshot of items at the time of the last successful save — used for dirty detection
  const lastSavedItemsRef = useRef<string>("");

  // Ensure the ISO string is always interpreted as UTC regardless of whether
  // the server includes the trailing 'Z' (some backends omit it).
  const parseUtcDate = (iso: string): Date =>
    new Date(
      iso.endsWith("Z") || /[+\-]\d{2}:?\d{2}$/.test(iso) ? iso : iso + "Z",
    );

  autoSaveCallbackRef.current = async () => {
    if (!templateName.trim() || !loadedTemplateId || !isTemplateOwner) return;
    // Don't auto-save a build that hasn't reached the minimum item count
    if (equippedItemCount < MIN_ITEMS_TO_SAVE) return;
    // Skip if nothing has changed since the last save
    const current = JSON.stringify({
      items,
      classId: builderClassId,
      level: templateLevel,
    });
    if (current === lastSavedItemsRef.current) return;
    setIsAutoSaving(true);
    // A template can only stay public while it still has enough items.
    const isPublicToSave =
      templateIsPublic && equippedItemCount >= MIN_ITEMS_TO_PUBLISH;
    if (templateIsPublic && !isPublicToSave) setTemplateIsPublic(false);
    // Strip null slots so the server treats missing keys as cleared
    const itemsToSave = Object.fromEntries(
      Object.entries(items).filter(([, v]) => v !== null),
    ) as Record<string, InventoryItem>;
    try {
      const result = await saveTemplate(
        templateName,
        itemsToSave,
        builderClassId || playerInfo?.classId || 0,
        loadedTemplateId,
        templateLevel,
        templateDescription,
        isPublicToSave,
      );
      if (result.success) {
        lastSavedItemsRef.current = JSON.stringify({
          items,
          classId: builderClassId,
          level: templateLevel,
        });
        if (loadedTemplateId)
          saveLocalMeta(loadedTemplateId, builderClassId, templateLevel);
        if (result.lastTimeRowUpdated) {
          try {
            setLastAutoSave(parseUtcDate(result.lastTimeRowUpdated));
            setTemplates((prev) =>
              prev.map((t) =>
                t.id === loadedTemplateId
                  ? { ...t, lastTimeRowUpdated: result.lastTimeRowUpdated }
                  : t,
              ),
            );
          } catch {
            /* ignore */
          }
        }
      }
    } catch (e) {
      console.error("[AutoSave] failed", e);
    }
    setIsAutoSaving(false);
  };

  useEffect(() => {
    if (!autoSave) return;
    // Save immediately when auto-save is turned on, then every 30 s
    void autoSaveCallbackRef.current?.();
    const interval = setInterval(() => {
      void autoSaveCallbackRef.current?.();
    }, 30_000);
    return () => clearInterval(interval);
  }, [autoSave]);

  // Fetch ingredient prices when the Craft or Make Order modal opens
  useEffect(() => {
    if (!showSlotGemsModal && !showMakeOrderModal) return;
    let cancelled = false;
    const doFetch = async () => {
      const realm = getRealmForClass(builderClassId);
      const item = selectedDollSlot !== null ? items[selectedDollSlot] : null;
      const armorRec = item
        ? getBestCraftRecipeForSelection(
            craftArmorType || (item.object_type ?? 0),
            craftRecipeVariantKey,
            selectedDollSlot!,
            templateLevel,
            realm,
          )
        : null;
      const skills = new Set<eCraftingSkill>([eCraftingSkill.SpellCrafting]);
      if (armorRec?.skillType) skills.add(armorRec.skillType as eCraftingSkill);
      const priceMap: Record<string, number> = {};
      await Promise.all(
        [...skills].map(async (skill) => {
          const cacheKey = `craftRecipes_${skill}_realm${playerInfo?.realm}`;
          let recipesRes: any = null;
          const cached = localStorage.getItem(cacheKey);
          if (cached) {
            try {
              const parsed = JSON.parse(cached);
              if (parsed.expireTime > Date.now()) recipesRes = parsed;
            } catch {}
          }
          if (!recipesRes) {
            const response = await httpPost("craft/recipes", {
              type: skill,
              realm: playerInfo?.realm,
            });
            recipesRes = response?.recipes;
          }
          if (recipesRes?.ingredients) {
            for (const ing of recipesRes.ingredients) {
              if (ing.id_nb) priceMap[ing.id_nb.toLowerCase()] = ing.price ?? 0;
            }
          }
        }),
      );
      if (!cancelled) setCraftIngredientPrices(priceMap);
    };
    doFetch().catch(console.error);
    return () => {
      cancelled = true;
    };
  }, [
    showSlotGemsModal,
    showMakeOrderModal,
    playerInfo?.realm,
    selectedDollSlot,
    craftArmorType,
    craftRecipeVariantKey,
    templateLevel,
    builderClassId,
  ]);

  const handleUseCurrentGear = async () => {
    try {
      const response = await getEquippedGear();
      const equippedItems = normalizeEquippedGearResponse(response).filter(
        (item) =>
          typeof item.slot === "number" &&
          TEMPLATE_EQUIPMENT_SLOTS.has(item.slot),
      );

      if (equippedItems.length === 0) {
        toast.error(
          response?.error || "No equipped gear returned from the server",
        );
        return;
      }

      const newItems: Record<string, InventoryItem | null> = {};
      for (const item of equippedItems) {
        if (typeof item.slot !== "number") continue;
        newItems[item.slot] = item;
      }

      setItems(newItems);
      toast.success("Loaded current gear!");
    } catch (e) {
      console.error(e);
      toast.error("Failed to load current gear");
    }
  };

  const handleSaveTemplate = async () => {
    if (!templateName.trim()) {
      toast.error("Please enter a template name");
      return;
    }

    if (equippedItemCount < MIN_ITEMS_TO_SAVE) {
      toast.error(
        `A template needs at least ${MIN_ITEMS_TO_SAVE} items before it can be saved.`,
      );
      return;
    }

    // A template can only stay public while it still has enough items.
    const isPublicToSave =
      templateIsPublic && equippedItemCount >= MIN_ITEMS_TO_PUBLISH;
    if (templateIsPublic && !isPublicToSave) setTemplateIsPublic(false);

    try {
      // Strip null slots so the server treats missing keys as cleared
      const itemsToSave = Object.fromEntries(
        Object.entries(items).filter(([, v]) => v !== null),
      ) as Record<string, InventoryItem>;
      const result = await saveTemplate(
        templateName,
        itemsToSave,
        builderClassId || playerInfo?.classId || 0,
        loadedTemplateId || undefined,
        templateLevel,
        templateDescription,
        isPublicToSave,
      );
      if (result.success) {
        toast.success("Template saved!");
        setShowSaveModal(false);
        lastSavedItemsRef.current = JSON.stringify({
          items,
          classId: builderClassId,
          level: templateLevel,
        });
        const savedId = result.templateId || loadedTemplateId;
        if (savedId) saveLocalMeta(savedId, builderClassId, templateLevel);
        if (result.lastTimeRowUpdated) {
          try {
            setLastAutoSave(parseUtcDate(result.lastTimeRowUpdated));
            if (savedId) {
              setTemplates((prev) =>
                prev.map((t) =>
                  t.id === savedId
                    ? { ...t, lastTimeRowUpdated: result.lastTimeRowUpdated }
                    : t,
                ),
              );
            }
          } catch {
            /* ignore */
          }
        }
        if (result.templateId) {
          setLoadedTemplateId(result.templateId);
          // First save of a new template: deep-link it so a reload restores it.
          if (!loadedTemplateId) {
            const url = new URL(window.location.href);
            url.searchParams.set("templateId", result.templateId);
            window.history.replaceState({}, "", url.toString());
          }
        }
      } else {
        toast.error(result.error || "Failed to save template");
      }
    } catch (e) {
      console.error(e);
      toast.error("Failed to save template");
    }
  };

  // Persist a public/private change for a saved template (works from a card or
  // the builder header). Only owners can call this; making a template public
  // requires it to have at least MIN_ITEMS_TO_PUBLISH items.
  const setTemplatePublic = async (template: Template, next: boolean) => {
    if (next && countTemplateItems(template.items) < MIN_ITEMS_TO_PUBLISH) {
      toast.error(
        `A template needs at least ${MIN_ITEMS_TO_PUBLISH} items to be made public.`,
      );
      return;
    }
    try {
      const result = await saveTemplate(
        template.name,
        template.items,
        template.classId,
        template.id,
        template.level,
        template.description ?? undefined,
        next,
      );
      if (result.success) {
        setTemplates((prev) =>
          prev.map((t) =>
            t.id === template.id ? { ...t, isPublic: next } : t,
          ),
        );
        if (loadedTemplateId === template.id) setTemplateIsPublic(next);
        toast.success(
          next ? "Template is now public." : "Template is now private.",
        );
      } else {
        toast.error(result.error || "Failed to update template");
      }
    } catch (e) {
      console.error(e);
      toast.error("Failed to update template");
    }
  };

  // Toggle public/private for the template currently open in the builder,
  // saving the live build so the change persists immediately.
  const toggleCurrentTemplatePublic = async (next: boolean) => {
    if (next && equippedItemCount < MIN_ITEMS_TO_PUBLISH) {
      toast.error(
        `A template needs at least ${MIN_ITEMS_TO_PUBLISH} items to be made public.`,
      );
      return;
    }
    if (!loadedTemplateId) {
      setTemplateIsPublic(next);
      return;
    }
    setTemplateIsPublic(next);
    try {
      const itemsToSave = Object.fromEntries(
        Object.entries(items).filter(([, v]) => v !== null),
      ) as Record<string, InventoryItem>;
      const result = await saveTemplate(
        templateName,
        itemsToSave,
        builderClassId || playerInfo?.classId || 0,
        loadedTemplateId,
        templateLevel,
        templateDescription,
        next,
      );
      if (result.success) {
        setTemplates((prev) =>
          prev.map((t) =>
            t.id === loadedTemplateId ? { ...t, isPublic: next } : t,
          ),
        );
      } else {
        toast.error(result.error || "Failed to update template");
        setTemplateIsPublic(!next);
      }
    } catch (e) {
      console.error(e);
      toast.error("Failed to update template");
      setTemplateIsPublic(!next);
    }
  };

  const handleLoadTemplates = async () => {
    try {
      const result = await getTemplates();
      if (result.success) {
        setTemplates(result.templates);
      } else {
        toast.error("Failed to fetch templates");
      }
    } catch (e) {
      console.error(e);
      toast.error("Failed to fetch templates");
    }
  };

  const handleLoadTemplatesByClass = async (classId: number) => {
    try {
      const result = await getTemplatesByClass(classId);
      if (result.success) {
        setTemplates(result.templates);
      } else {
        toast.error("Failed to fetch templates");
      }
    } catch (e) {
      console.error(e);
      toast.error("Failed to fetch templates");
    }
  };

  const handleLoadFavouriteTemplates = async () => {
    try {
      const result = await getFavouriteTemplates();
      if (result.success) {
        setTemplates(result.templates);
      } else {
        toast.error("Failed to fetch favourites");
      }
    } catch (e) {
      console.error(e);
      toast.error("Failed to fetch favourites");
    }
  };

  const handleToggleFavourite = async (
    template: Template,
    e: React.MouseEvent,
  ) => {
    e.stopPropagation();
    try {
      const result = await toggleTemplateFavourite(template.id);
      if (result.success) {
        setTemplates(
          templates.map((t) =>
            t.id === template.id
              ? { ...t, isFavourite: result.isFavourite }
              : t,
          ),
        );
        const msg = result.isFavourite
          ? "Added to favourites"
          : "Removed from favourites";
        toast.success(msg);
      }
    } catch (err) {
      toast.error("Failed to toggle favourite");
    }
  };

  const handleDeleteTemplate = async (template: Template) => {
    try {
      const result = await deleteTemplate(template.id);
      if (result.success) {
        clearLocalMeta(template.id);
        setTemplates((prev) => prev.filter((t) => t.id !== template.id));
        toast.success(`"${template.name}" deleted`);
        // If the deleted template is currently open in the builder, reset
        if (loadedTemplateId === template.id) {
          setLoadedTemplateId(null);
          setItems({});
          setTemplateName("");
        }
      } else {
        toast.error(result.error || "Failed to delete template");
      }
    } catch (err) {
      toast.error("Failed to delete template");
    } finally {
      setDeleteConfirmTemplate(null);
    }
  };

  const applyTemplate = (template: Template) => {
    setItems(template.items);
    // Prefer localStorage override — server doesn't update classId/level on existing rows
    const localMeta = template.id ? loadLocalMeta(template.id) : {};
    setBuilderClassId(localMeta.classId ?? template.classId);
    const lvl = localMeta.level ?? template.level ?? 50;
    setTemplateLevel(lvl);
    setLevelInputStr(String(lvl));
    setLoadedTemplateId(template.id);
    setIsTemplateOwner(template.isOwner);
    setTemplateName(template.name);
    setTemplateDescription(template.description ?? "");
    setTemplateIsPublic(template.isPublic ?? false);
    itemsHistoryRef.current = [];
    itemsFutureRef.current = [];
    setCanUndo(false);
    setCanRedo(false);

    // Show last-saved time from the database field
    const savedAt = template.lastTimeRowUpdated
      ? (() => {
          try {
            return parseUtcDate(template.lastTimeRowUpdated!);
          } catch {
            return null;
          }
        })()
      : null;
    setLastAutoSave(savedAt);
    // Mark current items as the last-saved snapshot (no dirty state on load)
    const loadedClassId =
      (template.id ? loadLocalMeta(template.id).classId : undefined) ??
      template.classId;
    const loadedLevel =
      (template.id ? loadLocalMeta(template.id).level : undefined) ??
      template.level ??
      50;
    lastSavedItemsRef.current = JSON.stringify({
      items: template.items,
      classId: loadedClassId,
      level: loadedLevel,
    });

    if (template.id) {
      const url = new URL(window.location.href);
      url.searchParams.set("templateId", template.id);
      window.history.replaceState({}, "", url.toString());
    }

    // If the slot editor is open, refresh it with the new template's data
    // for that slot so stale craft state from the previous template is replaced.
    if (selectedDollSlot !== null) {
      setCraftSlot(selectedDollSlot);
      syncEditorFromSlot(selectedDollSlot, template.items);
    }

    toast.success(`Loaded template: ${template.name}`);
    setView("builder");
  };

  const loadTemplate = async (template: Template) => {
    // Always fetch fresh data from server so we get the last saved state
    if (template.id) {
      try {
        const result = await getTemplateById(template.id);
        if (result.success && result.template) {
          applyTemplate(result.template);
          return;
        }
      } catch (e) {
        console.error(e);
      }
    }
    // Fallback: use in-memory data
    applyTemplate(template);
  };

  const handleCloneTemplate = async () => {
    if (!templateName.trim()) {
      toast.error("Please enter a name for the cloned template");
      return;
    }

    try {
      const result = await saveTemplate(
        templateName + " (Clone)",
        items,
        builderClassId || playerInfo?.classId || 0,
        undefined,
        templateLevel,
        templateDescription,
      );
      if (result.success) {
        toast.success("Template cloned successfully!");
        setIsTemplateOwner(true);
        setLoadedTemplateId(null);
      } else {
        toast.error(result.error || "Failed to clone template");
      }
    } catch (e) {
      console.error(e);
      toast.error("Failed to clone template");
    }
  };

  // Number of equipped items in the current build
  const equippedItemCount = useMemo(
    () => Object.values(items).filter((v) => v !== null).length,
    [items],
  );

  // Calculate bonuses from all equipped items
  const bonuses = useMemo(
    () => calculateBonuses(items, activeWeaponSet, disabledSlots),
    [items, activeWeaponSet, disabledSlots],
  );

  // Bonuses contributed by the item currently being hovered in the Item DB window
  const previewBonuses = useMemo<Record<number, number>>(() => {
    if (!hoveredPreviewItem) return {};
    const result: Record<number, number> = {};
    for (let i = 1; i <= 10; i++) {
      const bType = (hoveredPreviewItem as any)[`bonus${i}Type`] as
        | number
        | undefined;
      const bVal = (hoveredPreviewItem as any)[`bonus${i}`] as
        | number
        | undefined;
      if (bType && bVal) result[bType] = (result[bType] ?? 0) + bVal;
    }
    // Fold Acuity into the class mana stat — mirrors getBonus so the correct
    // stat bar lights up when hovering an item with an Acuity bonus.
    const manaStat = getClassManaStat(builderClassId);
    if (manaStat !== null && !ACUITY_EXCLUDED_CLASS_IDS.has(builderClassId)) {
      const acuityVal = result[eProperty.Acuity] ?? 0;
      if (acuityVal > 0) {
        result[manaStat] = (result[manaStat] ?? 0) + acuityVal;
      }
    }
    return result;
  }, [hoveredPreviewItem, builderClassId]);

  // Calculate bonus breakdown - which items contribute to each property
  const bonusBreakdown = useMemo(() => {
    const breakdown: Record<
      number,
      Array<{ itemName: string; slot: eInventorySlot; value: number }>
    > = {};

    const ignoredSlots: eInventorySlot[] = [];
    if (activeWeaponSet === "dual") {
      ignoredSlots.push(
        eInventorySlot.TwoHandWeapon,
        eInventorySlot.DistanceWeapon,
      );
    } else if (activeWeaponSet === "twohand") {
      ignoredSlots.push(
        eInventorySlot.RightHandWeapon,
        eInventorySlot.LeftHandWeapon,
        eInventorySlot.DistanceWeapon,
      );
    } else if (activeWeaponSet === "ranged") {
      ignoredSlots.push(
        eInventorySlot.RightHandWeapon,
        eInventorySlot.LeftHandWeapon,
        eInventorySlot.TwoHandWeapon,
      );
    }

    Object.entries(items).forEach(([slotKey, item]) => {
      if (!item) return;
      const slot = parseInt(slotKey) as eInventorySlot;
      if (ignoredSlots.includes(slot)) return;
      if (disabledSlots.has(slot)) return;

      const seenTypes = new Set<number>();
      for (let i = 1; i <= 10; i++) {
        const bonusType = item[`bonus${i}Type` as keyof InventoryItem] as
          | number
          | undefined;
        const bonusValue = item[`bonus${i}` as keyof InventoryItem] as
          | number
          | undefined;

        if (bonusType && bonusValue && !seenTypes.has(bonusType)) {
          seenTypes.add(bonusType);
          if (!breakdown[bonusType]) breakdown[bonusType] = [];
          breakdown[bonusType].push({
            itemName: item.name || "Unknown Item",
            slot,
            value: bonusValue,
          });
        }
      }
    });

    // Fold Acuity breakdown entries into the class mana stat so hoveredContrib
    // highlights the correct stat bar when an item has an Acuity bonus.
    const manaStat = getClassManaStat(builderClassId);
    if (
      manaStat !== null &&
      !ACUITY_EXCLUDED_CLASS_IDS.has(builderClassId) &&
      breakdown[eProperty.Acuity]
    ) {
      if (!breakdown[manaStat]) breakdown[manaStat] = [];
      for (const entry of breakdown[eProperty.Acuity]) {
        breakdown[manaStat].push(entry);
      }
    }

    return breakdown;
  }, [items, activeWeaponSet, disabledSlots, builderClassId]);

  const effectiveBonusBreakdown = useMemo(() => {
    const expanded: Record<
      number,
      Array<{ itemName: string; slot: eInventorySlot; value: number }>
    > = {};

    for (const [propKey, entries] of Object.entries(bonusBreakdown)) {
      expanded[Number(propKey)] = [...entries];
    }

    const appendEntries = (
      targetProp: number,
      entries?: Array<{
        itemName: string;
        slot: eInventorySlot;
        value: number;
      }>,
    ) => {
      if (!entries || entries.length === 0) return;
      if (!expanded[targetProp]) expanded[targetProp] = [];
      expanded[targetProp].push(...entries);
    };

    const uniqueSkillProps = new Set(
      Object.values(CLASS_SKILLS).flat() as number[],
    );

    for (const prop of uniqueSkillProps) {
      appendEntries(prop, bonusBreakdown[eProperty.AllSkills]);
      if (MAGIC_SKILLS.has(prop)) {
        appendEntries(prop, bonusBreakdown[eProperty.AllMagicSkills]);
      }
      if (MELEE_WEAPON_SKILLS.has(prop)) {
        appendEntries(prop, bonusBreakdown[eProperty.AllMeleeWeaponSkills]);
      }
      if (DUAL_WIELDING_SKILLS.has(prop)) {
        appendEntries(prop, bonusBreakdown[eProperty.AllDualWieldingSkills]);
      }
      if (ARCHERY_SKILLS.has(prop)) {
        appendEntries(prop, bonusBreakdown[eProperty.AllArcherySkills]);
      }
    }

    return expanded;
  }, [bonusBreakdown]);

  // Get skill bonuses from items
  const skillBonuses = useMemo(() => {
    const allMeleeBonus = bonuses[eProperty.AllMeleeWeaponSkills] ?? 0;
    const allMagicBonus = bonuses[eProperty.AllMagicSkills] ?? 0;
    const allDualBonus = bonuses[eProperty.AllDualWieldingSkills] ?? 0;
    const allArcheryBonus = bonuses[eProperty.AllArcherySkills] ?? 0;
    const allSkillsBonus = bonuses[eProperty.AllSkills] ?? 0;

    const getEffectiveValue = (prop: number): number => {
      const direct = bonuses[prop] ?? 0;
      let bonus = allSkillsBonus;
      if (MELEE_WEAPON_SKILLS.has(prop)) bonus += allMeleeBonus;
      if (DUAL_WIELDING_SKILLS.has(prop)) bonus += allDualBonus;
      if (ARCHERY_SKILLS.has(prop)) bonus += allArcheryBonus;
      if (MAGIC_SKILLS.has(prop)) bonus += allMagicBonus;
      return direct + bonus;
    };

    const skillEffects = getEffectsByType("Skills");
    const labelMap = new Map(skillEffects.map((e) => [e.value, e.label]));

    // AllX properties are folded into individual skill values, not shown separately
    const ALLX_PROPS = new Set([
      eProperty.AllMeleeWeaponSkills,
      eProperty.AllMagicSkills,
      eProperty.AllDualWieldingSkills,
      eProperty.AllArcherySkills,
      eProperty.AllSkills,
    ]);

    const result: Array<{ property: number; name: string; value: number }> = [];

    if (builderClassId) {
      // Always show all skills for the selected class (even at 0), filtered to that class only
      const classSkillProps = CLASS_SKILLS[builderClassId] ?? [];
      for (const prop of classSkillProps) {
        const label =
          labelMap.get(prop) ?? SKILL_EXTRA_LABELS.get(prop) ?? String(prop);
        result.push({
          property: prop,
          name: label,
          value: getEffectiveValue(prop),
        });
      }
    } else {
      // No class selected: show any skill with value > 0 (except AllX which are folded in)
      for (const skill of skillEffects) {
        if (ALLX_PROPS.has(skill.value)) continue;
        const val = getEffectiveValue(skill.value);
        if (val > 0) {
          result.push({ property: skill.value, name: skill.label, value: val });
        }
      }
    }

    return result.sort(
      (a, b) => b.value - a.value || a.name.localeCompare(b.name),
    );
  }, [bonuses, builderClassId]);

  // Get focus bonuses from items
  const focusBonuses = useMemo(() => {
    const focuses: Array<{ property: number; name: string; value: number }> =
      [];

    const focusEffects = getEffectsByType("Focus");
    focusEffects.forEach((focus) => {
      const value = bonuses[focus.value] || 0;
      if (value > 0) {
        focuses.push({ property: focus.value, name: focus.label, value });
      }
    });

    return focuses.sort((a, b) => b.value - a.value);
  }, [bonuses]);

  // Get utility bonuses from items
  const utilityBonuses = useMemo(() => {
    return UTILITY_DEFINITIONS.map((util) => ({
      ...util,
      value: bonuses[util.property] || 0,
    })).filter((util) => util.value > 0);
  }, [bonuses]);

  // Sum the .utility field across all active-slot items
  const totalUtility = useMemo(() => {
    const ignoredSlots: eInventorySlot[] = [];
    if (activeWeaponSet === "dual") {
      ignoredSlots.push(
        eInventorySlot.TwoHandWeapon,
        eInventorySlot.DistanceWeapon,
      );
    } else if (activeWeaponSet === "twohand") {
      ignoredSlots.push(
        eInventorySlot.RightHandWeapon,
        eInventorySlot.LeftHandWeapon,
        eInventorySlot.DistanceWeapon,
      );
    } else if (activeWeaponSet === "ranged") {
      ignoredSlots.push(
        eInventorySlot.RightHandWeapon,
        eInventorySlot.LeftHandWeapon,
        eInventorySlot.TwoHandWeapon,
      );
    }
    return Object.entries(items).reduce((sum, [slotKey, item]) => {
      if (!item) return sum;
      if (ignoredSlots.includes(Number(slotKey) as eInventorySlot)) return sum;
      // For crafted items always compute from bonuses (handles old saved templates too)
      if (item.id_nb?.startsWith("crafted_")) {
        let crafted = 0;
        for (let i = 1; i <= 10; i++) {
          const bType = (item as any)[`bonus${i}Type`] as number | undefined;
          const bVal = (item as any)[`bonus${i}`] as number | undefined;
          if (bType && bVal) crafted += calculateBonusTypeUtility(bType, bVal);
        }
        return sum + crafted;
      }
      return sum + (item.utility ?? 0);
    }, 0);
  }, [items, activeWeaponSet]);

  // Calculate SC gems used in crafted items
  const usedScGems = useMemo(() => {
    const gemCounts: Record<
      string,
      { name: string; count: number; realm: number }
    > = {};

    // Iterate through all items
    Object.values(items).forEach((item) => {
      if (!item) return;

      // Only count crafted items (id_nb starts with "crafted_"), not chatlog imports
      if (
        !item.id_nb?.startsWith("crafted_") ||
        item.craftedBy === "Chatlog Import"
      )
        return;

      // Check all 10 bonus slots
      for (let i = 1; i <= 10; i++) {
        const bonusType = item[`bonus${i}Type` as keyof typeof item] as
          | number
          | undefined;
        const bonusValue = item[`bonus${i}` as keyof typeof item] as
          | number
          | undefined;

        if (!bonusType || !bonusValue) continue;

        // Find matching SC gem — prefer the builder class's realm
        const realm = getRealmForClass(builderClassId);
        const matchingGems = scgems.filter(
          (gem) => gem.Bonus1Type === bonusType && gem.Bonus1 === bonusValue,
        );
        const gem =
          realm > 0
            ? (matchingGems.find((g) => g.Realm === realm) ?? matchingGems[0])
            : matchingGems[0];

        if (gem) {
          const key = `${gem.Bonus1Type}_${gem.Bonus1}`;
          if (gemCounts[key]) {
            gemCounts[key].count++;
          } else {
            gemCounts[key] = {
              name: gem.NAME,
              count: 1,
              realm: gem.Realm,
            };
          }
        }
      }
    });

    return Object.values(gemCounts);
  }, [items, builderClassId]);

  // Get bonus value for a specific property.
  // For the current class's mana stat, adds the Acuity item bonus on top
  // (unless the class is one of the four Acuity-excluded archer/rogue classes).
  const getBonus = (property: eProperty) => {
    let val = bonuses[property] || 0;
    const manaStat = getClassManaStat(builderClassId);
    if (
      manaStat !== null &&
      property === manaStat &&
      !ACUITY_EXCLUDED_CLASS_IDS.has(builderClassId)
    ) {
      val += bonuses[eProperty.Acuity] || 0;
    }
    return val;
  };

  // Returns false for a competing mana stat that doesn't match the current class,
  // so the stats overview and craft dropdowns only show the relevant mana stat.
  const isStatVisible = (property: eProperty): boolean => {
    if (!COMPETING_MANA_STATS.has(property)) return true;
    if (builderClassId === 0) return true;
    return property === getClassManaStat(builderClassId);
  };

  // Keep a ref to selectedSlot so the useListen callback always sees the latest value
  const selectedSlotRef = useRef<eInventorySlot | null>(null);

  // ─── Chatlog import ──────────────────────────────────────────────────────────

  const parseChatlogBlock = (block: string): InventoryItem | null => {
    // Strip [HH:MM:SS] timestamps and trim each line
    const lines = block
      .split(/\r?\n/)
      .map((l) => l.replace(/^\[\d{2}:\d{2}:\d{2}\]\s*/, "").trim())
      .filter((l) => l.length > 0);

    // Item name
    const beginLine = lines.find((l) => l.startsWith("<Begin Info:"));
    if (!beginLine) return null;
    const nameMatch = beginLine.match(/<Begin Info:\s*(.+?)>/);
    if (!nameMatch) return null;
    const itemName = nameMatch[1].trim();

    // Build a reverse map: lowercase display name → array of property ids
    const propByName = new Map<string, number[]>();
    for (const entry of propertyData as Array<{
      name: number;
      value: string;
    }>) {
      const key = entry.value.toLowerCase();
      const existing = propByName.get(key) ?? [];
      existing.push(entry.name);
      propByName.set(key, existing);
    }

    const lookupProp = (name: string, unit: string): number | null => {
      const candidates = propByName.get(name.toLowerCase()) ?? [];
      if (candidates.length === 0) return null;
      if (candidates.length === 1) return candidates[0];
      // Disambiguate by unit
      if (unit === "%") {
        const r = candidates.find((n) => n >= 11 && n <= 19);
        if (r !== undefined) return r;
      }
      if (unit === "pts") {
        const s = candidates.find((n) => n >= 1 && n <= 10);
        if (s !== undefined) return s;
        const sk = candidates.find((n) => n >= 20 && n <= 115);
        if (sk !== undefined) return sk;
      }
      if (unit === "lvls") {
        const f = candidates.find((n) => n >= 120);
        if (f !== undefined) return f;
        const sk = candidates.find((n) => n >= 20 && n <= 115);
        if (sk !== undefined) return sk;
      }
      return candidates[0];
    };

    const bonuses: Array<{ type: number; value: number }> = [];
    let section: "none" | "magical" | "focus" | "damage" = "none";
    let baseDps = 0;
    let weaponSpeed = 0;
    let quality = 100;
    let condition = 100;

    for (const line of lines) {
      if (line === "Magical Bonuses:") {
        section = "magical";
        continue;
      }
      if (line === "Focus Bonuses:") {
        section = "focus";
        continue;
      }
      if (line === "Damage Modifiers:") {
        section = "damage";
        continue;
      }
      if (
        line === "Effective Damage:" ||
        line.startsWith("<End Info>") ||
        line.startsWith("Kill monsters") ||
        line.startsWith("Total utility:")
      ) {
        section = "none";
        continue;
      }

      if (section === "magical") {
        // "6.00 | Dexterity: 9 pts"  or  "8.00 | Crush: 4 %"
        const m = line.match(/^[\d.]+\s*\|\s*(.+?):\s*([\d.]+)\s*(%|pts)$/);
        if (m) {
          const propId = lookupProp(m[1].trim(), m[3].trim());
          const val = Math.round(parseFloat(m[2]));
          if (propId !== null && val > 0)
            bonuses.push({ type: propId, value: val });
        }
      } else if (section === "focus") {
        // "- ALL Spell Lines: 31 lvls"
        const m = line.match(/^-\s*(.+?):\s*(\d+)\s*lvls$/);
        if (m) {
          const propId = lookupProp(m[1].trim(), "lvls");
          const val = parseInt(m[2], 10);
          if (propId !== null && val > 0)
            bonuses.push({ type: propId, value: val });
        }
      } else if (section === "damage") {
        const dpsM = line.match(/^-\s*([\d.]+)\s+Base DPS$/);
        if (dpsM) baseDps = parseFloat(dpsM[1]);
        const spdM = line.match(/^-\s*([\d.]+)\s+Weapon Speed$/);
        if (spdM) weaponSpeed = parseFloat(spdM[1]);
        const qualM = line.match(/^-\s*(\d+)%\s+Quality$/);
        if (qualM) quality = parseInt(qualM[1], 10);
        const condM = line.match(/^-\s*(\d+)%\s+Condition$/);
        if (condM) condition = parseInt(condM[1], 10);
      }
    }

    const item = new InventoryItem();
    item.id_nb = `crafted_chatlog_${Date.now()}`;
    item.objectId = `crafted_chatlog_${Date.now()}`;
    item.name = itemName;
    item.level = 51;
    item.quality = quality;
    item.conditionPercent = condition;
    item.price = 0;
    item.secondsSinceList = 0;
    item.count = 1;
    item.isTradable = false;
    item.hand = 0;
    item.dps_af = baseDps > 0 ? Math.round(baseDps * 10) : 0;
    item.spd_abs = weaponSpeed > 0 ? Math.round(weaponSpeed * 10) : 0;
    item.craftedBy = "Chatlog Import";

    bonuses.slice(0, 10).forEach((b, i) => {
      (item as any)[`bonus${i + 1}Type`] = b.type;
      (item as any)[`bonus${i + 1}`] = b.value;
    });

    item.utility = bonuses.reduce(
      (sum, b) => sum + calculateBonusTypeUtility(b.type, b.value),
      0,
    );

    return item;
  };

  const handleChatlogImport = async (slot: eInventorySlot) => {
    if (!isTauri) return;
    setChatlogImportState("waiting");
    setChatlogImportError("");
    try {
      const block = await invoke<string>("watch_chat_log_for_item");
      const item = parseChatlogBlock(block);
      if (!item) {
        setChatlogImportState("error");
        setChatlogImportError("Could not parse item from chatlog");
        return;
      }
      setItemsWithHistory((prev) => ({ ...prev, [slot]: item }));
      if (slot === selectedDollSlot) {
        setIsEditingDropItem(true);
        setCraftItemName(item.name || "");
        const newEffects: CraftEffect[] = [];
        for (let i = 1; i <= 10; i++) {
          const bType = (item as any)[`bonus${i}Type`] as number | undefined;
          const bVal = (item as any)[`bonus${i}`] as number | undefined;
          if (bType && bVal) {
            newEffects.push({
              id: Date.now() + i,
              type: getEffectTypeFromBonusType(bType),
              effect: bType,
              value: bVal,
            });
          }
        }
        if (newEffects.length === 0)
          newEffects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
        else if (newEffects.length < 4)
          newEffects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
        setCraftEffects(newEffects);
      }
      setChatlogImportState("idle");
    } catch (e: any) {
      const msg = typeof e === "string" ? e : (e?.message ?? "Unknown error");
      if (msg === "Cancelled") {
        setChatlogImportState("idle");
      } else {
        setChatlogImportState("error");
        setChatlogImportError(msg);
      }
    }
  };

  const handleCancelChatlogImport = () => {
    invoke("cancel_chat_log_watch").catch(() => {});
    setChatlogImportState("idle");
  };

  // ─────────────────────────────────────────────────────────────────────────────

  const handleOpenSearch = (slot: eInventorySlot) => {
    setSelectedSlot(slot);
    selectedSlotRef.current = slot;
    const templateRealm = getRealmForClass(builderClassId);
    // Pass filter as extraData — Rust writes it to localStorage via init script (cold)
    // or win.eval + btui-window-extra-data event (warm), before the window is shown.
    if (!isTauri) {
      // Browser mode: show Item DB inline instead of in a separate window
      setInlineItemDBFilter({
        itemTypeToFind: getItemTypeToFind(slot),
        objectTypeToFind: getObjectTypeToFind(slot),
        defaultMenuName: getDefaultMenuName(slot),
        templateRealm,
        characterClass: builderClassId,
      });
      setShowInlineItemDB(true);
      return;
    }
    openWindow({ WindowName: "Items" } as any, {
      openedFromTemplateBuilder: true,
      itemTypeToFind: getItemTypeToFind(slot),
      objectTypeToFind: getObjectTypeToFind(slot),
      defaultMenuName: getDefaultMenuName(slot),
      templateRealm,
      characterClass: builderClassId,
    });
  };

  const handleInlineItemSelect = (item: InventoryItem) => {
    setShowInlineItemDB(false);
    const slot = selectedSlotRef.current;
    if (!slot) return;
    if (!isItemValidForSlot(item, slot)) return;
    setItemsWithHistory((prev) => ({ ...prev, [slot]: item }));
    if (slot === selectedDollSlot) {
      setIsEditingDropItem(true);
      setCraftItemName(item.name || "");
      const newEffects: CraftEffect[] = [];
      for (let i = 1; i <= 10; i++) {
        const bType = (item as any)[`bonus${i}Type`] as number | undefined;
        const bVal = (item as any)[`bonus${i}`] as number | undefined;
        if (bType && bVal) {
          newEffects.push({
            id: Date.now() + i,
            type: getEffectTypeFromBonusType(bType),
            effect: bType,
            value: bVal,
          });
        }
      }
      if (newEffects.length === 0)
        newEffects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
      else if (newEffects.length < 4)
        newEffects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
      setCraftEffects(newEffects);
    }
    setSelectedSlot(null);
    selectedSlotRef.current = null;
    setHoveredPreviewItem(null);
  };

  // Listen for item selected in the standalone Item Database window
  useListen("tb-item-selected", (event: any) => {
    const item: InventoryItem = event.payload;
    const slot = selectedSlotRef.current;
    if (!slot) return;
    if (!isItemValidForSlot(item, slot)) return;
    setItemsWithHistory((prev) => ({ ...prev, [slot]: item }));
    if (slot === selectedDollSlot) {
      setIsEditingDropItem(true);
      setCraftItemName(item.name || "");
      const newEffects: CraftEffect[] = [];
      for (let i = 1; i <= 10; i++) {
        const bType = (item as any)[`bonus${i}Type`] as number | undefined;
        const bVal = (item as any)[`bonus${i}`] as number | undefined;
        if (bType && bVal) {
          newEffects.push({
            id: Date.now() + i,
            type: getEffectTypeFromBonusType(bType),
            effect: bType,
            value: bVal,
          });
        }
      }
      if (newEffects.length === 0)
        newEffects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
      else if (newEffects.length < 4)
        newEffects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
      setCraftEffects(newEffects);
    }
    setSelectedSlot(null);
    selectedSlotRef.current = null;
    setHoveredPreviewItem(null);
  });

  // Preview: item hovered in the Item DB window
  useListen("tb-item-hovered", (event: any) => {
    setHoveredPreviewItem(event.payload as InventoryItem);
  });
  useListen("tb-item-hover-end", () => {
    setHoveredPreviewItem(null);
  });

  const handleItemSelect = (item: InventoryItem) => {
    if (selectedSlot) {
      if (!isItemValidForSlot(item, selectedSlot)) return;
      setItemsWithHistory((prev) => ({
        ...prev,
        [selectedSlot]: item,
      }));

      // If the editor is open for this slot, sync craftEffects and mark as drop item
      if (selectedSlot === selectedDollSlot) {
        setIsEditingDropItem(true);
        setCraftItemName(item.name || "");
        const newEffects: CraftEffect[] = [];
        for (let i = 1; i <= 10; i++) {
          const bType = (item as any)[`bonus${i}Type`] as number | undefined;
          const bVal = (item as any)[`bonus${i}`] as number | undefined;
          if (bType && bVal) {
            newEffects.push({
              id: Date.now() + i,
              type: getEffectTypeFromBonusType(bType),
              effect: bType,
              value: bVal,
            });
          }
        }
        if (newEffects.length === 0)
          newEffects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
        else if (newEffects.length < 4)
          newEffects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
        setCraftEffects(newEffects);
      }
    }
    setSelectedSlot(null);
  };

  // Helper to determine effect type category from bonus type
  const getEffectTypeFromBonusType = (bonusType: number): string => {
    if (bonusType >= eProperty.Stat_First && bonusType <= eProperty.Stat_Last)
      return "Stats";
    if (bonusType === eProperty.MaxHealth) return "Hits";
    if (bonusType === eProperty.MaxMana) return "Power";
    if (
      bonusType >= eProperty.Resist_First &&
      bonusType <= eProperty.Resist_Last
    )
      return "Resists";
    if (bonusType >= eProperty.Skill_First && bonusType <= eProperty.Skill_Last)
      return "Skills";
    if (
      bonusType === eProperty.AllMagicSkills ||
      bonusType === eProperty.AllMeleeWeaponSkills ||
      bonusType === eProperty.AllDualWieldingSkills ||
      bonusType === eProperty.AllArcherySkills ||
      bonusType === eProperty.AllSkills
    )
      return "Skills";
    if (bonusType === eProperty.Acuity) return "Stats";
    if (bonusType >= 120) return "Focus";
    return "";
  };

  // Auto-apply crafted item to slot whenever effects change
  useEffect(() => {
    if (suppressAutoApplyRef.current) {
      suppressAutoApplyRef.current = false;
      return;
    }
    if (!selectedDollSlot || !craftSlot) return;
    // For drop items, patch the existing item's bonus fields so the stats overview
    // stays in sync, but don't replace it with a crafted_ item.
    if (isEditingDropItem) {
      setItemsWithHistory((prev) => {
        const existing = prev[craftSlot];
        if (!existing) return prev;
        const updated: any = { ...existing };
        for (let i = 1; i <= 10; i++) {
          delete updated[`bonus${i}Type`];
          delete updated[`bonus${i}`];
        }
        let idx = 1;
        for (const e of craftEffects) {
          if (e.effect && e.value) {
            updated[`bonus${idx}Type`] = e.effect;
            updated[`bonus${idx}`] = e.value;
            idx++;
          }
        }
        return { ...prev, [craftSlot]: updated };
      });
      return;
    }
    // Clear the slot only when there is truly nothing — no name, no effects, no proc/charge
    const hasAnyEffect = craftEffects.some((e) => e.effect && e.value);
    const hasAnyProc = !!(craftProcType || craftChargeType);
    const hasName = !!craftItemName.trim();
    if (!hasAnyEffect && !hasAnyProc && !hasName) {
      // Nothing set — clear the crafted item from the slot
      setItemsWithHistory((prev) => {
        const existing = prev[craftSlot];
        if (
          existing &&
          existing.id_nb?.startsWith("crafted_") &&
          existing.craftedBy !== "Chatlog Import"
        ) {
          return { ...prev, [craftSlot]: null };
        }
        return prev;
      });
      return;
    }

    const craftedItem = new InventoryItem();
    craftedItem.id_nb = `crafted_${craftSlot}`;
    craftedItem.objectId = `crafted_${craftSlot}`;
    craftedItem.name = craftItemName;
    craftedItem.slot = craftSlot;
    const selectedRecipe =
      craftArmorType > 0
        ? getBestCraftRecipeForSelection(
            craftArmorType,
            craftRecipeVariantKey,
            craftSlot,
            templateLevel,
            getRealmForClass(builderClassId),
          )
        : null;
    craftedItem.model =
      selectedRecipe?.item?.model ?? getDefaultSlotModel(craftSlot);
    craftedItem.level = 51;
    const effectCosts = craftEffects
      .filter((e) => e.effect && e.value)
      .map((e) => gemCost(e.effect, e.value));
    const effectImbue = totalImbueCost(effectCosts);
    craftedItem.quality = getMinCraftQuality(effectImbue, 51) ?? 100;
    craftedItem.price = 0;
    craftedItem.secondsSinceList = 0;
    craftedItem.count = 1;
    craftedItem.isTradable = false;
    craftedItem.object_type =
      selectedRecipe?.item?.object_type ?? craftArmorType;
    craftedItem.item_type = selectedRecipe?.item?.item_type ?? 0;
    craftedItem.procType = craftProcType || undefined;
    craftedItem.procValue = craftProcValue ?? undefined;
    craftedItem.chargeType = craftChargeType || undefined;
    craftedItem.chargeValue = craftChargeValue ?? undefined;
    craftedItem.hand = selectedRecipe?.item?.hand ?? 0;
    craftedItem.dps_af = selectedRecipe?.item?.dps_af ?? 0;
    craftedItem.spd_abs = selectedRecipe?.item?.spd_abs ?? 0;
    craftedItem.damage_type = selectedRecipe?.item?.damage_type ?? 0;
    craftedItem.conditionPercent = 100;
    craftedItem.craftedBy = "Template Builder";
    craftEffects.forEach((effect, index) => {
      if (effect.effect && effect.value) {
        const bonusNum = index + 1;
        (craftedItem as any)[`bonus${bonusNum}Type`] = effect.effect;
        (craftedItem as any)[`bonus${bonusNum}`] = effect.value;
      }
    });
    craftedItem.utility = craftEffects.reduce(
      (sum, e) =>
        e.effect && e.value
          ? sum + calculateBonusTypeUtility(e.effect, e.value)
          : sum,
      0,
    );
    setItemsWithHistory((prev) => ({ ...prev, [craftSlot]: craftedItem }));
  }, [
    craftItemName,
    craftEffects,
    craftArmorType,
    craftRecipeVariantKey,
    craftProcType,
    craftProcValue,
    craftChargeType,
    craftChargeValue,
    craftSlot,
    selectedDollSlot,
    isEditingDropItem,
    templateLevel,
    builderClassId,
  ]);

  // Open craft state for a doll slot inline (no modal)
  const handleSelectDollSlot = (slot: eInventorySlot) => {
    if (selectedDollSlot === slot) {
      setSelectedDollSlot(null);
      return;
    }
    setSelectedDollSlot(slot);
    setCraftSlot(slot);
    const existingItem = items[slot];
    if (existingItem) {
      const isDropItem =
        !existingItem.id_nb?.startsWith("crafted_") ||
        existingItem.craftedBy === "Chatlog Import";
      setIsEditingDropItem(isDropItem);
      setCraftItemName(existingItem.name || "");
      const existingEffects: CraftEffect[] = [];
      for (let i = 1; i <= 10; i++) {
        const bonusType = existingItem[
          `bonus${i}Type` as keyof InventoryItem
        ] as number | undefined;
        const bonusValue = existingItem[`bonus${i}` as keyof InventoryItem] as
          | number
          | undefined;
        if (bonusType && bonusValue) {
          existingEffects.push({
            id: Date.now() + i,
            type: getEffectTypeFromBonusType(bonusType),
            effect: bonusType,
            value: bonusValue,
          });
        }
      }
      if (existingEffects.length === 0)
        existingEffects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
      else if (existingEffects.length < 4)
        existingEffects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
      const matchedRecipe = getBestMatchingCraftRecipeForItem(
        existingItem,
        slot,
        templateLevel,
        getRealmForClass(builderClassId),
      );
      setCraftArmorType(existingItem.object_type || 0);
      setCraftRecipeVariantKey(
        matchedRecipe ? getCraftRecipeVariantMeta(matchedRecipe).key : "",
      );
      setCraftProcType(existingItem.procType || "");
      setCraftProcValue(existingItem.procValue ?? undefined);
      setCraftChargeType(existingItem.chargeType || "");
      setCraftChargeValue(existingItem.chargeValue ?? undefined);
      setCraftEffects(existingEffects);
    } else {
      setIsEditingDropItem(false);
      setCraftItemName("");
      setCraftArmorType(0);
      setCraftRecipeVariantKey("");
      setCraftProcType("");
      setCraftProcValue(undefined);
      setCraftChargeType("");
      setCraftChargeValue(undefined);
      setCraftEffects([{ id: Date.now(), type: "", effect: 0, value: 0 }]);
    }
  };

  // Craft modal handlers
  const handleOpenCraft = (slot: eInventorySlot) => {
    setCraftSlot(slot);

    // Check if there's an existing item in this slot
    const existingItem = items[slot];

    if (existingItem) {
      // Load existing item data
      setCraftItemName(existingItem.name || "");
      const matchedRecipe = getBestMatchingCraftRecipeForItem(
        existingItem,
        slot,
        templateLevel,
        getRealmForClass(builderClassId),
      );
      setCraftArmorType(existingItem.object_type || 0);
      setCraftRecipeVariantKey(
        matchedRecipe ? getCraftRecipeVariantMeta(matchedRecipe).key : "",
      );

      // Extract existing bonuses
      const existingEffects: CraftEffect[] = [];
      for (let i = 1; i <= 10; i++) {
        const bonusType = existingItem[
          `bonus${i}Type` as keyof InventoryItem
        ] as number | undefined;
        const bonusValue = existingItem[`bonus${i}` as keyof InventoryItem] as
          | number
          | undefined;

        if (bonusType && bonusValue) {
          existingEffects.push({
            id: Date.now() + i,
            type: getEffectTypeFromBonusType(bonusType),
            effect: bonusType,
            value: bonusValue,
          });
        }
      }

      // If no effects found, start with empty row
      if (existingEffects.length === 0) {
        existingEffects.push({ id: Date.now(), type: "", effect: 0, value: 0 });
      }

      setCraftEffects(existingEffects);
    } else {
      // New item - start fresh
      setCraftItemName("");
      setCraftArmorType(0);
      setCraftRecipeVariantKey("");
      setCraftEffects([{ id: Date.now(), type: "", effect: 0, value: 0 }]);
    }

    setShowCraftModal(true);
  };

  const handleAddEffect = () => {
    // Don't add if already have a trailing empty row
    const lastEffect = craftEffects[craftEffects.length - 1];
    if (lastEffect && !lastEffect.type) return;
    if (craftEffects.length < 4) {
      setCraftEffects([
        ...craftEffects,
        { id: Date.now(), type: "", effect: 0, value: 0 },
      ]);
    }
  };

  const handleRemoveEffect = (id: number) => {
    if (craftEffects.length > 1) {
      setCraftEffects(craftEffects.filter((e) => e.id !== id));
    }
  };

  const handleEffectChange = (
    id: number,
    field: keyof CraftEffect,
    value: string | number,
  ) => {
    setCraftEffects((prev) => {
      const updated = prev.map((e) => {
        if (e.id === id) {
          if (field === "type") {
            // Reset effect and value when type changes
            return { ...e, type: value as string, effect: 0, value: 0 };
          }
          return { ...e, [field]: value };
        }
        return e;
      });
      // If this row's type was cleared and it's not the only row, remove it
      if (field === "type" && value === "" && prev.length > 1) {
        return updated.filter((e) => e.id !== id);
      }
      return updated;
    });
  };

  // Calculate total utility for craft effects
  const craftTotalUtility = useMemo(() => {
    return craftEffects.reduce((total, effect) => {
      if (effect.effect && effect.value)
        return total + calculateBonusTypeUtility(effect.effect, effect.value);
      return total;
    }, 0);
  }, [craftEffects]);

  // Calculate total imbue points for craft effects using server's (sum+max)/2 formula
  const craftTotalImbue = useMemo(() => {
    const costs = craftEffects
      .filter((e) => e.effect && e.value)
      .map((e) => gemCost(e.effect, e.value));
    return totalImbueCost(costs);
  }, [craftEffects]);

  // Per-effect contribution display follows the same weighting as total imbue:
  // one highest-cost effect at full value, all others at half value.
  const craftImbueByEffectId = useMemo(() => {
    const entries = craftEffects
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
  }, [craftEffects]);

  // Check if craft form is valid
  const isCraftValid = useMemo(() => {
    if (!craftItemName.trim()) return false;
    // Level 51, quality 100 — the only grade used for crafted items here
    const capacity = maxImbue(51, 100) + CRAFT_OVERCHARGE_MAX;
    if (craftTotalImbue > capacity) return false;
    return craftEffects.every((e) => e.type && e.effect && e.value > 0);
  }, [craftItemName, craftEffects, craftTotalImbue]);

  const handleCraftItem = () => {
    if (!isCraftValid || !craftSlot) return;

    // Create a custom InventoryItem from craft effects
    const craftedItem = new InventoryItem();
    craftedItem.id_nb = `crafted_${Date.now()}`;
    craftedItem.objectId = `crafted_${Date.now()}`;
    craftedItem.name = craftItemName;
    craftedItem.slot = craftSlot;
    craftedItem.model = 0;
    craftedItem.level = 51;
    craftedItem.quality = 100;
    craftedItem.price = 0;
    craftedItem.secondsSinceList = 0;
    craftedItem.count = 1;
    craftedItem.isTradable = false;
    craftedItem.object_type = 0;
    craftedItem.item_type = 0;
    craftedItem.hand = 0;
    craftedItem.dps_af = 0;
    craftedItem.spd_abs = 0;
    craftedItem.conditionPercent = 100;
    craftedItem.craftedBy = "Template Builder";

    // Add bonuses to item
    craftEffects.forEach((effect, index) => {
      if (effect.effect && effect.value) {
        const bonusNum = index + 1;
        (craftedItem as any)[`bonus${bonusNum}Type`] = effect.effect;
        (craftedItem as any)[`bonus${bonusNum}`] = effect.value;
      }
    });

    // Compute and store utility
    craftedItem.utility = craftEffects.reduce(
      (sum, e) =>
        e.effect && e.value
          ? sum + calculateBonusTypeUtility(e.effect, e.value)
          : sum,
      0,
    );

    // Add item to slot
    setItemsWithHistory((prev) => ({
      ...prev,
      [craftSlot]: craftedItem,
    }));

    setShowCraftModal(false);
    setSelectedDollSlot(null);
    toast.success(`Crafted "${craftItemName}"!`);
  };

  const builderClass = ALL_CLASSES.find((c) => c.id === builderClassId);

  // Bards and Minstrels equip instruments in both the two-handed and ranged
  // slots, so their Search Item Database defaults to the Instrument weapon type
  // for those slots.
  const usesInstrument =
    builderClass?.name === "Bard" || builderClass?.name === "Minstrel";
  const isInstrumentSlot = (slot: eInventorySlot | null): boolean =>
    usesInstrument &&
    (slot === eInventorySlot.TwoHandWeapon ||
      slot === eInventorySlot.DistanceWeapon);

  const getObjectTypeToFind = (
    slotOverride?: eInventorySlot | null,
  ): eObjectType | null => {
    const slot = slotOverride ?? selectedSlot;
    if (isInstrumentSlot(slot)) {
      return eObjectType.Instrument;
    }
    switch (slot) {
      case eInventorySlot.HeadArmor:
      case eInventorySlot.TorsoArmor:
      case eInventorySlot.ArmsArmor:
      case eInventorySlot.HandsArmor:
      case eInventorySlot.LegsArmor:
      case eInventorySlot.FeetArmor:
        return builderClassId
          ? (builderClass?.armorType ?? eObjectType.GenericArmor)
          : null;
      case eInventorySlot.Neck:
      case eInventorySlot.Cloak:
      case eInventorySlot.Jewellery:
      case eInventorySlot.RightBracer:
      case eInventorySlot.LeftBracer:
      case eInventorySlot.RightRing:
      case eInventorySlot.LeftRing:
      case eInventorySlot.Waist:
        return eObjectType.Magical;
      case eInventorySlot.RightHandWeapon:
      case eInventorySlot.LeftHandWeapon:
      case eInventorySlot.TwoHandWeapon:
      case eInventorySlot.DistanceWeapon:
        return null; // any weapon objectType is valid
      default:
        return null;
    }
  };

  // Normalize slot for item database search — RightRing/RightBracer use the Left counterpart
  // (menus only define one entry per jewelry pair). Weapon slots pass slot directly as itemType.
  const getItemTypeToFind = (
    slotOverride?: eInventorySlot | null,
  ): eInventorySlot | null => {
    const slot = slotOverride ?? selectedSlot;
    // Instruments carry item_type 12 (two-handed) even when equipped in the
    // ranged slot, so match on that for Bard/Minstrel instrument slots.
    if (isInstrumentSlot(slot)) {
      return eInventorySlot.TwoHandWeapon;
    }
    switch (slot) {
      case eInventorySlot.RightRing:
        return eInventorySlot.LeftRing;
      case eInventorySlot.RightBracer:
        return eInventorySlot.LeftBracer;
      // Weapon slots: item_type in DB matches inventory slot number
      case eInventorySlot.RightHandWeapon:
      case eInventorySlot.LeftHandWeapon:
      case eInventorySlot.TwoHandWeapon:
      case eInventorySlot.DistanceWeapon:
        return slot;
      default:
        return slot;
    }
  };

  const getDefaultMenuName = (
    slotOverride?: eInventorySlot | null,
  ): string | undefined => {
    const slot = slotOverride ?? selectedSlot;
    if (isInstrumentSlot(slot)) {
      return "Instrument";
    }
    switch (slot) {
      case eInventorySlot.RightHandWeapon:
      case eInventorySlot.LeftHandWeapon:
      case eInventorySlot.TwoHandWeapon:
      case eInventorySlot.DistanceWeapon:
        return "Weapons";
      case eInventorySlot.HeadArmor:
      case eInventorySlot.TorsoArmor:
      case eInventorySlot.ArmsArmor:
      case eInventorySlot.HandsArmor:
      case eInventorySlot.LegsArmor:
      case eInventorySlot.FeetArmor:
        // When no class selected, fall back to showing all armor for this slot type
        return builderClassId ? undefined : "Armor";
      default:
        return undefined;
    }
  };

  // Returns true only if the given item is allowed in the given slot.
  // Uses the same item_type / object_type rules as the Item DB filter.
  const isItemValidForSlot = (
    item: InventoryItem,
    slot: eInventorySlot,
  ): boolean => {
    const expectedItemType = getItemTypeToFind(slot);
    const expectedObjectType = getObjectTypeToFind(slot);

    if (slot === eInventorySlot.LeftHandWeapon) {
      const isWeapon =
        item.object_type >= eObjectType.GenericWeapon &&
        item.object_type <= eObjectType.MaulerStaff;
      if (
        item.object_type !== eObjectType.Shield &&
        (!isWeapon || !canUseItemInLeftHand(item.hand))
      )
        return false;
    } else if (
      expectedItemType !== null &&
      item.item_type !== expectedItemType
    ) {
      return false;
    }

    // If we have a specific object_type requirement (e.g. Magical for jewelry),
    // the item must match it
    if (expectedObjectType !== null && item.object_type !== expectedObjectType)
      return false;

    // For armor slots with no class selected (objectType check was skipped),
    // still ensure the item is actually an armor piece
    const isArmorSlot = [
      eInventorySlot.HeadArmor,
      eInventorySlot.TorsoArmor,
      eInventorySlot.ArmsArmor,
      eInventorySlot.HandsArmor,
      eInventorySlot.LegsArmor,
      eInventorySlot.FeetArmor,
    ].includes(slot);
    if (isArmorSlot && expectedObjectType === null) {
      if (
        item.object_type < eObjectType.GenericArmor ||
        item.object_type > eObjectType.Scale
      )
        return false;
    }

    return true;
  };

  const getScGems = (bonusType: number) => {
    const realm = getRealmForClass(builderClassId);
    return scgems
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
  };

  // For Skills category, filter the effects list to only those
  // that have SC gems available in the selected class's realm.
  // Focus is NOT filtered by realm — all focus schools are always selectable.
  const getEffectsForCurrentRealm = (
    type: string,
  ): { value: number; label: string }[] => {
    const effects = getEffectsByType(type);
    if (type === "Stats" && builderClassId !== 0) {
      const manaStat = getClassManaStat(builderClassId);
      return effects.filter(
        (e) => !COMPETING_MANA_STATS.has(e.value) || e.value === manaStat,
      );
    }
    if (type !== "Skills") return effects;
    const realm = getRealmForClass(builderClassId);
    if (realm === 0) return effects;
    const realmTypes = SCGEM_TYPES_BY_REALM[realm] ?? new Set<number>();
    return effects.filter((e) => realmTypes.has(e.value));
  };

  const getDefaultSlotModel = (slot: eInventorySlot) => {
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

  // ── Auto Spellcraft clear slots ─────────────────────────────────────────
  const handleAutoSpellcraftClearSlots = (slots: eInventorySlot[]) => {
    setItemsWithHistory((prev) => {
      const next = { ...prev };
      for (const slot of slots) next[slot] = null;
      return next;
    });
  };

  // ── Auto Spellcraft apply ────────────────────────────────────────────────
  const handleAutoSpellcraftApply = (scResults: PieceResult[]) => {
    const builderClassInfo = ALL_CLASSES.find((c) => c.id === builderClassId);
    setItemsWithHistory((prev) => {
      const next = { ...prev };
      for (const piece of scResults) {
        if (piece.gems.length === 0) continue;
        const slot = piece.slot;
        const existing = prev[slot] as InventoryItem | null | undefined;
        const item = new InventoryItem();
        item.id_nb = `crafted_${slot}`;
        item.objectId = `crafted_${slot}`;
        item.name = (existing as any)?.name ?? "";
        item.slot = slot;
        item.model = getDefaultSlotModel(slot);
        item.level = 51;
        item.quality = piece.quality;
        item.price = 0;
        item.secondsSinceList = 0;
        item.count = 1;
        item.isTradable = false;
        item.object_type =
          (existing as any)?.object_type ?? builderClassInfo?.armorType ?? 0;
        item.item_type = 0;
        item.hand = 0;
        item.dps_af = 0;
        item.spd_abs = 0;
        item.conditionPercent = 100;
        item.craftedBy = "Template Builder";
        item.procType = (existing as any)?.procType;
        item.procValue = (existing as any)?.procValue;
        item.chargeType = (existing as any)?.chargeType;
        item.chargeValue = (existing as any)?.chargeValue;
        piece.gems.forEach((gem, i) => {
          (item as any)[`bonus${i + 1}Type`] = gem.bonusType;
          (item as any)[`bonus${i + 1}`] = gem.value;
        });
        item.utility = piece.gems.reduce(
          (sum, g) => sum + calculateBonusTypeUtility(g.bonusType, g.value),
          0,
        );
        next[slot] = item;
      }
      return next;
    });
  };

  // Helper to get paired slot
  const getPairedSlot = (slot: eInventorySlot): eInventorySlot | null => {
    switch (slot) {
      case eInventorySlot.LeftRing:
        return eInventorySlot.RightRing;
      case eInventorySlot.RightRing:
        return eInventorySlot.LeftRing;
      case eInventorySlot.LeftBracer:
        return eInventorySlot.RightBracer;
      case eInventorySlot.RightBracer:
        return eInventorySlot.LeftBracer;
      default:
        return null;
    }
  };

  // Copy item to paired slot
  const handleCopyToPairedSlot = (slot: eInventorySlot) => {
    const pairedSlot = getPairedSlot(slot);
    if (pairedSlot && items[slot]) {
      const copiedItem = { ...items[slot]!, slot: pairedSlot };
      setItemsWithHistory((prev) => ({
        ...prev,
        [pairedSlot]: copiedItem,
      }));
      toast.success(`Copied to ${inventorySlotToName(pairedSlot)}`);
    }
  };

  // Reusable equipment slot renderer
  const renderEquipmentSlot = (
    slot: eInventorySlot,
    placement: "left" | "right" = "right",
  ) => {
    const item = items[slot];
    const pairedSlot = getPairedSlot(slot);
    const hasPairedSlot = pairedSlot !== null;

    // Determine opacity based on active weapon set
    let active = true;
    if (
      activeWeaponSet === "dual" &&
      (slot === eInventorySlot.TwoHandWeapon ||
        slot === eInventorySlot.DistanceWeapon)
    )
      active = false;
    if (
      activeWeaponSet === "twohand" &&
      (slot === eInventorySlot.RightHandWeapon ||
        slot === eInventorySlot.LeftHandWeapon ||
        slot === eInventorySlot.DistanceWeapon)
    )
      active = false;
    if (
      activeWeaponSet === "ranged" &&
      (slot === eInventorySlot.RightHandWeapon ||
        slot === eInventorySlot.LeftHandWeapon ||
        slot === eInventorySlot.TwoHandWeapon)
    )
      active = false;

    const isDisabled = disabledSlots.has(slot);
    const opacityClass = !active
      ? "opacity-40 grayscale"
      : isDisabled
        ? "opacity-40 grayscale"
        : "opacity-100";

    const slotContent = (
      <div
        onContextMenu={(e) => {
          e.preventDefault();
          e.stopPropagation();
          setSlotContextMenu({ slot, x: e.clientX, y: e.clientY });
        }}
        className={`flex items-center gap-2 p-1 bg-neutral-800 border ${isDisabled ? "border-red-900/50" : "border-neutral-700"} hover:bg-neutral-700 transition-colors ${opacityClass}`}
      >
        <div className="relative w-[24px] h-[24px] flex items-center justify-center bg-neutral-900 border border-neutral-600 text-neutral-500 text-sm overflow-hidden">
          {item && item.craftedBy !== "Chatlog Import" ? (
            <div
              style={{
                background: getItemImageUrl2(item?.model, 0.75, iconVersion),
              }}
              className="cursor-pointer w-[24px] h-[24px]"
            />
          ) : (
            <div
              style={{
                background: getItemImageUrl2(
                  getDefaultSlotModel(slot),
                  0.75,
                  iconVersion,
                ),
                filter: "grayscale(100%)",
                opacity: item?.craftedBy === "Chatlog Import" ? 0.45 : 0.3,
              }}
              className="cursor-pointer w-[24px] h-[24px]"
            />
          )}
          {item?.craftedBy === "Chatlog Import" && (
            <div
              className="absolute inset-0 pointer-events-none"
              style={{
                background:
                  "linear-gradient(to bottom, rgba(168,85,247,0.45), rgba(168,85,247,0.20))",
              }}
            />
          )}
        </div>
        <div
          className={`flex-1 text-left text-sm truncate ${item ? "text-white" : "text-neutral-400"}`}
        >
          {item ? item.name : `Empty ${inventorySlotToName(slot)}`}
        </div>
        {/* Copy to paired slot button */}
        {hasPairedSlot && item && (
          <button
            className="p-1 hover:text-cyan-400 text-neutral-400"
            title={`Copy to other ${slot === eInventorySlot.LeftRing || slot === eInventorySlot.RightRing ? "Ring" : "Bracer"}`}
            onClick={() => handleCopyToPairedSlot(slot)}
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="w-4 h-4"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M15.75 17.25v3.375c0 .621-.504 1.125-1.125 1.125h-9.75a1.125 1.125 0 0 1-1.125-1.125V7.875c0-.621.504-1.125 1.125-1.125H6.75a9.06 9.06 0 0 1 1.5.124m7.5 10.376h3.375c.621 0 1.125-.504 1.125-1.125V11.25c0-4.46-3.243-8.161-7.5-8.876a9.06 9.06 0 0 0-1.5-.124H9.375c-.621 0-1.125.504-1.125 1.125v3.5m7.5 10.375H9.375a1.125 1.125 0 0 1-1.125-1.125v-9.25m12 6.625v-1.875a3.375 3.375 0 0 0-3.375-3.375h-1.5a1.125 1.125 0 0 1-1.125-1.125v-1.5a3.375 3.375 0 0 0-3.375-3.375H9.75"
              />
            </svg>
          </button>
        )}
        <button
          className="p-1 hover:text-white text-neutral-400"
          title="Search Item"
          onClick={() => handleOpenSearch(slot)}
        >
          <svg
            xmlns="http://www.w3.org/2000/svg"
            fill="none"
            viewBox="0 0 24 24"
            strokeWidth={1.5}
            stroke="currentColor"
            className="w-4 h-4"
          >
            <path
              strokeLinecap="round"
              strokeLinejoin="round"
              d="m21 21-5.197-5.197m0 0A7.5 7.5 0 1 0 5.196 5.196a7.5 7.5 0 0 0 10.607 10.607Z"
            />
          </svg>
        </button>
        <button
          className="p-1 hover:text-amber-400 text-neutral-400"
          title="Craft Item"
          onClick={() => handleOpenCraft(slot)}
        >
          <svg
            xmlns="http://www.w3.org/2000/svg"
            fill="none"
            viewBox="0 0 24 24"
            strokeWidth={1.5}
            stroke="currentColor"
            className="w-4 h-4"
          >
            <path
              strokeLinecap="round"
              strokeLinejoin="round"
              d="M11.42 15.17 17.25 21A2.652 2.652 0 0 0 21 17.25l-5.877-5.877M11.42 15.17l2.496-3.03c.317-.384.74-.626 1.208-.766M11.42 15.17l-4.655 5.653a2.548 2.548 0 1 1-3.586-3.586l6.837-5.63m5.108-.233c.55-.164 1.163-.188 1.743-.14a4.5 4.5 0 0 0 4.486-6.336l-3.276 3.277a3.004 3.004 0 0 1-2.25-2.25l3.276-3.276a4.5 4.5 0 0 0-6.336 4.486c.091 1.076-.071 2.264-.904 2.95l-.102.085m-1.745 1.437L5.909 7.5H4.5L2.25 3.75l1.5-1.5L7.5 4.5v1.409l4.26 4.26m-1.745 1.437 1.745-1.437m6.615 8.206L15.75 15.75M4.867 19.125h.008v.008h-.008v-.008Z"
            />
          </svg>
        </button>
      </div>
    );

    return item ? (
      <Tooltip
        key={slot}
        overlayClassName="pop-in"
        destroyTooltipOnHide={true}
        placement={placement}
        trigger={["hover"]}
        overlay={
          <ItemTooltip item={item} playerLevel={playerInfo?.level || 50} />
        }
      >
        {slotContent}
      </Tooltip>
    ) : (
      <div key={slot}>{slotContent}</div>
    );
  };

  // Per-slot SVG placeholder shown when the slot is empty.
  const getDollSlotIcon = (s: eInventorySlot): React.ReactNode => {
    const C = "w-5 h-5 text-neutral-500";
    const I = (d: string) => (
      <svg
        className={C}
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.4"
        strokeLinecap="round"
        strokeLinejoin="round"
      >
        <path d={d} />
      </svg>
    );
    switch (s) {
      case eInventorySlot.HeadArmor:
        return I("M12 3a7 7 0 0 0-7 7v3l2 1v3h10v-3l2-1v-3a7 7 0 0 0-7-7z");
      case eInventorySlot.TorsoArmor:
        return I("M9 3H6L3 7v3h3v11h12V10h3V7l-3-4h-3M9 3h6");
      case eInventorySlot.ArmsArmor:
        return I("M8 4h4l2 5v7l-2 5H8l-2-5V9z");
      case eInventorySlot.HandsArmor:
        return I(
          "M9 12V8a1 1 0 0 1 2 0m0 0V7a1 1 0 0 1 2 0v1m0 0V7a1 1 0 0 1 2 0v5c0 3-1.3 5-4 5-2.7 0-4-2-4-5v-2a1 1 0 0 1 2 0v2",
        );
      case eInventorySlot.LegsArmor:
        return I("M8 3h8v9l-2 9h-2l-1-6-1 6H8L6 12V3z");
      case eInventorySlot.FeetArmor:
        return I("M5 13h7l1 4H5v-4zm7 0V8l2-5h1v10m0 4h4l1 2H12v-2z");
      case eInventorySlot.Neck:
        return (
          <svg
            className={C}
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="1.4"
            strokeLinecap="round"
            strokeLinejoin="round"
          >
            <path d="M12 4a8 8 0 0 0-7 4.5M12 4a8 8 0 0 1 7 4.5" />
            <line x1="12" y1="8.5" x2="12" y2="13" />
            <circle cx="12" cy="17" r="3" />
          </svg>
        );
      case eInventorySlot.Cloak:
        return I("M9 3h6l3 4-4 14H10L6 7z");
      case eInventorySlot.Jewellery:
        return (
          <svg
            className={C}
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="1.4"
            strokeLinecap="round"
            strokeLinejoin="round"
          >
            <path d="M12 3l3 4-3 13-3-13z" />
            <path d="M9 7h6" />
          </svg>
        );
      case eInventorySlot.RightRing:
      case eInventorySlot.LeftRing:
        return (
          <svg
            className={C}
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="1.4"
          >
            <circle cx="12" cy="12" r="3.5" />
            <circle cx="12" cy="12" r="7.5" />
          </svg>
        );
      case eInventorySlot.RightBracer:
      case eInventorySlot.LeftBracer:
        return (
          <svg
            className={C}
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="1.4"
            strokeLinecap="round"
          >
            <rect x="5" y="8" width="14" height="8" rx="4" />
            <line x1="9" y1="8" x2="9" y2="16" />
            <line x1="15" y1="8" x2="15" y2="16" />
          </svg>
        );
      case eInventorySlot.Waist:
        return (
          <svg
            className={C}
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="1.4"
            strokeLinecap="round"
          >
            <rect x="2" y="10" width="20" height="4" rx="1" />
            <rect x="10" y="9" width="4" height="6" rx="0.5" />
          </svg>
        );
      case eInventorySlot.RightHandWeapon:
        return I("M14.5 4.5 19 9l-9 9-3 1 1-3 9-9zM4 20l2-2M12 7l3 3");
      case eInventorySlot.TwoHandWeapon:
        return I("M17 3L5 15M17 3h-4M17 3v4M10 18l-2 3M8 16l-3 3");
      case eInventorySlot.LeftHandWeapon:
        return I("M12 3l7 4v5c0 4.5-3 7-7 9-4-2-7-4.5-7-9V7z");
      case eInventorySlot.DistanceWeapon:
        return I("M5 19L19 5M5 5v6M5 5h6M15 14l4 4");
      default:
        return (
          <svg
            className={C}
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="1.4"
            strokeLinecap="round"
          >
            <rect x="4" y="4" width="16" height="16" rx="2" />
          </svg>
        );
    }
  };

  // Compact doll slot used in the paper-doll grid.
  // Width/height defaults to 52×60 px; pass btnStyle overrides for the weapon row.
  const renderDollSlot = (
    slot: eInventorySlot,
    tooltipPlacement: "left" | "right" = "right",
    inactive = false,
    btnStyle?: React.CSSProperties,
  ) => {
    const item = items[slot];
    const isFromChatlog = item?.craftedBy === "Chatlog Import";
    const isCrafted = item?.id_nb?.startsWith("crafted_") && !isFromChatlog;
    const active = !inactive;

    // Compute imbue fill for crafted slots
    let imbuePct = 0;
    let imbueAtMax = false;
    let imbueOverMax = false;
    if (isCrafted && item) {
      const slotCosts: number[] = [];
      for (let i = 1; i <= 10; i++) {
        const bType = (item as any)[`bonus${i}Type`] as number | undefined;
        const bVal = (item as any)[`bonus${i}`] as number | undefined;
        if (bType && bVal) slotCosts.push(gemCost(bType, bVal));
      }
      const total = totalImbueCost(slotCosts);
      const slotMax = maxImbue(item.level ?? 51, item.quality ?? 100);
      imbuePct = Math.min(
        (total / (slotMax + CRAFT_OVERCHARGE_MAX)) * 100,
        100,
      );
      imbueAtMax = total >= slotMax && total <= slotMax + CRAFT_OVERCHARGE_MAX;
      imbueOverMax = total > slotMax + CRAFT_OVERCHARGE_MAX;
    }

    const isDisabled = disabledSlots.has(slot);

    const btn = (
      <button
        onClick={() => {
          if (active && !isDisabled) handleSelectDollSlot(slot);
        }}
        onContextMenu={(e) => {
          e.preventDefault();
          e.stopPropagation();
          setSlotContextMenu({ slot, x: e.clientX, y: e.clientY });
        }}
        onMouseEnter={(e) => {
          if (active && !isDisabled) {
            setHoveredDollSlot(slot);
            if (item) {
              setHoveredDollTooltip({
                slot,
                rect: (e.currentTarget as HTMLElement).getBoundingClientRect(),
                placement: tooltipPlacement,
              });
            }
          }
        }}
        onMouseLeave={() => {
          setHoveredDollSlot(null);
          setHoveredDollTooltip(null);
        }}
        className={`group flex flex-col items-center justify-start pt-1 bg-neutral-950/80 border transition-all overflow-hidden ${
          !active
            ? "border-neutral-800/30 opacity-25 grayscale cursor-default"
            : isDisabled
              ? "border-red-900/50 cursor-pointer"
              : selectedDollSlot === slot
                ? "border-[rgb(112,88,55)] bg-neutral-800/70 cursor-pointer"
                : "border-neutral-700/50 hover:border-[rgb(112,88,55)] hover:bg-neutral-800/60 cursor-pointer"
        }`}
        style={{
          width: "52px",
          height: "60px",
          ...btnStyle,
          position: "relative",
        }}
      >
        {isDisabled && (
          <div className="absolute inset-0 pointer-events-none z-20">
            <svg
              className="w-full h-full text-red-500/60"
              viewBox="0 0 44 52"
              stroke="currentColor"
              strokeWidth="3"
              fill="none"
              preserveAspectRatio="none"
            >
              <line x1="4" y1="4" x2="40" y2="48" strokeLinecap="round" />
              <line x1="40" y1="4" x2="4" y2="48" strokeLinecap="round" />
            </svg>
          </div>
        )}
        <div
          className={`relative w-9 h-9 flex items-center justify-center flex-shrink-0 overflow-hidden${isDisabled ? " opacity-40 grayscale" : ""}`}
        >
          {/* Imbue fill overlay — icon area only */}
          {isCrafted && imbuePct > 0 && (
            <div
              className="absolute top-0 left-0 right-0 pointer-events-none"
              style={{
                height: `${imbuePct}%`,
                background: imbueOverMax
                  ? "linear-gradient(to bottom, rgba(239,68,68,0.45), rgba(239,68,68,0.15))"
                  : imbueAtMax
                    ? "linear-gradient(to bottom, rgba(251,146,60,0.35), rgba(251,146,60,0.10))"
                    : "linear-gradient(to bottom, rgba(74,222,128,0.35), rgba(74,222,128,0.10))",
              }}
            />
          )}
          {/* Purple overlay for chatlog-imported items */}
          {isFromChatlog && (
            <div
              className="absolute inset-0 pointer-events-none"
              style={{
                background:
                  "linear-gradient(to bottom, rgba(168,85,247,0.40), rgba(168,85,247,0.15))",
              }}
            />
          )}
          {item && !isCrafted && !isFromChatlog ? (
            <div
              style={{
                background: getItemImageUrl2(item.model, 1.125, iconVersion),
                backgroundRepeat: "no-repeat",
              }}
              className="w-9 h-9"
            />
          ) : (
            <div
              style={{
                background: getItemImageUrl2(
                  getDefaultSlotModel(slot),
                  1.125,
                  iconVersion,
                ),
                backgroundRepeat: "no-repeat",
              }}
              className={`w-9 h-9 grayscale ${
                isFromChatlog
                  ? "opacity-40"
                  : isCrafted
                    ? "opacity-25"
                    : "opacity-25 group-hover:opacity-40 transition-opacity"
              }`}
            />
          )}
          {hoveredStatProperty !== null &&
            (() => {
              const contrib = (
                effectiveBonusBreakdown[hoveredStatProperty] ?? []
              )
                .filter((b) => b.slot === slot)
                .reduce((s, b) => s + b.value, 0);
              if (!contrib) return null;
              return (
                <div className="absolute inset-0 flex items-center justify-center pointer-events-none z-10">
                  <span className="text-[13px] ysabeauBold text-purple-400 bg-neutral-900 px-1 py-0.5 leading-none">
                    +{contrib}
                  </span>
                </div>
              );
            })()}
        </div>
        <div
          className={`text-[13px] leading-none truncate w-full px-0.5 text-center transition-colors${isDisabled ? " opacity-40 grayscale" : " text-neutral-300 group-hover:text-white"}`}
        >
          {inventorySlotToName(slot)}
        </div>
      </button>
    );
    return btn;
  };

  const startNewTemplate = (classId: number, name: string) => {
    urlLoadCancelledRef.current = true; // cancel any in-flight URL-based template load
    setBuilderClassId(classId);
    setItems({});
    setLoadedTemplateId(null);
    setIsTemplateOwner(true);
    setTemplateName(name);
    setTemplateDescription("");
    setTemplateIsPublic(false);
    setAutoSave(false);
    setLastAutoSave(null);

    // Don't persist yet — a template isn't saved until it has at least
    // MIN_ITEMS_TO_SAVE items. The first save (once enough items are added)
    // creates the row on the server and assigns its id.
    lastSavedItemsRef.current = JSON.stringify({
      items: {},
      classId,
      level: 50,
    });
    // Clear any stale templateId from the URL so a reload doesn't revive an
    // old build under this new, not-yet-saved one.
    const url = new URL(window.location.href);
    url.searchParams.delete("templateId");
    window.history.replaceState({}, "", url.toString());

    setView("builder");
  };

  const startBrowseByClass = (classId: number) => {
    setBrowseClassId(classId);
    setView("browse_by_class");
  };

  const ASSIGNED_ORDER_CANCEL_DELAY_MS = 7 * 24 * 60 * 60 * 1000;

  const getAssignedOrderCancelState = (order: any) => {
    const assignedAt = order.assignedAt ?? order.assigned_at ?? null;
    const assignedAtMs = assignedAt ? parseUtcDate(assignedAt).getTime() : NaN;

    if (Number.isNaN(assignedAtMs)) {
      return {
        canCancel: false,
        statusLabel: "Assigned date unavailable",
      };
    }

    const elapsedMs = Math.max(0, Date.now() - assignedAtMs);
    const remainingMs = Math.max(0, ASSIGNED_ORDER_CANCEL_DELAY_MS - elapsedMs);
    const totalHours = Math.max(0, Math.floor(remainingMs / (1000 * 60 * 60)));
    const remainingDays = Math.floor(totalHours / 24);
    const remainingHours = totalHours % 24;

    return {
      canCancel: remainingMs === 0,
      statusLabel:
        remainingMs === 0
          ? "You can cancel this order now."
          : remainingDays > 0
            ? `Cancelable in ${remainingDays}d ${remainingHours}h`
            : `Cancelable in ${Math.max(1, remainingHours)}h`,
    };
  };

  // ── My Orders state (placed craft orders) ────────────────────────────────────────
  const [myPlacedOrders, setMyPlacedOrders] = useState<any[]>([]);
  const [myPlacedOrdersLoading, setMyPlacedOrdersLoading] = useState(false);
  const [cancellingOrderId, setCancellingOrderId] = useState<string | null>(
    null,
  );
  const [hoveredLockedCancelOrderId, setHoveredLockedCancelOrderId] = useState<
    string | null
  >(null);
  const [acceptingRequestId, setAcceptingRequestId] = useState<string | null>(
    null,
  );
  const [decliningRequestId, setDecliningRequestId] = useState<string | null>(
    null,
  );

  const handleAcceptPriceRequest = async (orderId: string) => {
    setAcceptingRequestId(orderId);
    try {
      const res = await httpPost("craft/order/acceptPrice", { orderId });
      if (res?.success) {
        await fetchMyPlacedOrders();
      } else alert(res?.error ?? "Failed to accept price");
    } catch (e) {
      console.error("[TemplateBuilder] acceptPrice error", e);
    } finally {
      setAcceptingRequestId(null);
    }
  };

  const handleDeclinePriceRequest = async (orderId: string) => {
    setDecliningRequestId(orderId);
    try {
      const res = await httpPost("craft/order/declinePrice", { orderId });
      if (res?.success) {
        await fetchMyPlacedOrders();
      } else alert(res?.error ?? "Failed to decline price");
    } catch (e) {
      console.error("[TemplateBuilder] declinePrice error", e);
    } finally {
      setDecliningRequestId(null);
    }
  };

  const fetchMyPlacedOrders = async () => {
    setMyPlacedOrdersLoading(true);
    try {
      const res = await httpPost("craft/order/myOrders", {});
      setMyPlacedOrders(res?.myOpenOrders ?? []);
    } catch (e) {
      console.error("[TemplateBuilder] fetchMyPlacedOrders error", e);
    } finally {
      setMyPlacedOrdersLoading(false);
    }
  };

  const handleCancelPlacedOrder = async (orderId: string) => {
    setCancellingOrderId(orderId);
    try {
      const res = await httpPost("craft/order/cancel", { orderId });
      if (res?.success) {
        await fetchMyPlacedOrders();
      } else alert(res?.error ?? "Failed to cancel order");
    } catch (e) {
      console.error("[TemplateBuilder] cancel order error", e);
    } finally {
      setCancellingOrderId(null);
    }
  };

  useEffect(() => {
    fetchMyPlacedOrders();
  }, []);
  // ── End My Orders ──────────────────────────────────────────────────────────────────

  // --- Views ---

  if (view === "landing") {
    return (
      <div className="w-full h-full flex flex-col items-center justify-center gap-6 p-6 relative">
        <h1 className="ysabeauBold text-2xl text-white outlineText">
          Template Builder
        </h1>

        {/* Top row: main actions */}
        <div className="flex gap-6">
          {/* Create Template */}
          <button
            onClick={() => {
              setIsBrowseMode(false);
              setView("select_class");
            }}
            className="relative flex flex-col items-center justify-center w-36 h-36 bg-neutral-800/60 hover:bg-neutral-700/70 transition-all group"
          >
            <img
              src="/client/frameminimal2.webp"
              className="absolute inset-0 w-full h-full pointer-events-none"
            />
            <div className="w-10 h-10 mb-2 text-neutral-400 group-hover:text-yellow-500 transition-colors z-10">
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1}
                stroke="currentColor"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M12 4.5v15m7.5-7.5h-15"
                />
              </svg>
            </div>
            <span className="text-base text-white z-10">Create Template</span>
            <span className="text-sm text-neutral-400 mt-1 z-10">
              Start from scratch
            </span>
          </button>

          {/* My Templates */}
          <button
            onClick={() => setView("load_template")}
            className="relative flex flex-col items-center justify-center w-36 h-36 bg-neutral-800/60 hover:bg-neutral-700/70 transition-all group"
          >
            <img
              src="/client/frameminimal2.webp"
              className="absolute inset-0 w-full h-full pointer-events-none"
            />
            <div className="w-10 h-10 mb-2 text-neutral-400 group-hover:text-yellow-500 transition-colors z-10">
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1}
                stroke="currentColor"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M3 16.5v2.25A2.25 2.25 0 0 0 5.25 21h13.5A2.25 2.25 0 0 0 21 18.75V16.5m-13.5-9L12 3m0 0 4.5 4.5M12 3v13.5"
                />
              </svg>
            </div>
            <span className="text-base text-white z-10">My Templates</span>
            <span className="text-sm text-neutral-400 mt-1 z-10">
              Edit your builds
            </span>
          </button>

          {/* Browse by Class */}
          <button
            onClick={() => {
              setIsBrowseMode(true);
              setView("select_class");
            }}
            className="relative flex flex-col items-center justify-center w-36 h-36 bg-neutral-800/60 hover:bg-neutral-700/70 transition-all group browse-templates-btn"
          >
            <img
              src="/client/frameminimal2.webp"
              className="absolute inset-0 w-full h-full pointer-events-none"
            />
            <div className="w-10 h-10 mb-2 text-neutral-400 group-hover:text-cyan-400 transition-colors z-10">
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1}
                stroke="currentColor"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M12 21a9.004 9.004 0 0 0 8.716-6.747M12 21a9.004 9.004 0 0 1-8.716-6.747M12 21c2.485 0 4.5-4.03 4.5-9S14.485 3 12 3m0 18c-2.485 0-4.5-4.03-4.5-9S9.515 3 12 3m0 0a8.997 8.997 0 0 1 7.843 4.582M12 3a8.997 8.997 0 0 0-7.843 4.582m15.686 0A11.953 11.953 0 0 1 12 10.5c-2.998 0-5.74-1.1-7.843-2.918m15.686 0A8.959 8.959 0 0 1 21 12c0 .778-.099 1.533-.284 2.253m0 0A17.919 17.919 0 0 1 12 16.5c-3.162 0-6.133-.815-8.716-2.247m0 0A9.015 9.015 0 0 1 3 12c0-1.605.42-3.113 1.157-4.418"
                />
              </svg>
            </div>
            <span className="text-base text-white z-10">Browse by Class</span>
            <span className="text-sm text-neutral-400 mt-1 z-10">
              See community builds
            </span>
          </button>
        </div>

        {/* Horizontal divider */}
        <div className="w-full border-t border-neutral-600/60" />

        {/* Bottom section: Favourites + My Orders */}
        <div className="flex gap-6 w-full items-start justify-center">
          {/* Favourites */}
          <button
            onClick={() => setView("favourites")}
            className="relative flex flex-col items-center justify-center w-36 h-36 bg-neutral-800/60 hover:bg-neutral-700/70 transition-all group shrink-0"
          >
            <img
              src="/client/frameminimal2.webp"
              className="absolute inset-0 w-full h-full pointer-events-none"
            />
            <div className="w-10 h-10 mb-2 text-neutral-400 group-hover:text-pink-400 transition-colors z-10">
              <svg
                xmlns="http://www.w3.org/2000/svg"
                viewBox="0 0 24 24"
                fill="currentColor"
                className="w-9 h-9"
              >
                <path
                  fillRule="evenodd"
                  d="M10.788 3.21c.448-1.077 1.976-1.077 2.424 0l2.082 5.007 5.404.433c1.164.093 1.636 1.545.749 2.305l-4.117 3.527 1.257 5.273c.271 1.136-.964 2.033-1.96 1.425L12 18.354 7.373 21.18c-.996.608-2.231-.29-1.96-1.425l1.257-5.273-4.117-3.527c-.887-.76-.415-2.212.749-2.305l5.404-.433 2.082-5.006z"
                  clipRule="evenodd"
                />
              </svg>
            </div>
            <span className="text-base text-white z-10">Favourites</span>
            <span className="text-sm text-neutral-400 mt-1 z-10">
              Your saved builds
            </span>
          </button>

          {/* My Orders */}
          <button
            onClick={() => setView("my_orders")}
            className="relative flex flex-col items-center justify-center w-36 h-36 bg-neutral-800/60 hover:bg-neutral-700/70 transition-all group shrink-0"
          >
            <img
              src="/client/frameminimal2.webp"
              className="absolute inset-0 w-full h-full pointer-events-none"
            />
            <div className="w-10 h-10 mb-2 text-neutral-400 group-hover:text-amber-400 transition-colors z-10">
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1.5}
                stroke="currentColor"
                className="w-9 h-9"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M9 12h3.75M9 15h3.75M9 18h3.75m3 .75H18a2.25 2.25 0 0 0 2.25-2.25V6.108c0-1.135-.845-2.098-1.976-2.192a48.424 48.424 0 0 0-1.123-.08m-5.801 0c-.065.21-.1.433-.1.664 0 .414.336.75.75.75h4.5a.75.75 0 0 0 .75-.75 2.25 2.25 0 0 0-.1-.664m-5.8 0A2.251 2.251 0 0 1 13.5 2.25H15c1.012 0 1.867.668 2.15 1.586m-5.8 0c-.376.023-.75.05-1.124.08C9.095 4.01 8.25 4.973 8.25 6.108V8.25m0 0H4.875c-.621 0-1.125.504-1.125 1.125v11.25c0 .621.504 1.125 1.125 1.125h9.75c.621 0 1.125-.504 1.125-1.125V9.375c0-.621-.504-1.125-1.125-1.125H8.25ZM6.75 12h.008v.008H6.75V12Zm0 3h.008v.008H6.75V15Zm0 3h.008v.008H6.75V18Z"
                />
              </svg>
            </div>
            <span className="text-base text-white z-10">My Orders</span>
            <span className="text-sm text-neutral-400 mt-1 z-10">
              Your craft requests
            </span>
            {myPlacedOrders.some(
              (o: any) => (o.pendingPrice ?? o.pending_price ?? null) != null,
            ) && (
              <span className="absolute top-3 right-3 w-2.5 h-2.5 rounded-full bg-amber-400 z-20" />
            )}
          </button>
        </div>
      </div>
    );
  }

  if (view === "select_class") {
    const handleClassSelect = (classId: number, templateName?: string) => {
      if (isBrowseMode) {
        startBrowseByClass(classId);
      } else {
        startNewTemplate(classId, templateName || "New Template");
      }
    };

    return (
      <SelectClassView
        isBrowseMode={isBrowseMode}
        onClassSelect={handleClassSelect}
        onBack={() => setView("landing")}
      />
    );
  }

  if (view === "load_template") {
    return (
      <>
        <div className="w-full h-full flex flex-col p-8 relative overflow-y-auto">
          <button
            onClick={() => setView("landing")}
            className="absolute top-4 left-4 flex items-center gap-2 text-neutral-400 hover:text-white transition-colors"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="w-5 h-5"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M10.5 19.5 3 12m0 0 7.5-7.5M3 12h18"
              />
            </svg>
            Back
          </button>
          <h1 className="ysabeauBold text-lg text-white outlineText mb-2 text-center mt-4">
            My Templates
          </h1>
          <p className="text-neutral-400 text-center text-sm mb-6">
            Your saved builds
          </p>

          <div className="max-w-2xl mx-auto w-full flex flex-col gap-1.5">
            {templates.length === 0 ? (
              <div className="text-neutral-500 text-center py-12 bg-neutral-900/50 border border-neutral-800">
                No saved templates found.
              </div>
            ) : (
              templates.map((t) => (
                <div
                  key={t.id}
                  className="group border border-neutral-700/50 bg-neutral-900/60 hover:bg-neutral-800/60 hover:border-neutral-600/80 transition-all overflow-hidden cursor-pointer"
                  onClick={() => loadTemplate(t)}
                >
                  <div className="flex items-center p-3 gap-3">
                    {/* Realm icon */}
                    <div className="flex-shrink-0 w-11 h-11 flex items-center justify-center">
                      <img
                        src={`/client/realm/${
                          [
                            1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 19, 33,
                          ].includes(t.classId)
                            ? "albion"
                            : [
                                  21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31,
                                  32, 34, 59,
                                ].includes(t.classId)
                              ? "midgard"
                              : "hibernia"
                        }.webp`}
                        alt=""
                        className="w-12 h-12 object-contain"
                      />
                    </div>
                    {/* Info */}
                    <div className="flex-1 min-w-0">
                      <div className="ysabeauBold text-white text-sm leading-tight truncate text-left">
                        {t.name}
                      </div>
                      <div className="flex items-center gap-1.5 mt-0.5">
                        <span className="text-sm text-neutral-500">
                          {getCharacterClassName(t.classId) ||
                            `Class ${t.classId}`}
                        </span>
                        <span className="text-neutral-700">·</span>
                        <span className="text-sm text-neutral-400">
                          {(() => {
                            if (!t.lastTimeRowUpdated) return "Not yet saved";
                            try {
                              const d = parseUtcDate(t.lastTimeRowUpdated);
                              const diffMs = Date.now() - d.getTime();
                              const diffDays = Math.floor(diffMs / 86400000);
                              if (diffDays === 0)
                                return `Saved today at ${d.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })}`;
                              if (diffDays === 1)
                                return `Saved yesterday at ${d.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })}`;
                              if (diffDays < 7) return `Saved ${diffDays}d ago`;
                              if (diffDays < 30)
                                return `Saved ${Math.floor(diffDays / 7)}w ago`;
                              return `Saved ${d.toLocaleDateString([], { month: "short", day: "numeric", year: "numeric" })}`;
                            } catch {
                              return `Saved ${t.lastTimeRowUpdated}`;
                            }
                          })()}
                        </span>
                      </div>
                      {t.description && (
                        <div className="text-sm text-neutral-400/80 mt-1 truncate text-left">
                          {t.description}
                        </div>
                      )}
                    </div>
                    {/* Actions */}
                    <div className="flex items-center gap-2 flex-shrink-0">
                      {t.isOwner && (
                        <div
                          onClick={(e) => e.stopPropagation()}
                          title={
                            !t.isPublic &&
                            countTemplateItems(t.items) < MIN_ITEMS_TO_PUBLISH
                              ? `Needs at least ${MIN_ITEMS_TO_PUBLISH} items to share publicly`
                              : t.isPublic
                                ? "Visible to everyone — click to make private"
                                : "Only you can see this — click to make public"
                          }
                        >
                          <DAoCCheckbox
                            checked={t.isPublic}
                            disabled={
                              !t.isPublic &&
                              countTemplateItems(t.items) < MIN_ITEMS_TO_PUBLISH
                            }
                            onToggled={(on) => void setTemplatePublic(t, on)}
                          >
                            <span className="text-[13px] text-neutral-400">
                              Public
                            </span>
                          </DAoCCheckbox>
                        </div>
                      )}
                      <button
                        onClick={(e) => handleToggleFavourite(t, e)}
                        className={`p-1.5 hover:bg-neutral-700 transition-colors ${
                          t.isFavourite
                            ? "text-yellow-400"
                            : "text-neutral-600 hover:text-yellow-400"
                        }`}
                        title={
                          t.isFavourite
                            ? "Remove from favourites"
                            : "Add to favourites"
                        }
                      >
                        {t.isFavourite ? (
                          <svg
                            xmlns="http://www.w3.org/2000/svg"
                            viewBox="0 0 24 24"
                            fill="currentColor"
                            className="w-5 h-5"
                          >
                            <path
                              fillRule="evenodd"
                              d="M10.788 3.21c.448-1.077 1.976-1.077 2.424 0l2.082 5.007 5.404.433c1.164.093 1.636 1.545.749 2.305l-4.117 3.527 1.257 5.273c.271 1.136-.964 2.033-1.96 1.425L12 18.354 7.373 21.18c-.996.608-2.231-.29-1.96-1.425l1.257-5.273-4.117-3.527c-.887-.76-.415-2.212.749-2.305l5.404-.433 2.082-5.006z"
                              clipRule="evenodd"
                            />
                          </svg>
                        ) : (
                          <svg
                            xmlns="http://www.w3.org/2000/svg"
                            fill="none"
                            viewBox="0 0 24 24"
                            strokeWidth={1.5}
                            stroke="currentColor"
                            className="w-5 h-5"
                          >
                            <path
                              strokeLinecap="round"
                              strokeLinejoin="round"
                              d="M11.48 3.499a.562.562 0 0 1 1.04 0l2.125 5.111a.563.563 0 0 0 .475.345l5.518.442c.563.045.797.77.285 1.105l-3.929 2.56a.565.565 0 0 0-.182.557l1.205 5.508c.137.63-.565 1.09-1.037.79l-4.576-2.905a.562.562 0 0 0-.586 0l-4.576 2.905c-.472.3-.174-.16-.037-.79l1.205-5.508a.565.565 0 0 0-.182-.557l-3.929-2.56c-.512-.335-.278-1.06.285-1.105l5.518-.442a.563.563 0 0 0 .475-.345L11.48 3.5Z"
                            />
                          </svg>
                        )}
                      </button>
                      {t.isOwner && (
                        <button
                          onClick={(e) => {
                            e.stopPropagation();
                            setDeleteConfirmTemplate(t);
                          }}
                          className="p-1.5 text-neutral-600 hover:text-red-400 hover:bg-neutral-700 transition-colors"
                          title="Delete template"
                        >
                          <svg
                            xmlns="http://www.w3.org/2000/svg"
                            fill="none"
                            viewBox="0 0 24 24"
                            strokeWidth={1.5}
                            stroke="currentColor"
                            className="w-5 h-5"
                          >
                            <path
                              strokeLinecap="round"
                              strokeLinejoin="round"
                              d="m14.74 9-.346 9m-4.788 0L9.26 9m9.968-3.21c.342.052.682.107 1.022.166m-1.022-.165L18.16 19.673a2.25 2.25 0 0 1-2.244 2.077H8.084a2.25 2.25 0 0 1-2.244-2.077L4.772 5.79m14.456 0a48.108 48.108 0 0 0-3.478-.397m-12 .562c.34-.059.68-.114 1.022-.165m0 0a48.11 48.11 0 0 1 3.478-.397m7.5 0v-.916c0-1.18-.91-2.164-2.09-2.201a51.964 51.964 0 0 0-3.32 0c-1.18.037-2.09 1.022-2.09 2.201v.916m7.5 0a48.667 48.667 0 0 0-7.5 0"
                            />
                          </svg>
                        </button>
                      )}
                    </div>
                  </div>
                </div>
              ))
            )}
          </div>
        </div>

        {/* Delete confirm dialog */}
        {deleteConfirmTemplate !== null && (
          <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
            <div className="bg-neutral-900 border border-neutral-700 p-6 w-[420px] shadow-2xl">
              <h3 className="text-base ysabeauBold text-white mb-2">
                Delete Template
              </h3>
              <p className="text-sm text-neutral-400 mb-6">
                Are you sure you want to delete{" "}
                <span className="text-white ysabeauBold">
                  "{deleteConfirmTemplate.name}"
                </span>
                ? This cannot be undone.
              </p>
              <div className="flex justify-end gap-3">
                <DAoCButton
                  onClick={() => setDeleteConfirmTemplate(null)}
                  className="px-6 py-3 text-sm"
                >
                  Cancel
                </DAoCButton>
                <DAoCButton
                  onClick={() => handleDeleteTemplate(deleteConfirmTemplate)}
                  className="px-6 py-3 text-sm"
                >
                  Delete
                </DAoCButton>
              </div>
            </div>
          </div>
        )}
      </>
    );
  }

  if (view === "browse_by_class") {
    const handleCloneTemplate = async (template: Template) => {
      const cloneName = template.name + " (Clone)";
      setItems(template.items);
      setBuilderClassId(template.classId);
      setLoadedTemplateId(null);
      setIsTemplateOwner(true);
      setTemplateName(cloneName);
      setTemplateDescription(template.description ?? "");
      setTemplateIsPublic(false);
      setView("builder");
      try {
        const result = await saveTemplate(
          cloneName,
          template.items,
          template.classId,
          undefined,
          template.level,
          template.description ?? undefined,
        );
        if (result.success && result.templateId) {
          setLoadedTemplateId(result.templateId);
        }
      } catch (e) {
        console.error(e);
      }
    };

    return (
      <BrowseByClassView
        browseClassId={browseClassId}
        templates={templates}
        onBack={() => {
          setView("select_class");
          setIsBrowseMode(true);
        }}
        onLoadTemplate={loadTemplate}
        onCloneTemplate={handleCloneTemplate}
        onToggleFavourite={handleToggleFavourite}
      />
    );
  }

  if (view === "my_orders") {
    return (
      <div className="w-full h-full flex flex-col relative overflow-hidden">
        {/* Header */}
        <div className="relative flex items-center justify-between px-6 py-4 shrink-0">
          <button
            onClick={() => setView("landing")}
            className="relative z-10 flex items-center gap-2 text-neutral-400 hover:text-white transition-colors"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="w-5 h-5"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M10.5 19.5 3 12m0 0 7.5-7.5M3 12h18"
              />
            </svg>
            Back
          </button>
          <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
            <div className="ysabeauBold text-lg text-white outlineText">
              My Orders
            </div>
          </div>
          <BTIconTextButton
            className="relative z-10"
            icon={
              <FaSyncAlt
                className={myPlacedOrdersLoading ? "animate-spin" : ""}
              />
            }
            onClick={fetchMyPlacedOrders}
          >
            Refresh
          </BTIconTextButton>
        </div>

        {/* Body */}
        <div className="flex-1 overflow-y-auto min-h-0 px-6 py-4">
          {myPlacedOrdersLoading && myPlacedOrders.length === 0 && (
            <div className="flex items-center justify-center h-32 text-neutral-400 text-sm">
              Loading…
            </div>
          )}
          {!myPlacedOrdersLoading && myPlacedOrders.length === 0 && (
            <div className="flex items-center justify-center h-32 text-neutral-400 text-sm">
              You have no open orders.
            </div>
          )}
          <div className="flex flex-col gap-3 max-w-xl mx-auto">
            {myPlacedOrders.map((order: any) => {
              const orderId = String(order.id);
              const pendingPrice =
                order.pendingPrice ?? order.pending_price ?? null;
              const crafterName =
                order.pendingPriceCrafterName ??
                order.pending_price_crafter_name ??
                null;
              const assignedCrafterName =
                order.assignedToName ??
                order.assigned_to_name ??
                order.assignedTo ??
                order.assigned_to ??
                order.crafterName ??
                order.crafter_name ??
                crafterName ??
                null;
              const tplName = order.templateName ?? order.template_name ?? null;
              const stats = order.itemStats ?? order.item_stats ?? null;
              const slotName = stats?.slotName ?? null;
              const armor = stats?.armor ?? null;
              const gems: any[] = stats?.gems ?? [];
              const hasPending = pendingPrice != null && pendingPrice > 0;
              const assignedCancelState = getAssignedOrderCancelState(order);
              const canShowAssignedCancel =
                order.status === "assigned" && !hasPending;

              const tooltipOverlay = (
                <div
                  className="pointer-events-none text-[13px] text-neutral-100"
                  style={{
                    background: "rgba(10,10,10,0.97)",
                    border: "1px solid rgba(76,72,68,0.72)",
                    boxShadow: "0 8px 18px rgba(0,0,0,0.75)",
                    minWidth: 180,
                    maxWidth: 260,
                  }}
                >
                  {/* Header: item / template name */}
                  <div className="px-2 py-[5px] border-b border-[#4a4540]/50 text-[13px] ysabeauBold leading-tight text-white">
                    {tplName ?? order.itemName}
                  </div>
                  <div
                    className="px-2 pt-1 pb-1 flex flex-col"
                    style={{ gap: "1px" }}
                  >
                    {slotName && (
                      <div className="text-neutral-400 leading-tight">
                        {slotName}
                      </div>
                    )}
                    {armor && (
                      <>
                        <div className="text-neutral-400 leading-tight">
                          {armor.itemName}
                        </div>
                        {armor.level && (
                          <div className="text-neutral-400 leading-tight">
                            Level{" "}
                            <span className="text-btgold">{armor.level}</span>
                            {armor.af ? (
                              <>
                                {" "}
                                · AF{" "}
                                <span className="text-btgold">{armor.af}</span>
                              </>
                            ) : null}
                          </div>
                        )}
                        {armor.minQuality && (
                          <div className="text-neutral-400 leading-tight">
                            Min quality:{" "}
                            <span className="text-btgold">
                              {armor.minQuality}%
                            </span>
                          </div>
                        )}
                      </>
                    )}
                  </div>
                  {gems.length > 0 && (
                    <div
                      className="px-2 pb-2 border-t border-neutral-800/70 pt-1"
                      style={{ gap: "1px" }}
                    >
                      {gems.map((g: any, i: number) => {
                        const bType: number = g.bonusType ?? g.bonus_type ?? 0;
                        const bVal: number = g.bonusValue ?? g.bonus_value ?? 0;
                        const isResist =
                          bType >= eProperty.Resist_First &&
                          bType <= eProperty.Resist_Last;
                        const statName = bType
                          ? getPropertyName(bType)
                          : (g.itemName ?? g.item_name ?? `Gem ${i + 1}`);
                        return (
                          <div
                            key={i}
                            className="flex items-center justify-between gap-3 leading-tight py-[1px]"
                          >
                            <span className="text-neutral-300">{statName}</span>
                            <span className="ysabeauBold text-white whitespace-nowrap">
                              {bVal}
                              {isResist ? "%" : " pts"}
                            </span>
                          </div>
                        );
                      })}
                    </div>
                  )}
                </div>
              );

              return (
                <div
                  key={order.id}
                  className="bg-neutral-900 border border-[#5c3a18]/60 shadow-[0_4px_12px_rgba(0,0,0,0.5)]"
                >
                  {/* Single row: template name left | item name centered | button right */}
                  <div className="relative px-4 py-2 flex items-center justify-center">
                    {tplName && (
                      <div className="absolute left-4">
                        <span className="text-sm ysabeauBold text-neutral-400 truncate">
                          {tplName}
                        </span>
                      </div>
                    )}
                    <Tooltip
                      overlayClassName="pop-in pointer-events-none"
                      destroyTooltipOnHide
                      placement="right"
                      trigger={["hover"]}
                      overlay={tooltipOverlay}
                    >
                      <div className="text-center cursor-default">
                        <div className="text-sm text-neutral-300">
                          {order.itemName}
                        </div>
                        {slotName && (
                          <div className="text-sm text-neutral-500 mt-0.5">
                            {slotName}
                          </div>
                        )}
                        {order.status === "assigned" && !hasPending && (
                          <div className="text-sm text-amber-400 mt-1">
                            Assigned to {assignedCrafterName ?? "crafter"}
                          </div>
                        )}
                      </div>
                    </Tooltip>
                    {order.status === "open" && !hasPending && (
                      <div className="absolute right-4">
                        <DAoCButton
                          type="ingame"
                          size="sm"
                          disabled={cancellingOrderId === orderId}
                          onClick={() => handleCancelPlacedOrder(orderId)}
                        >
                          {cancellingOrderId === order.id ? "…" : "Cancel"}
                        </DAoCButton>
                      </div>
                    )}
                    {canShowAssignedCancel && (
                      <div className="absolute right-4 top-2">
                        {assignedCancelState.canCancel ? (
                          <DAoCButton
                            type="ingame"
                            size="sm"
                            disabled={cancellingOrderId === orderId}
                            onClick={() => handleCancelPlacedOrder(orderId)}
                          >
                            {cancellingOrderId === orderId ? "..." : "Cancel"}
                          </DAoCButton>
                        ) : (
                          <div
                            onMouseEnter={() =>
                              setHoveredLockedCancelOrderId(orderId)
                            }
                            onMouseLeave={() =>
                              setHoveredLockedCancelOrderId((current) =>
                                current === orderId ? null : current,
                              )
                            }
                          >
                            <div className="daocbutton-normal-sm flex cursor-default items-center justify-center text-neutral-500 opacity-50">
                              Cancel
                            </div>
                          </div>
                        )}
                        {!assignedCancelState.canCancel &&
                          hoveredLockedCancelOrderId === orderId && (
                            <div className="absolute left-1/2 top-full z-10 mt-1 -translate-x-1/2 whitespace-nowrap text-center text-[13px] leading-tight text-neutral-400">
                              {assignedCancelState.statusLabel}
                            </div>
                          )}
                      </div>
                    )}
                  </div>

                  {/* Price request card */}
                  {hasPending && (
                    <div className="mx-4 mb-3 border border-[#5c3a18] bg-black/60">
                      {/* Crafter name + gold on same row */}
                      <div className="flex items-center justify-between px-4 py-2.5 border-b border-[#5c3a18]">
                        <div>
                          <span className="text-sm ysabeauBold text-btgold">
                            {crafterName ?? "A crafter"}
                          </span>
                          <span className="text-sm text-neutral-400 ml-1">
                            sent a price request
                          </span>
                        </div>
                        <DAoCGold price={pendingPrice} />
                      </div>
                      {/* Accept / Decline */}
                      <div className="flex items-center justify-end gap-2 px-4 py-2.5">
                        <DAoCButton
                          type="ingame"
                          size="sm"
                          disabled={
                            acceptingRequestId === order.id ||
                            decliningRequestId === order.id
                          }
                          onClick={() => handleDeclinePriceRequest(order.id)}
                        >
                          {decliningRequestId === order.id ? "…" : "Decline"}
                        </DAoCButton>
                        <DAoCButton
                          type="ingame"
                          size="sm"
                          disabled={
                            acceptingRequestId === order.id ||
                            decliningRequestId === order.id
                          }
                          onClick={() => handleAcceptPriceRequest(order.id)}
                        >
                          {acceptingRequestId === order.id ? "…" : "Accept"}
                        </DAoCButton>
                      </div>
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        </div>
      </div>
    );
  }

  if (view === "favourites") {
    return (
      <div className="w-full h-full flex flex-col p-8 relative overflow-y-auto">
        <button
          onClick={() => setView("landing")}
          className="absolute top-4 left-4 flex items-center gap-2 text-neutral-400 hover:text-white transition-colors"
        >
          <svg
            xmlns="http://www.w3.org/2000/svg"
            fill="none"
            viewBox="0 0 24 24"
            strokeWidth={1.5}
            stroke="currentColor"
            className="w-5 h-5"
          >
            <path
              strokeLinecap="round"
              strokeLinejoin="round"
              d="M10.5 19.5 3 12m0 0 7.5-7.5M3 12h18"
            />
          </svg>
          Back
        </button>
        <h1 className="ysabeauBold text-lg text-white outlineText mb-2 text-center mt-4">
          Favourite Templates
        </h1>
        <p className="text-neutral-400 text-center text-sm mb-6">
          Your favourited builds
        </p>

        <div className="max-w-2xl mx-auto w-full flex flex-col gap-1.5">
          {templates.length === 0 ? (
            <div className="text-neutral-400 text-center py-12 bg-neutral-900/50 border border-neutral-800">
              No favourite templates found.
            </div>
          ) : (
            templates.map((t) => {
              const realm = [
                1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 19, 33,
              ].includes(t.classId)
                ? "albion"
                : [
                      21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 34, 59,
                    ].includes(t.classId)
                  ? "midgard"
                  : "hibernia";
              const relativeSaveTime = (() => {
                if (!t.lastTimeRowUpdated) return null;
                try {
                  const d = parseUtcDate(t.lastTimeRowUpdated);
                  const diffDays = Math.floor(
                    (Date.now() - d.getTime()) / 86400000,
                  );
                  if (diffDays === 0)
                    return `Saved today at ${d.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })}`;
                  if (diffDays === 1)
                    return `Saved yesterday at ${d.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })}`;
                  if (diffDays < 7) return `Saved ${diffDays}d ago`;
                  if (diffDays < 30)
                    return `Saved ${Math.floor(diffDays / 7)}w ago`;
                  return `Saved ${d.toLocaleDateString([], { month: "short", day: "numeric", year: "numeric" })}`;
                } catch {
                  return null;
                }
              })();
              return (
                <div
                  key={t.id}
                  className="group border border-neutral-700/50 bg-neutral-900/60 hover:bg-neutral-800/60 hover:border-neutral-600/80 transition-all overflow-hidden cursor-pointer"
                  onClick={() => loadTemplate(t)}
                >
                  <div className="flex items-center p-3 gap-3">
                    {/* Realm icon */}
                    <div className="flex-shrink-0 w-11 h-11 flex items-center justify-center">
                      <img
                        src={`/client/realm/${realm}.webp`}
                        alt=""
                        className="w-10 h-10 object-contain"
                      />
                    </div>

                    {/* Info */}
                    <div className="flex-1 min-w-0">
                      <div className="ysabeauBold text-white text-sm leading-tight truncate text-left">
                        {t.name}
                      </div>
                      <div className="flex items-center gap-1.5 mt-0.5">
                        <span className="text-sm text-neutral-500">
                          {getCharacterClassName(t.classId)}
                        </span>
                        <span className="text-neutral-700">·</span>
                        <span
                          className={`text-sm ${t.isOwner ? "text-cyan-400" : "text-neutral-400"}`}
                        >
                          {getTemplateCreatorDisplayName(t)}
                          {t.isOwner ? " (You)" : ""}
                        </span>
                        {relativeSaveTime && (
                          <>
                            <span className="text-neutral-700">·</span>
                            <span className="text-sm text-neutral-400">
                              {relativeSaveTime}
                            </span>
                          </>
                        )}
                      </div>
                    </div>

                    {/* Actions */}
                    <div className="flex items-center gap-2 flex-shrink-0">
                      {!t.isOwner && (
                        <div onClick={(e) => e.stopPropagation()}>
                          <DAoCButton
                            onClick={async () => {
                              const cloneName = t.name + " (Clone)";
                              setItems(t.items);
                              setBuilderClassId(t.classId);
                              setLoadedTemplateId(null);
                              setIsTemplateOwner(true);
                              setTemplateName(cloneName);
                              setTemplateDescription(t.description ?? "");
                              setTemplateIsPublic(false);
                              setView("builder");
                              try {
                                const result = await saveTemplate(
                                  cloneName,
                                  t.items,
                                  t.classId,
                                  undefined,
                                  t.level,
                                  t.description ?? undefined,
                                );
                                if (result.success && result.templateId) {
                                  setLoadedTemplateId(result.templateId);
                                }
                              } catch (e) {
                                console.error(e);
                              }
                            }}
                            className="px-4 py-3 text-sm"
                          >
                            Clone
                          </DAoCButton>
                        </div>
                      )}
                      <button
                        onClick={(e) => handleToggleFavourite(t, e)}
                        className={`p-1.5 hover:bg-neutral-700 transition-colors ${
                          t.isFavourite
                            ? "text-yellow-400"
                            : "text-neutral-600 hover:text-yellow-400"
                        }`}
                        title={
                          t.isFavourite
                            ? "Remove from favourites"
                            : "Add to favourites"
                        }
                      >
                        {t.isFavourite ? (
                          <svg
                            xmlns="http://www.w3.org/2000/svg"
                            viewBox="0 0 24 24"
                            fill="currentColor"
                            className="w-5 h-5"
                          >
                            <path
                              fillRule="evenodd"
                              d="M10.788 3.21c.448-1.077 1.976-1.077 2.424 0l2.082 5.007 5.404.433c1.164.093 1.636 1.545.749 2.305l-4.117 3.527 1.257 5.273c.271 1.136-.964 2.033-1.96 1.425L12 18.354 7.373 21.18c-.996.608-2.231-.29-1.96-1.425l1.257-5.273-4.117-3.527c-.887-.76-.415-2.212.749-2.305l5.404-.433 2.082-5.006z"
                              clipRule="evenodd"
                            />
                          </svg>
                        ) : (
                          <svg
                            xmlns="http://www.w3.org/2000/svg"
                            fill="none"
                            viewBox="0 0 24 24"
                            strokeWidth={1.5}
                            stroke="currentColor"
                            className="w-5 h-5"
                          >
                            <path
                              strokeLinecap="round"
                              strokeLinejoin="round"
                              d="M11.48 3.499a.562.562 0 0 1 1.04 0l2.125 5.111a.563.563 0 0 0 .475.345l5.518.442c.563.045.797.77.285 1.105l-3.929 2.56a.565.565 0 0 0-.182.557l1.205 5.508c.137.63-.565 1.09-1.037.79l-4.576-2.905a.562.562 0 0 0-.586 0l-4.576 2.905c-.472.3-.174-.16-.037-.79l1.205-5.508a.565.565 0 0 0-.182-.557l-3.929-2.56c-.512-.335-.278-1.06.285-1.105l5.518-.442a.563.563 0 0 0 .475-.345L11.48 3.5Z"
                            />
                          </svg>
                        )}
                      </button>
                    </div>
                  </div>
                </div>
              );
            })
          )}
        </div>
      </div>
    );
  }

  // view === 'builder'
  return (
    <>
      <div className="w-full h-full text-white font-sans text-sm relative pt-1 px-2 flex flex-col">
        <button
          onClick={() => setView("landing")}
          className="absolute -top-3 left-2 flex items-center gap-2 text-neutral-400 hover:text-white transition-colors text-sm"
        >
          <svg
            xmlns="http://www.w3.org/2000/svg"
            fill="none"
            viewBox="0 0 24 24"
            strokeWidth={1.5}
            stroke="currentColor"
            className="w-4 h-4"
          >
            <path
              strokeLinecap="round"
              strokeLinejoin="round"
              d="M10.5 19.5 3 12m0 0 7.5-7.5M3 12h18"
            />
          </svg>
          Back
        </button>

        {/* Save Template Modal */}
        {showSaveModal && (
          <div className="fixed items-center inset-0 z-50 bg-neutral-900 bg-opacity-80 flex justify-center p-4">
            <div className="bg-neutral-800 border border-neutral-600 p-6 w-[400px] shadow-xl">
              <h3 className="text-lg ysabeauBold text-white mb-4">
                Save Template
              </h3>
              <div className="mb-4">
                <label className="block text-neutral-400 text-sm mb-2">
                  Template Name
                </label>
                <BTInput
                  value={templateName}
                  onChange={(e) => setTemplateName(e.target.value)}
                  placeholder="My Awesome Build"
                  className="w-full"
                />
              </div>
              <div className="flex justify-end gap-3">
                <DAoCButton onClick={() => setShowSaveModal(false)}>
                  Cancel
                </DAoCButton>
                <DAoCButton onClick={handleSaveTemplate}>Save</DAoCButton>
              </div>
            </div>
          </div>
        )}

        {/* Inline Item Database (browser mode) */}
        {showInlineItemDB && inlineItemDBFilter && (
          <div className="fixed inset-0 z-50 bg-black/70 flex items-center justify-center p-4">
            <div className="relative bg-neutral-900 border border-neutral-700 shadow-2xl w-[900px] max-h-[700px] flex flex-col overflow-hidden">
              <div className="flex items-center justify-between px-4 py-2 border-b border-neutral-700 flex-shrink-0">
                <span className="text-sm ysabeauBold text-neutral-200">
                  Item Database
                </span>
                <button
                  onClick={() => {
                    setShowInlineItemDB(false);
                    setSelectedSlot(null);
                    selectedSlotRef.current = null;
                  }}
                  className="text-neutral-400 hover:text-white transition-colors"
                >
                  <svg
                    xmlns="http://www.w3.org/2000/svg"
                    fill="none"
                    viewBox="0 0 24 24"
                    strokeWidth={1.5}
                    stroke="currentColor"
                    className="w-5 h-5"
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      d="M6 18 18 6M6 6l12 12"
                    />
                  </svg>
                </button>
              </div>
              <div className="flex-1 overflow-auto">
                <ItemDatabase
                  onItemSelect={handleInlineItemSelect}
                  itemTypeToFind={inlineItemDBFilter.itemTypeToFind}
                  objectTypeToFind={inlineItemDBFilter.objectTypeToFind}
                  defaultMenuName={inlineItemDBFilter.defaultMenuName}
                  templateRealm={inlineItemDBFilter.templateRealm}
                  characterClass={inlineItemDBFilter.characterClass}
                />
              </div>
            </div>
          </div>
        )}

        {/* Description Editor Modal */}
        {showDescriptionEditor && (
          <div className="fixed items-center inset-0 z-50 bg-neutral-900 bg-opacity-80 flex justify-center p-4">
            <div className="bg-neutral-800 border border-neutral-600 p-6 w-[500px] shadow-xl">
              <div className="flex items-center gap-2 mb-4">
                <svg
                  xmlns="http://www.w3.org/2000/svg"
                  fill="none"
                  viewBox="0 0 24 24"
                  strokeWidth={1.5}
                  stroke="currentColor"
                  className="w-5 h-5 text-neutral-400"
                >
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    d="M19.5 14.25v-2.625a3.375 3.375 0 0 0-3.375-3.375h-1.5A1.125 1.125 0 0 1 13.5 7.125v-1.5a3.375 3.375 0 0 0-3.375-3.375H8.25m0 12.75h7.5m-7.5 3H12M10.5 2.25H5.625c-.621 0-1.125.504-1.125 1.125v17.25c0 .621.504 1.125 1.125 1.125h12.75c.621 0 1.125-.504 1.125-1.125V11.25a9 9 0 0 0-9-9Z"
                  />
                </svg>
                <h3 className="text-lg ysabeauBold text-white">
                  Template Description
                </h3>
              </div>
              {isTemplateOwner ? (
                <>
                  <textarea
                    value={templateDescription}
                    onChange={(e) => setTemplateDescription(e.target.value)}
                    maxLength={350}
                    placeholder="Describe this template... (playstyle, RA recommendations, etc.)"
                    className="w-full h-32 bg-neutral-900 border border-neutral-700 p-3 text-sm text-neutral-200 resize-none focus:outline-none focus:border-neutral-500"
                  />
                  <div className="mt-1 text-right text-sm text-neutral-500">
                    {templateDescription.length}/350
                  </div>
                </>
              ) : (
                <div className="w-full h-32 overflow-y-auto bg-neutral-900 border border-neutral-700 p-3 text-sm text-neutral-200 whitespace-pre-wrap">
                  {templateDescription || (
                    <span className="text-neutral-500">
                      No description provided.
                    </span>
                  )}
                </div>
              )}
              <div className="flex justify-end gap-3 mt-4">
                <BTTextButton
                  onClick={async () => {
                    setShowDescriptionEditor(false);
                    // Persist the edited description for owners so it survives
                    // a reload; non-owners can only view.
                    if (isTemplateOwner) await handleSaveTemplate();
                  }}
                >
                  Done
                </BTTextButton>
              </div>
            </div>
          </div>
        )}

        {/* SC Gems Modal */}
        {showScGemsModal && (
          <div className="fixed items-center inset-0 z-50 bg-neutral-900 bg-opacity-80 flex justify-center p-4">
            <div className="bg-neutral-800 border border-purple-600/30 p-6 w-[400px] max-h-[500px] shadow-xl">
              <div className="flex items-center justify-between mb-4">
                <div className="flex items-center gap-2">
                  <svg
                    xmlns="http://www.w3.org/2000/svg"
                    fill="none"
                    viewBox="0 0 24 24"
                    strokeWidth={1.5}
                    stroke="currentColor"
                    className="w-5 h-5 text-purple-400"
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      d="M9.813 15.904 9 18.75l-.813-2.846a4.5 4.5 0 0 0-3.09-3.09L2.25 12l2.846-.813a4.5 4.5 0 0 0 3.09-3.09L9 5.25l.813 2.846a4.5 4.5 0 0 0 3.09 3.09L15.75 12l-2.846.813a4.5 4.5 0 0 0-3.09 3.09ZM18.259 8.715 18 9.75l-.259-1.035a3.375 3.375 0 0 0-2.455-2.456L14.25 6l1.036-.259a3.375 3.375 0 0 0 2.455-2.456L18 2.25l.259 1.035a3.375 3.375 0 0 0 2.456 2.456L21.75 6l-1.035.259a3.375 3.375 0 0 0-2.456 2.456Z"
                    />
                  </svg>
                  <h3 className="text-lg ysabeauBold text-white">
                    SC Gems Required
                  </h3>
                </div>
                <button
                  onClick={() => setShowScGemsModal(false)}
                  className="text-neutral-400 hover:text-white"
                >
                  <svg
                    xmlns="http://www.w3.org/2000/svg"
                    fill="none"
                    viewBox="0 0 24 24"
                    strokeWidth={1.5}
                    stroke="currentColor"
                    className="w-5 h-5"
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      d="M6 18 18 6M6 6l12 12"
                    />
                  </svg>
                </button>
              </div>
              <div className="text-sm text-neutral-400 mb-3">
                Total gems needed:{" "}
                <span className="text-purple-400 ysabeauBold">
                  {usedScGems.reduce((sum, g) => sum + g.count, 0)}
                </span>
              </div>
              <div className="max-h-[350px] overflow-y-auto">
                {usedScGems.length === 0 ? (
                  <div className="text-neutral-500 text-center py-8">
                    No crafted items with SC gems
                  </div>
                ) : (
                  <div className="space-y-1">
                    {usedScGems.map((gem, idx) => (
                      <div
                        key={idx}
                        className="flex items-center justify-between py-2 px-3 bg-neutral-900/50"
                      >
                        <span className="text-purple-300 text-sm">
                          {gem.name}
                        </span>
                        <span className="text-neutral-400 text-sm font-mono">
                          x{gem.count}
                        </span>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            </div>
          </div>
        )}

        {/* Craft Item Modal */}
        {showCraftModal && (
          <div
            className="fixed inset-0 z-50 flex items-center justify-center p-4"
            style={{
              background:
                "radial-gradient(ellipse at center, rgba(30,30,35,0.95) 0%, rgba(10,10,12,0.98) 100%)",
            }}
          >
            <div
              className="relative w-[620px] max-h-[85vh] overflow-hidden border border-amber-900/30"
              style={{
                background: "linear-gradient(180deg, #1a1a1f 0%, #141417 100%)",
              }}
            >
              {/* Decorative top accent */}
              <div className="absolute top-0 left-0 right-0 h-1 bg-gradient-to-r from-transparent via-amber-500/60 to-transparent" />

              {/* Header with icon */}
              <div className="relative px-6 pt-5 pb-4 border-b border-neutral-800/50">
                <div className="flex items-center gap-3">
                  <div className="w-10 h-10 bg-amber-500/10 border border-amber-500/20 flex items-center justify-center">
                    <svg
                      xmlns="http://www.w3.org/2000/svg"
                      fill="none"
                      viewBox="0 0 24 24"
                      strokeWidth={1.5}
                      stroke="currentColor"
                      className="w-5 h-5 text-amber-500"
                    >
                      <path
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        d="M11.42 15.17 17.25 21A2.652 2.652 0 0 0 21 17.25l-5.877-5.877M11.42 15.17l2.496-3.03c.317-.384.74-.626 1.208-.766M11.42 15.17l-4.655 5.653a2.548 2.548 0 1 1-3.586-3.586l6.837-5.63m5.108-.233c.55-.164 1.163-.188 1.743-.14a4.5 4.5 0 0 0 4.486-6.336l-3.276 3.277a3.004 3.004 0 0 1-2.25-2.25l3.276-3.276a4.5 4.5 0 0 0-6.336 4.486c.091 1.076-.071 2.264-.904 2.95l-.102.085m-1.745 1.437L5.909 7.5H4.5L2.25 3.75l1.5-1.5L7.5 4.5v1.409l4.26 4.26m-1.745 1.437 1.745-1.437m6.615 8.206L15.75 15.75M4.867 19.125h.008v.008h-.008v-.008Z"
                      />
                    </svg>
                  </div>
                  <div>
                    <h2 className="text-lg ysabeauBold text-neutral-100">
                      Custom Item
                    </h2>
                    <p className="text-sm text-neutral-500">
                      Slot:{" "}
                      {craftSlot ? inventorySlotToName(craftSlot) : "Unknown"}
                    </p>
                  </div>
                </div>
                <button
                  onClick={() => setShowCraftModal(false)}
                  className="absolute top-4 right-4 p-1.5 text-neutral-500 hover:text-neutral-300 hover:bg-neutral-800/50 transition-all"
                >
                  <svg
                    xmlns="http://www.w3.org/2000/svg"
                    fill="none"
                    viewBox="0 0 24 24"
                    strokeWidth={2}
                    stroke="currentColor"
                    className="w-5 h-5"
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      d="M6 18 18 6M6 6l12 12"
                    />
                  </svg>
                </button>
              </div>

              {/* Content */}
              <div className="px-6 py-5 overflow-y-auto max-h-[calc(85vh-180px)]">
                {/* Item Name & Imbue Row */}
                <div className="flex gap-4 mb-5">
                  <div className="flex-1">
                    <label className="block text-sm ysabeauBold text-neutral-400 mb-1.5 uppercase">
                      Item Name
                    </label>
                    <input
                      type="text"
                      value={craftItemName}
                      onChange={(e) => setCraftItemName(e.target.value)}
                      placeholder="Enter item name..."
                      className="w-full px-3 py-2.5 bg-neutral-900/50 border border-neutral-700/50 text-neutral-200 placeholder-neutral-600 focus:outline-none focus:border-amber-500/50 focus:ring-1 focus:ring-amber-500/20 transition-all"
                    />
                  </div>
                  <div className="w-24">
                    <label className="block text-sm ysabeauBold text-neutral-400 mb-1.5 uppercase">
                      Utility
                    </label>
                    <div className="px-3 py-2.5 border text-center font-mono text-sm bg-neutral-900/50 border-neutral-700/50 text-amber-400/90">
                      {craftTotalUtility.toFixed(1)}
                    </div>
                  </div>
                  <div className="w-32">
                    <label className="block text-sm ysabeauBold text-neutral-400 mb-1.5 uppercase">
                      Imbue
                    </label>
                    <div
                      className={`px-3 py-2.5 border text-center font-mono text-sm ${
                        craftTotalImbue > MAX_IMBUE_POINTS
                          ? "bg-red-950/30 border-red-500/30 text-red-400"
                          : craftTotalImbue > 35
                            ? "bg-orange-950/20 border-orange-500/30 text-orange-400"
                            : craftTotalImbue > 0
                              ? "bg-green-950/20 border-green-500/30 text-green-400"
                              : "bg-neutral-900/50 border-neutral-700/50 text-neutral-500"
                      }`}
                    >
                      {formatImbueValue(craftTotalImbue)} / {MAX_IMBUE_POINTS}
                    </div>
                  </div>
                </div>

                {/* Effects Header */}
                <div className="flex items-center justify-between mb-3">
                  <span className="text-sm ysabeauBold text-neutral-400 uppercase">
                    Bonuses ({craftEffects.length}/4)
                  </span>
                  <button
                    onClick={handleAddEffect}
                    disabled={craftEffects.length >= 4}
                    className="flex items-center gap-1.5 px-2.5 py-1 text-sm ysabeauBold text-amber-500 hover:text-amber-400 bg-amber-500/10 hover:bg-amber-500/20 border border-amber-500/20 disabled:opacity-30 disabled:cursor-not-allowed transition-all"
                  >
                    <svg
                      xmlns="http://www.w3.org/2000/svg"
                      fill="none"
                      viewBox="0 0 24 24"
                      strokeWidth={2}
                      stroke="currentColor"
                      className="w-3.5 h-3.5"
                    >
                      <path
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        d="M12 4.5v15m7.5-7.5h-15"
                      />
                    </svg>
                    Add Bonus
                  </button>
                </div>

                {/* Effect Rows */}
                <div className="space-y-2">
                  {craftEffects.map((effect, idx) => {
                    const isDuplicate =
                      effect.effect > 0 &&
                      craftEffects.filter((e) => e.effect === effect.effect)
                        .length > 1;
                    const effectImbue =
                      craftImbueByEffectId.get(effect.id) ?? 0;
                    return (
                      <div
                        key={effect.id}
                        className={`group flex gap-2 items-center p-2 border transition-all ${
                          isDuplicate
                            ? "bg-red-950/30 border-red-500/50 hover:border-red-500/70"
                            : "bg-neutral-800/30 border-neutral-700/30 hover:border-neutral-600/50"
                        }`}
                      >
                        <span className="w-5 text-sm text-neutral-600 text-center">
                          {idx + 1}
                        </span>

                        {/* Type */}
                        <select
                          value={effect.type}
                          onChange={(e) =>
                            handleEffectChange(
                              effect.id,
                              "type",
                              e.target.value,
                            )
                          }
                          className="w-28 px-2 py-1.5 text-sm bg-neutral-900/60 border border-neutral-700/50 text-neutral-300 focus:outline-none focus:border-amber-500/50 cursor-pointer"
                        >
                          <option value="" className="bg-neutral-900">
                            Category
                          </option>
                          {EFFECT_TYPES.map((t) => (
                            <option
                              key={t.value}
                              value={t.value}
                              className="bg-neutral-900"
                            >
                              {t.label}
                            </option>
                          ))}
                        </select>

                        {/* Effect */}
                        <select
                          value={effect.effect}
                          onChange={(e) =>
                            handleEffectChange(
                              effect.id,
                              "effect",
                              parseInt(e.target.value),
                            )
                          }
                          disabled={!effect.type}
                          className={`flex-1 px-2 py-1.5 text-sm border focus:outline-none disabled:opacity-40 disabled:cursor-not-allowed cursor-pointer ${
                            isDuplicate
                              ? "bg-red-900/40 border-red-500/60 text-red-300 focus:border-red-400"
                              : "bg-neutral-900/60 border-neutral-700/50 text-neutral-300 focus:border-amber-500/50"
                          }`}
                        >
                          <option value={0} className="bg-neutral-900">
                            Select Effect
                          </option>
                          {getEffectsForCurrentRealm(effect.type)
                            .filter(
                              (e) =>
                                e.value !== eProperty.Acuity ||
                                effect.effect === eProperty.Acuity,
                            )
                            .map((e) => (
                              <option
                                key={e.value}
                                value={e.value}
                                className="bg-neutral-900"
                              >
                                {e.label}
                              </option>
                            ))}
                        </select>

                        {/* Duplicate warning */}
                        {isDuplicate && (
                          <span
                            className="flex-shrink-0 text-red-400"
                            title="Duplicate stat"
                          >
                            <svg
                              xmlns="http://www.w3.org/2000/svg"
                              viewBox="0 0 20 20"
                              fill="currentColor"
                              className="w-4 h-4"
                            >
                              <path
                                fillRule="evenodd"
                                d="M8.485 2.495c.673-1.167 2.357-1.167 3.03 0l6.28 10.875c.673 1.167-.17 2.625-1.516 2.625H3.72c-1.347 0-2.189-1.458-1.515-2.625L8.485 2.495zM10 5a.75.75 0 0 1 .75.75v3.5a.75.75 0 0 1-1.5 0v-3.5A.75.75 0 0 1 10 5zm0 9a1 1 0 1 0 0-2 1 1 0 0 0 0 2z"
                                clipRule="evenodd"
                              />
                            </svg>
                          </span>
                        )}

                        {/* Value */}
                        <select
                          value={effect.value}
                          onChange={(e) =>
                            handleEffectChange(
                              effect.id,
                              "value",
                              parseInt(e.target.value),
                            )
                          }
                          disabled={!effect.effect}
                          className="w-16 px-2 py-1.5 text-sm bg-neutral-900/60 border border-neutral-700/50 text-neutral-300 text-center focus:outline-none focus:border-amber-500/50 disabled:opacity-40 disabled:cursor-not-allowed cursor-pointer"
                        >
                          <option value={0} className="bg-neutral-900">
                            —
                          </option>
                          {effect.effect > 0 &&
                            (() => {
                              const gems = getScGems(effect.effect);
                              const baseOpts =
                                gems.length > 0
                                  ? gems
                                      .map((g) => g.bonus)
                                      .sort((a, b) => a - b)
                                  : getValueOptions(effect.effect);
                              const allOpts =
                                effect.value > 0 &&
                                !baseOpts.includes(effect.value)
                                  ? [effect.value, ...baseOpts]
                                  : baseOpts;
                              return allOpts.map((v) => (
                                <option
                                  key={v}
                                  value={v}
                                  className="bg-neutral-900"
                                >
                                  {v}
                                </option>
                              ));
                            })()}
                        </select>

                        {/* Imbue cost badge */}
                        {effect.effect > 0 && effect.value > 0 && (
                          <span className="w-10 text-sm text-amber-500/70 text-center font-mono">
                            +{formatImbueValue(effectImbue)}
                          </span>
                        )}

                        {/* Delete */}
                        <button
                          onClick={() => handleRemoveEffect(effect.id)}
                          disabled={craftEffects.length <= 1}
                          className="p-1 text-neutral-600 hover:text-red-400 opacity-0 group-hover:opacity-100 disabled:opacity-0 transition-all"
                        >
                          <svg
                            xmlns="http://www.w3.org/2000/svg"
                            fill="none"
                            viewBox="0 0 24 24"
                            strokeWidth={1.5}
                            stroke="currentColor"
                            className="w-4 h-4"
                          >
                            <path
                              strokeLinecap="round"
                              strokeLinejoin="round"
                              d="M6 18 18 6M6 6l12 12"
                            />
                          </svg>
                        </button>
                      </div>
                    );
                  })}
                </div>
              </div>

              {/* Footer */}
              <div className="px-6 py-4 border-t border-neutral-800/50 bg-neutral-900/30">
                {!isCraftValid && (
                  <p className="text-sm text-neutral-500 mb-3 text-center">
                    Complete all fields to forge your item
                  </p>
                )}
                <div className="flex gap-3">
                  <button
                    onClick={() => setShowCraftModal(false)}
                    className="flex-1 py-2.5 ysabeauBold text-neutral-400 bg-neutral-800/50 border border-neutral-700/50 hover:bg-neutral-700/50 hover:text-neutral-300 transition-all"
                  >
                    Cancel
                  </button>
                  <button
                    onClick={handleCraftItem}
                    disabled={!isCraftValid}
                    className={`flex-1 py-2.5 ysabeauBold transition-all ${
                      isCraftValid
                        ? "bg-gradient-to-r from-amber-600 to-amber-500 text-white hover:from-amber-500 hover:to-amber-400 shadow-lg shadow-amber-500/20"
                        : "bg-neutral-800 text-neutral-500 cursor-not-allowed"
                    }`}
                  >
                    {isCraftValid ? "Forge Item" : "Incomplete"}
                  </button>
                </div>
              </div>
            </div>
          </div>
        )}

        {/* Spacers mirror the slot-editor and doll column widths of the row
            below, so the name centres over the stats panel and not the window.
            Their widths must stay in sync with those columns. min-h reserves
            the height of the absolutely-positioned toolbar, which is out of
            flow — without it the row below rides up under the toolbar whenever
            the name is empty. */}
        <div className="flex gap-3 mb-2 min-h-[40px]">
          <div className="flex-1 min-w-0 pr-1 text-center">
            {templateName && (
              <div className="text-lg text-neutral-200 leading-tight">
                {templateName}
              </div>
            )}
            {!isTemplateOwner && (
              <div className="text-sm text-amber-400 mt-1">
                <span className="bg-amber-500/20 px-2 py-0.5 text-sm">
                  Viewing - Clone to edit
                </span>
              </div>
            )}
            {templateDescription && (
              <button
                onClick={() => setShowDescriptionEditor(true)}
                className="text-sm text-neutral-400/70 hover:text-neutral-300 mt-1 flex items-center gap-1 mx-auto"
                title={templateDescription}
              >
                <svg
                  xmlns="http://www.w3.org/2000/svg"
                  fill="none"
                  viewBox="0 0 24 24"
                  strokeWidth={1.5}
                  stroke="currentColor"
                  className="w-3 h-3"
                >
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    d="M19.5 14.25v-2.625a3.375 3.375 0 0 0-3.375-3.375h-1.5A1.125 1.125 0 0 1 13.5 7.125v-1.5a3.375 3.375 0 0 0-3.375-3.375H8.25m0 12.75h7.5m-7.5 3H12M10.5 2.25H5.625c-.621 0-1.125.504-1.125 1.125v17.25c0 .621.504 1.125 1.125 1.125h12.75c.621 0 1.125-.504 1.125-1.125V11.25a9 9 0 0 0-9-9Z"
                  />
                </svg>
                View description
              </button>
            )}
          </div>
          {selectedDollSlot !== null && (
            <div className="flex-shrink-0" style={{ width: "322px" }} />
          )}
          <div className="flex-shrink-0" style={{ width: "272px" }} />
          <div className="absolute right-4 top-1 flex items-center gap-1">
            {/* AutoSave toggle */}
            {isTemplateOwner && loadedTemplateId && (
              <div className="flex flex-col items-end mr-2 select-none">
                <label className="flex items-center gap-1.5 cursor-pointer">
                  <span className="text-[13px] text-neutral-400">AutoSave</span>
                  <div
                    onClick={() => setAutoSave((v) => !v)}
                    className={`relative w-7 h-4 rounded-full transition-colors cursor-pointer flex-shrink-0 ${autoSave ? "bg-green-600" : "bg-neutral-700"}`}
                  >
                    <div
                      className={`absolute top-0.5 w-3 h-3 rounded-full bg-white transition-transform ${autoSave ? "translate-x-3.5" : "translate-x-0.5"}`}
                    />
                  </div>
                </label>
                <span className="text-[13px] text-neutral-400 leading-tight mt-0.5 whitespace-nowrap">
                  {isAutoSaving
                    ? "Saving..."
                    : lastAutoSave
                      ? `Last saved: ${lastAutoSave.toLocaleString([], { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" })}`
                      : "Never saved"}
                </span>
              </div>
            )}
            {/* Public toggle */}
            {isTemplateOwner && loadedTemplateId && (
              <div
                className="mr-2 select-none"
                title={
                  !templateIsPublic && equippedItemCount < MIN_ITEMS_TO_PUBLISH
                    ? `Needs at least ${MIN_ITEMS_TO_PUBLISH} items to share publicly`
                    : templateIsPublic
                      ? "Visible to everyone — click to make private"
                      : "Only you can see this — click to make public"
                }
              >
                <DAoCCheckbox
                  checked={templateIsPublic}
                  disabled={
                    !templateIsPublic &&
                    equippedItemCount < MIN_ITEMS_TO_PUBLISH
                  }
                  onToggled={(on) => void toggleCurrentTemplatePublic(on)}
                >
                  <span className="text-[13px] text-neutral-400">Public</span>
                </DAoCCheckbox>
              </div>
            )}
            {/* Save */}
            <button
              className="p-2 text-neutral-400 hover:text-green-400 hover:bg-neutral-800 transition-colors"
              onClick={handleSaveTemplate}
              title="Save template"
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                strokeWidth={1.5}
                strokeLinecap="round"
                strokeLinejoin="round"
                className="w-5 h-5"
              >
                <path d="M19 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11l5 5v11a2 2 0 0 1-2 2z" />
                <polyline points="17 21 17 13 7 13 7 21" />
                <polyline points="7 3 7 8 15 8" />
              </svg>
            </button>
            {/* Undo */}
            <button
              className="p-2 text-neutral-400 hover:text-white hover:bg-neutral-800 transition-colors disabled:opacity-30 disabled:cursor-not-allowed"
              onClick={handleUndo}
              disabled={!canUndo}
              title="Undo"
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1.5}
                stroke="currentColor"
                className="w-5 h-5"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M9 15 3 9m0 0 6-6M3 9h12a6 6 0 0 1 0 12h-3"
                />
              </svg>
            </button>
            {/* Redo */}
            <button
              className="p-2 text-neutral-400 hover:text-white hover:bg-neutral-800 transition-colors disabled:opacity-30 disabled:cursor-not-allowed"
              onClick={handleRedo}
              disabled={!canRedo}
              title="Redo"
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1.5}
                stroke="currentColor"
                className="w-5 h-5"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M15 15l6-6m0 0-6-6m6 6H9a6 6 0 0 0 0 12h3"
                />
              </svg>
            </button>
            {/* Hamburger */}
            <button
              className="p-2 text-neutral-400 hover:text-white hover:bg-neutral-800 transition-colors"
              onClick={() => setShowMenu(!showMenu)}
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1.5}
                stroke="currentColor"
                className="w-6 h-6"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M3.75 6.75h16.5M3.75 12h16.5m-16.5 5.25h16.5"
                />
              </svg>
            </button>

            {showMenu && (
              <>
                <div
                  className="fixed inset-0 z-40"
                  onClick={() => setShowMenu(false)}
                />
                <div className="absolute right-0 top-full mt-1 bg-neutral-900 border border-neutral-700 shadow-xl z-50 w-48 py-1 flex flex-col">
                  {isTemplateOwner && (
                    <button
                      className="text-left px-4 py-2 text-sm text-neutral-300 hover:bg-neutral-800 hover:text-white transition-colors"
                      onClick={() => {
                        handleUseCurrentGear();
                        setShowMenu(false);
                      }}
                    >
                      Use Current Gear
                    </button>
                  )}
                  {!isTemplateOwner && (
                    <button
                      className="text-left px-4 py-2 text-sm text-cyan-400 hover:bg-neutral-800 hover:text-cyan-300 transition-colors"
                      onClick={() => {
                        handleCloneTemplate();
                        setShowMenu(false);
                      }}
                    >
                      Clone Template
                    </button>
                  )}
                  <div className="border-t border-neutral-800 my-1"></div>
                  <button
                    className="text-left px-4 py-2 text-sm text-neutral-300 hover:bg-neutral-800 hover:text-white transition-colors flex items-center gap-2"
                    onClick={() => {
                      setShowDescriptionEditor(true);
                      setShowMenu(false);
                    }}
                  >
                    <svg
                      xmlns="http://www.w3.org/2000/svg"
                      fill="none"
                      viewBox="0 0 24 24"
                      strokeWidth={1.5}
                      stroke="currentColor"
                      className="w-4 h-4"
                    >
                      <path
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        d="M19.5 14.25v-2.625a3.375 3.375 0 0 0-3.375-3.375h-1.5A1.125 1.125 0 0 1 13.5 7.125v-1.5a3.375 3.375 0 0 0-3.375-3.375H8.25m0 12.75h7.5m-7.5 3H12M10.5 2.25H5.625c-.621 0-1.125.504-1.125 1.125v17.25c0 .621.504 1.125 1.125 1.125h12.75c.621 0 1.125-.504 1.125-1.125V11.25a9 9 0 0 0-9-9Z"
                      />
                    </svg>
                    {templateDescription
                      ? "Edit Description"
                      : "Add Description"}
                  </button>
                  <div className="border-t border-neutral-800 my-1"></div>
                  <button
                    className="text-left px-4 py-2 text-sm text-neutral-300 hover:bg-neutral-800 hover:text-white transition-colors"
                    onClick={() => {
                      setShowAutoSpellcraft(true);
                      setShowMenu(false);
                    }}
                  >
                    Auto Spellcraft
                  </button>
                  {isTemplateOwner && (
                    <>
                      <div className="border-t border-neutral-800 my-1"></div>
                      <button
                        className="text-left px-4 py-2 text-sm text-red-400 hover:bg-neutral-800 hover:text-red-300 transition-colors"
                        onClick={() => {
                          setItems({});
                          setShowMenu(false);
                        }}
                      >
                        Clear All
                      </button>
                    </>
                  )}
                </div>
              </>
            )}
          </div>
        </div>

        <div className="flex-1 min-h-0 flex gap-3 text-white font-sans text-sm relative">
          {/* Stats/Resists Panel — scrollable */}
          <div className="flex-1 flex flex-col gap-2 min-w-0 overflow-y-auto pr-1">
            {/* Stats & Resists Panel */}
            <div className="bg-neutral-900/85 border border-neutral-700/60 p-3 font-mono text-sm">
              {/* Stats Header */}
              <div className="border-neutral-700 pt-2 mb-1">
                <span className="text-neutral-400 ysabeauBold">Stats</span>
              </div>
              {/* Stats Section */}
              {(() => {
                const renderStat = (
                  statDef: (typeof TEMPLATE_STAT_DEFINITIONS.left)[0],
                  value: number,
                ) => {
                  const breakdown =
                    effectiveBonusBreakdown[statDef.property] || [];
                  const max =
                    getTemplateCapForProperty(
                      statDef.property,
                      templateLevel,
                    ) ?? statDef.max;
                  const hoveredContrib =
                    hoveredDollSlot !== null
                      ? breakdown
                          .filter((b) => b.slot === hoveredDollSlot)
                          .reduce((s, b) => s + b.value, 0)
                      : 0;
                  const previewVal = previewBonuses[statDef.property] ?? 0;
                  return (
                    <Tooltip
                      key={statDef.name}
                      overlayClassName="pop-in"
                      destroyTooltipOnHide={true}
                      placement="top"
                      trigger={[]}
                      overlay={
                        <BonusTooltip
                          title={`${statDef.name} Breakdown`}
                          value={value}
                          max={max}
                          breakdown={breakdown}
                        />
                      }
                    >
                      <div
                        className="flex flex-col py-0.5 cursor-default"
                        onMouseEnter={() =>
                          setHoveredStatProperty(statDef.property)
                        }
                        onMouseLeave={() => setHoveredStatProperty(null)}
                      >
                        <div className="flex items-center justify-between">
                          <div className="flex items-center gap-1.5">
                            <span className="text-neutral-300">
                              {statDef.name}
                            </span>
                          </div>
                          <span className="text-right text-neutral-300">
                            {value}
                            {previewVal > 0 && (
                              <span className="text-purple-400">
                                {" "}
                                +{previewVal}
                              </span>
                            )}{" "}
                            <span className="text-neutral-600">/</span> {max}
                          </span>
                        </div>
                        <div className="h-1 bg-neutral-800 rounded-full overflow-hidden mt-0.5 relative">
                          <div
                            className="h-full rounded-full transition-all"
                            style={{
                              width: `${Math.min((value / max) * 100, 100)}%`,
                              backgroundColor: "#705837",
                            }}
                          />
                          {hoveredContrib > 0 && (
                            <div
                              className="absolute inset-y-0 rounded-full pointer-events-none"
                              style={{
                                left: `${Math.min(((value - hoveredContrib) / max) * 100, 100)}%`,
                                width: `${Math.min((hoveredContrib / max) * 100, 100)}%`,
                                backgroundColor: "#ff7700",
                              }}
                            />
                          )}
                          {previewVal > 0 && (
                            <div
                              className="absolute inset-y-0 bg-purple-400/60 rounded-full pointer-events-none"
                              style={{
                                left: `${Math.min((value / max) * 100, 100)}%`,
                                width: `${Math.min((previewVal / max) * 100, 100 - Math.min((value / max) * 100, 100))}%`,
                              }}
                            />
                          )}
                        </div>
                      </div>
                    </Tooltip>
                  );
                };
                if (selectedDollSlot !== null) {
                  return (
                    <div className="flex flex-col gap-y-1">
                      {[
                        ...TEMPLATE_STAT_DEFINITIONS.left,
                        ...TEMPLATE_STAT_DEFINITIONS.right,
                      ]
                        .filter((s) => isStatVisible(s.property))
                        .map((stat) =>
                          renderStat(stat, getBonus(stat.property)),
                        )}
                    </div>
                  );
                }
                return (
                  <div className="grid grid-cols-2 gap-x-6 gap-y-1">
                    {TEMPLATE_STAT_DEFINITIONS.left.map((stat, i) => {
                      const rightStat = TEMPLATE_STAT_DEFINITIONS.right[i];
                      return (
                        <div key={stat.name} className="contents">
                          {renderStat(stat, getBonus(stat.property))}
                          {rightStat && isStatVisible(rightStat.property)
                            ? renderStat(
                                rightStat,
                                getBonus(rightStat.property),
                              )
                            : null}
                        </div>
                      );
                    })}
                  </div>
                );
              })()}

              {/* Resists Header */}
              <div className="border-t border-neutral-700 mt-3 pt-2 mb-1">
                <span className="text-neutral-400 ysabeauBold">Resists</span>
              </div>

              {/* Resists Grid */}
              {(() => {
                const renderResist = (
                  resistDef: (typeof RESIST_DEFINITIONS.left)[0],
                  value: number,
                ) => {
                  const breakdown =
                    effectiveBonusBreakdown[resistDef.property] || [];
                  const max =
                    getTemplateCapForProperty(
                      resistDef.property,
                      templateLevel,
                    ) ?? resistDef.max;
                  const hoveredContrib =
                    hoveredDollSlot !== null
                      ? breakdown
                          .filter((b) => b.slot === hoveredDollSlot)
                          .reduce((s, b) => s + b.value, 0)
                      : 0;
                  const previewVal = previewBonuses[resistDef.property] ?? 0;
                  return (
                    <Tooltip
                      key={resistDef.name}
                      overlayClassName="pop-in"
                      destroyTooltipOnHide={true}
                      placement="top"
                      trigger={[]}
                      overlay={
                        <BonusTooltip
                          title={`${resistDef.name} Resist Breakdown`}
                          value={value}
                          max={max}
                          breakdown={breakdown}
                          suffix="%"
                        />
                      }
                    >
                      <div
                        className="flex flex-col py-0.5 cursor-default"
                        onMouseEnter={() =>
                          setHoveredStatProperty(resistDef.property)
                        }
                        onMouseLeave={() => setHoveredStatProperty(null)}
                      >
                        <div className="flex items-center justify-between">
                          <span className="text-neutral-300">
                            {resistDef.name}
                          </span>
                          <span className="text-right text-neutral-300">
                            {value}%
                            {previewVal > 0 && (
                              <span className="text-purple-400">
                                {" "}
                                +{previewVal}%
                              </span>
                            )}{" "}
                            <span className="text-neutral-600">/</span> {max}%
                          </span>
                        </div>
                        <div className="h-1 bg-neutral-800 rounded-full overflow-hidden mt-0.5 relative">
                          <div
                            className={`h-full rounded-full transition-all${value > max ? " bg-red-500" : ""}`}
                            style={{
                              width: `${Math.min((value / max) * 100, 100)}%`,
                              backgroundColor:
                                value > max ? undefined : "#503C20",
                            }}
                          />
                          {hoveredContrib > 0 && (
                            <div
                              className="absolute inset-y-0 rounded-full pointer-events-none"
                              style={{
                                left: `${Math.min(((value - hoveredContrib) / max) * 100, 100)}%`,
                                width: `${Math.min((hoveredContrib / max) * 100, 100)}%`,
                                backgroundColor: "#ff7700",
                              }}
                            />
                          )}
                          {previewVal > 0 && (
                            <div
                              className="absolute inset-y-0 bg-purple-400/60 rounded-full pointer-events-none"
                              style={{
                                left: `${Math.min((value / max) * 100, 100)}%`,
                                width: `${Math.min((previewVal / max) * 100, 100 - Math.min((value / max) * 100, 100))}%`,
                              }}
                            />
                          )}
                        </div>
                      </div>
                    </Tooltip>
                  );
                };
                if (selectedDollSlot !== null) {
                  return (
                    <div className="flex flex-col gap-y-1">
                      {[
                        ...RESIST_DEFINITIONS.left,
                        ...RESIST_DEFINITIONS.right,
                      ].map((resist) =>
                        renderResist(resist, getBonus(resist.property)),
                      )}
                    </div>
                  );
                }
                return (
                  <div className="grid grid-cols-2 gap-x-6 gap-y-1">
                    {Array.from({
                      length: Math.max(
                        RESIST_DEFINITIONS.left.length,
                        RESIST_DEFINITIONS.right.length,
                      ),
                    }).map((_, i) => {
                      const leftResist = RESIST_DEFINITIONS.left[i];
                      const rightResist = RESIST_DEFINITIONS.right[i];
                      return (
                        <div
                          key={leftResist?.name ?? rightResist?.name ?? i}
                          className="contents"
                        >
                          {leftResist ? (
                            renderResist(
                              leftResist,
                              getBonus(leftResist.property),
                            )
                          ) : (
                            <div />
                          )}
                          {rightResist &&
                            renderResist(
                              rightResist,
                              getBonus(rightResist.property),
                            )}
                        </div>
                      );
                    })}
                  </div>
                );
              })()}

              {/* Skills Section */}
              {skillBonuses.length > 0 && (
                <>
                  <div className="border-t border-neutral-700 mt-3 pt-2 mb-1">
                    <span className="text-neutral-400 ysabeauBold">Skills</span>
                  </div>
                  <div
                    className={
                      selectedDollSlot !== null
                        ? "flex flex-col gap-y-0.5"
                        : "grid grid-cols-2 gap-x-6 gap-y-0.5"
                    }
                  >
                    {skillBonuses.map((skill) => {
                      const breakdown =
                        effectiveBonusBreakdown[skill.property] || [];
                      const max = getTemplateSkillCap(templateLevel);
                      const percentage = Math.min(
                        (skill.value / max) * 100,
                        100,
                      );
                      const hoveredContrib =
                        hoveredDollSlot !== null
                          ? breakdown
                              .filter((b) => b.slot === hoveredDollSlot)
                              .reduce((sum, b) => sum + b.value, 0)
                          : 0;

                      return (
                        <Tooltip
                          key={skill.property}
                          overlayClassName="pop-in"
                          destroyTooltipOnHide={true}
                          placement="left"
                          trigger={[]}
                          overlay={
                            <BonusTooltip
                              title={`${skill.name} Breakdown`}
                              value={skill.value}
                              max={max}
                              breakdown={breakdown}
                            />
                          }
                        >
                          <div
                            className="flex flex-col py-0.5 cursor-default"
                            onMouseEnter={() =>
                              setHoveredStatProperty(skill.property)
                            }
                            onMouseLeave={() => setHoveredStatProperty(null)}
                          >
                            <div className="flex items-center justify-between">
                              <span className="text-neutral-300">
                                {skill.name}
                              </span>
                              <span className="text-right text-neutral-300">
                                +{skill.value}{" "}
                                <span className="text-neutral-600">/</span>{" "}
                                {max}
                              </span>
                            </div>
                            <div className="h-1 bg-neutral-800 rounded-full overflow-hidden mt-0.5 relative">
                              <div
                                className="h-full rounded-full transition-all"
                                style={{
                                  width: `${percentage}%`,
                                  backgroundColor: "#503C20",
                                }}
                              />
                              {hoveredContrib > 0 && (
                                <div
                                  className="absolute inset-y-0 rounded-full pointer-events-none"
                                  style={{
                                    left: `${Math.min(((skill.value - hoveredContrib) / max) * 100, 100)}%`,
                                    width: `${Math.min((hoveredContrib / max) * 100, 100)}%`,
                                    backgroundColor: "#ff7700",
                                  }}
                                />
                              )}
                            </div>
                          </div>
                        </Tooltip>
                      );
                    })}
                  </div>
                </>
              )}

              {/* Focus Section */}
              {focusBonuses.length > 0 && (
                <>
                  <div className="border-t border-neutral-700 mt-3 pt-2 mb-1">
                    <span className="text-neutral-400 ysabeauBold">Focus</span>
                  </div>
                  <div
                    className={
                      selectedDollSlot !== null
                        ? "flex flex-col gap-y-0.5"
                        : "grid grid-cols-2 gap-x-6 gap-y-0.5"
                    }
                  >
                    {focusBonuses.map((focus) => {
                      const breakdown =
                        effectiveBonusBreakdown[focus.property] || [];
                      return (
                        <Tooltip
                          key={focus.property}
                          overlayClassName="pop-in"
                          destroyTooltipOnHide={true}
                          placement="top"
                          trigger={[]}
                          overlay={
                            <div className="bg-neutral-900 border border-neutral-700 p-2 text-sm max-w-[200px]">
                              <div className="ysabeauBold text-neutral-200 mb-1 border-b border-neutral-700 pb-1">
                                {focus.name} Focus Breakdown
                              </div>
                              {breakdown.map((item, idx) => (
                                <div
                                  key={idx}
                                  className="flex justify-between text-neutral-300 py-0.5"
                                >
                                  <span className="truncate mr-2">
                                    {item.itemName}
                                  </span>
                                  <span className="text-neutral-400 flex-shrink-0">
                                    +{item.value}
                                  </span>
                                </div>
                              ))}
                            </div>
                          }
                        >
                          <div
                            className="flex items-center justify-between py-0.5 cursor-default"
                            onMouseEnter={() =>
                              setHoveredStatProperty(focus.property)
                            }
                            onMouseLeave={() => setHoveredStatProperty(null)}
                          >
                            <span className="text-neutral-300 truncate mr-2">
                              {focus.name}
                            </span>
                            <span className="text-neutral-300 flex-shrink-0">
                              +{focus.value}
                            </span>
                          </div>
                        </Tooltip>
                      );
                    })}
                  </div>
                </>
              )}

              {/* Utility Bonuses Section */}
              {utilityBonuses.length > 0 && (
                <>
                  <div className="border-t border-neutral-700 mt-3 pt-2 mb-1">
                    <span className="text-neutral-400 ysabeauBold">
                      Utility Bonuses
                    </span>
                  </div>
                  <div
                    className={
                      selectedDollSlot !== null
                        ? "flex flex-col gap-y-0.5"
                        : "grid grid-cols-2 gap-x-6 gap-y-0.5"
                    }
                  >
                    {utilityBonuses.map((util) => {
                      const breakdown =
                        effectiveBonusBreakdown[util.property] || [];
                      const isCapped = util.value >= util.max;
                      const isOvercapped = util.value > util.max;
                      return (
                        <Tooltip
                          key={util.property}
                          overlayClassName="pop-in"
                          destroyTooltipOnHide={true}
                          placement="top"
                          trigger={[]}
                          overlay={
                            <div className="bg-neutral-900 border border-neutral-700 p-2 text-sm max-w-[200px]">
                              <div className="ysabeauBold text-neutral-200 mb-1 border-b border-neutral-700 pb-1">
                                {util.name} Breakdown
                              </div>
                              {breakdown.map((item, idx) => (
                                <div
                                  key={idx}
                                  className="flex justify-between text-neutral-300 py-0.5"
                                >
                                  <span className="truncate mr-2">
                                    {item.itemName}
                                  </span>
                                  <span className="text-neutral-400 flex-shrink-0">
                                    +{item.value}
                                    {util.suffix}
                                  </span>
                                </div>
                              ))}
                              <div className="border-t border-neutral-700 mt-1 pt-1 flex justify-between ysabeauBold">
                                <span>Total</span>
                                <span
                                  className={
                                    isOvercapped
                                      ? "text-red-400"
                                      : "text-neutral-300"
                                  }
                                >
                                  {util.value}
                                  {util.suffix}
                                </span>
                              </div>
                              {isOvercapped && (
                                <div className="text-red-400 text-[13px] mt-1">
                                  Overcapped by {util.value - util.max}
                                  {util.suffix}
                                </div>
                              )}
                              {!isCapped && (
                                <div className="text-neutral-500 text-[13px] mt-1">
                                  Cap: {util.max}
                                  {util.suffix}
                                </div>
                              )}
                            </div>
                          }
                        >
                          <div
                            className="flex items-center justify-between py-0.5 cursor-default"
                            onMouseEnter={() =>
                              setHoveredStatProperty(util.property)
                            }
                            onMouseLeave={() => setHoveredStatProperty(null)}
                          >
                            <span className="text-neutral-300 truncate mr-2">
                              {util.name}
                            </span>
                            <span
                              className={`flex-shrink-0 ${isOvercapped ? "text-red-400" : "text-neutral-300"}`}
                            >
                              +{util.value}
                              {util.suffix}
                              {isCapped && !isOvercapped && (
                                <span className="text-neutral-500 text-[13px] ml-1">
                                  ✓
                                </span>
                              )}
                            </span>
                          </div>
                        </Tooltip>
                      );
                    })}
                  </div>
                </>
              )}
            </div>

            {/* SC Gems Button 
          {usedScGems.length > 0 && (
            <button
              onClick={() => setShowScGemsModal(true)}
              className="flex items-center justify-center gap-2 py-2 px-4 bg-neutral-900 border border-purple-600/30 hover:border-purple-500/50 transition-colors"
            >
              <svg
                xmlns="http://www.w3.org/2000/svg"
                fill="none"
                viewBox="0 0 24 24"
                strokeWidth={1.5}
                stroke="currentColor"
                className="w-5 h-5 text-purple-400"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  d="M9.813 15.904 9 18.75l-.813-2.846a4.5 4.5 0 0 0-3.09-3.09L2.25 12l2.846-.813a4.5 4.5 0 0 0 3.09-3.09L9 5.25l.813 2.846a4.5 4.5 0 0 0 3.09 3.09L15.75 12l-2.846.813a4.5 4.5 0 0 0-3.09 3.09Z"
                />
              </svg>
              <span className="text-purple-300 text-sm">SC Gems Required</span>
              <span className="text-purple-400 ysabeauBold text-sm">
                {usedScGems.reduce((sum, g) => sum + g.count, 0)}
              </span>
            </button>
          )}*/}
          </div>

          {/* Inline Slot Editor — middle column */}
          {selectedDollSlot !== null &&
            (() => {
              const isCurrentItemCrafted = !isEditingDropItem;
              return (
                <div
                  className="flex-shrink-0 flex flex-col bg-neutral-900/85 border border-neutral-700/60 overflow-hidden"
                  style={{ width: "322px" }}
                >
                  {/* Header */}
                  <div className="flex items-center justify-between px-3 py-2 border-b border-neutral-700/60 bg-neutral-950/40 flex-shrink-0">
                    <div className="flex items-center gap-2 min-w-0">
                      <div
                        style={{
                          background: getItemImageUrl2(
                            getDefaultSlotModel(selectedDollSlot),
                            0.75,
                            iconVersion,
                          ),
                          backgroundRepeat: "no-repeat",
                        }}
                        className="w-6 h-6 flex-shrink-0 opacity-25 grayscale"
                      />
                      <span className="text-sm ysabeauBold text-neutral-200 truncate">
                        {inventorySlotToName(selectedDollSlot)}
                      </span>
                    </div>
                    <div className="flex items-center gap-2 flex-shrink-0">
                      {/* Imbue points — only for crafted items */}
                      {isCurrentItemCrafted && (
                        <span
                          className={`text-[13px] font-mono ${
                            craftTotalImbue > MAX_IMBUE_POINTS
                              ? "text-red-400"
                              : craftTotalImbue > 35
                                ? "text-orange-400"
                                : craftTotalImbue > 0
                                  ? "text-green-400"
                                  : "text-neutral-500"
                          }`}
                        >
                          {formatImbueValue(craftTotalImbue)}&nbsp;/&nbsp;
                          {MAX_IMBUE_POINTS}
                        </span>
                      )}
                      {/* Search DB */}
                      <button
                        onClick={() => handleOpenSearch(selectedDollSlot)}
                        className="p-1 text-neutral-500 hover:text-sky-400 transition-colors"
                        title="Search Item Database"
                      >
                        <svg
                          xmlns="http://www.w3.org/2000/svg"
                          fill="none"
                          viewBox="0 0 24 24"
                          strokeWidth={1.5}
                          stroke="currentColor"
                          className="w-3.5 h-3.5"
                        >
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="m21 21-5.197-5.197m0 0A7.5 7.5 0 1 0 5.196 5.196a7.5 7.5 0 0 0 10.607 10.607Z"
                          />
                        </svg>
                      </button>
                      {/* Import from Chatlog */}
                      {isTauri && (
                        <>
                          {chatlogImportState === "waiting" ? (
                            <button
                              onClick={handleCancelChatlogImport}
                              className="flex items-center gap-1 px-1.5 py-0.5 text-[13px] ysabeauBold text-amber-400 bg-amber-500/10 border border-amber-500/20 hover:bg-red-500/10 hover:text-red-400 hover:border-red-500/20 transition-colors"
                              title="Waiting for chatlog — click to cancel"
                            >
                              <svg
                                xmlns="http://www.w3.org/2000/svg"
                                viewBox="0 0 24 24"
                                fill="none"
                                stroke="currentColor"
                                strokeWidth={2}
                                className="w-3 h-3 animate-spin"
                              >
                                <path
                                  strokeLinecap="round"
                                  strokeLinejoin="round"
                                  d="M16.023 9.348h4.992v-.001M2.985 19.644v-4.992m0 0h4.992m-4.993 0 3.181 3.183a8.25 8.25 0 0 0 13.803-3.7M4.031 9.865a8.25 8.25 0 0 1 13.803-3.7l3.181 3.182m0-4.991v4.99"
                                />
                              </svg>
                              <span>Waiting…</span>
                            </button>
                          ) : (
                            <button
                              onClick={() =>
                                handleChatlogImport(selectedDollSlot)
                              }
                              className={`p-1 transition-colors ${
                                chatlogImportState === "error"
                                  ? "text-red-400 hover:text-red-300"
                                  : "text-neutral-500 hover:text-amber-400"
                              }`}
                              title={
                                chatlogImportState === "error"
                                  ? `Chatlog error: ${chatlogImportError} — click to retry`
                                  : "Import from Chatlog — type /chatlog in-game then inspect an item"
                              }
                            >
                              <svg
                                xmlns="http://www.w3.org/2000/svg"
                                fill="none"
                                viewBox="0 0 24 24"
                                strokeWidth={1.5}
                                stroke="currentColor"
                                className="w-3.5 h-3.5"
                              >
                                <path
                                  strokeLinecap="round"
                                  strokeLinejoin="round"
                                  d="M7.5 8.25h9m-9 3H12m-9.75 1.51c0 1.6 1.123 2.994 2.707 3.227 1.129.166 2.27.293 3.423.379.35.026.67.21.865.501L12 21l2.755-4.133a1.14 1.14 0 0 1 .865-.501 48.172 48.172 0 0 0 3.423-.379c1.584-.233 2.707-1.626 2.707-3.228V6.741c0-1.602-1.123-2.995-2.707-3.228A48.394 48.394 0 0 0 12 3c-2.392 0-4.744.175-7.043.513C3.373 3.746 2.25 5.14 2.25 6.741v6.018Z"
                                />
                              </svg>
                            </button>
                          )}
                        </>
                      )}
                      {/* Clear slot */}
                      {items[selectedDollSlot] && (
                        <button
                          onClick={() => {
                            setItemsWithHistory((prev) => ({
                              ...prev,
                              [selectedDollSlot]: null,
                            }));
                            setSelectedDollSlot(null);
                          }}
                          className="p-1 text-neutral-500 hover:text-red-400 transition-colors"
                          title="Clear Slot"
                        >
                          <svg
                            xmlns="http://www.w3.org/2000/svg"
                            fill="none"
                            viewBox="0 0 24 24"
                            strokeWidth={1.5}
                            stroke="currentColor"
                            className="w-3.5 h-3.5"
                          >
                            <path
                              strokeLinecap="round"
                              strokeLinejoin="round"
                              d="m14.74 9-.346 9m-4.788 0L9.26 9m9.968-3.21c.342.052.682.107 1.022.166m-1.022-.165L18.16 19.673a2.25 2.25 0 0 1-2.244 2.077H8.084a2.25 2.25 0 0 1-2.244-2.077L4.772 5.79m14.456 0a48.108 48.108 0 0 0-3.478-.397m-12 .562c.34-.059.68-.114 1.022-.165m0 0a48.11 48.11 0 0 1 3.478-.397m7.5 0v-.916c0-1.18-.91-2.164-2.09-2.201a51.964 51.964 0 0 0-3.32 0c-1.18.037-2.09 1.022-2.09 2.201v.916m7.5 0a48.667 48.667 0 0 0-7.5 0"
                            />
                          </svg>
                        </button>
                      )}
                      {/* Close */}
                      <button
                        onClick={() => setSelectedDollSlot(null)}
                        className="p-1 text-neutral-500 hover:text-neutral-300 transition-colors"
                      >
                        <svg
                          xmlns="http://www.w3.org/2000/svg"
                          fill="none"
                          viewBox="0 0 24 24"
                          strokeWidth={2}
                          stroke="currentColor"
                          className="w-3.5 h-3.5"
                        >
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="M6 18 18 6M6 6l12 12"
                          />
                        </svg>
                      </button>
                    </div>
                  </div>

                  {/* Upper — bonus rows, scrollable */}
                  <div className="flex-1 min-h-0 overflow-y-auto px-3 py-2 space-y-1">
                    {/* Bonus rows */}
                    <div className="space-y-1">
                      {craftEffects.map((effect, idx) => {
                        const isLast = idx === craftEffects.length - 1;
                        const isDuplicate =
                          effect.effect > 0 &&
                          craftEffects.filter((e) => e.effect === effect.effect)
                            .length > 1;
                        const effectImbue =
                          craftImbueByEffectId.get(effect.id) ?? 0;
                        return (
                          <Fragment key={effect.id}>
                            <div
                              className={`group flex items-center gap-0.5 ${isDuplicate ? "bg-red-950/30" : ""}`}
                            >
                              {/* Row number */}
                              <span className="w-3 text-[13px] text-neutral-600 text-center flex-shrink-0">
                                {idx + 1}
                              </span>
                              {/* Type */}
                              <CraftSelect
                                value={effect.type}
                                options={[
                                  { value: "", label: "Undefined" },
                                  ...EFFECT_TYPES,
                                ]}
                                className="w-[82px] flex-shrink-0"
                                onChange={(newType) => {
                                  const t = newType as string;
                                  if (!t) {
                                    setCraftEffects((prev) => {
                                      if (prev.length <= 1) {
                                        return [
                                          {
                                            ...prev[0],
                                            type: "",
                                            effect: 0,
                                            value: 0,
                                          },
                                        ];
                                      }
                                      const filtered = prev.filter(
                                        (eff) => eff.id !== effect.id,
                                      );
                                      const maxRows = isCurrentItemCrafted
                                        ? 4
                                        : 10;
                                      const newLast =
                                        filtered[filtered.length - 1];
                                      if (
                                        filtered.length < maxRows &&
                                        newLast?.type
                                      ) {
                                        return [
                                          ...filtered,
                                          {
                                            id: Date.now(),
                                            type: "",
                                            effect: 0,
                                            value: 0,
                                          },
                                        ];
                                      }
                                      return filtered;
                                    });
                                    return;
                                  }
                                  const firstEffect =
                                    getEffectsForCurrentRealm(t)[0];
                                  const firstValueOpts = firstEffect
                                    ? (() => {
                                        const gems = getScGems(
                                          firstEffect.value,
                                        );
                                        return gems.length > 0
                                          ? gems
                                              .map((g) => g.bonus)
                                              .sort((a, b) => a - b)
                                          : getValueOptions(firstEffect.value);
                                      })()
                                    : [];
                                  const firstValue = firstValueOpts[0] ?? 0;
                                  setCraftEffects((prev) => {
                                    const updated = prev.map((eff) =>
                                      eff.id === effect.id
                                        ? {
                                            ...eff,
                                            type: t,
                                            effect: firstEffect?.value ?? 0,
                                            value: firstValue,
                                          }
                                        : eff,
                                    );
                                    const maxRows = isCurrentItemCrafted
                                      ? 4
                                      : 10;
                                    if (isLast && t && prev.length < maxRows) {
                                      return [
                                        ...updated,
                                        {
                                          id: Date.now(),
                                          type: "",
                                          effect: 0,
                                          value: 0,
                                        },
                                      ];
                                    }
                                    return updated;
                                  });
                                }}
                              />
                              {/* Effect */}
                              {effect.type ? (
                                effect.type === "Hits" ||
                                effect.type === "Power" ? (
                                  <div className="flex-1 min-w-[100px] flex items-center justify-between gap-1 pl-2 pr-1.5 py-1 text-[13px] bg-neutral-800 border border-neutral-700/60 text-neutral-500 italic">
                                    {effect.type === "Hits" ? "H.P." : "Power"}
                                  </div>
                                ) : (
                                  <CraftSelect
                                    value={effect.effect}
                                    options={getEffectsForCurrentRealm(
                                      effect.type,
                                    )}
                                    className="flex-1 min-w-[100px] w-full"
                                    onChange={(val) =>
                                      handleEffectChange(
                                        effect.id,
                                        "effect",
                                        val as number,
                                      )
                                    }
                                  />
                                )
                              ) : (
                                <div className="flex-1 min-w-0" />
                              )}
                              {/* Value + Imbue pts — fixed width so effect dropdown never shifts */}
                              <div className="flex items-center flex-shrink-0 w-[88px]">
                                {effect.type ? (
                                  isCurrentItemCrafted ? (
                                    <CraftSelect
                                      value={effect.value}
                                      disabled={!effect.effect}
                                      className="w-14"
                                      options={
                                        effect.effect > 0
                                          ? (() => {
                                              const gems = getScGems(
                                                effect.effect,
                                              );
                                              const baseOpts =
                                                gems.length > 0
                                                  ? gems
                                                      .map((g) => g.bonus)
                                                      .sort((a, b) => a - b)
                                                  : getValueOptions(
                                                      effect.effect,
                                                    );
                                              return (
                                                effect.value > 0 &&
                                                !baseOpts.includes(effect.value)
                                                  ? [effect.value, ...baseOpts]
                                                  : baseOpts
                                              ).map((v) => ({
                                                value: v,
                                                label: String(v),
                                              }));
                                            })()
                                          : []
                                      }
                                      onChange={(val) =>
                                        handleEffectChange(
                                          effect.id,
                                          "value",
                                          val as number,
                                        )
                                      }
                                    />
                                  ) : (
                                    <input
                                      type="number"
                                      value={effect.value || ""}
                                      onChange={(e) =>
                                        handleEffectChange(
                                          effect.id,
                                          "value",
                                          parseInt(e.target.value) || 0,
                                        )
                                      }
                                      disabled={!effect.effect}
                                      className="w-14 pl-2 pr-1.5 py-1 text-[13px] bg-neutral-800 border border-neutral-700/60 text-neutral-300 text-center focus:outline-none focus:border-amber-500/60 disabled:opacity-40"
                                    />
                                  )
                                ) : (
                                  <div className="w-14" />
                                )}
                                {isCurrentItemCrafted &&
                                effect.effect > 0 &&
                                effect.value > 0 ? (
                                  <span className="pl-1 text-[13px] text-amber-500/70 font-mono">
                                    +{formatImbueValue(effectImbue)}
                                  </span>
                                ) : null}
                              </div>
                            </div>
                            {/* SC Gem row — crafted items only */}
                            {isCurrentItemCrafted &&
                              effect.effect > 0 &&
                              effect.value > 0 &&
                              (() => {
                                const gem = getScGems(effect.effect).find(
                                  (g) => g.bonus === effect.value,
                                );
                                if (!gem) return null;
                                return (
                                  <div className="flex items-center gap-1 pl-4 pt-0.5">
                                    <svg
                                      xmlns="http://www.w3.org/2000/svg"
                                      fill="none"
                                      viewBox="0 0 24 24"
                                      strokeWidth={1.5}
                                      stroke="currentColor"
                                      className="w-3 h-3 text-purple-400 flex-shrink-0"
                                    >
                                      <path
                                        strokeLinecap="round"
                                        strokeLinejoin="round"
                                        d="M9.813 15.904 9 18.75l-.813-2.846a4.5 4.5 0 0 0-3.09-3.09L2.25 12l2.846-.813a4.5 4.5 0 0 0 3.09-3.09L9 5.25l.813 2.846a4.5 4.5 0 0 0 3.09 3.09L15.75 12l-2.846.813a4.5 4.5 0 0 0-3.09 3.09Z"
                                      />
                                    </svg>
                                    <span className="text-[13px] text-purple-300/80 truncate">
                                      {gem.name}
                                    </span>
                                  </div>
                                );
                              })()}
                          </Fragment>
                        );
                      })}
                    </div>
                  </div>

                  {/* Craft / Make Order buttons — crafted armor and weapons */}
                  <div className="flex-shrink-0 border-t border-neutral-700/60 mb-1">
                    {isCurrentItemCrafted &&
                      isCraftableEquipmentSlot(selectedDollSlot) && (
                        <>
                          {(() => {
                            const _item = items[selectedDollSlot];
                            const craftPieceRecipe =
                              craftArmorType > 0 && _item
                                ? getBestCraftRecipeForSelection(
                                    craftArmorType,
                                    craftRecipeVariantKey,
                                    selectedDollSlot,
                                    templateLevel,
                                    getRealmForClass(builderClassId),
                                  )
                                : null;
                            return craftPieceRecipe ? (
                              <div className="px-3 py-1 text-[13px] text-neutral-400 text-center truncate">
                                {craftPieceRecipe.name}
                              </div>
                            ) : null;
                          })()}
                          <div className="flex gap-2 px-3 py-1.5">
                            <BTTextButton
                              fullWidth
                              onClick={() => {
                                setGemActionState({});
                                setShowSlotGemsModal(true);
                              }}
                            >
                              Craft
                            </BTTextButton>
                            <BTTextButton
                              fullWidth
                              onClick={() => {
                                setGemActionState({});
                                if (selectedDollSlot !== null) {
                                  const _item = items[selectedDollSlot];
                                  const _realm =
                                    getRealmForClass(builderClassId);
                                  const _sel = new Set<string>();
                                  if (_item) {
                                    for (let _i = 1; _i <= 10; _i++) {
                                      const _bt = (_item as any)[
                                        `bonus${_i}Type`
                                      ] as number | undefined;
                                      const _bv = (_item as any)[
                                        `bonus${_i}`
                                      ] as number | undefined;
                                      if (!_bt || !_bv) continue;
                                      const _cands = scgems.filter(
                                        (g) =>
                                          g.Bonus1Type === _bt &&
                                          g.Bonus1 === _bv,
                                      );
                                      const _gem =
                                        _realm > 0
                                          ? (_cands.find(
                                              (g) => g.Realm === _realm,
                                            ) ?? _cands[0])
                                          : _cands[0];
                                      if (_gem) _sel.add(_gem.Id_nb);
                                    }
                                    const _rec = getBestCraftRecipeForSelection(
                                      craftArmorType ||
                                        (_item.object_type ?? 0),
                                      craftRecipeVariantKey,
                                      selectedDollSlot,
                                      templateLevel,
                                      _realm,
                                    );
                                    if (_rec) _sel.add("__armor__");
                                  }
                                  setMakeOrderSelected(_sel);
                                }
                                setShowMakeOrderModal(true);
                              }}
                            >
                              Make Order
                            </BTTextButton>
                          </div>
                        </>
                      )}
                  </div>
                  <div
                    className="overflow-y-auto flex-shrink-0 px-3 py-2 space-y-1.5 text-left"
                    style={{ maxHeight: "200px" }}
                  >
                    {/* Utility */}
                    <div className="flex items-center gap-2">
                      <span className="text-[13px] text-neutral-200 w-14 flex-shrink-0">
                        Utility
                      </span>
                      <span className="text-[13px] font-mono px-1.5 py-0.5 bg-neutral-800 text-amber-400">
                        {isCurrentItemCrafted
                          ? craftTotalUtility.toFixed(1)
                          : (() => {
                              const item = items[selectedDollSlot];
                              if (!item) return "—";
                              if (item.utility && item.utility > 0)
                                return item.utility.toFixed(1);
                              let u = 0;
                              for (let i = 1; i <= 10; i++) {
                                const bT = (item as any)[`bonus${i}Type`] as
                                  | number
                                  | undefined;
                                const bV = (item as any)[`bonus${i}`] as
                                  | number
                                  | undefined;
                                if (bT && bV)
                                  u += calculateBonusTypeUtility(bT, bV);
                              }
                              return u > 0 ? u.toFixed(1) : "—";
                            })()}
                      </span>
                    </div>

                    {/* Name */}
                    <div className="flex items-center gap-2">
                      <span className="text-[13px] text-neutral-200 w-14 flex-shrink-0">
                        Name
                      </span>
                      {isCurrentItemCrafted ? (
                        <input
                          type="text"
                          value={craftItemName}
                          onChange={(e) => setCraftItemName(e.target.value)}
                          placeholder="Item name…"
                          className="flex-1 min-w-0 px-2 py-0.5 text-sm bg-neutral-800/60 border border-neutral-700/50 text-neutral-200 placeholder-neutral-600 focus:outline-none focus:border-amber-500/50"
                        />
                      ) : (
                        <span className="flex-1 text-sm text-neutral-300 truncate">
                          {craftItemName || "—"}
                        </span>
                      )}
                    </div>

                    {/* Armor / Type */}
                    {craftSlot !== null && ARMOR_SLOT_SET.has(craftSlot) && (
                      <div className="flex items-center gap-2">
                        <span className="text-[13px] text-neutral-200 w-14 flex-shrink-0">
                          Armor
                        </span>
                        {isCurrentItemCrafted ? (
                          <CraftSelect
                            value={craftArmorType}
                            className="flex-1"
                            upward
                            onChange={(v) => setCraftArmorType(v as number)}
                            options={(() => {
                              const realm = getRealmForClass(builderClassId);
                              const maxArmor =
                                builderClass?.armorType ?? eObjectType.Plate;
                              const albionTiers = [
                                { value: eObjectType.Cloth, label: "Cloth" },
                                {
                                  value: eObjectType.Leather,
                                  label: "Leather",
                                },
                                {
                                  value: eObjectType.Studded,
                                  label: "Studded",
                                },
                                { value: eObjectType.Chain, label: "Chain" },
                                { value: eObjectType.Plate, label: "Plate" },
                              ];
                              const midgardTiers = [
                                { value: eObjectType.Cloth, label: "Cloth" },
                                {
                                  value: eObjectType.Leather,
                                  label: "Leather",
                                },
                                {
                                  value: eObjectType.Studded,
                                  label: "Studded",
                                },
                                { value: eObjectType.Chain, label: "Chain" },
                              ];
                              const hiberniaTiers = [
                                { value: eObjectType.Cloth, label: "Cloth" },
                                {
                                  value: eObjectType.Leather,
                                  label: "Leather",
                                },
                                {
                                  value: eObjectType.Reinforced,
                                  label: "Reinforced",
                                },
                                { value: eObjectType.Scale, label: "Scale" },
                              ];
                              const allTiers = [
                                { value: eObjectType.Cloth, label: "Cloth" },
                                {
                                  value: eObjectType.Leather,
                                  label: "Leather",
                                },
                                {
                                  value: eObjectType.Studded,
                                  label: "Studded",
                                },
                                {
                                  value: eObjectType.Reinforced,
                                  label: "Reinforced",
                                },
                                { value: eObjectType.Chain, label: "Chain" },
                                { value: eObjectType.Scale, label: "Scale" },
                                { value: eObjectType.Plate, label: "Plate" },
                              ];
                              const realmTierRank: Record<number, number[]> = {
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
                              let tiers = allTiers;
                              if (realm === 1) tiers = albionTiers;
                              else if (realm === 2) tiers = midgardTiers;
                              else if (realm === 3) tiers = hiberniaTiers;
                              const order =
                                realmTierRank[realm] ??
                                allTiers.map((t) => t.value);
                              const maxRank = order.indexOf(maxArmor);
                              const filtered = tiers.filter((t) => {
                                const rank = order.indexOf(t.value);
                                return (
                                  rank === -1 ||
                                  maxRank === -1 ||
                                  rank <= maxRank
                                );
                              });
                              return [{ value: 0, label: "—" }, ...filtered];
                            })()}
                          />
                        ) : (
                          <span className="text-sm text-neutral-300">
                            {eObjectType[
                              items[selectedDollSlot]?.object_type ?? 0
                            ] ?? "—"}
                          </span>
                        )}
                      </div>
                    )}
                    {craftSlot !== null &&
                      WEAPON_SLOT_SET.has(craftSlot) &&
                      isCurrentItemCrafted && (
                        <div className="flex items-center gap-2">
                          <span className="text-[13px] text-neutral-200 w-14 flex-shrink-0">
                            Type
                          </span>
                          <CraftSelect
                            value={
                              craftArmorType > 0
                                ? `${craftArmorType}:${craftRecipeVariantKey}`
                                : ""
                            }
                            className="flex-1"
                            upward
                            onChange={(v) => {
                              const option = getCraftTypeOptionsForSlot(
                                craftSlot,
                                getRealmForClass(builderClassId),
                              ).find((opt) => opt.value === v);
                              setCraftArmorType(option?.objectType ?? 0);
                              setCraftRecipeVariantKey(
                                option?.variantKey ?? "",
                              );
                            }}
                            options={getCraftTypeOptionsForSlot(
                              craftSlot,
                              getRealmForClass(builderClassId),
                            )}
                          />
                        </div>
                      )}

                    {/* Quality */}
                    <div className="flex items-center gap-2">
                      <span className="text-[13px] text-neutral-200 w-14 flex-shrink-0">
                        Min Quality
                      </span>
                      {isCurrentItemCrafted ? (
                        <span
                          className={`text-[13px] font-mono px-1.5 py-0.5 ${(() => {
                            const minQ =
                              craftTotalImbue > 0
                                ? getMinCraftQuality(craftTotalImbue, 51)
                                : null;
                            return minQ === null && craftTotalImbue > 0
                              ? "bg-red-950/40 text-red-400"
                              : minQ === 100
                                ? "bg-amber-950/30 text-amber-400"
                                : "bg-neutral-800 text-neutral-400";
                          })()}`}
                        >
                          {(() => {
                            const minQ =
                              craftTotalImbue > 0
                                ? getMinCraftQuality(craftTotalImbue, 51)
                                : null;
                            return minQ !== null
                              ? `${minQ}%`
                              : craftTotalImbue > 0
                                ? "N/A"
                                : "—";
                          })()}
                        </span>
                      ) : (
                        <span className="text-[13px] font-mono px-1.5 py-0.5 bg-neutral-800 text-neutral-400">
                          {items[selectedDollSlot]?.quality
                            ? `${items[selectedDollSlot]!.quality}%`
                            : "—"}
                        </span>
                      )}
                    </div>

                    {/* Procs */}
                    <div className="flex items-center gap-2">
                      <span className="text-[13px] text-neutral-200 w-14 flex-shrink-0">
                        Proc
                      </span>
                      {isCurrentItemCrafted ? (
                        <>
                          <input
                            type="text"
                            value={craftProcType}
                            onChange={(e) => setCraftProcType(e.target.value)}
                            placeholder="Proc spell…"
                            className="flex-1 min-w-0 px-2 py-0.5 text-sm bg-neutral-800/60 border border-neutral-700/50 text-neutral-200 placeholder-neutral-600 focus:outline-none focus:border-amber-500/50"
                          />
                          <input
                            type="number"
                            value={craftProcValue ?? ""}
                            onChange={(e) =>
                              setCraftProcValue(
                                e.target.value
                                  ? Number(e.target.value)
                                  : undefined,
                              )
                            }
                            placeholder="Val"
                            className="w-14 flex-shrink-0 px-2 py-0.5 text-sm bg-neutral-800/60 border border-neutral-700/50 text-neutral-200 placeholder-neutral-600 focus:outline-none focus:border-amber-500/50"
                          />
                        </>
                      ) : (
                        <span className="flex-1 text-sm text-neutral-300 truncate">
                          {items[selectedDollSlot]?.procType
                            ? items[selectedDollSlot]?.procValue
                              ? `${items[selectedDollSlot]!.procType} ${items[selectedDollSlot]!.procValue}`
                              : items[selectedDollSlot]!.procType
                            : "—"}
                        </span>
                      )}
                    </div>

                    {/* Charges */}
                    <div className="flex items-center gap-2">
                      <span className="text-[13px] text-neutral-200 w-14 flex-shrink-0">
                        Charge
                      </span>
                      {isCurrentItemCrafted ? (
                        <>
                          <input
                            type="text"
                            value={craftChargeType}
                            onChange={(e) => setCraftChargeType(e.target.value)}
                            placeholder="Charge spell…"
                            className="flex-1 min-w-0 px-2 py-0.5 text-sm bg-neutral-800/60 border border-neutral-700/50 text-neutral-200 placeholder-neutral-600 focus:outline-none focus:border-amber-500/50"
                          />
                          <input
                            type="number"
                            value={craftChargeValue ?? ""}
                            onChange={(e) =>
                              setCraftChargeValue(
                                e.target.value
                                  ? Number(e.target.value)
                                  : undefined,
                              )
                            }
                            placeholder="Val"
                            className="w-14 flex-shrink-0 px-2 py-0.5 text-sm bg-neutral-800/60 border border-neutral-700/50 text-neutral-200 placeholder-neutral-600 focus:outline-none focus:border-amber-500/50"
                          />
                        </>
                      ) : (
                        <span className="flex-1 text-sm text-neutral-300 truncate">
                          {items[selectedDollSlot]?.chargeType
                            ? items[selectedDollSlot]?.chargeValue
                              ? `${items[selectedDollSlot]!.chargeType} ${items[selectedDollSlot]!.chargeValue}`
                              : items[selectedDollSlot]!.chargeType
                            : "—"}
                        </span>
                      )}
                    </div>
                  </div>
                </div>
              );
            })()}

          {/* Paper Doll Column */}
          <div
            className="flex-shrink-0 flex flex-col gap-1.5"
            style={{ width: "272px" }}
          >
            {/* ── Equipment grid: 5 cols × 6 rows ── */}
            {/*   Col 1      = left armor/jewel slots                              */}
            {/*   Cols 2-4   = character silhouette (shared background cell)       */}
            {/*   Col 5      = right armor/jewel slots                             */}
            {/*   Top row    = Torso | Neck | [silhouette] | Cloak | Helm          */}
            <div
              style={{
                display: "grid",
                gridTemplateColumns: "repeat(5, 52px)",
                gridAutoRows: "60px",
                gap: "3px",
                width: "272px",
              }}
            >
              {/* ── Character silhouette: sits behind the centre slots ── */}
              <div
                style={{ gridColumn: "2 / span 3", gridRow: "1 / span 6" }}
                className="relative bg-neutral-950/55 border border-neutral-700/20 flex items-center justify-center"
              >
                {/* Total Utility + Class + Level overlay, centered in silhouette */}
                <div className="flex flex-col items-center gap-1.5">
                  {/* Total Utility */}
                  <div className="flex flex-col items-center leading-none">
                    <span className="text-[13px] text-neutral-500 uppercase">
                      Total Utility
                    </span>
                    <span className="text-[13px] font-mono text-amber-400/90 leading-tight">
                      {totalUtility.toFixed(1)}
                    </span>
                  </div>
                  {/* Class */}
                  {(() => {
                    const classOptions: {
                      type: "realm" | "class";
                      label: string;
                      id?: number;
                      realmColor?: string;
                    }[] = [
                      {
                        type: "realm",
                        label: "Albion",
                        realmColor: "text-red-400",
                      },
                      ...ALBION_CLASSES.sort((a, b) =>
                        a.name.localeCompare(b.name),
                      ).map((c) => ({
                        type: "class" as const,
                        label: c.name,
                        id: c.id,
                      })),
                      {
                        type: "realm",
                        label: "Midgard",
                        realmColor: "text-blue-400",
                      },
                      ...MIDGARD_CLASSES.sort((a, b) =>
                        a.name.localeCompare(b.name),
                      ).map((c) => ({
                        type: "class" as const,
                        label: c.name,
                        id: c.id,
                      })),
                      {
                        type: "realm",
                        label: "Hibernia",
                        realmColor: "text-emerald-400",
                      },
                      ...HIBERNIA_CLASSES.sort((a, b) =>
                        a.name.localeCompare(b.name),
                      ).map((c) => ({
                        type: "class" as const,
                        label: c.name,
                        id: c.id,
                      })),
                    ];
                    const selectedClass = ALL_CLASSES.find(
                      (c) => c.id === builderClassId,
                    );
                    return (
                      <ClassDropdown
                        selectedLabel={selectedClass?.name ?? "— Class —"}
                        options={classOptions}
                        onSelect={(id) => setBuilderClassId(id)}
                      />
                    );
                  })()}
                  <label className="flex flex-col items-center gap-0.5 text-[13px] text-neutral-500 leading-none">
                    <span>Level</span>
                    <input
                      type="text"
                      inputMode="numeric"
                      value={levelInputStr}
                      onChange={(e) => {
                        const raw = e.target.value
                          .replace(/[^0-9]/g, "")
                          .slice(0, 2);
                        setLevelInputStr(raw);
                        const n = parseInt(raw, 10);
                        if (!isNaN(n) && n >= 1 && n <= 50) setTemplateLevel(n);
                      }}
                      onBlur={() => {
                        const n = parseInt(levelInputStr, 10);
                        const clamped = isNaN(n)
                          ? 50
                          : Math.min(50, Math.max(1, n));
                        setTemplateLevel(clamped);
                        setLevelInputStr(String(clamped));
                      }}
                      className="px-2 py-1 text-[13px] bg-neutral-900/90 border border-neutral-700/60 text-neutral-300 focus:outline-none focus:border-neutral-500 text-center"
                      style={{ width: "3.25rem" }}
                      placeholder="50"
                    />
                  </label>
                </div>
              </div>

              {/* ── Row 1: top band ── */}
              {/* Torso – outer left, no overlap */}
              <div style={{ gridColumn: "1", gridRow: "1" }}>
                {renderDollSlot(eInventorySlot.TorsoArmor, "right")}
              </div>
              {/* Neck – sits above silhouette, needs z-index */}
              <div
                style={{
                  gridColumn: "2",
                  gridRow: "1",
                  position: "relative",
                  zIndex: 1,
                }}
              >
                {renderDollSlot(eInventorySlot.Neck, "right")}
              </div>
              {/* col 3 is the silhouette centre – left empty */}
              {/* Cloak – sits above silhouette */}
              <div
                style={{
                  gridColumn: "4",
                  gridRow: "1",
                  position: "relative",
                  zIndex: 1,
                }}
              >
                {renderDollSlot(eInventorySlot.Cloak, "left")}
              </div>
              {/* Helm – outer right, no overlap */}
              <div style={{ gridColumn: "5", gridRow: "1" }}>
                {renderDollSlot(eInventorySlot.HeadArmor, "left")}
              </div>

              {/* ── Left column (col 1), rows 2-6 ── */}
              <div style={{ gridColumn: "1", gridRow: "2" }}>
                {renderDollSlot(eInventorySlot.ArmsArmor, "right")}
              </div>
              <div style={{ gridColumn: "1", gridRow: "3" }}>
                {renderDollSlot(eInventorySlot.Jewellery, "right")}
              </div>
              <div style={{ gridColumn: "1", gridRow: "4" }}>
                {renderDollSlot(eInventorySlot.LeftRing, "right")}
              </div>
              <div style={{ gridColumn: "1", gridRow: "5" }}>
                {renderDollSlot(eInventorySlot.LeftBracer, "right")}
              </div>
              <div style={{ gridColumn: "1", gridRow: "6" }}>
                {renderDollSlot(eInventorySlot.LegsArmor, "right")}
              </div>

              {/* ── Right column (col 5), rows 2-6 ── */}
              <div style={{ gridColumn: "5", gridRow: "2" }}>
                {renderDollSlot(eInventorySlot.HandsArmor, "left")}
              </div>
              <div style={{ gridColumn: "5", gridRow: "3" }}>
                {renderDollSlot(eInventorySlot.Waist, "left")}
              </div>
              <div style={{ gridColumn: "5", gridRow: "4" }}>
                {renderDollSlot(eInventorySlot.RightRing, "left")}
              </div>
              <div style={{ gridColumn: "5", gridRow: "5" }}>
                {renderDollSlot(eInventorySlot.RightBracer, "left")}
              </div>
              <div style={{ gridColumn: "5", gridRow: "6" }}>
                {renderDollSlot(eInventorySlot.FeetArmor, "left")}
              </div>
            </div>

            {/* ── Weapon row: 4 equal slots spanning full width ── */}
            <div className="flex gap-[3px]" style={{ width: "272px" }}>
              <div className="flex-1" style={{ height: "60px" }}>
                {renderDollSlot(
                  eInventorySlot.RightHandWeapon,
                  "right",
                  activeWeaponSet === "twohand" || activeWeaponSet === "ranged",
                  { width: "100%" },
                )}
              </div>
              <div className="flex-1" style={{ height: "60px" }}>
                {renderDollSlot(
                  eInventorySlot.LeftHandWeapon,
                  "right",
                  activeWeaponSet === "twohand" || activeWeaponSet === "ranged",
                  { width: "100%" },
                )}
              </div>
              <div className="flex-1" style={{ height: "60px" }}>
                {renderDollSlot(
                  eInventorySlot.TwoHandWeapon,
                  "left",
                  activeWeaponSet !== "twohand",
                  { width: "100%" },
                )}
              </div>
              <div className="flex-1" style={{ height: "60px" }}>
                {renderDollSlot(
                  eInventorySlot.DistanceWeapon,
                  "left",
                  activeWeaponSet !== "ranged",
                  { width: "100%" },
                )}
              </div>
            </div>

            {/* ── Weapon set toggle ── */}
            <div className="flex gap-1 bg-neutral-900/80 p-1 border border-neutral-700/60">
              <button
                className={`flex-1 text-[13px] py-1 ${
                  activeWeaponSet === "dual"
                    ? "bg-neutral-600 text-white"
                    : "text-neutral-500 hover:bg-neutral-800"
                }`}
                onClick={() => {
                  setActiveWeaponSet("dual");
                  localStorage.setItem(
                    "templateBuilder_activeWeaponSet",
                    "dual",
                  );
                }}
                title="Right Hand + Left Hand"
              >
                1H
              </button>
              <button
                className={`flex-1 text-[13px] py-1 ${
                  activeWeaponSet === "twohand"
                    ? "bg-neutral-600 text-white"
                    : "text-neutral-500 hover:bg-neutral-800"
                }`}
                onClick={() => {
                  setActiveWeaponSet("twohand");
                  localStorage.setItem(
                    "templateBuilder_activeWeaponSet",
                    "twohand",
                  );
                }}
                title="Two Handed Weapon"
              >
                2H
              </button>
              <button
                className={`flex-1 text-[13px] py-1 ${
                  activeWeaponSet === "ranged"
                    ? "bg-neutral-600 text-white"
                    : "text-neutral-500 hover:bg-neutral-800"
                }`}
                onClick={() => {
                  setActiveWeaponSet("ranged");
                  localStorage.setItem(
                    "templateBuilder_activeWeaponSet",
                    "ranged",
                  );
                }}
                title="Ranged Weapon"
              >
                Ranged
              </button>
            </div>
          </div>
        </div>
      </div>

      {/* ── Doll slot portal tooltip ── */}
      {hoveredDollTooltip &&
        (() => {
          const { slot, rect, placement } = hoveredDollTooltip;
          const item = items[slot];
          if (!item) return null;
          const GAP = 6;
          const style: React.CSSProperties =
            placement === "right"
              ? {
                  position: "fixed",
                  top: rect.top + rect.height / 2,
                  transform: "translateY(-50%)",
                  left: rect.right + GAP,
                  zIndex: 99999,
                }
              : {
                  position: "fixed",
                  top: rect.top + rect.height / 2,
                  transform: "translateY(-50%)",
                  right: window.innerWidth - rect.left + GAP,
                  zIndex: 99999,
                };
          return createPortal(
            <div style={style} className="pop-in pointer-events-none">
              <ItemTooltip
                item={item ?? undefined}
                playerLevel={playerInfo?.level || 50}
                fallbackName={inventorySlotToName(slot)}
              />
            </div>,
            document.body,
          );
        })()}

      {/* ── SC Gems modal for a single crafted slot ── */}
      {/* ── Craft Modal ─────────────────────────────────────────────────── */}
      {showSlotGemsModal &&
        selectedDollSlot !== null &&
        (() => {
          const item = items[selectedDollSlot];
          if (!item) return null;
          const realm = getRealmForClass(builderClassId);
          type SlotGem = {
            gem: (typeof scgems)[0];
            bonusType: number;
            bonusValue: number;
            imbue: number;
          };
          const slotGems: SlotGem[] = [];
          for (let i = 1; i <= 10; i++) {
            const bType = (item as any)[`bonus${i}Type`] as number | undefined;
            const bVal = (item as any)[`bonus${i}`] as number | undefined;
            if (!bType || !bVal) continue;
            const candidates = scgems.filter(
              (g) => g.Bonus1Type === bType && g.Bonus1 === bVal,
            );
            const gem =
              realm > 0
                ? (candidates.find((g) => g.Realm === realm) ?? candidates[0])
                : candidates[0];
            if (gem)
              slotGems.push({
                gem,
                bonusType: bType,
                bonusValue: bVal,
                imbue: getGemImbuePoints(bType, bVal),
              });
          }

          const buyGem = async (gem: SlotGem) => {
            const key = gem.gem.Id_nb;
            setGemActionState((s) => ({ ...s, [key]: "buying" }));
            try {
              // Fetch the craft recipe to get the raw ingredient id_nbs,
              // exactly like the Craft window does. The merchant sells raw
              // materials (si_dust, si_powder, etc.), NOT finished SC gems.
              const cacheKey = `craftRecipes_${eCraftingSkill.SpellCrafting}_realm${playerInfo?.realm}`;
              let recipesRes: any = null;
              const cached = localStorage.getItem(cacheKey);
              if (cached) {
                const parsed = JSON.parse(cached);
                if (parsed.expireTime > Date.now()) recipesRes = parsed;
              }
              if (!recipesRes) {
                const response = await httpPost("craft/recipes", {
                  type: eCraftingSkill.SpellCrafting,
                  realm: playerInfo?.realm,
                });
                // response.recipes is { success, recipes: [...], ingredients: [...] }
                recipesRes = response?.recipes;
              }
              const gemIdLower = gem.gem.Id_nb.toLowerCase();
              const recipe = recipesRes?.recipes?.find(
                (r: any) => r.id_nb?.toLowerCase() === gemIdLower,
              );
              if (!recipe) {
                toast.error(`No craft recipe found for ${gem.gem.NAME}`);
                return;
              }
              const ingredients = recipe.ingredients.map((i: any) => ({
                id_nb: i.id_nb,
                count: i.count,
              }));
              const res = await buyIngredients(ingredients);
              if (res?.error) {
                toast.error(res.error);
              } else {
                toast.success(`Bought ingredients for ${gem.gem.NAME}`);
              }
            } catch (e) {
              toast.error(`Error buying ingredients for ${gem.gem.NAME}`);
            } finally {
              setGemActionState((s) => ({ ...s, [key]: "idle" }));
            }
          };

          const craftGem = async (gem: SlotGem) => {
            const key = gem.gem.Id_nb;
            setGemActionState((s) => ({ ...s, [key]: "crafting" }));
            try {
              const res = await craftItem(
                gem.gem.Id_nb,
                eCraftingSkill.SpellCrafting,
                1,
              );
              if (res?.success) {
                toast.success(`Crafted ${gem.gem.NAME}`);
              } else {
                toast.error(res?.error || `Failed to craft ${gem.gem.NAME}`);
              }
            } catch (e) {
              toast.error(`Error crafting ${gem.gem.NAME}`);
            } finally {
              setGemActionState((s) => ({ ...s, [key]: "idle" }));
            }
          };

          const craftPieceRecipe =
            (craftArmorType || (item.object_type ?? 0)) > 0
              ? getBestCraftRecipeForSelection(
                  craftArmorType || (item.object_type ?? 0),
                  craftRecipeVariantKey,
                  selectedDollSlot,
                  templateLevel,
                  realm,
                )
              : null;

          const ARMOR_KEY = "__armor__";

          const buyArmorPiece = async () => {
            if (!craftPieceRecipe) return;
            setGemActionState((s) => ({ ...s, [ARMOR_KEY]: "buying" }));
            try {
              const ingredients = craftPieceRecipe.ingredients.map(
                (i: any) => ({
                  id_nb: i.id_nb,
                  count: i.count,
                }),
              );
              await buyIngredients(ingredients);
            } catch (e) {
              console.error("[buyArmorPiece] error", e);
            } finally {
              setGemActionState((s) => ({ ...s, [ARMOR_KEY]: "idle" }));
            }
          };

          const craftArmorPiece = async () => {
            if (!craftPieceRecipe) return;
            setGemActionState((s) => ({ ...s, [ARMOR_KEY]: "crafting" }));
            try {
              await craftItem(
                craftPieceRecipe.id_nb,
                craftPieceRecipe.skillType as eCraftingSkill,
                1,
              );
            } catch (e) {
              console.error("[craftArmorPiece] error", e);
            } finally {
              setGemActionState((s) => ({ ...s, [ARMOR_KEY]: "idle" }));
            }
          };

          return createPortal(
            <div
              className="fixed inset-0 z-[99990] flex items-center justify-center bg-black/70 p-4"
              onClick={() => setShowSlotGemsModal(false)}
            >
              <div
                className="bt-border flex max-h-[550px] w-[560px] flex-col overflow-hidden bg-neutral-950 shadow-[0_8px_18px_rgba(0,0,0,0.55)]"
                onClick={(e) => e.stopPropagation()}
              >
                {/* Header */}
                <div className="bt-border-b flex flex-shrink-0 items-center justify-between px-4 py-2.5">
                  <div className="flex items-center gap-2">
                    <span className="ysabeauBold text-lg text-white outlineText">
                      Craft — {inventorySlotToName(selectedDollSlot)}
                    </span>
                  </div>
                  <button
                    onClick={() => setShowSlotGemsModal(false)}
                    className="p-1 text-neutral-400 transition-colors hover:text-white"
                  >
                    <svg
                      xmlns="http://www.w3.org/2000/svg"
                      fill="none"
                      viewBox="0 0 24 24"
                      strokeWidth={2}
                      stroke="currentColor"
                      className="w-4 h-4"
                    >
                      <path
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        d="M6 18 18 6M6 6l12 12"
                      />
                    </svg>
                  </button>
                </div>

                {/* Scrollable body */}
                <div className="flex-1 overflow-y-auto px-4 py-3 space-y-3">
                  {/* ── Armor Piece ───────────────────────────────────── */}
                  {craftPieceRecipe && (
                    <div>
                      <div className="mb-1.5 text-[13px] uppercase ysabeauBold text-neutral-400">
                        {getCraftPieceSectionLabel(selectedDollSlot)}
                      </div>
                      <div className="bt-border space-y-2.5 bg-black/30 p-3">
                        {/* Armor item row */}
                        <div className="flex items-center gap-3">
                          <div
                            style={{
                              background: getItemImageUrl2(
                                craftPieceRecipe.model,
                                1,
                                iconVersion,
                              ),
                              backgroundRepeat: "no-repeat",
                            }}
                            className="bt-border h-8 w-8 flex-shrink-0 overflow-hidden"
                          />
                          <div className="min-w-0 flex-1">
                            <div className="truncate text-sm ysabeauBold text-neutral-100">
                              {craftPieceRecipe.name}
                            </div>
                            {(() => {
                              const totalImbue = totalImbueCost(
                                slotGems.map((g) => g.imbue),
                              );
                              const minQ = getMinCraftQuality(
                                totalImbue,
                                craftPieceRecipe.item?.level ?? 51,
                              );
                              return minQ !== null ? (
                                <div className="text-[13px] text-neutral-400">
                                  Min Quality: {minQ}%
                                </div>
                              ) : null;
                            })()}
                            <div className="text-[13px] text-neutral-400">
                              {craftPieceRecipe.item?.dps_af
                                ? `${
                                    ARMOR_SLOT_SET.has(selectedDollSlot)
                                      ? "AF"
                                      : "DPS"
                                  } ${craftPieceRecipe.item.dps_af} · `
                                : ""}
                              Skill {craftPieceRecipe.skill}
                            </div>
                          </div>
                          <div className="flex flex-shrink-0 items-center gap-1.5">
                            <BTTextButton
                              height={28}
                              disabled={
                                gemActionState[ARMOR_KEY] !== undefined &&
                                gemActionState[ARMOR_KEY] !== "idle"
                              }
                              onClick={buyArmorPiece}
                            >
                              {gemActionState[ARMOR_KEY] === "buying"
                                ? "…"
                                : "Buy"}
                            </BTTextButton>
                            <BTTextButton
                              height={28}
                              variant="primary"
                              disabled={
                                gemActionState[ARMOR_KEY] !== undefined &&
                                gemActionState[ARMOR_KEY] !== "idle"
                              }
                              onClick={craftArmorPiece}
                            >
                              {gemActionState[ARMOR_KEY] === "crafting"
                                ? "…"
                                : "Craft"}
                            </BTTextButton>
                          </div>
                        </div>
                        {/* Ingredients */}
                        {craftPieceRecipe.ingredients?.length > 0 && (
                          <div>
                            <div className="mb-1.5 text-[13px] uppercase text-neutral-500">
                              Ingredients
                            </div>
                            <div className="flex flex-wrap gap-1.5">
                              {craftPieceRecipe.ingredients.map(
                                (ing: any, ii: number) => (
                                  <div
                                    key={ii}
                                    className="flex items-center gap-1.5 bt-border overflow-hidden pl-0 pr-2"
                                    title={ing.name}
                                  >
                                    <div
                                      style={{
                                        background: getItemImageUrl2(
                                          ing.model,
                                          0.75,
                                          iconVersion,
                                        ),
                                        backgroundRepeat: "no-repeat",
                                      }}
                                      className="h-[24px] w-[24px] flex-shrink-0 overflow-hidden"
                                    />
                                    <span className="text-[13px] text-neutral-300">
                                      ×{ing.count}
                                    </span>
                                    <span className="max-w-[80px] truncate text-[13px] text-neutral-400">
                                      {ing.name}
                                    </span>
                                  </div>
                                ),
                              )}
                            </div>
                          </div>
                        )}
                      </div>
                    </div>
                  )}

                  {/* ── SC Gems ───────────────────────────────────────── */}
                  <div>
                    <div className="mb-1.5 text-[13px] uppercase ysabeauBold text-neutral-400">
                      SC Gems ({slotGems.length})
                    </div>
                    {slotGems.length === 0 ? (
                      <div className="bt-border bg-black/30 py-8 text-center text-sm text-neutral-500">
                        No SC gems found for this item.
                      </div>
                    ) : (
                      <div className="bt-border divide-y divide-[var(--bt-border-color-subtle)] bg-black/30">
                        {slotGems.map((sg, idx) => {
                          const actionState =
                            gemActionState[sg.gem.Id_nb] ?? "idle";
                          const gemRec =
                            SC_RECIPE_MAP[sg.gem.Id_nb.toLowerCase()];
                          return (
                            <div
                              key={idx}
                              className="flex items-center gap-3 px-3 py-2"
                            >
                              {gemRec?.model ? (
                                <div
                                  style={{
                                    background: getItemImageUrl2(
                                      gemRec.model,
                                      1,
                                      iconVersion,
                                    ),
                                    backgroundRepeat: "no-repeat",
                                  }}
                                  className="h-8 w-8 flex-shrink-0 overflow-hidden"
                                />
                              ) : (
                                <svg
                                  xmlns="http://www.w3.org/2000/svg"
                                  fill="none"
                                  viewBox="0 0 24 24"
                                  strokeWidth={1.5}
                                  stroke="currentColor"
                                  className="h-5 w-5 flex-shrink-0 text-purple-400 opacity-40"
                                >
                                  <path
                                    strokeLinecap="round"
                                    strokeLinejoin="round"
                                    d="M9.813 15.904 9 18.75l-.813-2.846a4.5 4.5 0 0 0-3.09-3.09L2.25 12l2.846-.813a4.5 4.5 0 0 0 3.09-3.09L9 5.25l.813 2.846a4.5 4.5 0 0 0 3.09 3.09L15.75 12l-2.846.813a4.5 4.5 0 0 0-3.09 3.09Z"
                                  />
                                </svg>
                              )}
                              <div className="min-w-0 flex-1">
                                <div className="truncate text-sm text-purple-200">
                                  {sg.gem.NAME}
                                </div>
                                {(() => {
                                  const rec =
                                    SC_RECIPE_MAP[sg.gem.Id_nb.toLowerCase()];
                                  if (!rec?.ingredients?.length) return null;
                                  return (
                                    <div className="mt-1.5 flex flex-wrap gap-1">
                                      {rec.ingredients.map(
                                        (ing: any, ii: number) => (
                                          <div
                                            key={ii}
                                            className="flex items-center gap-1 bt-border overflow-hidden pl-0 pr-1.5"
                                            title={ing.name}
                                          >
                                            <div
                                              style={{
                                                background: getItemImageUrl2(
                                                  ing.model,
                                                  0.75,
                                                  iconVersion,
                                                ),
                                                backgroundRepeat: "no-repeat",
                                              }}
                                              className="h-[24px] w-[24px] flex-shrink-0 overflow-hidden"
                                            />
                                            <span className="text-[13px] text-neutral-300">
                                              ×{ing.count}
                                            </span>
                                            <span className="max-w-[70px] truncate text-[13px] text-neutral-400">
                                              {ing.name}
                                            </span>
                                          </div>
                                        ),
                                      )}
                                    </div>
                                  );
                                })()}
                              </div>
                              <div className="flex flex-shrink-0 items-center gap-1.5">
                                <BTTextButton
                                  height={28}
                                  disabled={actionState !== "idle"}
                                  onClick={() => buyGem(sg)}
                                >
                                  {actionState === "buying" ? "…" : "Buy"}
                                </BTTextButton>
                                <BTTextButton
                                  height={28}
                                  variant="primary"
                                  disabled={actionState !== "idle"}
                                  onClick={() => craftGem(sg)}
                                >
                                  {actionState === "crafting" ? "…" : "Craft"}
                                </BTTextButton>
                              </div>
                            </div>
                          );
                        })}
                      </div>
                    )}
                  </div>
                </div>

                {/* Footer */}
                <div className="flex flex-shrink-0 items-center justify-between border-t border-[var(--bt-border-color-subtle)] px-4 py-2.5">
                  <div className="flex items-center gap-4">
                    {craftPieceRecipe &&
                      (() => {
                        const armorCost = (
                          craftPieceRecipe.ingredients ?? []
                        ).reduce(
                          (s: number, i: any) =>
                            s +
                            (craftIngredientPrices[i.id_nb?.toLowerCase()] ??
                              0) *
                              i.count,
                          0,
                        );
                        return (
                          <span className="flex items-center gap-1 text-[13px] text-neutral-400">
                            Base:
                            <DAoCGold price={armorCost} small />
                          </span>
                        );
                      })()}
                    {(() => {
                      const gemsCost = slotGems.reduce((total, sg) => {
                        const rec = SC_RECIPE_MAP[sg.gem.Id_nb.toLowerCase()];
                        if (!rec?.ingredients) return total;
                        return (
                          total +
                          rec.ingredients.reduce(
                            (s: number, i: any) =>
                              s +
                              (craftIngredientPrices[i.id_nb?.toLowerCase()] ??
                                0) *
                                i.count,
                            0,
                          )
                        );
                      }, 0);
                      return (
                        <span className="flex items-center gap-1 text-[13px] text-neutral-400">
                          Gems:
                          <DAoCGold price={gemsCost} small />
                        </span>
                      );
                    })()}
                  </div>
                  <BTTextButton onClick={() => setShowSlotGemsModal(false)}>
                    Close
                  </BTTextButton>
                </div>
              </div>
            </div>,
            document.body,
          );
        })()}

      {/* ── Make Order Modal ─────────────────────────────────────────────── */}
      {showMakeOrderModal &&
        selectedDollSlot !== null &&
        (() => {
          const item = items[selectedDollSlot];
          if (!item) return null;
          const realm = getRealmForClass(builderClassId);
          type SlotGem = {
            gem: (typeof scgems)[0];
            bonusType: number;
            bonusValue: number;
            imbue: number;
          };
          const slotGems: SlotGem[] = [];
          for (let i = 1; i <= 10; i++) {
            const bType = (item as any)[`bonus${i}Type`] as number | undefined;
            const bVal = (item as any)[`bonus${i}`] as number | undefined;
            if (!bType || !bVal) continue;
            const candidates = scgems.filter(
              (g) => g.Bonus1Type === bType && g.Bonus1 === bVal,
            );
            const gem =
              realm > 0
                ? (candidates.find((g) => g.Realm === realm) ?? candidates[0])
                : candidates[0];
            if (gem)
              slotGems.push({
                gem,
                bonusType: bType,
                bonusValue: bVal,
                imbue: getGemImbuePoints(bType, bVal),
              });
          }

          const craftPieceRecipe =
            (craftArmorType || (item.object_type ?? 0)) > 0
              ? getBestCraftRecipeForSelection(
                  craftArmorType || (item.object_type ?? 0),
                  craftRecipeVariantKey,
                  selectedDollSlot,
                  templateLevel,
                  realm,
                )
              : null;
          const ARMOR_ORDER_KEY = "__armor__";

          const toggleSelected = (key: string) => {
            setMakeOrderSelected((prev) => {
              const next = new Set(prev);
              if (next.has(key)) next.delete(key);
              else next.add(key);
              return next;
            });
          };

          const placeOrderAll = async () => {
            const selectedGems = slotGems
              .filter((sg) => makeOrderSelected.has(sg.gem.Id_nb))
              .map((sg) => ({
                itemIdNb: sg.gem.Id_nb,
                itemName: sg.gem.NAME,
                bonusType: sg.bonusType,
                bonusValue: sg.bonusValue,
                imbue: sg.imbue,
              }));

            const includeArmor =
              makeOrderSelected.has(ARMOR_ORDER_KEY) && !!craftPieceRecipe;
            if (!includeArmor && selectedGems.length === 0) return;

            const totalImbue = totalImbueCost(slotGems.map((g) => g.imbue));
            const minQ = includeArmor
              ? getMinCraftQuality(
                  totalImbue,
                  craftPieceRecipe!.item?.level ?? 51,
                )
              : null;

            const slotLabel = inventorySlotToName(selectedDollSlot!);

            setMakeOrderLoading(true);
            try {
              const res = await httpPost("craft/order/place", {
                itemIdNb: includeArmor
                  ? craftPieceRecipe!.id_nb
                  : selectedGems[0].itemIdNb,
                itemName: includeArmor ? craftPieceRecipe!.name : slotLabel,
                templateName: templateName.trim() || undefined,
                itemStats: {
                  slotName: slotLabel,
                  armor: includeArmor
                    ? {
                        itemIdNb: craftPieceRecipe!.id_nb,
                        itemName: craftPieceRecipe!.name,
                        level: craftPieceRecipe!.item?.level,
                        af: craftPieceRecipe!.item?.dps_af,
                        minQuality: minQ,
                      }
                    : null,
                  craftedItem: includeArmor
                    ? {
                        itemIdNb: craftPieceRecipe!.id_nb,
                        itemName: craftPieceRecipe!.name,
                        level: craftPieceRecipe!.item?.level,
                        dpsOrAf: craftPieceRecipe!.item?.dps_af,
                        minQuality: minQ,
                      }
                    : null,
                  gems: selectedGems,
                },
              });
              if (res?.success) {
                setShowMakeOrderModal(false);
                setMakeOrderSelected(new Set());
              } else {
                alert(res?.error ?? "Failed to place order");
              }
            } catch (e) {
              console.error("[TemplateBuilder] placeOrder error", e);
            } finally {
              setMakeOrderLoading(false);
            }
          };

          return createPortal(
            <div
              className="fixed inset-0 z-[99990] flex items-center justify-center bg-black/70 p-4"
              onClick={() => setShowMakeOrderModal(false)}
            >
              <div
                className="bt-border flex max-h-[700px] w-[560px] flex-col overflow-hidden bg-neutral-950 shadow-[0_8px_18px_rgba(0,0,0,0.55)]"
                onClick={(e) => e.stopPropagation()}
              >
                {/* Header */}
                <div className="bt-border-b flex flex-shrink-0 items-center justify-between px-4 py-2.5">
                  <div className="flex items-center gap-2">
                    <span className="ysabeauBold text-lg text-white outlineText">
                      Make Order — {inventorySlotToName(selectedDollSlot)}
                    </span>
                  </div>
                  <button
                    onClick={() => setShowMakeOrderModal(false)}
                    className="p-1 text-neutral-400 transition-colors hover:text-white"
                  >
                    <svg
                      xmlns="http://www.w3.org/2000/svg"
                      fill="none"
                      viewBox="0 0 24 24"
                      strokeWidth={2}
                      stroke="currentColor"
                      className="w-4 h-4"
                    >
                      <path
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        d="M6 18 18 6M6 6l12 12"
                      />
                    </svg>
                  </button>
                </div>

                {/* Scrollable list */}
                <div className="flex-1 overflow-y-auto px-4 py-3 space-y-3">
                  {/* ── Armor Piece ───────────────────────────────────── */}
                  {craftPieceRecipe && (
                    <div>
                      <div className="mb-1.5 text-[13px] uppercase ysabeauBold text-neutral-400">
                        {getCraftPieceSectionLabel(selectedDollSlot)}
                      </div>
                      <div className="bt-border bg-black/30 p-3">
                        <DAoCCheckbox
                          checked={makeOrderSelected.has(ARMOR_ORDER_KEY)}
                          onToggled={() => toggleSelected(ARMOR_ORDER_KEY)}
                          containerClassName="w-full"
                        >
                          <div className="flex items-center gap-3">
                            <div
                              style={{
                                background: getItemImageUrl2(
                                  craftPieceRecipe.model,
                                  1,
                                  iconVersion,
                                ),
                                backgroundRepeat: "no-repeat",
                              }}
                              className="bt-border h-8 w-8 flex-shrink-0 overflow-hidden"
                            />
                            <div className="min-w-0 flex-1 text-left">
                              <div className="truncate text-sm ysabeauBold text-neutral-100">
                                {craftPieceRecipe.name}
                              </div>
                              {(() => {
                                const totalImbue = totalImbueCost(
                                  slotGems.map((g) => g.imbue),
                                );
                                const minQ = getMinCraftQuality(
                                  totalImbue,
                                  craftPieceRecipe.item?.level ?? 51,
                                );
                                return minQ !== null ? (
                                  <div className="text-[13px] text-neutral-400">
                                    Min Quality: {minQ}%
                                  </div>
                                ) : null;
                              })()}
                            </div>
                          </div>
                        </DAoCCheckbox>
                      </div>
                    </div>
                  )}

                  {/* ── No armor type hint ───────────────────────────── */}
                  {!craftPieceRecipe &&
                    isCraftableEquipmentSlot(selectedDollSlot!) && (
                      <div className="flex items-center gap-2 bt-border bg-black/30 px-3 py-2.5 text-sm text-[#e4c665]">
                        <svg
                          xmlns="http://www.w3.org/2000/svg"
                          fill="none"
                          viewBox="0 0 24 24"
                          strokeWidth={1.8}
                          stroke="currentColor"
                          className="h-3.5 w-3.5 flex-shrink-0 text-[#e4c665]"
                        >
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="m11.25 11.25.041-.02a.75.75 0 0 1 1.063.852l-.708 2.836a.75.75 0 0 0 1.063.853l.041-.021M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Zm-9-3.75h.008v.008H12V8.25Z"
                          />
                        </svg>
                        <span>
                          To order the crafted base item too, select a type in
                          the slot editor first.
                        </span>
                      </div>
                    )}

                  {/* ── SC Gems ───────────────────────────────────────── */}
                  <div>
                    <div className="mb-1.5 text-[13px] uppercase ysabeauBold text-neutral-400">
                      SC Gems ({slotGems.length})
                    </div>
                    {slotGems.length === 0 ? (
                      <div className="bt-border bg-black/30 py-8 text-center text-sm text-neutral-500">
                        No SC gems found for this item.
                      </div>
                    ) : (
                      <div className="bt-border divide-y divide-[var(--bt-border-color-subtle)] bg-black/30">
                        {slotGems.map((sg, idx) => {
                          const gemRec =
                            SC_RECIPE_MAP[sg.gem.Id_nb.toLowerCase()];
                          const isChecked = makeOrderSelected.has(sg.gem.Id_nb);
                          const actionState =
                            gemActionState[sg.gem.Id_nb] ?? "idle";
                          return (
                            <DAoCCheckbox
                              key={idx}
                              checked={isChecked}
                              onToggled={() => toggleSelected(sg.gem.Id_nb)}
                              containerClassName="w-full px-3 py-2 hover:bg-black/10 transition-colors"
                            >
                              <div className="flex items-center gap-3">
                                {gemRec?.model ? (
                                  <div
                                    style={{
                                      background: getItemImageUrl2(
                                        gemRec.model,
                                        1,
                                        iconVersion,
                                      ),
                                      backgroundRepeat: "no-repeat",
                                    }}
                                    className="w-8 h-8 flex-shrink-0 overflow-hidden"
                                  />
                                ) : (
                                  <svg
                                    xmlns="http://www.w3.org/2000/svg"
                                    fill="none"
                                    viewBox="0 0 24 24"
                                    strokeWidth={1.5}
                                    stroke="currentColor"
                                    className="w-5 h-5 flex-shrink-0 text-purple-400 opacity-40"
                                  >
                                    <path
                                      strokeLinecap="round"
                                      strokeLinejoin="round"
                                      d="M9.813 15.904 9 18.75l-.813-2.846a4.5 4.5 0 0 0-3.09-3.09L2.25 12l2.846-.813a4.5 4.5 0 0 0 3.09-3.09L9 5.25l.813 2.846a4.5 4.5 0 0 0 3.09 3.09L15.75 12l-2.846.813a4.5 4.5 0 0 0-3.09 3.09Z"
                                    />
                                  </svg>
                                )}
                                <div className="flex-1 min-w-0 text-left">
                                  <div className="text-sm text-purple-200 truncate">
                                    {sg.gem.NAME}
                                  </div>
                                  <div className="text-[13px] text-neutral-400">
                                    +{sg.bonusValue}{" "}
                                    {PROPERTY_LABEL[sg.bonusType] ??
                                      sg.bonusType}
                                  </div>
                                </div>
                              </div>
                            </DAoCCheckbox>
                          );
                        })}
                      </div>
                    )}
                  </div>
                </div>

                {/* Footer */}
                <div className="flex flex-shrink-0 items-center gap-3 border-t border-[var(--bt-border-color-subtle)] px-4 py-2.5">
                  {/* Left: selected count + total cost */}
                  <div className="flex min-w-0 flex-1 items-center gap-3">
                    <span className="whitespace-nowrap text-[13px] text-neutral-400">
                      {makeOrderSelected.size} selected
                    </span>
                    {(() => {
                      if (makeOrderSelected.size === 0) return null;
                      let total = 0;
                      if (
                        makeOrderSelected.has(ARMOR_ORDER_KEY) &&
                        craftPieceRecipe
                      ) {
                        total += (craftPieceRecipe.ingredients ?? []).reduce(
                          (s: number, i: any) =>
                            s +
                            (craftIngredientPrices[i.id_nb?.toLowerCase()] ??
                              0) *
                              i.count,
                          0,
                        );
                      }
                      for (const sg of slotGems) {
                        if (!makeOrderSelected.has(sg.gem.Id_nb)) continue;
                        const rec = SC_RECIPE_MAP[sg.gem.Id_nb.toLowerCase()];
                        if (!rec?.ingredients) continue;
                        total += rec.ingredients.reduce(
                          (s: number, i: any) =>
                            s +
                            (craftIngredientPrices[i.id_nb?.toLowerCase()] ??
                              0) *
                              i.count,
                          0,
                        );
                      }
                      return (
                        <span className="flex items-center gap-1 whitespace-nowrap text-[13px] text-neutral-400">
                          Cost: <DAoCGold price={total} small />
                        </span>
                      );
                    })()}
                  </div>

                  {/* Right: buttons */}
                  <div className="flex flex-shrink-0 items-center gap-2">
                    <BTTextButton onClick={() => setShowMakeOrderModal(false)}>
                      Close
                    </BTTextButton>
                    <BTTextButton
                      variant="primary"
                      disabled={
                        makeOrderSelected.size === 0 || makeOrderLoading
                      }
                      onClick={placeOrderAll}
                    >
                      {makeOrderLoading ? "Ordering…" : "Make Order"}
                    </BTTextButton>
                  </div>
                </div>
              </div>
            </div>,
            document.body,
          );
        })()}

      {/* Slot enable/disable context menu */}
      {slotContextMenu &&
        createPortal(
          <>
            <div
              className="fixed inset-0 z-[99998]"
              onClick={() => setSlotContextMenu(null)}
              onContextMenu={(e) => {
                e.preventDefault();
                setSlotContextMenu(null);
              }}
            />
            <div
              className="fixed z-[99999] bg-neutral-900 border border-neutral-700 shadow-xl py-1 min-w-[160px]"
              style={{ left: slotContextMenu.x, top: slotContextMenu.y }}
            >
              <div className="px-3 py-1 text-[13px] text-neutral-300 select-none border-b border-neutral-700/60 mb-1">
                {inventorySlotToName(slotContextMenu.slot)}
              </div>
              <button
                className="w-full text-left px-3 py-1.5 text-sm hover:bg-neutral-700 transition-colors flex items-center gap-2"
                onClick={() => {
                  const s = slotContextMenu.slot;
                  setDisabledSlots((prev) => {
                    const next = new Set(prev);
                    if (next.has(s)) next.delete(s);
                    else next.add(s);
                    return next;
                  });
                  setSlotContextMenu(null);
                }}
              >
                {disabledSlots.has(slotContextMenu.slot) ? (
                  <>
                    <svg
                      className="w-4 h-4 text-emerald-400"
                      fill="none"
                      viewBox="0 0 24 24"
                      stroke="currentColor"
                      strokeWidth={2}
                    >
                      <path
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        d="M5 13l4 4L19 7"
                      />
                    </svg>
                    <span className="text-emerald-400">Enable Slot</span>
                  </>
                ) : (
                  <>
                    <svg
                      className="w-4 h-4 text-red-400"
                      fill="none"
                      viewBox="0 0 24 24"
                      stroke="currentColor"
                      strokeWidth={2}
                    >
                      <path
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        d="M6 18L18 6M6 6l12 12"
                      />
                    </svg>
                    <span className="text-red-400">Disable Slot</span>
                  </>
                )}
              </button>
              {items[slotContextMenu.slot] && (
                <button
                  className="w-full text-left px-3 py-1.5 text-sm hover:bg-neutral-700 transition-colors flex items-center gap-2"
                  onClick={() => {
                    const s = slotContextMenu.slot;
                    setItemsWithHistory((prev) => ({ ...prev, [s]: null }));
                    if (selectedDollSlot === s) setSelectedDollSlot(null);
                    setSlotContextMenu(null);
                  }}
                >
                  <svg
                    className="w-4 h-4 text-neutral-400"
                    fill="none"
                    viewBox="0 0 24 24"
                    stroke="currentColor"
                    strokeWidth={2}
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      d="M19 7l-.867 12.142A2 2 0 0116.138 21H7.862a2 2 0 01-1.995-1.858L5 7m5 4v6m4-6v6m1-10V4a1 1 0 00-1-1h-4a1 1 0 00-1 1v3M4 7h16"
                    />
                  </svg>
                  <span className="text-neutral-300">Clear Slot</span>
                </button>
              )}
            </div>
          </>,
          document.body,
        )}

      {/* ── Auto Spellcraft Modal ──────────────────────────────────────────── */}
      {showAutoSpellcraft && (
        <AutoSpellcraft
          onClose={() => setShowAutoSpellcraft(false)}
          items={items}
          builderClassId={builderClassId}
          templatePreferenceKey={
            loadedTemplateId ?? `draft:${templateName.trim() || "untitled"}`
          }
          activeWeaponSet={activeWeaponSet}
          disabledSlots={disabledSlots}
          templateLevel={templateLevel}
          onApply={handleAutoSpellcraftApply}
          onClearSlots={handleAutoSpellcraftClearSlots}
        />
      )}
    </>
  );
}

export default TemplateBuilder;
