import {
  Fragment,
  Suspense,
  lazy,
  useEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import { createPortal } from "react-dom";
import { FaPlus, FaSyncAlt } from "react-icons/fa";
import Tooltip from "rc-tooltip";
import {
  BTDataCard,
  BTDataCardHeader,
  BTEmptyState,
  BTIconTextButton,
  BTSearchField,
  BTSelect,
  BTTabsN,
  BTText,
  BTTextButton,
  BTTooltip,
} from "../design-system";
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
import {
  getItemRealm,
  isEquipableItem,
  setInventoryImportArmed as publishInventoryImportArmed,
  useInventoryDelveHandoff,
} from "./inventoryImport";
import { useItemDbHoveredItem, useItemDbSelection } from "./itemDbHandoff";
import { getEquipCompareSlots } from "../hooks/useTooltipCompareItems";
import DAoCGold from "../components/DAoCGold";
import { useIconVersion } from "../hooks/useIconVersion";
import {
  usePlayerInfo,
  usePlayerRealm,
} from "../components/PlayerInfoProvider";
import OverlayItemTooltip from "../components/OverlayItemTooltip";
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
import {
  emitCraftOrdersChanged,
  getMyCraftOrders,
  getOrderBids,
  hasReviewableBids,
} from "../api/craftOrders";
import { getCraftSkill, isCraftRecipeUnlocked } from "../utils/craftUtils";
/** A save of the builder's template, recorded when it is sent so its reply can
 *  tell whether it still applies. */
interface TemplateSave {
  /** Increases with every save sent, so replies can be told apart in order. */
  seq: number;
  sentItems: Record<string, InventoryItem | null>;
  /** The builder's class when sent, which an unsaved change is measured by. */
  classId: number;
  /** The class the template was saved with: the builder's, or the player's
   *  own when the builder has none. */
  savedClassId: number;
  level: number;
  /** The id the save was sent for; none for a new template or a copy. */
  sentId: string | null | undefined;
  sentPublic: boolean;
  /** The builder's template session when the save was sent. */
  session: number;
}

type TemplateSort = "realm" | "recent" | "oldest" | "name" | "class" | "level";

const TEMPLATE_SORT_OPTIONS: { value: TemplateSort; label: string }[] = [
  { value: "realm", label: "My realm first" },
  { value: "recent", label: "Recently saved" },
  { value: "oldest", label: "Oldest saved" },
  { value: "name", label: "Name A–Z" },
  { value: "class", label: "Class" },
  { value: "level", label: "Level" },
];

/** Saves a template and says which unique items it had to leave out because
 *  they no longer exist in game — something the player has to act on. */
const saveTemplateWithWarnings: typeof saveTemplate = async (...args) => {
  const result = await saveTemplate(...args);
  if (result.success && result.missingSlots?.length) {
    const items = args[1];
    const names = result.missingSlots
      .map((slot) => items[slot]?.name ?? inventorySlotToName(slot))
      .join(", ");
    notify.warning(
      `No longer in the game, so left out of the template: ${names}`,
    );
  }
  if (result.success && args[6] && result.isPublic === false) {
    notify.warning(
      result.missingSlots?.length
        ? `Kept private: a public template needs at least ${MIN_ITEMS_TO_PUBLISH} items, and it had fewer once the missing ones were left out.`
        : `Kept private: a public template needs at least ${MIN_ITEMS_TO_PUBLISH} saved items.`,
    );
  }
  if (result.success && result.rejectedReforges?.length) {
    const items = args[1];
    for (const { slot, reason, keptPrevious } of result.rejectedReforges) {
      const name = items[slot]?.name ?? inventorySlotToName(slot);
      notify.warning(
        keptPrevious
          ? `${name} kept its last saved reforge, as the new one can't be made: ${reason}`
          : `${name} was saved without its reforge, as it can't be made: ${reason}`,
      );
    }
  }
  return result;
};

// toast notifications are intentionally disabled in the template builder.
// Craft order actions are the exception — they surface server errors the user
// has to act on, so they notify through `notify` instead of this stub.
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
import { CraftSelect } from "../craftorder/CraftSelect";
import {
  type ReforgeBase,
  type ReforgeBonus,
  canReforgeLineTo,
  canReforgeProperty,
  getKeptReforgeLines,
  getReforgeLineMax,
  getReforgeLines,
  getReforgeLinesUtility,
  getReforgeUtilityBudget,
  getReforgedItemName,
  isKeptReforgeProperty,
  isReforgeableObjectType,
  isReforgedItem,
} from "../keepreforge/reforgeRules";
import {
  buildClassDropdownOptions,
  ClassDropdown,
} from "../craftorder/ClassDropdown";
import {
  ALL_ARMOR_RECIPES,
  ALL_CRAFTED_ITEM_RECIPES,
  ARMOR_SLOT_SET,
  COMPETING_MANA_STATS,
  CRAFT_OVERCHARGE_MAX,
  CRAFT_QUALITY_TIERS,
  type CraftEffect,
  EFFECT_TYPES,
  getEffectsByType,
  MAX_IMBUE_POINTS,
  PROPERTY_LABEL,
  SC_RECIPE_MAP,
  WEAPON_SLOT_SET,
  calculateBonusTypeUtility,
  effectiveCraftLevel,
  formatImbueValue,
  gemCost,
  getArmorTypeOptionsForClass,
  getBestCraftRecipeForSelection,
  getCraftPieceLevelForSlot,
  getCraftPieceSectionLabel,
  getCraftRecipeVariantMeta,
  getClassShieldSizes,
  getClassWeaponObjectTypes,
  getClassWeaponSlots,
  getCraftTypeOptionsForSlot,
  getDefaultArmorTypeForSlot,
  getDefaultSlotModel,
  getClassFirstEffects,
  getEffectsForClassRealm,
  getGemImbuePoints,
  getImbueByEffectId,
  getMinCraftQuality,
  getScGemsForRealm,
  getUsedBonusTypes,
  getValueOptions,
  isCraftRecipeValidForSlot,
  isCraftableEquipmentSlot,
  maxImbue,
  totalImbueCost,
  validateCraftEffects,
  validateGemSet,
} from "../craftorder/craftData";
import { fetchIngredientPrices } from "../craftorder/ingredientPrices";
import ItemDatabase from "../itemdatabase/itemdatabase";
import { isBTUIRuntime, isTauri, httpPost } from "../../http/http";
import { toast as notify } from "react-toastify";
import {
  getAssignedOrderCancelState,
  getCancelOrderErrorMessage,
} from "../utils/craftUtils";
import { invoke } from "../../runtime";
import propertyData from "../../data/property_data.json";
import armorCraftData from "../../data/crafting/craft_armorcraft.json";
import clothworkingData from "../../data/crafting/craft_clothworking.json";
import leathercraftingData from "../../data/crafting/craft_leathercrafting.json";
import tailoringData from "../../data/crafting/craft_tailoring.json";
import weaponCraftData from "../../data/crafting/craft_weaponcraft.json";
import fletchingData from "../../data/crafting/craft_fletching.json";
import spellcraftData from "../../data/crafting/craft_spellcraft.json";

// A craft order takes at most 3 bids before the server locks it as "bids_full".
const DEFAULT_MAX_ORDER_BIDS = 3;
const NewCraftOrderModal = lazy(
  () => import("../craftorder/NewCraftOrderModal"),
);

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
  | "select_class"
  | "load_template"
  | "browse_by_class"
  | "builder"
  | "favourites"
  | "my_orders";

// The builder can be opened straight onto a destination (e.g. from the craft
// window's order board) by passing { view: "my_orders" } as a request.
const REQUESTABLE_VIEWS: ViewState[] = [
  "load_template",
  "browse_by_class",
  "favourites",
  "my_orders",
];

function parseRequestedView(source: any): ViewState | undefined {
  const raw = String(source?.view ?? "").toLowerCase();
  return REQUESTABLE_VIEWS.find((destination) => destination === raw);
}

// The six sub tabs every view is reached through. "create" and "browse" share
// the class picker and are told apart by isBrowseMode.
type BuilderTab =
  | "create"
  | "my_templates"
  | "browse"
  | "favourites"
  | "my_orders"
  | "last_viewed";

/**
 * The builder now lives in a craft window tab that stays mounted once opened, so
 * a view request carries a token: the same destination asked for twice in a row
 * still has to navigate a live component back to it.
 */
export type TemplateBuilderViewRequest = {
  view: string;
  token: number;
};

type TemplateBuilderProps = {
  viewRequest?: TemplateBuilderViewRequest | null;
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

/** Clamps an item's stored quality into the 94–100 tier range the inline
 *  crafted-item editor's Quality dropdown offers. */
const clampCraftQualityTier = (quality: number | undefined): number =>
  Math.min(100, Math.max(94, quality || 94));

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

// ── Reforging database items ──
const isDatabaseItem = (item: InventoryItem) =>
  !item.id_nb?.startsWith("crafted_");

const readItemBonuses = (item: InventoryItem): ReforgeBonus[] => {
  const bonuses: ReforgeBonus[] = [];
  for (let i = 1; i <= 10; i++) {
    const type = item[`bonus${i}Type` as keyof InventoryItem] as
      | number
      | undefined;
    const value = item[`bonus${i}` as keyof InventoryItem] as
      | number
      | undefined;
    if (type && value) bonuses.push({ type, value });
  }
  return bonuses;
};

const effectsToBonuses = (effects: Iterable<CraftEffect>): ReforgeBonus[] => {
  const bonuses: ReforgeBonus[] = [];
  for (const e of effects) {
    if (e.effect && e.value) bonuses.push({ type: e.effect, value: e.value });
  }
  return bonuses;
};

/** The stats a database item is measured against, or null when it can't be
 *  reforged. As at the keep forge, an item is measured as it is now, so a
 *  unique item (one already reforged in game included) is its own base. */
const getItemReforgeBase = (
  item: InventoryItem | null | undefined,
): ReforgeBase | null => {
  if (!item || !isDatabaseItem(item)) return null;
  if (!isReforgeableObjectType(item.object_type) || item.stackable) return null;
  const base = item.reforgeBase ?? {
    id_nb: item.id_nb,
    name: item.name,
    level: item.level,
    reforged: item.reforged,
    utility: item.utility ?? 0,
    bonuses: readItemBonuses(item),
  };
  return getReforgeLines(base.bonuses).length > 0 ? base : null;
};

const sameBonuses = (a: ReforgeBonus[], b: ReforgeBonus[]) => {
  if (a.length !== b.length) return false;
  const order = (x: ReforgeBonus, y: ReforgeBonus) =>
    x.type - y.type || x.value - y.value;
  const left = [...a].sort(order);
  const right = [...b].sort(order);
  return left.every(
    (bonus, i) =>
      bonus.type === right[i].type && bonus.value === right[i].value,
  );
};

const withItemBonuses = (
  item: InventoryItem,
  bonuses: ReforgeBonus[],
): InventoryItem => {
  const updated: any = { ...item };
  for (let i = 1; i <= 10; i++) {
    delete updated[`bonus${i}Type`];
    delete updated[`bonus${i}`];
  }
  bonuses.forEach((bonus, i) => {
    updated[`bonus${i + 1}Type`] = bonus.type;
    updated[`bonus${i + 1}`] = bonus.value;
  });
  return updated;
};

/** The RGB of a slot's item tint: cyan for a unique item, which outranks
 *  purple for a reforged one, or null for no tint. */
const getItemTintRgb = (item: InventoryItem | null | undefined) =>
  item?.unique ? "34,211,238" : isReforgedItem(item) ? "168,85,247" : null;

/** Puts a reforged item back to the item it was made from. */
const restoreReforgedItem = (
  item: InventoryItem,
  base: ReforgeBase,
): InventoryItem => {
  const restored = withItemBonuses(item, base.bonuses);
  restored.id_nb = base.id_nb ?? restored.id_nb;
  restored.name = base.name ?? restored.name;
  restored.utility = base.utility;
  delete restored.reforgeBase;
  if (base.reforged) restored.reforged = true;
  else delete restored.reforged;
  return restored;
};

/** Gives `item` the reforged `lines`, or puts it back to its original stats
 *  when the lines match what it started with. Once edited here, an item is no
 *  longer the copy a keep forge made, so it loses that flag. */
const applyReforgedLines = (
  item: InventoryItem,
  base: ReforgeBase,
  lines: ReforgeBonus[],
): InventoryItem => {
  const bonuses = [...lines, ...getKeptReforgeLines(base.bonuses)];
  if (sameBonuses(bonuses, readItemBonuses(item))) return item;
  if (sameBonuses(lines, getReforgeLines(base.bonuses)))
    return item.reforgeBase ? restoreReforgedItem(item, base) : item;
  const reforged = withItemBonuses(item, bonuses);
  reforged.name = getReforgedItemName(base.name ?? item.name);
  reforged.utility = Math.round(getReforgeLinesUtility(lines) * 100) / 100;
  reforged.reforgeBase = base;
  delete reforged.reforged;
  return reforged;
};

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

const getBestMatchingCraftRecipeForItem = (
  item: InventoryItem,
  slot: eInventorySlot,
  level: number,
  realm: number,
): any | null => {
  const lookupLevel = effectiveCraftLevel(level);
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
      getItemConLevel(a.item?.level, lookupLevel) !== "daoc-purple" ? 1 : 0;
    const bWearable =
      getItemConLevel(b.item?.level, lookupLevel) !== "daoc-purple" ? 1 : 0;
    if (aWearable !== bWearable) return bWearable - aWearable;
    return (b.item?.level ?? 0) - (a.item?.level ?? 0);
  });

  return candidates[0];
};

/** For a weapon slot with exactly one usable type (a Shaman's hammer-only
 *  right hand), returns it so an empty slot can default straight to it
 *  instead of leaving the Type dropdown on "—". Armor slots always have a
 *  default already via getDefaultArmorTypeForSlot, so this is weapon-only. */
const getDefaultWeaponTypeForSlot = (
  slot: eInventorySlot,
  classId: number,
): { objectType: number; variantKey: string } => {
  const realm = getRealmForClass(classId);
  const choices = getCraftTypeOptionsForSlot(slot, realm, classId).filter(
    (o) => o.objectType > 0,
  );
  return choices.length === 1
    ? { objectType: choices[0].objectType, variantKey: choices[0].variantKey }
    : { objectType: 0, variantKey: "" };
};

function TemplateBuilder({ viewRequest }: TemplateBuilderProps = {}) {
  const { iconVersion } = useIconVersion();
  const [view, setView] = useState<ViewState>(
    () => parseRequestedView(viewRequest) ?? "select_class",
  );
  // The view showing now, for replies that arrive after the render they began in.
  const viewRef = useRef(view);
  viewRef.current = view;
  const handledViewTokenRef = useRef(viewRequest?.token);

  useEffect(() => {
    const token = viewRequest?.token;
    if (token == null || token === handledViewTokenRef.current) return;
    handledViewTokenRef.current = token;
    const requested = parseRequestedView(viewRequest);
    if (requested) setView(requested);
  }, [viewRequest]);
  const [builderClassId, setBuilderClassId] = useState<number>(0);
  // Which hands the class can actually fill — a Bonedancer's class table has
  // no entry for Right/Left/Distance, so those weapon slots hide entirely.
  const classWeaponSlots = useMemo(
    () => getClassWeaponSlots(builderClassId),
    [builderClassId],
  );
  const classCanUseWeaponSlot = (slot: eInventorySlot): boolean =>
    !WEAPON_SLOT_SET.has(slot) ||
    !classWeaponSlots ||
    classWeaponSlots.has(slot);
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
      if (next === prev) return prev;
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
      const effects = buildSlotEffects(item, reforgeMode);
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
      setCraftQuality(clampCraftQualityTier(item.quality));
      setCraftEffects(effects);
    } else {
      setIsEditingDropItem(false);
      setCraftItemName("");
      if (ARMOR_SLOT_SET.has(slot)) {
        setCraftArmorType(getDefaultArmorTypeForSlot(slot, builderClassId));
        setCraftRecipeVariantKey("");
      } else {
        const defaultType = getDefaultWeaponTypeForSlot(slot, builderClassId);
        setCraftArmorType(defaultType.objectType);
        setCraftRecipeVariantKey(defaultType.variantKey);
      }
      setCraftProcType("");
      setCraftProcValue(undefined);
      setCraftChargeType("");
      setCraftChargeValue(undefined);
      setCraftQuality(defaultCraftQuality);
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
  const availableWeaponSets = useMemo(() => {
    const sets: ("dual" | "twohand" | "ranged")[] = [];
    if (
      classCanUseWeaponSlot(eInventorySlot.RightHandWeapon) ||
      classCanUseWeaponSlot(eInventorySlot.LeftHandWeapon)
    ) {
      sets.push("dual");
    }
    if (classCanUseWeaponSlot(eInventorySlot.TwoHandWeapon)) {
      sets.push("twohand");
    }
    if (classCanUseWeaponSlot(eInventorySlot.DistanceWeapon)) {
      sets.push("ranged");
    }
    return sets;
  }, [classWeaponSlots]);
  useEffect(() => {
    if (
      availableWeaponSets.length > 0 &&
      !availableWeaponSets.includes(activeWeaponSet)
    ) {
      setActiveWeaponSet(availableWeaponSets[0]);
    }
  }, [availableWeaponSets, activeWeaponSet]);
  // User-level preference (not saved with the template) for the quality new
  // crafted items default to. Set from the hamburger menu's Default Quality
  // submenu.
  const [defaultCraftQuality, setDefaultCraftQuality] = useState<number>(() => {
    const stored = Number(
      localStorage.getItem("templateBuilder_defaultQuality"),
    );
    return CRAFT_QUALITY_TIERS.includes(stored) ? stored : 99;
  });
  const [templateLevel, setTemplateLevel] = useState<number>(50);
  const [levelInputStr, setLevelInputStr] = useState<string>("50");

  const [showMenu, setShowMenu] = useState(false);
  const [showQualitySubmenu, setShowQualitySubmenu] = useState(false);
  useEffect(() => {
    if (!showMenu) setShowQualitySubmenu(false);
  }, [showMenu]);
  const [showAutoSpellcraft, setShowAutoSpellcraft] = useState(false);
  const [showSaveModal, setShowSaveModal] = useState(false);
  const [deleteConfirmTemplate, setDeleteConfirmTemplate] =
    useState<Template | null>(null);
  const [templateName, setTemplateName] = useState("");
  const [templates, setTemplates] = useState<Template[]>([]);
  const [templateSearch, setTemplateSearch] = useState("");
  const [templateSort, setTemplateSort] = useState<TemplateSort>("realm");
  const [browseClassId, setBrowseClassId] = useState<number>(0);
  const [loadedTemplateId, setLoadedTemplateId] = useState<string | null>(null);
  // Counts changes of the template open in the builder (load, new, copy,
  // delete). A save records the count when sent; its reply touches the builder
  // only while the count is unchanged. Bumped at once, not on the next render.
  const openSessionRef = useRef(0);
  const beginTemplateSession = () => {
    openSessionRef.current += 1;
  };
  // Saves are numbered as they are sent. A template's card and local class and
  // level are written only by the newest save recorded for it, so a reply that
  // arrives late can't put back older values; a deleted template takes none.
  const saveSeqRef = useRef(0);
  const recordedSaveSeqRef = useRef(new Map<string, number>());
  // Set while a save that creates the open template is in flight, so a second
  // one can't create a duplicate before the first reply gives it an id.
  const creatingTemplateRef = useRef(false);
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
  // Quality of the manually-crafted item (94–100%); auto-bumped up if the
  // chosen bonuses need more than this to fit, never bumped down.
  const [craftQuality, setCraftQuality] = useState<number>(defaultCraftQuality);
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
  // "Setup as Crafted" popup (single slot) — full New Order flow that assigns
  // the built item into the slot instead of placing a server order.
  const [showSetupAsCraftedModal, setShowSetupAsCraftedModal] = useState(false);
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

  // Inventory import — while armed, delving in the Inventory window copies the
  // selection onto the doll instead of only printing it in game.
  const [inventoryImportArmed, setInventoryImportArmed] = useState(false);
  // Reforge mode — database items' stats can be edited, within the keep
  // reforge rules, to match an item reforged in game.
  const [reforgeMode, setReforgeMode] = useState(false);
  const [pendingInventoryImport, setPendingInventoryImport] = useState<
    InventoryItem[] | null
  >(null);

  useEffect(() => {
    publishInventoryImportArmed(inventoryImportArmed);
    if (!inventoryImportArmed) return;
    return () => publishInventoryImportArmed(false);
  }, [inventoryImportArmed]);

  // Inline slot editor (replaces modal)
  const [selectedDollSlot, setSelectedDollSlot] =
    useState<eInventorySlot | null>(null);
  const [hoveredDollSlot, setHoveredDollSlot] = useState<eInventorySlot | null>(
    null,
  );
  // Property hovered in the stat/resist panel — highlights per-slot contribution on the doll
  const [hoveredStatProperty, setHoveredStatProperty] =
    useState<eProperty | null>(null);

  // Item hovered in the standalone Item DB window — used for stat preview
  const [hoveredPreviewItem, setHoveredPreviewItem] =
    useState<InventoryItem | null>(null);

  let { playerInfo } = usePlayerInfo();
  const playerRealm = usePlayerRealm();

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

    // Only on a plain open — a requested destination means the user is heading
    // somewhere else and must not be yanked into a shared template.
    if (view === "select_class") {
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

  // A later open can request a different destination. The window is only
  // hidden, never destroyed, so the payload arrives as an event rather than an
  // initial read.
  useEffect(() => {
    const applyExtraData = (event: Event) => {
      const requested = parseRequestedView((event as CustomEvent).detail);
      if (requested) setView(requested);
    };
    window.addEventListener("btui-window-extra-data", applyExtraData);
    return () =>
      window.removeEventListener("btui-window-extra-data", applyExtraData);
  }, []);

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

  const visibleTemplates = useMemo(() => {
    if (view !== "load_template") return templates;

    const query = templateSearch.trim().toLowerCase();
    const savedAt = new Map<string, number>();
    const matches: Template[] = [];
    for (const t of templates) {
      if (
        query &&
        !t.name.toLowerCase().includes(query) &&
        !t.description?.toLowerCase().includes(query) &&
        !getCharacterClassName(t.classId).toLowerCase().includes(query)
      )
        continue;
      matches.push(t);
      const time = t.lastTimeRowUpdated
        ? parseUtcDate(t.lastTimeRowUpdated).getTime()
        : 0;
      savedAt.set(t.id, Number.isNaN(time) ? 0 : time);
    }

    const realmRank = (classId: number) => {
      const realm = getRealmForClass(classId);
      if (realm === 0) return 4;
      return realm === playerRealm ? 0 : realm;
    };
    const byRecent = (a: Template, b: Template) =>
      savedAt.get(b.id)! - savedAt.get(a.id)!;
    const byName = (a: Template, b: Template) =>
      a.name.localeCompare(b.name, undefined, { sensitivity: "base" });
    const byClass = (a: Template, b: Template) =>
      getCharacterClassName(a.classId).localeCompare(
        getCharacterClassName(b.classId),
      );

    const compare: Record<TemplateSort, (a: Template, b: Template) => number> =
      {
        realm: (a, b) =>
          realmRank(a.classId) - realmRank(b.classId) || byRecent(a, b),
        recent: byRecent,
        oldest: (a, b) => byRecent(b, a),
        name: (a, b) => byName(a, b) || byRecent(a, b),
        class: (a, b) => byClass(a, b) || byRecent(a, b),
        level: (a, b) => (b.level ?? 0) - (a.level ?? 0) || byRecent(a, b),
      };
    return matches.sort(compare[templateSort]);
  }, [view, templates, templateSearch, templateSort, playerRealm]);

  /** Brings everything in line with a successful save. The saved template's
   *  card and local class and level are updated whatever the player is doing
   *  now. The builder (id, link, items, public switch) follows only if the
   *  template open when the save was sent is still open. Returns whether it
   *  did. */
  const recordSavedTemplate = (
    result: Awaited<ReturnType<typeof saveTemplate>>,
    save: TemplateSave,
  ) => {
    const { sentItems, classId, level } = save;
    const savedId = result.templateId || save.sentId;
    const savedPublic = result.isPublic ?? save.sentPublic;
    if (savedId && save.seq > (recordedSaveSeqRef.current.get(savedId) ?? 0)) {
      recordedSaveSeqRef.current.set(savedId, save.seq);
      saveLocalMeta(savedId, save.savedClassId, level);
      setTemplates((prev) =>
        prev.map((t) =>
          t.id === savedId
            ? {
                ...t,
                isPublic: savedPublic,
                items: result.savedItems ?? sentItems,
                lastTimeRowUpdated:
                  result.lastTimeRowUpdated ?? t.lastTimeRowUpdated,
              }
            : t,
        ),
      );
    }

    if (openSessionRef.current !== save.session) return false;

    lastSavedItemsRef.current = JSON.stringify({
      items: sentItems,
      classId,
      level,
    });
    if (result.lastTimeRowUpdated) {
      try {
        setLastAutoSave(parseUtcDate(result.lastTimeRowUpdated));
      } catch {
        /* ignore */
      }
    }
    if (result.templateId && result.templateId !== save.sentId) {
      setLoadedTemplateId(result.templateId);
      setTemplateLink(result.templateId);
    }
    // Only a save that asked to be public can have been kept private.
    if (save.sentPublic && !savedPublic) setTemplateIsPublic(false);
    // Show the template exactly as the server saved it.
    if (result.savedItems) replaceItems(result.savedItems, classId, level);
    return true;
  };

  /** Sends a save, recording it so its reply can tell whether it still
   *  applies. `items`, `classId` and `level` are what the builder will show for
   *  this template; the class saved falls back to the player's own. Empty slots
   *  are left out by saveTemplate, which the server treats as cleared. */
  const sendTemplateSave = async (spec: {
    name: string;
    items: Record<string, InventoryItem | null>;
    classId: number;
    level: number;
    description: string | undefined;
    sentId: string | null | undefined;
    isPublic: boolean;
    sourceId?: string;
  }) => {
    saveSeqRef.current += 1;
    const save: TemplateSave = {
      seq: saveSeqRef.current,
      sentItems: spec.items,
      classId: spec.classId,
      savedClassId: spec.classId || playerInfo?.classId || 0,
      level: spec.level,
      sentId: spec.sentId,
      sentPublic: spec.isPublic,
      session: openSessionRef.current,
    };
    const result = await saveTemplateWithWarnings(
      spec.name,
      spec.items,
      save.savedClassId,
      spec.sentId || undefined,
      spec.level,
      spec.description,
      spec.isPublic,
      spec.sourceId,
    );
    if (result.templateMissing) detachDeletedTemplate(save);
    return { save, result };
  };

  /** The template a save was sent for has been deleted, perhaps from another
   *  window. If it is still open, the build stays on screen as a new, unsaved
   *  template, so the player can save it again rather than lose it. */
  const detachDeletedTemplate = (save: TemplateSave) => {
    if (save.sentId) {
      recordedSaveSeqRef.current.set(save.sentId, Number.POSITIVE_INFINITY);
      clearLocalMeta(save.sentId);
      const deletedId = save.sentId;
      setTemplates((prev) => prev.filter((t) => t.id !== deletedId));
    }
    if (openSessionRef.current !== save.session) return;
    beginTemplateSession();
    setLoadedTemplateId(null);
    setIsTemplateOwner(true);
    setTemplateIsPublic(false);
    setTemplateLink(null);
    notify.warning(
      "This template was deleted, so your build is no longer saved. Save it to keep it as a new template.",
    );
  };

  /** Points the page link at a saved template, or at none, so a reload
   *  restores what is open. */
  const setTemplateLink = (templateId: string | null) => {
    const url = new URL(window.location.href);
    if (templateId) url.searchParams.set("templateId", templateId);
    else url.searchParams.delete("templateId");
    window.history.replaceState({}, "", url.toString());
  };

  /** Saves the template open in the builder. */
  const sendOpenTemplate = (isPublic: boolean) =>
    sendTemplateSave({
      name: templateName,
      items,
      classId: builderClassId,
      level: templateLevel,
      description: templateDescription,
      sentId: loadedTemplateId,
      isPublic,
    });

  /** Replaces the items with ones that count as saved: no undo history, and
   *  the slot editor closed, so nothing can bring back what was replaced. */
  const replaceItems = (
    next: Record<string, InventoryItem | null>,
    classId: number,
    level: number,
  ) => {
    setItems(next);
    itemsHistoryRef.current = [];
    itemsFutureRef.current = [];
    setCanUndo(false);
    setCanRedo(false);
    setSelectedDollSlot(null);
    lastSavedItemsRef.current = JSON.stringify({ items: next, classId, level });
  };

  /** Opens a template in the builder in place of whatever was open, starting
   *  a new session. `id` is null for one not saved yet. */
  const openInBuilder = (open: {
    id: string | null;
    items: Record<string, InventoryItem | null>;
    classId: number;
    level: number;
    name: string;
    description: string;
    isPublic: boolean;
    isOwner: boolean;
    savedAt: Date | null;
  }) => {
    beginTemplateSession();
    replaceItems(open.items, open.classId, open.level);
    setBuilderClassId(open.classId);
    setTemplateLevel(open.level);
    setLevelInputStr(String(open.level));
    setLoadedTemplateId(open.id);
    setIsTemplateOwner(open.isOwner);
    setTemplateName(open.name);
    setTemplateDescription(open.description);
    setTemplateIsPublic(open.isPublic);
    setLastAutoSave(open.savedAt);
    setTemplateLink(open.id);
  };

  /** Copies another player's template from a list into a new private one the
   *  player owns, and opens it in the builder at the copy's class and level. */
  const cloneTemplateFromList = async (template: Template) => {
    const cloneName = template.name + " (Clone)";
    openInBuilder({
      id: null,
      items: template.items,
      classId: template.classId,
      level: template.level ?? 50,
      name: cloneName,
      description: template.description ?? "",
      isPublic: false,
      isOwner: true,
      savedAt: null,
    });
    setView("builder");
    try {
      const { save, result } = await sendTemplateSave({
        name: cloneName,
        items: template.items,
        classId: template.classId,
        level: template.level ?? 50,
        description: template.description ?? undefined,
        sentId: undefined,
        isPublic: false,
        sourceId: template.id,
      });
      if (result.success) adoptSavedClone(result, save);
    } catch (e) {
      console.error(e);
    }
  };

  /** After a copy is saved, carry on editing it as a private template the
   *  player owns. `cloneName` is given when the builder still shows the
   *  source's name; a list copy already shows its own, which the player may
   *  have renamed while it saved. */
  const adoptSavedClone = (
    result: Awaited<ReturnType<typeof saveTemplate>>,
    save: TemplateSave,
    cloneName?: string,
  ) => {
    if (!recordSavedTemplate(result, save)) return;
    // The copy is now the open template, so earlier saves of its source can't
    // reach it.
    beginTemplateSession();
    setIsTemplateOwner(true);
    setTemplateIsPublic(false);
    if (cloneName !== undefined) setTemplateName(cloneName);
    // Other lists don't hold the copy, and this one reloads when opened.
    if (viewRef.current === "load_template") void handleLoadTemplates();
  };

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
    try {
      const { save, result } = await sendOpenTemplate(isPublicToSave);
      if (result.success) recordSavedTemplate(result, save);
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
      const priceMap = await fetchIngredientPrices(skills, playerInfo?.realm);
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
    const creating = !loadedTemplateId;
    if (creating) {
      if (creatingTemplateRef.current) return;
      creatingTemplateRef.current = true;
    }
    if (templateIsPublic && !isPublicToSave) setTemplateIsPublic(false);

    try {
      const { save, result } = await sendOpenTemplate(isPublicToSave);
      if (result.success) {
        toast.success("Template saved!");
        setShowSaveModal(false);
        recordSavedTemplate(result, save);
      } else {
        toast.error(result.error || "Failed to save template");
      }
    } catch (e) {
      console.error(e);
      toast.error("Failed to save template");
    } finally {
      if (creating) creatingTemplateRef.current = false;
    }
  };

  // Persist a public/private change for a saved template (works from a card or
  // the builder header). Only owners can call this; making a template public
  // requires it to have at least MIN_ITEMS_TO_PUBLISH items.
  const setTemplatePublic = async (template: Template, next: boolean) => {
    // The open template is saved from the builder, so its unsaved edits are
    // kept rather than replaced by the list's copy.
    if (loadedTemplateId === template.id) {
      await toggleCurrentTemplatePublic(next);
      return;
    }
    if (next && countTemplateItems(template.items) < MIN_ITEMS_TO_PUBLISH) {
      toast.error(
        `A template needs at least ${MIN_ITEMS_TO_PUBLISH} items to be made public.`,
      );
      return;
    }
    try {
      const result = await saveTemplateWithWarnings(
        template.name,
        template.items,
        template.classId,
        template.id,
        template.level,
        template.description ?? undefined,
        next,
      );
      if (result.success) {
        const savedPublic = result.isPublic ?? next;
        setTemplates((prev) =>
          prev.map((t) =>
            t.id === template.id
              ? {
                  ...t,
                  isPublic: savedPublic,
                  items: result.savedItems ?? t.items,
                }
              : t,
          ),
        );
        if (savedPublic === next)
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
    const session = openSessionRef.current;
    const revert = () => {
      if (openSessionRef.current === session) setTemplateIsPublic(!next);
    };
    try {
      const { save, result } = await sendOpenTemplate(next);
      if (result.success) {
        recordSavedTemplate(result, save);
      } else {
        toast.error(result.error || "Failed to update template");
        revert();
      }
    } catch (e) {
      console.error(e);
      toast.error("Failed to update template");
      revert();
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
    const wasOpen = loadedTemplateId === template.id;
    const session = openSessionRef.current;
    try {
      const result = await deleteTemplate(template.id);
      if (result.success) {
        clearLocalMeta(template.id);
        // No later save reply may write this template's card or local meta.
        recordedSaveSeqRef.current.set(template.id, Number.POSITIVE_INFINITY);
        setTemplates((prev) => prev.filter((t) => t.id !== template.id));
        toast.success(`"${template.name}" deleted`);
        // If the deleted template is still the one open in the builder, reset
        if (wasOpen && openSessionRef.current === session) {
          openInBuilder({
            id: null,
            items: {},
            classId: builderClassId,
            level: templateLevel,
            name: "",
            description: "",
            isPublic: false,
            isOwner: true,
            savedAt: null,
          });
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
    // Prefer localStorage override — server doesn't update classId/level on existing rows
    const localMeta = template.id ? loadLocalMeta(template.id) : {};
    // Show last-saved time from the database field
    let savedAt: Date | null = null;
    if (template.lastTimeRowUpdated) {
      try {
        savedAt = parseUtcDate(template.lastTimeRowUpdated);
      } catch {
        /* ignore */
      }
    }
    openInBuilder({
      id: template.id || null,
      items: template.items,
      classId: localMeta.classId ?? template.classId,
      level: localMeta.level ?? template.level ?? 50,
      name: template.name,
      description: template.description ?? "",
      isPublic: template.isPublic ?? false,
      isOwner: template.isOwner,
      savedAt,
    });
    toast.success(`Loaded template: ${template.name}`);
    setView("builder");
  };

  const loadTemplate = async (template: Template) => {
    // Choosing a template leaves the open one, and anything opened while this
    // one loads takes its place.
    beginTemplateSession();
    const session = openSessionRef.current;
    let loaded = template;
    // Always fetch fresh data from server so we get the last saved state
    if (template.id) {
      try {
        const result = await getTemplateById(template.id);
        if (result.success && result.template) loaded = result.template;
      } catch (e) {
        console.error(e);
      }
    }
    if (openSessionRef.current === session) applyTemplate(loaded);
  };

  const handleCloneTemplate = async () => {
    if (!templateName.trim()) {
      toast.error("Please enter a name for the cloned template");
      return;
    }

    const cloneName = templateName + " (Clone)";
    try {
      const { save, result } = await sendTemplateSave({
        name: cloneName,
        items,
        classId: builderClassId,
        level: templateLevel,
        description: templateDescription,
        sentId: undefined,
        isPublic: false,
        sourceId: loadedTemplateId ?? undefined,
      });
      if (result.success) {
        toast.success("Template cloned successfully!");
        // Carry on editing the copy, so later saves update it rather than
        // creating yet another template.
        adoptSavedClone(result, save, cloneName);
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
    // A chatlog is only text, so the keep forge's "Reforged" name is the one
    // sign the item was reforged.
    item.reforged = /^reforged /i.test(itemName.trim());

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

  // ── Inventory import ─────────────────────────────────────────────────────────

  // The doll slot a delved item belongs in. Rings and bracers accept either
  // side, so a pair fills both; every other slot holds one item, and a second
  // candidate for it overwrites the first.
  const resolveImportSlot = (
    item: InventoryItem,
    claimed: Set<eInventorySlot>,
    preferredSlot: eInventorySlot | null,
  ): eInventorySlot | null => {
    const candidates = getEquipCompareSlots(item).filter(
      (slot) =>
        TEMPLATE_EQUIPMENT_SLOTS.has(slot) &&
        !disabledSlots.has(slot) &&
        isItemValidForSlot(item, slot),
    );
    if (candidates.length === 0) return null;
    if (
      preferredSlot !== null &&
      candidates.includes(preferredSlot) &&
      !claimed.has(preferredSlot)
    ) {
      return preferredSlot;
    }
    return (
      candidates.find((slot) => !claimed.has(slot)) ??
      candidates[candidates.length - 1]
    );
  };

  const importInventoryItems = (candidates: InventoryItem[]) => {
    const templateRealm = getRealmForClass(builderClassId);
    const claimed = new Set<eInventorySlot>();
    const imported: Record<string, InventoryItem> = {};

    for (const item of candidates) {
      const itemRealm = getItemRealm(item);
      if (templateRealm > 0 && itemRealm > 0 && itemRealm !== templateRealm) {
        continue;
      }
      const slot = resolveImportSlot(item, claimed, selectedDollSlot);
      if (slot === null) continue;
      claimed.add(slot);
      imported[slot] = item;
    }

    const importedCount = Object.keys(imported).length;
    if (importedCount === 0) {
      notify.error("None of the selected items fit this template.");
      return;
    }

    const next = { ...items, ...imported };
    setItemsWithHistory(next);
    if (selectedDollSlot !== null && imported[selectedDollSlot]) {
      syncEditorFromSlot(selectedDollSlot, next);
    }

    const skipped = candidates.length - importedCount;
    if (skipped > 0) {
      notify.info(
        `Imported ${importedCount} item${importedCount === 1 ? "" : "s"} — ` +
          `skipped ${skipped} (wrong realm, wrong type, or no free slot).`,
      );
    }
  };

  // Items delved in the Inventory window. Only equipable pieces can go on the
  // doll; a multi-item selection is confirmed before it overwrites slots.
  useInventoryDelveHandoff((delved) => {
    if (!inventoryImportArmed || selectedDollSlot === null) return;
    const equipable = delved.filter(isEquipableItem);
    if (equipable.length === 0) {
      notify.error("No equipable items in the inventory selection.");
      return;
    }
    if (equipable.length === 1) {
      importInventoryItems(equipable);
      return;
    }
    setPendingInventoryImport(equipable);
  });

  // ─────────────────────────────────────────────────────────────────────────────

  const handleOpenSearch = (slot: eInventorySlot) => {
    setSelectedSlot(slot);
    selectedSlotRef.current = slot;
    const templateRealm = getRealmForClass(builderClassId);
    // The filter travels as extraData; every windowed host delivers it to the
    // Item DB window before it is shown.
    if (!isBTUIRuntime) {
      // Browser mode has no second window, so the Item DB renders inline.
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

  // Item picked in the standalone Item Database window
  useItemDbSelection((item) => {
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
  useItemDbHoveredItem(setHoveredPreviewItem);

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

  // A database item's stats are fixed unless it is being reforged, and a
  // reforge only works with the lines it can keep — up to as many as it had.
  const buildSlotEffects = (
    item: InventoryItem,
    reforging: boolean,
  ): CraftEffect[] => {
    const reforgeBase = reforging ? getItemReforgeBase(item) : null;
    const bonuses = readItemBonuses(item);
    const rows = reforgeBase ? getReforgeLines(bonuses) : bonuses;
    const now = Date.now();
    const effects: CraftEffect[] = rows.map((bonus, i) => ({
      id: now + i + 1,
      type: getEffectTypeFromBonusType(bonus.type),
      effect: bonus.type,
      value: bonus.value,
    }));
    const maxRows = reforgeBase
      ? getReforgeLines(reforgeBase.bonuses).length
      : isDatabaseItem(item)
        ? effects.length
        : 4;
    if (effects.length === 0 || effects.length < maxRows)
      effects.push({ id: now, type: "", effect: 0, value: 0 });
    return effects;
  };

  const handleToggleReforge = () => {
    const reforging = !reforgeMode;
    setReforgeMode(reforging);
    const item = selectedDollSlot !== null ? items[selectedDollSlot] : null;
    if (item && isDatabaseItem(item))
      setCraftEffects(buildSlotEffects(item, reforging));
  };

  const handleResetReforge = () => {
    if (selectedDollSlot === null) return;
    const item = items[selectedDollSlot];
    const base = item?.reforgeBase;
    if (!item || !base) return;
    const restored = restoreReforgedItem(item, base);
    setItemsWithHistory((prev) => ({ ...prev, [selectedDollSlot]: restored }));
    setCraftEffects(buildSlotEffects(restored, reforgeMode));
  };

  // Reforge state for the item open in the slot editor. A database item that
  // isn't being reforged keeps the stats it dropped with.
  const editorItem = selectedDollSlot !== null ? items[selectedDollSlot] : null;
  const editorCanReforge = getItemReforgeBase(editorItem) !== null;
  const editorReforgeBase = reforgeMode ? getItemReforgeBase(editorItem) : null;
  const editorStatsLocked =
    !!editorItem && isDatabaseItem(editorItem) && !editorReforgeBase;

  /** Holds the row just edited to what the reforge rules leave room for. */
  const limitReforgeRow = (
    effects: CraftEffect[],
    rowId: number,
  ): CraftEffect[] => {
    if (!editorReforgeBase) return effects;
    const row = effects.find((e) => e.id === rowId);
    if (!row?.effect) return effects;
    const max = getReforgeLineMax(
      editorReforgeBase,
      row.effect,
      editorReforgeBase.level ?? editorItem?.level,
      effectsToBonuses(effects.filter((e) => e.id !== rowId)),
    );
    const value = Math.min(max, Math.max(0, row.value));
    return value !== row.value
      ? effects.map((e) => (e.id === rowId ? { ...e, value } : e))
      : effects;
  };

  // The recipe the inline slot editor forges from — it decides the piece's
  // model, stats and, through its item level, how much imbue the piece holds.
  const craftSelectedRecipe = useMemo(
    () =>
      craftSlot !== null && craftArmorType > 0
        ? getBestCraftRecipeForSelection(
            craftArmorType,
            craftRecipeVariantKey,
            craftSlot,
            templateLevel,
            getRealmForClass(builderClassId),
          )
        : null,
    [
      craftSlot,
      craftArmorType,
      craftRecipeVariantKey,
      templateLevel,
      builderClassId,
    ],
  );

  // Imbue capacity scales with item level, so a template below 50 forges lower
  // level pieces that hold proportionally less. Falls back to the tier the
  // template would forge for the slot when no type is picked yet.
  const craftPieceLevel =
    craftSelectedRecipe?.item?.level ??
    (craftSlot !== null
      ? getCraftPieceLevelForSlot(
          craftSlot,
          templateLevel,
          getRealmForClass(builderClassId),
          getDefaultArmorTypeForSlot(craftSlot, builderClassId),
        )
      : effectiveCraftLevel(templateLevel));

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
      const slotItem = items[craftSlot];
      if (slotItem && isDatabaseItem(slotItem)) {
        if (!reforgeMode) return;
        setItemsWithHistory((prev) => {
          const existing = prev[craftSlot];
          const base = getItemReforgeBase(existing);
          if (!existing || !base) return prev;
          const updated = applyReforgedLines(
            existing,
            base,
            effectsToBonuses(craftEffects),
          );
          return updated === existing
            ? prev
            : { ...prev, [craftSlot]: updated };
        });
        return;
      }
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
    const selectedRecipe = craftSelectedRecipe;
    craftedItem.model =
      selectedRecipe?.item?.model ?? getDefaultSlotModel(craftSlot);
    craftedItem.level = craftPieceLevel;
    // The player's chosen quality is a floor — it's bumped up (never down) if
    // the bonuses picked need more room than it holds. Only armor and weapons
    // are spellcrafted, so only their quality answers to imbue.
    const effectImbue = isCraftableEquipmentSlot(craftSlot)
      ? totalImbueCost(
          craftEffects
            .filter((e) => e.effect && e.value)
            .map((e) => gemCost(e.effect, e.value)),
        )
      : 0;
    const requiredQuality =
      effectImbue > 0 ? getMinCraftQuality(effectImbue, craftPieceLevel) : null;
    const effectiveQuality = Math.max(
      craftQuality,
      requiredQuality ?? craftQuality,
    );
    craftedItem.quality = effectiveQuality;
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
    if (effectiveQuality !== craftQuality) {
      // Item is already built with the bumped quality above; suppress the
      // rebuild this state change would otherwise trigger so it doesn't push
      // a duplicate, identical entry onto the undo stack.
      suppressAutoApplyRef.current = true;
      setCraftQuality(effectiveQuality);
    }
  }, [
    craftItemName,
    craftEffects,
    craftArmorType,
    craftSelectedRecipe,
    craftPieceLevel,
    craftProcType,
    craftProcValue,
    craftChargeType,
    craftChargeValue,
    craftQuality,
    craftSlot,
    selectedDollSlot,
    isEditingDropItem,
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
      const existingEffects = buildSlotEffects(existingItem, reforgeMode);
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
      setCraftQuality(clampCraftQualityTier(existingItem.quality));
      setCraftEffects(existingEffects);
    } else {
      setIsEditingDropItem(false);
      setCraftItemName("");
      if (ARMOR_SLOT_SET.has(slot)) {
        setCraftArmorType(getDefaultArmorTypeForSlot(slot, builderClassId));
        setCraftRecipeVariantKey("");
      } else {
        const defaultType = getDefaultWeaponTypeForSlot(slot, builderClassId);
        setCraftArmorType(defaultType.objectType);
        setCraftRecipeVariantKey(defaultType.variantKey);
      }
      setCraftProcType("");
      setCraftProcValue(undefined);
      setCraftChargeType("");
      setCraftChargeValue(undefined);
      setCraftQuality(defaultCraftQuality);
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
      setCraftArmorType(getDefaultArmorTypeForSlot(slot, builderClassId));
      setCraftRecipeVariantKey("");
      setCraftEffects([{ id: Date.now(), type: "", effect: 0, value: 0 }]);
    }

    setShowCraftModal(true);
  };

  // Jewelry takes no gems, so the gem rules — four gem slots, gem-sized values,
  // an imbue budget — only bind armor and weapons.
  const craftSlotIsSpellcrafted =
    craftSlot !== null && isCraftableEquipmentSlot(craftSlot);
  const craftMaxEffectRows = craftSlotIsSpellcrafted ? 4 : 10;

  const handleAddEffect = () => {
    // Don't add if already have a trailing empty row
    const lastEffect = craftEffects[craftEffects.length - 1];
    if (lastEffect && !lastEffect.type) return;
    if (craftEffects.length < craftMaxEffectRows) {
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
      return limitReforgeRow(updated, id);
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

  // Imbue capacity for the inline slot editor's crafted item — the level and
  // quality of the piece actually in the slot, not an assumed level 51 / 100%.
  const craftImbueCapacity = useMemo(
    () => maxImbue(craftPieceLevel, craftQuality) + CRAFT_OVERCHARGE_MAX,
    [craftPieceLevel, craftQuality],
  );

  // Per-effect contribution display follows the same weighting as total imbue:
  // one highest-cost effect at full value, all others at half value.
  const craftImbueByEffectId = useMemo(
    () => getImbueByEffectId(craftEffects),
    [craftEffects],
  );

  // Why the forged piece couldn't be spellcrafted, or null when it can be.
  // Level 51, quality 100 — the only grade used for crafted items here.
  const craftGemError = useMemo(
    () =>
      craftSlotIsSpellcrafted
        ? validateCraftEffects(craftEffects, 51, 100)
        : null,
    [craftEffects, craftSlotIsSpellcrafted],
  );

  // Check if craft form is valid
  const isCraftValid = useMemo(() => {
    if (!craftItemName.trim()) return false;
    if (craftGemError) return false;
    return craftEffects.every((e) => e.type && e.effect && e.value > 0);
  }, [craftItemName, craftEffects, craftGemError]);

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
  // for those slots. Which class that is comes from the class weapon table, the
  // same source the slot list itself is filtered by.
  const isInstrumentSlot = (slot: eInventorySlot | null): boolean =>
    slot !== null &&
    (getClassWeaponObjectTypes(builderClassId, slot)?.has(
      eObjectType.Instrument,
    ) ??
      false);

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
      if (
        item.object_type === eObjectType.Shield &&
        builderClassId &&
        !(
          getClassShieldSizes(builderClassId)?.has(
            // Item DB rows carry the shield size in damage_type
            item.type_damage || item.damage_type || 0,
          ) ??
          true
        )
      )
        return false;
    } else if (
      expectedItemType !== null &&
      !getEquipCompareSlots(item).includes(expectedItemType)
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

  // The pickers narrow their bonuses to a class. An unset template falls back to
  // whoever is playing, so browsing spellcraft without a class picked still only
  // offers skills the player can actually train.
  const effectClassId = builderClassId || playerInfo?.classId || 0;

  const getScGems = (bonusType: number) =>
    getScGemsForRealm(bonusType, getRealmForClass(effectClassId));

  const getEffectsForCurrentRealm = (
    type: string,
  ): { value: number; label: string }[] =>
    getEffectsForClassRealm(type, effectClassId);

  // A spellcrafted piece takes one gem per bonus, so a bonus another row already
  // holds is off this row's list — the row keeps its own pick. Drop items aren't
  // spellcrafted and keep the full realm list, class skills first.
  // A reforge, like a spellcraft, keeps one line per bonus, and only offers
  // the bonuses the keep forge accepts on this item.
  const getRowEffectOptions = (
    row: CraftEffect,
    crafted: boolean,
  ): { value: number; label: string }[] => {
    if (editorReforgeBase) {
      const used = getUsedBonusTypes(craftEffects, row.id);
      return getClassFirstEffects(row.type, effectClassId).filter(
        (o) =>
          o.value === row.effect ||
          (!used.has(o.value) && canReforgeLineTo(editorReforgeBase, o.value)),
      );
    }
    if (!crafted) return getClassFirstEffects(row.type, effectClassId);
    const options = getEffectsForCurrentRealm(row.type);
    const used = getUsedBonusTypes(craftEffects, row.id);
    return options.filter((o) => o.value === row.effect || !used.has(o.value));
  };

  // A category with nothing left to offer — "H.P." once another row holds it —
  // drops off the type list rather than leaving a row that can't be filled in.
  const getRowTypeOptions = (row: CraftEffect, crafted: boolean) => {
    if (editorReforgeBase)
      return EFFECT_TYPES.filter(
        (t) =>
          t.value === row.type ||
          getRowEffectOptions({ ...row, type: t.value, effect: 0 }, crafted)
            .length > 0,
      );
    if (!crafted) return EFFECT_TYPES;
    const used = getUsedBonusTypes(craftEffects, row.id);
    return EFFECT_TYPES.filter(
      (t) =>
        t.value === row.type ||
        getEffectsForCurrentRealm(t.value).some((o) => !used.has(o.value)),
    );
  };

  // ── Auto Spellcraft clear slots ─────────────────────────────────────────
  // Only the spellcraft comes off. The piece itself — its name, type, quality
  // and procs — is what the player already decided on, so it stays put.
  const handleAutoSpellcraftClearSlots = (slots: eInventorySlot[]) => {
    setItemsWithHistory((prev) => {
      const next = { ...prev };
      for (const slot of slots) {
        const existing = next[slot];
        if (!existing) continue;
        const stripped: any = { ...existing };
        for (let i = 1; i <= 10; i++) {
          delete stripped[`bonus${i}Type`];
          delete stripped[`bonus${i}`];
        }
        stripped.utility = 0;
        next[slot] = stripped;
      }
      return next;
    });
  };

  // ── Auto Spellcraft apply ────────────────────────────────────────────────
  const handleAutoSpellcraftApply = (scResults: PieceResult[]) => {
    const builderClassInfo = ALL_CLASSES.find((c) => c.id === builderClassId);
    const realm = getRealmForClass(builderClassId);
    setItemsWithHistory((prev) => {
      const next = { ...prev };
      for (const piece of scResults) {
        if (piece.gems.length === 0) continue;
        const slot = piece.slot;
        const existing = prev[slot] as InventoryItem | null | undefined;
        // Gems need a piece to sit in. A slot that was empty gets the one the
        // template would forge for it, so the item reads as a real item.
        const defaults = ARMOR_SLOT_SET.has(slot)
          ? {
              objectType: getDefaultArmorTypeForSlot(slot, builderClassId),
              variantKey: "",
            }
          : getDefaultWeaponTypeForSlot(slot, builderClassId);
        const objectType = existing?.object_type || defaults.objectType;
        const recipe = getBestCraftRecipeForSelection(
          objectType,
          existing ? "" : defaults.variantKey,
          slot,
          templateLevel,
          realm,
        );
        const item = new InventoryItem();
        item.id_nb = `crafted_${slot}`;
        item.objectId = `crafted_${slot}`;
        item.name = existing?.name || recipe?.name || "";
        item.slot = slot;
        item.model =
          existing?.model || recipe?.item?.model || getDefaultSlotModel(slot);
        item.level = piece.level;
        item.quality = piece.quality;
        item.price = 0;
        item.secondsSinceList = 0;
        item.count = 1;
        item.isTradable = false;
        item.object_type =
          objectType ||
          recipe?.item?.object_type ||
          builderClassInfo?.armorType ||
          0;
        item.item_type = existing?.item_type || recipe?.item?.item_type || 0;
        item.hand = existing?.hand || recipe?.item?.hand || 0;
        item.dps_af = existing?.dps_af || recipe?.item?.dps_af || 0;
        item.spd_abs = existing?.spd_abs || recipe?.item?.spd_abs || 0;
        item.damage_type =
          existing?.damage_type || recipe?.item?.damage_type || 0;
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
    const itemTint = getItemTintRgb(item);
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
          {itemTint && (
            <div
              className="absolute inset-0 pointer-events-none"
              style={{
                background: `linear-gradient(to bottom, rgba(${itemTint},0.45), rgba(${itemTint},0.20))`,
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
          <BTTooltip
            tooltip={`Copy to other ${slot === eInventorySlot.LeftRing || slot === eInventorySlot.RightRing ? "Ring" : "Bracer"}`}
          >
            <button
              className="p-1 hover:text-cyan-400 text-neutral-400"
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
          </BTTooltip>
        )}
        <BTTooltip tooltip="Search Item">
          <button
            aria-label="Search Item"
            className="p-1 hover:text-white text-neutral-400"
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
        </BTTooltip>
        <BTTooltip tooltip="Craft Item">
          <button
            aria-label="Craft Item"
            className="p-1 hover:text-amber-400 text-neutral-400"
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
        </BTTooltip>
      </div>
    );

    return item ? (
      <OverlayItemTooltip
        showUnique
        key={slot}
        placement={placement}
        item={item}
        playerLevel={playerInfo?.level || 50}
      >
        {slotContent}
      </OverlayItemTooltip>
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
    tooltipPlacement: "left" | "right" | "top" = "right",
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
    const itemTint = getItemTintRgb(item);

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
        onMouseEnter={() => {
          if (active && !isDisabled) {
            setHoveredDollSlot(slot);
          }
        }}
        onMouseLeave={() => {
          setHoveredDollSlot(null);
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
          {item && !isFromChatlog ? (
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
                  : "opacity-25 group-hover:opacity-40 transition-opacity"
              }`}
            />
          )}
          {/* Imbue fill overlay — tints the icon area up to the imbue used */}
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
          {/* Cyan overlay for unique items, purple for reforged ones */}
          {itemTint && (
            <div
              className="absolute inset-0 pointer-events-none"
              style={{
                background: `linear-gradient(to bottom, rgba(${itemTint},0.40), rgba(${itemTint},0.15))`,
              }}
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

    // The doll used to place this tooltip itself, from the slot's rectangle.
    // The overlay does the same arithmetic against the whole screen instead, so
    // a tooltip on an edge slot is no longer cut off by the window.
    return item ? (
      <OverlayItemTooltip
        showUnique
        placement={tooltipPlacement}
        item={item}
        playerLevel={playerInfo?.level || 50}
      >
        {btn}
      </OverlayItemTooltip>
    ) : (
      btn
    );
  };

  const startNewTemplate = (classId: number, name: string) => {
    urlLoadCancelledRef.current = true; // cancel any in-flight URL-based template load
    // Don't persist yet — a template isn't saved until it has at least
    // MIN_ITEMS_TO_SAVE items. The first save (once enough items are added)
    // creates the row on the server and assigns its id.
    openInBuilder({
      id: null,
      items: {},
      classId,
      level: 50,
      name,
      description: "",
      isPublic: false,
      isOwner: true,
      savedAt: null,
    });
    setAutoSave(false);

    setView("builder");
  };

  const startBrowseByClass = (classId: number) => {
    setBrowseClassId(classId);
    setView("browse_by_class");
  };

  // ── My Orders state (placed craft orders) ────────────────────────────────────────
  const [showNewOrderModal, setShowNewOrderModal] = useState(false);
  const [myPlacedOrders, setMyPlacedOrders] = useState<any[]>([]);
  const [myPlacedOrdersLoading, setMyPlacedOrdersLoading] = useState(false);
  const [cancellingOrderId, setCancellingOrderId] = useState<string | null>(
    null,
  );
  // Accept/decline act on a single bid, so the busy key is order + crafter.
  const [acceptingBidKey, setAcceptingBidKey] = useState<string | null>(null);
  const [decliningBidKey, setDecliningBidKey] = useState<string | null>(null);

  const bidKey = (orderId: string, crafterId?: any) =>
    `${orderId}:${crafterId ?? "all"}`;

  const handleAcceptBid = async (orderId: string, crafterId: any) => {
    setAcceptingBidKey(bidKey(orderId, crafterId));
    try {
      const res = await httpPost("craft/order/acceptPrice", {
        orderId,
        crafterId,
      });
      if (res?.success) {
        notify.success(
          `${res.crafterName ?? "The crafter"} is now crafting this order.`,
        );
      } else {
        notify.error(res?.error ?? "Failed to accept bid");
      }
      // A rejected accept usually means the order moved on without us, so
      // resync either way.
      await fetchMyPlacedOrders();
      emitCraftOrdersChanged();
    } catch (e) {
      console.error("[TemplateBuilder] acceptPrice error", e);
      notify.error("Failed to accept bid");
    } finally {
      setAcceptingBidKey(null);
    }
  };

  // Omitting crafterId declines every bid on the order.
  const handleDeclineBid = async (orderId: string, crafterId?: any) => {
    setDecliningBidKey(bidKey(orderId, crafterId));
    try {
      const res = await httpPost(
        "craft/order/declinePrice",
        crafterId != null ? { orderId, crafterId } : { orderId },
      );
      if (!res?.success) {
        notify.error(res?.error ?? "Failed to decline bid");
      }
      await fetchMyPlacedOrders();
      emitCraftOrdersChanged();
    } catch (e) {
      console.error("[TemplateBuilder] declinePrice error", e);
      notify.error("Failed to decline bid");
    } finally {
      setDecliningBidKey(null);
    }
  };

  const fetchMyPlacedOrders = async () => {
    setMyPlacedOrdersLoading(true);
    try {
      const res = await getMyCraftOrders();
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
      if (!res?.success) {
        notify.error(getCancelOrderErrorMessage(res));
      }
      await fetchMyPlacedOrders();
      emitCraftOrdersChanged();
    } catch (e) {
      console.error("[TemplateBuilder] cancel order error", e);
      notify.error("Failed to cancel order");
    } finally {
      setCancellingOrderId(null);
    }
  };

  useEffect(() => {
    fetchMyPlacedOrders();
  }, []);
  // ── End My Orders ──────────────────────────────────────────────────────────────────

  // ── Sub tabs ───────────────────────────────────────────────────────────────
  const activeTab: BuilderTab =
    view === "load_template"
      ? "my_templates"
      : view === "browse_by_class"
        ? "browse"
        : view === "favourites"
          ? "favourites"
          : view === "my_orders"
            ? "my_orders"
            : view === "builder"
              ? "last_viewed"
              : isBrowseMode
                ? "browse"
                : "create";

  const goToTab = (tab: string) => {
    switch (tab as BuilderTab) {
      case "create":
        setIsBrowseMode(false);
        setView("select_class");
        break;
      case "my_templates":
        setView("load_template");
        break;
      case "browse":
        setIsBrowseMode(true);
        // Returning to a class already browsed skips the picker.
        setView(browseClassId > 0 ? "browse_by_class" : "select_class");
        break;
      case "favourites":
        setView("favourites");
        break;
      case "my_orders":
        setView("my_orders");
        break;
      case "last_viewed":
        setView("builder");
        break;
    }
  };

  // Nothing has been opened in the builder yet, so there is no last view to
  // return to.
  const hasLastViewedTemplate = builderClassId > 0;

  const hasBidsToReview = myPlacedOrders.some(hasReviewableBids);

  // Extra actions trail the tabs rather than lead them — a leading action would
  // push every tab sideways on the one view that has one.
  const renderTabBar = (trailingAction?: React.ReactNode) => (
    <BTTabsN
      bare
      className="template-builder-tabs ml-[-4px] mt-[4px] shrink-0 ysabeauBold"
      value={activeTab}
      onValueChange={goToTab}
      trailingAction={trailingAction}
      tabs={[
        {
          value: "my_orders",
          label: "My Orders",
          title: hasBidsToReview
            ? "My Orders — bids waiting for review"
            : "My Orders",
          badgeReview: hasBidsToReview,
        },
        { value: "create", label: "Create", title: "Create Template" },
        { value: "my_templates", label: "My Templates" },
        { value: "favourites", label: "Favourites" },
        { value: "browse", label: "Browse by Class" },
        {
          value: "last_viewed",
          label: "Last Viewed",
          disabled: !hasLastViewedTemplate,
          title: hasLastViewedTemplate
            ? "Last Viewed Template"
            : "Open or create a template first",
        },
      ]}
    />
  );

  // --- Views ---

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
        playerRealm={playerRealm}
        onClassSelect={handleClassSelect}
        tabBar={renderTabBar()}
      />
    );
  }

  if (view === "load_template") {
    return (
      <>
        <div className="w-full h-full flex flex-col px-4 pt-2 pb-8 relative overflow-y-auto">
          {renderTabBar()}
          <h1 className="ysabeauBold text-lg text-white outlineText mb-2 text-center mt-4">
            My Templates
          </h1>
          <p className="text-neutral-400 text-center text-sm mb-4">
            Your saved builds
          </p>

          <div className="max-w-2xl mx-auto w-full flex flex-col gap-1.5">
            {templates.length > 0 && (
              <div className="flex items-center gap-2 mb-1.5">
                <BTSearchField
                  containerClassName="flex-1"
                  placeholder="Search by name, class or description"
                  value={templateSearch}
                  onChange={(e) => setTemplateSearch(e.target.value)}
                />
                <BTSelect
                  ariaLabel="Sort templates"
                  className="bt-field w-[180px]"
                  value={templateSort}
                  options={TEMPLATE_SORT_OPTIONS}
                  onChange={setTemplateSort}
                />
              </div>
            )}
            {visibleTemplates.length === 0 ? (
              <div className="text-neutral-500 text-center py-12 bg-neutral-900/50 border border-neutral-800">
                {templates.length === 0
                  ? "No saved templates found."
                  : "No templates match your search."}
              </div>
            ) : (
              visibleTemplates.map((t) => (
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
                        <BTTooltip
                          tooltip={
                            !t.isPublic &&
                            countTemplateItems(t.items) < MIN_ITEMS_TO_PUBLISH
                              ? `Needs at least ${MIN_ITEMS_TO_PUBLISH} items to share publicly`
                              : t.isPublic
                                ? "Visible to everyone — click to make private"
                                : "Only you can see this — click to make public"
                          }
                        >
                          <div onClick={(e) => e.stopPropagation()}>
                            <DAoCCheckbox
                              checked={t.isPublic}
                              disabled={
                                !t.isPublic &&
                                countTemplateItems(t.items) <
                                  MIN_ITEMS_TO_PUBLISH
                              }
                              onToggled={(on) => void setTemplatePublic(t, on)}
                            >
                              <span className="text-[13px] text-neutral-400">
                                Public
                              </span>
                            </DAoCCheckbox>
                          </div>
                        </BTTooltip>
                      )}
                      <BTTooltip
                        tooltip={
                          t.isFavourite
                            ? "Remove from favourites"
                            : "Add to favourites"
                        }
                      >
                        <button
                          onClick={(e) => handleToggleFavourite(t, e)}
                          className={`p-1.5 hover:bg-neutral-700 transition-colors ${
                            t.isFavourite
                              ? "text-yellow-400"
                              : "text-neutral-600 hover:text-yellow-400"
                          }`}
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
                      </BTTooltip>
                      {t.isOwner && (
                        <BTTooltip tooltip="Delete template">
                          <button
                            aria-label="Delete template"
                            onClick={(e) => {
                              e.stopPropagation();
                              setDeleteConfirmTemplate(t);
                            }}
                            className="p-1.5 text-neutral-600 hover:text-red-400 hover:bg-neutral-700 transition-colors"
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
                        </BTTooltip>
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
    return (
      <BrowseByClassView
        browseClassId={browseClassId}
        templates={templates}
        tabBar={renderTabBar(
          <BTTextButton
            variant="toolbar"
            height={24}
            onClick={() => {
              setIsBrowseMode(true);
              setView("select_class");
            }}
          >
            Classes
          </BTTextButton>,
        )}
        onLoadTemplate={loadTemplate}
        onCloneTemplate={cloneTemplateFromList}
        onToggleFavourite={handleToggleFavourite}
      />
    );
  }

  if (view === "my_orders") {
    return (
      <div className="w-full h-full flex flex-col relative overflow-hidden">
        {/* Header — items-start so the taller action buttons don't nudge the
            tab bar off the top edge the other views align it to. */}
        <div className="relative flex items-start gap-3 px-4 pt-2 pb-3 shrink-0">
          {renderTabBar()}
          <div className="ml-auto flex items-center gap-2 shrink-0">
            <BTIconTextButton
              icon={<FaPlus />}
              onClick={() => setShowNewOrderModal(true)}
            >
              New Order
            </BTIconTextButton>
            <BTIconTextButton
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
        </div>

        {/* Body */}
        <div className="flex-1 overflow-y-auto min-h-0 px-6 py-4">
          {myPlacedOrdersLoading && myPlacedOrders.length === 0 && (
            <BTEmptyState className="h-32">Loading…</BTEmptyState>
          )}
          {!myPlacedOrdersLoading && myPlacedOrders.length === 0 && (
            <BTEmptyState className="h-32">
              You have no open orders.
            </BTEmptyState>
          )}
          <div className="flex flex-col gap-3 max-w-xl mx-auto">
            {myPlacedOrders.map((order: any) => {
              const orderId = String(order.id);
              const assignedCrafterName =
                order.assignedToName ??
                order.assigned_to_name ??
                order.assignedTo ??
                order.assigned_to ??
                order.crafterName ??
                order.crafter_name ??
                null;
              const tplName = order.templateName ?? order.template_name ?? null;
              const stats = order.itemStats ?? order.item_stats ?? null;
              const slotName = stats?.slotName ?? null;
              const armor = stats?.armor ?? null;
              const gems: any[] = stats?.gems ?? [];
              const bids = getOrderBids(order);
              const maxBids =
                order.maxBids ?? order.max_bids ?? DEFAULT_MAX_ORDER_BIDS;
              const bidsFull = order.status === "bids_full";
              const isAssigned = order.status === "assigned";
              const cancelState = getAssignedOrderCancelState(order);
              // Any order the server puts a countdown on is locked until it runs
              // out, whatever its status says.
              const isCancelLocked =
                !cancelState.canCancel &&
                (cancelState.minutesRemaining != null || isAssigned);
              const cancelLockLabel = isCancelLocked
                ? cancelState.statusLabel
                : null;
              const isCancelling = cancellingOrderId === orderId;
              const isRespondingToBid =
                acceptingBidKey?.startsWith(`${orderId}:`) ||
                decliningBidKey?.startsWith(`${orderId}:`);

              const tooltipOverlay = (
                <div className="pointer-events-none min-w-[180px] max-w-[260px] border border-neutral-700/70 bg-black/95 text-[13px] text-neutral-300 shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
                  {/* Header: item / template name */}
                  <div className="bt-border-b ysabeauBold px-2 py-[5px] text-[13px] leading-tight text-white">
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
                      className="px-2 pb-2 border-t border-neutral-700/70 pt-1"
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
                <BTDataCard key={order.id}>
                  {/* Item name + slot on the left, source template on the right */}
                  <BTDataCardHeader className="items-center gap-3">
                    <Tooltip
                      overlayClassName="pop-in pointer-events-none"
                      destroyTooltipOnHide
                      placement="right"
                      trigger={["hover"]}
                      overlay={tooltipOverlay}
                    >
                      <div className="min-w-0 flex-1 cursor-default">
                        <BTText
                          as="div"
                          bold
                          size="text-sm"
                          tone="default"
                          truncate
                        >
                          {order.itemName}
                        </BTText>
                        {slotName && (
                          <BTText
                            as="div"
                            size="text-sm"
                            tone="subtle"
                            className="mt-0.5"
                            truncate
                          >
                            {slotName}
                          </BTText>
                        )}
                      </div>
                    </Tooltip>
                    {tplName && (
                      <BTText
                        size="text-sm"
                        tone="muted"
                        truncate
                        className="max-w-[45%] shrink-0"
                      >
                        {tplName}
                      </BTText>
                    )}
                  </BTDataCardHeader>

                  <div className="flex items-center justify-between gap-2 px-3 pb-2 pt-1.5">
                    <div className="flex min-w-0 flex-col gap-0.5">
                      {isAssigned && (
                        <BTText as="div" size="text-sm" tone="warning">
                          Assigned to {assignedCrafterName ?? "crafter"}
                        </BTText>
                      )}
                      {cancelLockLabel && (
                        <BTText as="div" size="text-sm" tone="subtle">
                          {cancelLockLabel}
                        </BTText>
                      )}
                    </div>
                    {!isCancelLocked && (
                      <BTTextButton
                        variant="toolbar"
                        className="shrink-0"
                        disabled={isCancelling}
                        onClick={() => handleCancelPlacedOrder(orderId)}
                      >
                        {isCancelling ? "Cancelling…" : "Cancel"}
                      </BTTextButton>
                    )}
                  </div>

                  {/* Bids — cheapest first, capped at maxBids */}
                  {!isAssigned && bids.length > 0 && (
                    <div className="border-t border-neutral-900/95">
                      <div className="flex items-center justify-between gap-3 px-3 pt-2 pb-1">
                        <BTText as="div" size="text-sm" tone="muted">
                          {bids.length} of {maxBids} bid
                          {bids.length === 1 ? "" : "s"}
                          {bidsFull ? " — no more accepted" : ""}
                        </BTText>
                        {bids.length > 1 && (
                          <BTTextButton
                            variant="toolbar"
                            disabled={isRespondingToBid}
                            onClick={() => handleDeclineBid(order.id)}
                          >
                            {decliningBidKey === bidKey(orderId)
                              ? "Declining…"
                              : "Decline all"}
                          </BTTextButton>
                        )}
                      </div>
                      {bids.map((bid) => {
                        const thisKey = bidKey(orderId, bid.crafterId);
                        return (
                          <div
                            key={thisKey}
                            className="flex items-center justify-between gap-2 px-3 py-1.5"
                          >
                            <BTText
                              bold
                              size="text-sm"
                              tone="gold"
                              truncate
                              className="min-w-0 flex-1"
                            >
                              {bid.crafterName}
                            </BTText>
                            <DAoCGold price={bid.priceCopper} />
                            <BTTextButton
                              variant="toolbar"
                              disabled={isRespondingToBid}
                              onClick={() =>
                                handleDeclineBid(order.id, bid.crafterId)
                              }
                            >
                              {decliningBidKey === thisKey
                                ? "Declining…"
                                : "Decline"}
                            </BTTextButton>
                            <BTTextButton
                              variant="toolbar"
                              disabled={isRespondingToBid}
                              onClick={() =>
                                handleAcceptBid(order.id, bid.crafterId)
                              }
                            >
                              {acceptingBidKey === thisKey
                                ? "Accepting…"
                                : "Accept"}
                            </BTTextButton>
                          </div>
                        );
                      })}
                      {bidsFull && (
                        <BTText
                          as="div"
                          size="text-sm"
                          tone="subtle"
                          className="px-3 pb-2"
                        >
                          Accept a bid, or decline one to make room for another
                          crafter.
                        </BTText>
                      )}
                    </div>
                  )}
                </BTDataCard>
              );
            })}
          </div>
        </div>

        {showNewOrderModal && (
          <Suspense fallback={null}>
            <NewCraftOrderModal
              playerClassId={playerInfo?.classId ?? builderClassId}
              playerLevel={playerInfo?.level ?? templateLevel}
              playerRealm={playerInfo?.realm}
              ingredientPrices={craftIngredientPrices}
              onPlaced={fetchMyPlacedOrders}
              onClose={() => setShowNewOrderModal(false)}
            />
          </Suspense>
        )}
      </div>
    );
  }

  if (view === "favourites") {
    return (
      <div className="w-full h-full flex flex-col px-4 pt-2 pb-8 relative overflow-y-auto">
        {renderTabBar()}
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
                            onClick={() => void cloneTemplateFromList(t)}
                            className="px-4 py-3 text-sm"
                          >
                            Clone
                          </DAoCButton>
                        </div>
                      )}
                      <BTTooltip
                        tooltip={
                          t.isFavourite
                            ? "Remove from favourites"
                            : "Add to favourites"
                        }
                      >
                        <button
                          onClick={(e) => handleToggleFavourite(t, e)}
                          className={`p-1.5 hover:bg-neutral-700 transition-colors ${
                            t.isFavourite
                              ? "text-yellow-400"
                              : "text-neutral-600 hover:text-yellow-400"
                          }`}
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
                      </BTTooltip>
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
                  {/* Imbue — spellcraftable pieces only; jewelry takes no gems */}
                  {craftSlotIsSpellcrafted && (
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
                  )}
                </div>

                {/* Effects Header */}
                <div className="flex items-center justify-between mb-3">
                  <span className="text-sm ysabeauBold text-neutral-400 uppercase">
                    Bonuses ({craftEffects.length}/{craftMaxEffectRows})
                  </span>
                  <button
                    onClick={handleAddEffect}
                    disabled={craftEffects.length >= craftMaxEffectRows}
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
                        <BTSelect
                          ariaLabel="Category"
                          value={effect.type}
                          options={[
                            { value: "", label: "Category" },
                            ...getRowTypeOptions(
                              effect,
                              craftSlotIsSpellcrafted,
                            ).map((t) => ({ value: t.value, label: t.label })),
                          ]}
                          onChange={(type) =>
                            handleEffectChange(effect.id, "type", type)
                          }
                          className="w-28 px-2 py-1.5 text-sm bg-neutral-900/60 border border-neutral-700/50 text-neutral-300 focus:outline-none focus:border-amber-500/50 cursor-pointer"
                        />

                        {/* Effect */}
                        <BTSelect
                          ariaLabel="Effect"
                          value={effect.effect}
                          options={[
                            { value: 0, label: "Select Effect" },
                            ...getRowEffectOptions(
                              effect,
                              craftSlotIsSpellcrafted,
                            )
                              .filter(
                                (e) =>
                                  e.value !== eProperty.Acuity ||
                                  effect.effect === eProperty.Acuity,
                              )
                              .map((e) => ({ value: e.value, label: e.label })),
                          ]}
                          onChange={(value) =>
                            handleEffectChange(effect.id, "effect", value)
                          }
                          disabled={!effect.type}
                          className={`flex-1 px-2 py-1.5 text-sm border focus:outline-none disabled:opacity-40 disabled:cursor-not-allowed cursor-pointer ${
                            isDuplicate
                              ? "bg-red-900/40 border-red-500/60 text-red-300 focus:border-red-400"
                              : "bg-neutral-900/60 border-neutral-700/50 text-neutral-300 focus:border-amber-500/50"
                          }`}
                        />

                        {/* Duplicate warning */}
                        {isDuplicate && (
                          <BTTooltip tooltip="Duplicate stat">
                            <span className="flex-shrink-0 text-red-400">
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
                          </BTTooltip>
                        )}

                        {/* Value */}
                        <BTSelect
                          ariaLabel="Value"
                          value={effect.value}
                          options={[
                            { value: 0, label: "—" },
                            ...(effect.effect > 0
                              ? (() => {
                                  // Only a spellcrafted piece is limited to the
                                  // values a gem actually comes in.
                                  const gems = craftSlotIsSpellcrafted
                                    ? getScGems(effect.effect)
                                    : [];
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
                                  return allOpts.map((v) => ({
                                    value: v,
                                    label: String(v),
                                  }));
                                })()
                              : []),
                          ]}
                          onChange={(value) =>
                            handleEffectChange(effect.id, "value", value)
                          }
                          disabled={!effect.effect}
                          className="w-16 px-2 py-1.5 text-sm bg-neutral-900/60 border border-neutral-700/50 text-neutral-300 text-center focus:outline-none focus:border-amber-500/50 disabled:opacity-40 disabled:cursor-not-allowed cursor-pointer"
                        />

                        {/* Imbue cost badge */}
                        {craftSlotIsSpellcrafted &&
                          effect.effect > 0 &&
                          effect.value > 0 && (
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
                {craftGemError ? (
                  <p className="text-sm text-red-400 mb-3 text-center">
                    {craftGemError}
                  </p>
                ) : (
                  !isCraftValid && (
                    <p className="text-sm text-neutral-500 mb-3 text-center">
                      Complete all fields to forge your item
                    </p>
                  )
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

        {/* The sub tabs claim the left of this row, so the template name gets a
            row of its own below where it can centre on the window. The extra
            padding tops up this pane's tighter pt-1 px-2 to the pt-2 px-4 the
            other views use, so the tab bar doesn't jump when switching tabs. */}
        <div className="flex items-start gap-3 pl-2 pt-1">
          {renderTabBar()}
          {/* A read-only template shows only the button row. Editing adds the
              owner toggles underneath rather than alongside, so both modes lay
              the header out identically. */}
          <div className="ml-auto flex flex-shrink-0 flex-col items-end">
            <div className="relative z-10 flex items-center gap-1">
              {/* Save */}
              <BTTooltip tooltip="Save template">
                <button
                  aria-label="Save template"
                  className="p-2 text-neutral-400 hover:text-green-400 hover:bg-neutral-800 transition-colors"
                  onClick={handleSaveTemplate}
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
              </BTTooltip>
              {/* Undo */}
              <BTTooltip tooltip="Undo">
                <span className="inline-flex">
                  <button
                    aria-label="Undo"
                    className="p-2 text-neutral-400 hover:text-white hover:bg-neutral-800 transition-colors disabled:opacity-30 disabled:cursor-not-allowed"
                    onClick={handleUndo}
                    disabled={!canUndo}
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
                </span>
              </BTTooltip>
              {/* Redo */}
              <BTTooltip tooltip="Redo">
                <span className="inline-flex">
                  <button
                    aria-label="Redo"
                    className="p-2 text-neutral-400 hover:text-white hover:bg-neutral-800 transition-colors disabled:opacity-30 disabled:cursor-not-allowed"
                    onClick={handleRedo}
                    disabled={!canRedo}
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
                </span>
              </BTTooltip>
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
                    <div className="border-t border-neutral-800 my-1"></div>
                    <button
                      className="text-left px-4 py-2 text-sm text-neutral-300 hover:bg-neutral-800 hover:text-white transition-colors flex items-center justify-between gap-2"
                      onClick={() => setShowQualitySubmenu((v) => !v)}
                    >
                      <span>Default Quality: {defaultCraftQuality}%</span>
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={2}
                        stroke="currentColor"
                        className={`w-3.5 h-3.5 flex-shrink-0 transition-transform ${
                          showQualitySubmenu ? "rotate-90" : ""
                        }`}
                      >
                        <path
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          d="m8.25 4.5 7.5 7.5-7.5 7.5"
                        />
                      </svg>
                    </button>
                    {showQualitySubmenu && (
                      <div className="flex flex-col bg-neutral-950/40 py-0.5">
                        {CRAFT_QUALITY_TIERS.map((q) => (
                          <button
                            key={q}
                            className={`text-left pl-7 pr-4 py-1.5 text-sm transition-colors ${
                              q === defaultCraftQuality
                                ? "text-amber-400"
                                : "text-neutral-400 hover:bg-neutral-800 hover:text-white"
                            }`}
                            onClick={() => {
                              setDefaultCraftQuality(q);
                              localStorage.setItem(
                                "templateBuilder_defaultQuality",
                                String(q),
                              );
                              setShowQualitySubmenu(false);
                              setShowMenu(false);
                            }}
                          >
                            {q}%
                          </button>
                        ))}
                      </div>
                    )}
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

            {isTemplateOwner && loadedTemplateId && (
              <div className="mt-0.5 flex items-center gap-3 select-none">
                <span className="text-[13px] text-neutral-400 max-w-[150px] truncate">
                  {isAutoSaving
                    ? "Saving..."
                    : lastAutoSave
                      ? `Last saved: ${lastAutoSave.toLocaleString([], { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" })}`
                      : "Never saved"}
                </span>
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
                <BTTooltip
                  tooltip={
                    !templateIsPublic &&
                    equippedItemCount < MIN_ITEMS_TO_PUBLISH
                      ? `Needs at least ${MIN_ITEMS_TO_PUBLISH} items to share publicly`
                      : templateIsPublic
                        ? "Visible to everyone — click to make private"
                        : "Only you can see this — click to make public"
                  }
                >
                  <div>
                    <DAoCCheckbox
                      checked={templateIsPublic}
                      disabled={
                        !templateIsPublic &&
                        equippedItemCount < MIN_ITEMS_TO_PUBLISH
                      }
                      onToggled={(on) => void toggleCurrentTemplatePublic(on)}
                    >
                      <span className="text-[13px] text-neutral-400">
                        Public
                      </span>
                    </DAoCCheckbox>
                  </div>
                </BTTooltip>
              </div>
            )}
          </div>
        </div>

        <div className="mb-2 text-center">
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
            <BTTooltip tooltip={templateDescription}>
              <button
                onClick={() => setShowDescriptionEditor(true)}
                className="text-sm text-neutral-400/70 hover:text-neutral-300 mt-1 flex items-center gap-1 mx-auto"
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
            </BTTooltip>
          )}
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
              // Only armor and weapons take SC gems. Jewelry has no imbue
              // budget and no gems to pick from, so its bonuses are edited as
              // plain numbers — the same way a drop item's are.
              const isCurrentItemSpellcrafted =
                isCurrentItemCrafted &&
                isCraftableEquipmentSlot(selectedDollSlot);
              const maxEffectRows = editorReforgeBase
                ? getReforgeLines(editorReforgeBase.bonuses).length
                : isCurrentItemSpellcrafted
                  ? 4
                  : 10;
              const reforgeUtilityUsed = getReforgeLinesUtility(
                effectsToBonuses(craftEffects),
              );
              const reforgeUtilityBudget = editorReforgeBase
                ? getReforgeUtilityBudget(editorReforgeBase)
                : 0;
              const bonusesLostToReforge = editorReforgeBase
                ? editorReforgeBase.bonuses.filter(
                    (b) =>
                      !canReforgeProperty(b.type) &&
                      !isKeptReforgeProperty(b.type),
                  )
                : [];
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
                    <div className="flex items-center gap-1 flex-shrink-0">
                      {/* Imbue points — only for spellcraftable pieces */}
                      {isCurrentItemSpellcrafted && (
                        <span
                          className={`text-[13px] font-mono ${
                            craftTotalImbue > craftImbueCapacity
                              ? "text-red-400"
                              : craftTotalImbue > craftImbueCapacity * 0.85
                                ? "text-orange-400"
                                : craftTotalImbue > 0
                                  ? "text-green-400"
                                  : "text-neutral-500"
                          }`}
                        >
                          {formatImbueValue(craftTotalImbue)}&nbsp;/&nbsp;
                          {formatImbueValue(craftImbueCapacity)}
                        </span>
                      )}
                      {/* Reforge utility spent — the original item's utility is the budget */}
                      {editorReforgeBase && (
                        <BTTooltip tooltip="Utility used / the original item's utility">
                          <span
                            className={`text-[13px] font-mono ${
                              reforgeUtilityUsed > reforgeUtilityBudget + 0.01
                                ? "text-red-400"
                                : "text-purple-300"
                            }`}
                          >
                            {reforgeUtilityUsed.toFixed(1)}&nbsp;/&nbsp;
                            {reforgeUtilityBudget.toFixed(1)}
                          </span>
                        </BTTooltip>
                      )}
                      {/* Search DB */}
                      <BTTooltip tooltip="Search Item Database">
                        <button
                          aria-label="Search Item Database"
                          onClick={() => handleOpenSearch(selectedDollSlot)}
                          className="p-1 text-neutral-500 hover:text-sky-400 transition-colors"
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
                      </BTTooltip>
                      {/* Reforge mode */}
                      <BTTooltip
                        tooltip={
                          !editorCanReforge
                            ? `Reforge mode ${reforgeMode ? "on" : "off"} — only dropped armor, weapons and instruments that don't stack and have reforgeable stats can be reforged`
                            : reforgeMode
                              ? "Reforge mode on — edit this item's stats within the keep reforge rules"
                              : "Reforge mode — turn on to edit this item's stats within the keep reforge rules"
                        }
                      >
                        <button
                          aria-label="Reforge mode"
                          aria-pressed={reforgeMode}
                          onClick={handleToggleReforge}
                          className={`w-[22px] h-[22px] flex items-center justify-center text-[13px] ysabeauBold leading-none border transition-colors ${
                            reforgeMode
                              ? "bg-purple-500/10 border-purple-500/40 text-purple-300"
                              : "border-transparent text-neutral-500 hover:text-purple-300"
                          } ${editorCanReforge ? "" : "opacity-50"}`}
                        >
                          R
                        </button>
                      </BTTooltip>
                      {/* Import from Inventory delve */}
                      <BTTooltip
                        tooltip={
                          inventoryImportArmed
                            ? "Inventory import on — delve item(s) in the BT Inventory window to copy it here"
                            : "Import from Inventory — turn on, then delve a selected item(s) in the BT Inventory window"
                        }
                      >
                        <button
                          onClick={() => setInventoryImportArmed((on) => !on)}
                          className={`p-1 transition-colors ${
                            inventoryImportArmed
                              ? "bg-amber-500/10 border border-amber-500/30"
                              : "border border-transparent"
                          }`}
                        >
                          <img
                            src="/client/ui/eye.webp"
                            alt=""
                            className={`w-5 h-5 ${
                              inventoryImportArmed
                                ? "[filter:brightness(0)_saturate(100%)_invert(78%)_sepia(69%)_saturate(748%)_hue-rotate(345deg)_brightness(101%)_contrast(97%)]"
                                : "opacity-60 hover:opacity-100"
                            }`}
                          />
                        </button>
                      </BTTooltip>
                      {/* Import from Chatlog */}
                      {isTauri && (
                        <>
                          {chatlogImportState === "waiting" ? (
                            <BTTooltip tooltip="Waiting for chatlog — click to cancel">
                              <button
                                aria-label="Waiting for chatlog — click to cancel"
                                onClick={handleCancelChatlogImport}
                                className="flex items-center gap-1 px-1.5 py-0.5 text-[13px] ysabeauBold text-amber-400 bg-amber-500/10 border border-amber-500/20 hover:bg-red-500/10 hover:text-red-400 hover:border-red-500/20 transition-colors"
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
                            </BTTooltip>
                          ) : (
                            <BTTooltip
                              tooltip={
                                chatlogImportState === "error"
                                  ? `Chatlog error: ${chatlogImportError} — click to retry`
                                  : "Import from Chatlog — type /chatlog in-game, inspect an item, and then /chatlog again."
                              }
                            >
                              <button
                                onClick={() =>
                                  handleChatlogImport(selectedDollSlot)
                                }
                                className={`p-1 transition-colors ${
                                  chatlogImportState === "error"
                                    ? "text-red-400 hover:text-red-300"
                                    : "text-neutral-500 hover:text-amber-400"
                                }`}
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
                            </BTTooltip>
                          )}
                        </>
                      )}
                      {/* Clear slot */}
                      {items[selectedDollSlot] && (
                        <BTTooltip tooltip="Clear Slot">
                          <button
                            aria-label="Clear Slot"
                            onClick={() => {
                              setItemsWithHistory((prev) => ({
                                ...prev,
                                [selectedDollSlot]: null,
                              }));
                              setSelectedDollSlot(null);
                            }}
                            className="p-1 text-neutral-500 hover:text-red-400 transition-colors"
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
                        </BTTooltip>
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
                  <div className="flex-1 min-h-[210px] overflow-y-auto px-3 py-2 space-y-1">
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
                        if (editorStatsLocked) {
                          if (!effect.effect) return null;
                          return (
                            <div
                              key={effect.id}
                              className="flex items-center gap-0.5 text-[13px]"
                            >
                              <span className="w-3 text-neutral-600 text-center flex-shrink-0">
                                {idx + 1}
                              </span>
                              <span className="flex-1 min-w-0 pl-2 py-1 text-neutral-300 truncate">
                                {getPropertyName(effect.effect)}
                              </span>
                              <span className="w-14 py-1 text-center font-mono text-neutral-300">
                                {effect.value}
                              </span>
                            </div>
                          );
                        }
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
                                  ...getRowTypeOptions(
                                    effect,
                                    isCurrentItemSpellcrafted,
                                  ),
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
                                      const newLast =
                                        filtered[filtered.length - 1];
                                      if (
                                        filtered.length < maxEffectRows &&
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
                                  const firstEffect = getRowEffectOptions(
                                    { ...effect, type: t, effect: 0 },
                                    isCurrentItemSpellcrafted,
                                  )[0];
                                  const firstValueOpts = firstEffect
                                    ? (() => {
                                        // A gem-sized starting value only makes
                                        // sense where gems are involved.
                                        const gems = isCurrentItemSpellcrafted
                                          ? getScGems(firstEffect.value)
                                          : [];
                                        return gems.length > 0
                                          ? gems
                                              .map((g) => g.bonus)
                                              .sort((a, b) => a - b)
                                          : getValueOptions(firstEffect.value);
                                      })()
                                    : [];
                                  const firstValue = firstValueOpts[0] ?? 0;
                                  setCraftEffects((prev) => {
                                    const updated = limitReforgeRow(
                                      prev.map((eff) =>
                                        eff.id === effect.id
                                          ? {
                                              ...eff,
                                              type: t,
                                              effect: firstEffect?.value ?? 0,
                                              value: firstValue,
                                            }
                                          : eff,
                                      ),
                                      effect.id,
                                    );
                                    if (
                                      isLast &&
                                      t &&
                                      prev.length < maxEffectRows
                                    ) {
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
                                    options={getRowEffectOptions(
                                      effect,
                                      isCurrentItemSpellcrafted,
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
                                  isCurrentItemSpellcrafted ? (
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
                                {isCurrentItemSpellcrafted &&
                                effect.effect > 0 &&
                                effect.value > 0 ? (
                                  <span className="pl-1 text-[13px] text-amber-500/70 font-mono">
                                    +{formatImbueValue(effectImbue)}
                                  </span>
                                ) : null}
                              </div>
                            </div>
                            {/* SC Gem row — spellcraftable pieces only */}
                            {isCurrentItemSpellcrafted &&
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
                    {editorStatsLocked && editorCanReforge && (
                      <p className="pt-1 text-[13px] text-neutral-500">
                        Turn on Reforge mode (R) to change this item's stats.
                      </p>
                    )}
                    {bonusesLostToReforge.length > 0 && (
                      <p className="pt-1 text-[13px] text-neutral-500">
                        Not reforgeable, removed once the stats change:{" "}
                        {bonusesLostToReforge
                          .map((b) => `${getPropertyName(b.type)} ${b.value}`)
                          .join(", ")}
                      </p>
                    )}
                  </div>

                  {/* Craft / Make Order buttons — crafted armor and weapons */}
                  <div className="flex-shrink-0 border-t border-neutral-700/60 mb-1">
                    {isCurrentItemSpellcrafted &&
                      (() => {
                        // Craft / Make Order open a modal keyed off the item
                        // already sitting in this slot — before one exists
                        // (name/effect/proc/charge not set yet) the click
                        // silently no-ops and then pops the modal open later
                        // once the auto-apply effect creates it. Disable
                        // until there's an item id to key off of.
                        const _item = items[selectedDollSlot];
                        return (
                          <>
                            <div className="flex gap-2 px-3 py-1.5">
                              <BTTextButton
                                fullWidth
                                disabled={!_item}
                                onClick={() => {
                                  setGemActionState({});
                                  setShowSlotGemsModal(true);
                                }}
                              >
                                Craft
                              </BTTextButton>
                              <BTTextButton
                                fullWidth
                                disabled={!_item}
                                onClick={() => {
                                  setGemActionState({});
                                  if (selectedDollSlot !== null && _item) {
                                    const _realm =
                                      getRealmForClass(builderClassId);
                                    const _sel = new Set<string>();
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
                                    setMakeOrderSelected(_sel);
                                  }
                                  setShowMakeOrderModal(true);
                                }}
                              >
                                Make Order
                              </BTTextButton>
                            </div>
                            <div className="px-3 pb-1.5">
                              <BTTextButton
                                fullWidth
                                onClick={() => setShowSetupAsCraftedModal(true)}
                              >
                                Setup as Crafted
                              </BTTextButton>
                            </div>
                          </>
                        );
                      })()}
                  </div>
                  <div
                    className="overflow-y-auto min-h-0 px-3 py-2 space-y-1.5 text-left"
                    style={{ maxHeight: "170px" }}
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
                      {isReforgedItem(items[selectedDollSlot]) && (
                        <span className="text-[13px] text-purple-300">
                          (Reforged)
                        </span>
                      )}
                      {items[selectedDollSlot]?.unique && (
                        <BTTooltip tooltip="A one-of-a-kind random drop">
                          <span className="text-[13px] text-cyan-300">
                            (Unique)
                          </span>
                        </BTTooltip>
                      )}
                      {items[selectedDollSlot]?.reforgeBase && (
                        <BTTooltip tooltip="Put this item back to its original stats">
                          <button
                            aria-label="Reset reforge"
                            onClick={handleResetReforge}
                            className="ml-auto px-1.5 py-0.5 text-[13px] text-neutral-400 border border-neutral-700/60 hover:text-purple-300 hover:border-purple-500/40 transition-colors"
                          >
                            Reset
                          </button>
                        </BTTooltip>
                      )}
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
                            options={[
                              { value: 0, label: "—" },
                              ...getArmorTypeOptionsForClass(builderClassId),
                            ]}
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
                                builderClassId,
                              ).find((opt) => opt.value === v);
                              setCraftArmorType(option?.objectType ?? 0);
                              setCraftRecipeVariantKey(
                                option?.variantKey ?? "",
                              );
                            }}
                            options={getCraftTypeOptionsForSlot(
                              craftSlot,
                              getRealmForClass(builderClassId),
                              builderClassId,
                            )}
                          />
                        </div>
                      )}

                    {/* Quality */}
                    <div className="flex items-center gap-2">
                      <span className="text-[13px] text-neutral-200 w-14 flex-shrink-0">
                        Quality
                      </span>
                      {isCurrentItemCrafted ? (
                        <>
                          <CraftSelect
                            value={craftQuality}
                            className="flex-1"
                            upward
                            onChange={(v) => setCraftQuality(Number(v))}
                            options={CRAFT_QUALITY_TIERS.map((q) => ({
                              value: q,
                              label: `${q}%`,
                            }))}
                          />
                          {isCurrentItemSpellcrafted &&
                            craftTotalImbue > 0 &&
                            getMinCraftQuality(
                              craftTotalImbue,
                              craftPieceLevel,
                            ) === null && (
                              <BTTooltip tooltip="These bonuses don't fit even at 100% quality">
                                <span className="text-[13px] text-red-400 flex-shrink-0">
                                  over
                                </span>
                              </BTTooltip>
                            )}
                        </>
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
                  <ClassDropdown
                    selectedLabel={
                      ALL_CLASSES.find((c) => c.id === builderClassId)?.name ??
                      "— Class —"
                    }
                    options={buildClassDropdownOptions()}
                    onSelect={(id) => setBuilderClassId(id)}
                  />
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

            {/* ── Weapon row: hidden slots (class can't equip them) drop out entirely ── */}
            {(() => {
              const showRight = classCanUseWeaponSlot(
                eInventorySlot.RightHandWeapon,
              );
              const showLeft = classCanUseWeaponSlot(
                eInventorySlot.LeftHandWeapon,
              );
              const showTwoHand = classCanUseWeaponSlot(
                eInventorySlot.TwoHandWeapon,
              );
              const showDistance = classCanUseWeaponSlot(
                eInventorySlot.DistanceWeapon,
              );
              const showDualToggle = availableWeaponSets.includes("dual");
              const weaponSlotStyle: React.CSSProperties = {
                flex: "0 0 calc((100% - 9px) / 4)",
                height: "60px",
              };

              return (
                <>
                  <div
                    className="flex justify-center gap-[3px]"
                    style={{ width: "272px" }}
                  >
                    {showRight && (
                      <div style={weaponSlotStyle}>
                        {renderDollSlot(
                          eInventorySlot.RightHandWeapon,
                          "right",
                          activeWeaponSet === "twohand" ||
                            activeWeaponSet === "ranged",
                          { width: "100%" },
                        )}
                      </div>
                    )}
                    {showLeft && (
                      <div style={weaponSlotStyle}>
                        {renderDollSlot(
                          eInventorySlot.LeftHandWeapon,
                          "top",
                          activeWeaponSet === "twohand" ||
                            activeWeaponSet === "ranged",
                          { width: "100%" },
                        )}
                      </div>
                    )}
                    {showTwoHand && (
                      <div style={weaponSlotStyle}>
                        {renderDollSlot(
                          eInventorySlot.TwoHandWeapon,
                          "left",
                          activeWeaponSet !== "twohand",
                          { width: "100%" },
                        )}
                      </div>
                    )}
                    {showDistance && (
                      <div style={weaponSlotStyle}>
                        {renderDollSlot(
                          eInventorySlot.DistanceWeapon,
                          "left",
                          activeWeaponSet !== "ranged",
                          { width: "100%" },
                        )}
                      </div>
                    )}
                  </div>

                  {/* ── Weapon set toggle ── */}
                  {availableWeaponSets.length > 1 && (
                    <div className="flex gap-1 bg-neutral-900/80 p-1 border border-neutral-700/60">
                      {showDualToggle && (
                        <BTTooltip tooltip="Right Hand + Left Hand">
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
                          >
                            1H
                          </button>
                        </BTTooltip>
                      )}
                      {showTwoHand && (
                        <BTTooltip tooltip="Two Handed Weapon">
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
                          >
                            2H
                          </button>
                        </BTTooltip>
                      )}
                      {showDistance && (
                        <BTTooltip tooltip="Ranged Weapon">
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
                          >
                            Ranged
                          </button>
                        </BTTooltip>
                      )}
                    </div>
                  )}
                </>
              );
            })()}
          </div>
        </div>
      </div>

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
            const recipe = SC_RECIPE_MAP[key.toLowerCase()];
            if (
              !isCraftRecipeUnlocked(
                playerInfo,
                eCraftingSkill.SpellCrafting,
                recipe,
              )
            ) {
              return;
            }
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

          const canCraftPiece = isCraftRecipeUnlocked(
            playerInfo,
            (craftPieceRecipe?.skillType ?? 0) as eCraftingSkill,
            craftPieceRecipe,
          );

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
            if (!craftPieceRecipe || !canCraftPiece) return;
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
                            {!canCraftPiece && (
                              <div className="text-[13px] text-amber-400">
                                Requires {craftPieceRecipe.skill} skill; you
                                have{" "}
                                {getCraftSkill(
                                  playerInfo,
                                  craftPieceRecipe.skillType as eCraftingSkill,
                                )}
                                .
                              </div>
                            )}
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
                                (gemActionState[ARMOR_KEY] !== undefined &&
                                  gemActionState[ARMOR_KEY] !== "idle") ||
                                !canCraftPiece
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
                                  <BTTooltip key={ii} tooltip={ing.name}>
                                    <div className="flex items-center gap-1.5 bt-border overflow-hidden pl-0 pr-2">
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
                                  </BTTooltip>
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
                          const canCraftGem = isCraftRecipeUnlocked(
                            playerInfo,
                            eCraftingSkill.SpellCrafting,
                            gemRec,
                          );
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
                                {gemRec?.skill != null && !canCraftGem && (
                                  <div className="text-[13px] text-amber-400">
                                    Requires {gemRec.skill} Spellcrafting; you
                                    have{" "}
                                    {getCraftSkill(
                                      playerInfo,
                                      eCraftingSkill.SpellCrafting,
                                    )}
                                    .
                                  </div>
                                )}
                                {(() => {
                                  const rec =
                                    SC_RECIPE_MAP[sg.gem.Id_nb.toLowerCase()];
                                  if (!rec?.ingredients?.length) return null;
                                  return (
                                    <div className="mt-1.5 flex flex-wrap gap-1">
                                      {rec.ingredients.map(
                                        (ing: any, ii: number) => (
                                          <BTTooltip
                                            key={ii}
                                            tooltip={ing.name}
                                          >
                                            <div className="flex items-center gap-1 bt-border overflow-hidden pl-0 pr-1.5">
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
                                          </BTTooltip>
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
                                  disabled={
                                    actionState !== "idle" || !canCraftGem
                                  }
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

          // The piece ends up holding every gem in the slot, so the whole set is
          // what has to be craftable — not just the parts being ordered now.
          const orderItemLevel = craftPieceRecipe?.item?.level ?? 51;
          const slotGemsImbue = totalImbueCost(slotGems.map((g) => g.imbue));
          const orderMinQuality = getMinCraftQuality(
            slotGemsImbue,
            orderItemLevel,
          );
          // Two gems of one bonus, or more imbue than the piece can hold, leave
          // an order nobody can fill — catch it here, not at the crafter's bench.
          const gemSetError = validateGemSet(
            slotGems.map((g) => ({
              bonusType: g.bonusType,
              bonusValue: g.bonusValue,
            })),
            orderItemLevel,
            orderMinQuality ?? 100,
          );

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
            if (gemSetError) {
              notify.error(gemSetError);
              return;
            }

            const minQ = includeArmor ? orderMinQuality : null;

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
                emitCraftOrdersChanged();
              } else {
                notify.error(res?.error ?? "Failed to place order");
              }
            } catch (e) {
              console.error("[TemplateBuilder] placeOrder error", e);
              notify.error("Failed to place order");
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
                  {/* ── Impossible spellcraft ─────────────────────────── */}
                  {gemSetError && (
                    <div className="flex items-center gap-2 bt-border bg-red-950/30 px-3 py-2.5 text-sm text-red-300">
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        viewBox="0 0 20 20"
                        fill="currentColor"
                        className="h-4 w-4 flex-shrink-0"
                      >
                        <path
                          fillRule="evenodd"
                          d="M8.485 2.495c.673-1.167 2.357-1.167 3.03 0l6.28 10.875c.673 1.167-.17 2.625-1.516 2.625H3.72c-1.347 0-2.189-1.458-1.515-2.625L8.485 2.495zM10 5a.75.75 0 0 1 .75.75v3.5a.75.75 0 0 1-1.5 0v-3.5A.75.75 0 0 1 10 5zm0 9a1 1 0 1 0 0-2 1 1 0 0 0 0 2z"
                          clipRule="evenodd"
                        />
                      </svg>
                      <span>
                        {gemSetError} Fix it in the slot editor first.
                      </span>
                    </div>
                  )}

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
                              {orderMinQuality !== null && (
                                <div className="text-[13px] text-neutral-400">
                                  Min Quality: {orderMinQuality}%
                                </div>
                              )}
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
                        makeOrderSelected.size === 0 ||
                        makeOrderLoading ||
                        !!gemSetError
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

      {showSetupAsCraftedModal && selectedDollSlot !== null && (
        <Suspense fallback={null}>
          <NewCraftOrderModal
            initialSlot={selectedDollSlot}
            playerClassId={builderClassId}
            playerLevel={templateLevel}
            playerRealm={getRealmForClass(builderClassId)}
            ingredientPrices={craftIngredientPrices}
            defaultQuality={defaultCraftQuality}
            onAssign={(item) => {
              const next = { ...items, [selectedDollSlot]: item };
              setItemsWithHistory(next);
              // Keep the slot selected and resync the inline editor from the
              // assigned item, the same way undo/redo does, instead of closing
              // it — the auto-apply effect is suppressed for this one update so
              // it doesn't immediately rebuild over what was just assigned.
              syncEditorFromSlot(selectedDollSlot, next);
            }}
            onClose={() => setShowSetupAsCraftedModal(false)}
          />
        </Suspense>
      )}

      {/* Confirm a multi-item inventory import */}
      {pendingInventoryImport !== null && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
          <div className="bg-neutral-900 border border-neutral-700 p-6 w-[420px] shadow-2xl">
            <h3 className="text-base ysabeauBold text-white mb-2">
              Import from Inventory
            </h3>
            <p className="text-sm text-neutral-400 mb-6">
              Do you want to import all {pendingInventoryImport.length} of your
              selected items into this template?
            </p>
            <div className="flex justify-end gap-3">
              <DAoCButton
                onClick={() => setPendingInventoryImport(null)}
                className="px-6 py-3 text-sm"
              >
                Cancel
              </DAoCButton>
              <DAoCButton
                onClick={() => {
                  importInventoryItems(pendingInventoryImport);
                  setPendingInventoryImport(null);
                }}
                className="px-6 py-3 text-sm"
              >
                Import
              </DAoCButton>
            </div>
          </div>
        </div>
      )}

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
              ref={(el) => {
                if (!el) return;
                const { width, height } = el.getBoundingClientRect();
                const { x, y } = slotContextMenu;
                const left =
                  x + width > window.innerWidth ? Math.max(0, x - width) : x;
                const top =
                  y + height > window.innerHeight ? Math.max(0, y - height) : y;
                el.style.left = `${left}px`;
                el.style.top = `${top}px`;
              }}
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
          defaultQuality={defaultCraftQuality}
          onApply={handleAutoSpellcraftApply}
          onClearSlots={handleAutoSpellcraftClearSlots}
        />
      )}
    </>
  );
}

export default TemplateBuilder;
