import { useMemo, useState, useCallback, useRef, useEffect } from "react";
import type { CSSProperties } from "react";
import { createPortal } from "react-dom";
import {
  eInventorySlot,
  eProperty,
  getItemImageUrl2,
  getPropertyName,
} from "../../util";
import { InventoryItem } from "../auctionhouse/types";
import { useIconVersion } from "../hooks/useIconVersion";
import {
  BTChip,
  BTEmptyState,
  BTMenuItemButton,
  BTProgressBar,
  BTTextButton,
  BTTooltip,
} from "../design-system";
import {
  ARCHERY_SKILLS,
  CLASS_SKILLS,
  DUAL_WIELDING_SKILLS,
  getRealmForClass,
  MAGIC_SKILLS,
  MELEE_WEAPON_SKILLS,
  SKILL_EXTRA_LABELS,
} from "./ClassData";
import {
  ACUITY_EXCLUDED_CLASS_IDS,
  classBenefitsFromQuickness,
  classUsesPower,
  getClassManaStat,
  getClassStatImportance,
  getTemplateCapForProperty,
  getTemplateSkillCap,
} from "./shared";
import {
  runAutoSpellcraftOptimal,
  gemCostAlgo,
  totalImbueCostAlgo,
  getItemBudget,
  type StatTarget,
  type PieceResult,
  type GemPlacement,
} from "./autoSpellcraftAlgo";
import {
  getCraftPieceLevelForSlot,
  getDefaultArmorTypeForSlot,
} from "../craftorder/craftData";

// ─── Constants ───────────────────────────────────────────────────────────────

const ARMOR_SLOTS: eInventorySlot[] = [
  eInventorySlot.HeadArmor,
  eInventorySlot.TorsoArmor,
  eInventorySlot.ArmsArmor,
  eInventorySlot.HandsArmor,
  eInventorySlot.LegsArmor,
  eInventorySlot.FeetArmor,
];

const SLOT_LABELS: Record<number, string> = {
  [eInventorySlot.HeadArmor]: "Helm",
  [eInventorySlot.TorsoArmor]: "Chest",
  [eInventorySlot.ArmsArmor]: "Arms",
  [eInventorySlot.HandsArmor]: "Hands",
  [eInventorySlot.LegsArmor]: "Legs",
  [eInventorySlot.FeetArmor]: "Feet",
  [eInventorySlot.RightHandWeapon]: "Right Hand",
  [eInventorySlot.LeftHandWeapon]: "Left Hand",
  [eInventorySlot.TwoHandWeapon]: "Two Hand",
  [eInventorySlot.DistanceWeapon]: "Distance",
};

function getDefaultSlotModel(slot: eInventorySlot): number {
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
    case eInventorySlot.DistanceWeapon:
      return 471;
  }
  return 1;
}

function getActiveWeaponSlots(
  activeWeaponSet: "dual" | "twohand" | "ranged",
): eInventorySlot[] {
  if (activeWeaponSet === "dual")
    return [eInventorySlot.RightHandWeapon, eInventorySlot.LeftHandWeapon];
  if (activeWeaponSet === "twohand") return [eInventorySlot.TwoHandWeapon];
  return [eInventorySlot.DistanceWeapon];
}

const DEFAULT_QUALITY = 100;
const EXCLUDED_QUALITY = 0;
const QUALITY_OPTIONS = [94, 95, 96, 97, 98, 99, 100];
const QUALITY_DROPDOWN_OPTIONS = [
  { value: EXCLUDED_QUALITY, label: "Excluded" },
  ...QUALITY_OPTIONS.map((quality) => ({
    value: quality,
    label: `${quality}%`,
  })),
];
const PRIORITY_STORAGE_PREFIX = "templateBuilder_autoSpellcraft_priority_";
const EXCLUDED_STORAGE_PREFIX = "templateBuilder_autoSpellcraft_excluded_";
const QUALITY_STORAGE_PREFIX = "templateBuilder_autoSpellcraft_quality_";
const DRAG_START_THRESHOLD_PX = 4;
/** The solver has no overall deadline and its late phase can grind for minutes
 *  without improving on what it already found, so a run that stops producing
 *  better combinations for this long ends itself and keeps the best one. */
const STAGNATION_TIMEOUT_MS = 60_000;

export const AUTO_SC_STAT_LIST: StatTarget[] = [
  { property: eProperty.Strength, name: "Strength", max: 75 },
  { property: eProperty.Constitution, name: "Constitution", max: 75 },
  { property: eProperty.Dexterity, name: "Dexterity", max: 75 },
  { property: eProperty.Quickness, name: "Quickness", max: 75 },
  { property: eProperty.MaxHealth, name: "Hits", max: 200 },
  { property: eProperty.Intelligence, name: "Intelligence", max: 75 },
  { property: eProperty.Piety, name: "Piety", max: 75 },
  { property: eProperty.Empathy, name: "Empathy", max: 75 },
  { property: eProperty.Charisma, name: "Charisma", max: 75 },
  { property: eProperty.MaxMana, name: "Power", max: 26 },
  { property: eProperty.Resist_Body, name: "Body", max: 26 },
  { property: eProperty.Resist_Cold, name: "Cold", max: 26 },
  { property: eProperty.Resist_Crush, name: "Crush", max: 26 },
  { property: eProperty.Resist_Energy, name: "Energy", max: 26 },
  { property: eProperty.Resist_Heat, name: "Heat", max: 26 },
  { property: eProperty.Resist_Matter, name: "Matter", max: 26 },
  { property: eProperty.Resist_Slash, name: "Slash", max: 26 },
  { property: eProperty.Resist_Spirit, name: "Spirit", max: 26 },
  { property: eProperty.Resist_Thrust, name: "Thrust", max: 26 },
];

/** Stats that only apply to specific caster archetypes. */
const CASTER_STATS = new Set([
  eProperty.Intelligence,
  eProperty.Piety,
  eProperty.Empathy,
  eProperty.Charisma,
]);

/**
 * Returns the stat priority list filtered to this class and sorted by
 * the priority tier that matters most for a well-rounded template:
 *
 *   0 — primary class stat   (must cap — core DPS / healing stat)
 *   1 — all 9 resists        (must cap — survivability)
 *   2 — secondary class stat
 *   3 — Hits                 (nice to have at cap)
 *   4 — tertiary class stat
 *   5 — any remaining stats
 *   6 — Power / mana pool
 *   7 — class spec skills    (filled after core caps)
 *
 * The rank directly drives the scoring weight inside the algorithm, so stats
 * higher in this list receive more budget in every piece.
 */
function buildStatList(classId: number, templateLevel: number): StatTarget[] {
  const classSkillTargets = (CLASS_SKILLS[classId] ?? []).map((prop) => ({
    property: prop,
    name: SKILL_EXTRA_LABELS.get(prop) ?? getPropertyName(prop),
    max: getTemplateSkillCap(templateLevel),
  }));
  const classSkillSet = new Set(classSkillTargets.map((s) => s.property));

  const manaStat = getClassManaStat(classId);
  // A class with no power pool gains nothing from Power gems.
  const hasPowerPool = classId === 0 || classUsesPower(classId);
  // Remove caster stats that don't belong to this class.
  const filteredBaseStats = AUTO_SC_STAT_LIST.filter((s) => {
    if (s.property === eProperty.MaxMana) return hasPowerPool;
    if (!CASTER_STATS.has(s.property)) return true;
    return s.property === manaStat;
  });

  const filtered = [...filteredBaseStats, ...classSkillTargets].map((stat) => ({
    ...stat,
    max: getTemplateCapForProperty(stat.property, templateLevel) ?? stat.max,
  }));

  if (classId === 0) return filtered;

  const getOrder = (s: StatTarget): number => {
    const isResist =
      s.property >= eProperty.Resist_First &&
      s.property <= eProperty.Resist_Last;
    const importance = getClassStatImportance(s.property, classId);

    if (importance === "primary") return 0;
    if (isResist) return 1;
    if (importance === "secondary") return 2;
    if (s.property === eProperty.MaxHealth) return 3;
    if (importance === "tertiary") return 4;
    if (s.property === eProperty.MaxMana) return 6;
    if (classSkillSet.has(s.property)) return 7;
    return 5; // remaining stats (e.g. QUI for a caster)
  };

  // Stable sort: ties keep original AUTO_SC_STAT_LIST order.
  return [...filtered].sort((a, b) => getOrder(a) - getOrder(b));
}

function getPriorityStorageKey(classId: number): string {
  return `${PRIORITY_STORAGE_PREFIX}${classId}`;
}

function getExcludedStorageKey(classId: number): string {
  return `${EXCLUDED_STORAGE_PREFIX}${classId}`;
}

function getQualityStorageKey(classId: number): string {
  return `${QUALITY_STORAGE_PREFIX}${classId}`;
}

function buildPreferenceScope(
  classId: number,
  templatePreferenceKey?: string,
): string {
  const scope = (templatePreferenceKey ?? "").trim();
  return scope.length > 0 ? `${classId}_${scope}` : String(classId);
}

function getScopedPriorityStorageKey(
  classId: number,
  templatePreferenceKey?: string,
): string {
  return `${PRIORITY_STORAGE_PREFIX}${buildPreferenceScope(classId, templatePreferenceKey)}`;
}

function getScopedExcludedStorageKey(
  classId: number,
  templatePreferenceKey?: string,
): string {
  return `${EXCLUDED_STORAGE_PREFIX}${buildPreferenceScope(classId, templatePreferenceKey)}`;
}

function getScopedQualityStorageKey(
  classId: number,
  templatePreferenceKey?: string,
): string {
  return `${QUALITY_STORAGE_PREFIX}${buildPreferenceScope(classId, templatePreferenceKey)}`;
}

function applyStoredPriorityOrder(
  baseList: StatTarget[],
  storedProps: number[],
): StatTarget[] {
  const byProp = new Map(baseList.map((s) => [s.property, s]));
  const ordered: StatTarget[] = [];

  for (const prop of storedProps) {
    const stat = byProp.get(prop);
    if (!stat) continue;
    ordered.push(stat);
    byProp.delete(prop);
  }

  for (const stat of baseList) {
    if (byProp.has(stat.property)) ordered.push(stat);
  }

  return ordered;
}

function loadPriorityListForClass(
  classId: number,
  baseList: StatTarget[],
  templatePreferenceKey?: string,
): StatTarget[] {
  if (typeof window === "undefined") return baseList;
  try {
    const raw = localStorage.getItem(
      getScopedPriorityStorageKey(classId, templatePreferenceKey),
    );
    // Backward-compatibility with previous class-scoped preference key.
    const legacyRaw =
      raw ?? localStorage.getItem(getPriorityStorageKey(classId));
    if (!legacyRaw) return baseList;
    const parsed = JSON.parse(legacyRaw);
    if (!Array.isArray(parsed)) return baseList;
    const props = parsed.filter((v): v is number => typeof v === "number");
    return applyStoredPriorityOrder(baseList, props);
  } catch {
    return baseList;
  }
}

/** Stats excluded until the player says otherwise — kept in the list so they
 *  stay one click away, unlike the stats the class simply cannot use. */
function getDefaultExcludedStats(classId: number): Set<number> {
  if (classId === 0 || classBenefitsFromQuickness(classId))
    return new Set<number>();
  return new Set<number>([eProperty.Quickness]);
}

function loadExcludedStatsForClass(
  classId: number,
  baseList: StatTarget[],
  templatePreferenceKey?: string,
): Set<number> {
  const defaults = getDefaultExcludedStats(classId);
  if (typeof window === "undefined") return defaults;
  try {
    const raw = localStorage.getItem(
      getScopedExcludedStorageKey(classId, templatePreferenceKey),
    );
    // Backward-compatibility with previous class-scoped preference key.
    const legacyRaw =
      raw ?? localStorage.getItem(getExcludedStorageKey(classId));
    if (!legacyRaw) return defaults;
    const parsed = JSON.parse(legacyRaw);
    if (!Array.isArray(parsed)) return defaults;
    const validProps = new Set(baseList.map((s) => s.property));
    const props = parsed.filter(
      (v): v is number => typeof v === "number" && validProps.has(v),
    );
    return new Set<number>(props);
  } catch {
    return defaults;
  }
}

// ─── Helpers ─────────────────────────────────────────────────────────────────

function normalizeSlotQualities(
  raw: unknown,
  slotsToDefault: eInventorySlot[] = [],
  defaultQuality: number = DEFAULT_QUALITY,
): Record<number, number> {
  const next: Record<number, number> = {};

  if (raw && typeof raw === "object" && !Array.isArray(raw)) {
    for (const [slotKey, value] of Object.entries(raw)) {
      const slot = Number(slotKey);
      if (!Number.isFinite(slot)) continue;
      const quality =
        typeof value === "number"
          ? value
          : typeof value === "string"
            ? Number(value)
            : NaN;
      if (quality === EXCLUDED_QUALITY || QUALITY_OPTIONS.includes(quality))
        next[slot] = quality;
    }
  }

  for (const slot of slotsToDefault) {
    if (
      next[slot] !== EXCLUDED_QUALITY &&
      !QUALITY_OPTIONS.includes(next[slot])
    ) {
      next[slot] = defaultQuality;
    }
  }

  return next;
}

function areSlotQualitiesEqual(
  a: Record<number, number>,
  b: Record<number, number>,
): boolean {
  const aKeys = Object.keys(a);
  const bKeys = Object.keys(b);
  if (aKeys.length !== bKeys.length) return false;
  return aKeys.every((key) => a[Number(key)] === b[Number(key)]);
}

function loadSlotQualitiesForClass(
  classId: number,
  defaultQuality: number,
  templatePreferenceKey?: string,
): Record<number, number> {
  const defaults = normalizeSlotQualities({}, ARMOR_SLOTS, defaultQuality);
  if (typeof window === "undefined") return defaults;

  try {
    const raw = localStorage.getItem(
      getScopedQualityStorageKey(classId, templatePreferenceKey),
    );
    const legacyRaw =
      raw ?? localStorage.getItem(getQualityStorageKey(classId));
    if (!legacyRaw) return defaults;
    return normalizeSlotQualities(
      JSON.parse(legacyRaw),
      ARMOR_SLOTS,
      defaultQuality,
    );
  } catch {
    return defaults;
  }
}

function getTypeTag(bonusType: number): string {
  if (bonusType === eProperty.MaxHealth) return "H.P.";
  if (bonusType === eProperty.MaxMana) return "Power";
  if (bonusType >= eProperty.Resist_First && bonusType <= eProperty.Resist_Last)
    return "Resist";
  if (bonusType >= eProperty.Skill_First && bonusType <= eProperty.Skill_Last)
    return "Skill";
  if (bonusType >= eProperty.Stat_First && bonusType <= eProperty.Stat_Last)
    return "Stat";
  return "Bonus";
}

function gemValStr(bonusType: number, value: number): string {
  const isResist =
    bonusType >= eProperty.Resist_First && bonusType <= eProperty.Resist_Last;
  return `+${value}${isResist ? "%" : ""}`;
}

function calcGemUtil(bonusType: number, value: number): number {
  if (bonusType >= eProperty.Stat_First && bonusType <= eProperty.Stat_Last)
    return (value * 2) / 3;
  if (bonusType === eProperty.MaxHealth) return value * 0.25;
  if (bonusType === eProperty.MaxMana) return value * 2;
  if (bonusType >= eProperty.Resist_First && bonusType <= eProperty.Resist_Last)
    return value * 2;
  if (bonusType >= eProperty.Skill_First && bonusType <= eProperty.Skill_Last)
    return value * 5;
  return 0;
}

function computeGemsUtil(gems: GemPlacement[]): number {
  return gems.reduce((sum, g) => sum + calcGemUtil(g.bonusType, g.value), 0);
}

function fmtImbue(v: number): string {
  const s = v.toFixed(1);
  return s.endsWith(".0") ? s.slice(0, -2) : s;
}

function fmtUtil(v: number): string {
  return v.toFixed(2);
}

function getStatName(bonusType: number): string {
  return (
    AUTO_SC_STAT_LIST.find((s) => s.property === bonusType)?.name ??
    SKILL_EXTRA_LABELS.get(bonusType) ??
    getPropertyName(bonusType)
  );
}

function clonePieceResultsSnapshot(source: PieceResult[]): PieceResult[] {
  return source.map((piece) => ({
    ...piece,
    gems: piece.gems.map((gem) => ({ ...gem })),
  }));
}

function isCraftableItem(item: InventoryItem | null | undefined): boolean {
  if (!item) return true; // empty slot = available for SC
  return (
    item.id_nb?.startsWith("crafted_") === true &&
    item.craftedBy !== "Chatlog Import"
  );
}

function isSlotQualityExcluded(
  slotQualities: Record<number, number>,
  slot: eInventorySlot,
): boolean {
  return slotQualities[slot] === EXCLUDED_QUALITY;
}

/** The piece a slot is planned against: a crafted item already in the slot, or
 *  nothing — in which case the template forges a fresh one at its own level. */
function getPlannedPiece(
  item: InventoryItem | null | undefined,
): InventoryItem | null {
  return item != null && isCraftableItem(item) ? item : null;
}

/** Imbue capacity scales with item level, so the piece in the slot sets it.
 *  An empty slot is planned as the piece the template would forge for it. */
function getSlotLevel(
  item: InventoryItem | null | undefined,
  slot: eInventorySlot,
  templateLevel: number,
  classId: number,
): number {
  return (
    getPlannedPiece(item)?.level ||
    getCraftPieceLevelForSlot(
      slot,
      templateLevel,
      getRealmForClass(classId),
      getDefaultArmorTypeForSlot(slot, classId),
    )
  );
}

/** The quality a slot's plan starts from — the item's own when it holds one,
 *  otherwise the builder's default quality setting. */
function getSlotSeedQuality(
  item: InventoryItem | null | undefined,
  defaultQuality: number,
): number {
  const quality = getPlannedPiece(item)?.quality;
  if (!quality) return defaultQuality;
  return Math.min(100, Math.max(94, Math.floor(quality)));
}

/**
 * Pulls slot qualities back to what the pieces in the slots say. A slot keeps
 * whatever the user picked for as long as its item is unchanged; once the item
 * (or the default) moves, the seed wins again. Excluded slots stay excluded.
 */
function applySeedQualities(
  current: Record<number, number>,
  seeds: Record<number, number>,
  appliedSeeds: Record<number, number> | null,
): Record<number, number> {
  const next = { ...current };
  let changed = false;
  for (const [slotKey, seed] of Object.entries(seeds)) {
    const slot = Number(slotKey);
    if (appliedSeeds?.[slot] === seed) continue;
    if (next[slot] === EXCLUDED_QUALITY || next[slot] === seed) continue;
    next[slot] = seed;
    changed = true;
  }
  return changed ? next : current;
}

function extractGems(item: InventoryItem | null | undefined): GemPlacement[] {
  if (!item) return [];
  const gems: GemPlacement[] = [];
  for (let i = 1; i <= 10; i++) {
    const bType = (item as any)[`bonus${i}Type`] as number | undefined;
    const bVal = (item as any)[`bonus${i}`] as number | undefined;
    if (bType && bVal && bType !== 0 && bVal !== 0) {
      gems.push({
        bonusType: bType,
        value: bVal,
        imbue: gemCostAlgo(bType, bVal),
      });
    }
  }
  return gems;
}

function computeFixedBonuses(
  items: Record<string, InventoryItem | null>,
  excludeSlots: Set<number>,
  activeWeaponSet: "dual" | "twohand" | "ranged",
  classId: number,
): Record<number, number> {
  const ignored: number[] = [];
  if (activeWeaponSet === "dual") {
    ignored.push(eInventorySlot.TwoHandWeapon, eInventorySlot.DistanceWeapon);
  } else if (activeWeaponSet === "twohand") {
    ignored.push(
      eInventorySlot.RightHandWeapon,
      eInventorySlot.LeftHandWeapon,
      eInventorySlot.DistanceWeapon,
    );
  } else {
    ignored.push(
      eInventorySlot.RightHandWeapon,
      eInventorySlot.LeftHandWeapon,
      eInventorySlot.TwoHandWeapon,
    );
  }

  const bonuses: Record<number, number> = {};
  Object.entries(items).forEach(([slotKey, item]) => {
    if (!item) return;
    const slot = Number(slotKey);
    if (ignored.includes(slot) || excludeSlots.has(slot)) return;
    const seenTypes = new Set<number>();
    for (let i = 1; i <= 10; i++) {
      const bType = (item as any)[`bonus${i}Type`] as number | undefined;
      const bVal = (item as any)[`bonus${i}`] as number | undefined;
      if (bType && bVal && !seenTypes.has(bType)) {
        seenTypes.add(bType);
        bonuses[bType] = (bonuses[bType] ?? 0) + bVal;
      }
    }
  });

  // Match TemplateBuilder stat logic: Acuity contributes to the class mana stat
  // (except the acuity-excluded classes).
  const manaStat = getClassManaStat(classId);
  if (manaStat !== null && !ACUITY_EXCLUDED_CLASS_IDS.has(classId)) {
    const acuityVal = bonuses[eProperty.Acuity] ?? 0;
    if (acuityVal > 0) {
      bonuses[manaStat] = (bonuses[manaStat] ?? 0) + acuityVal;
    }
  }

  // Match TemplateBuilder skill logic: fold All-Skills style bonuses into
  // individual class skills so displayed values/deficits reflect the template.
  const classSkillProps = [...new Set(CLASS_SKILLS[classId] ?? [])];
  if (classSkillProps.length > 0) {
    const allMeleeBonus = bonuses[eProperty.AllMeleeWeaponSkills] ?? 0;
    const allMagicBonus = bonuses[eProperty.AllMagicSkills] ?? 0;
    const allDualBonus = bonuses[eProperty.AllDualWieldingSkills] ?? 0;
    const allArcheryBonus = bonuses[eProperty.AllArcherySkills] ?? 0;
    const allSkillsBonus = bonuses[eProperty.AllSkills] ?? 0;

    for (const prop of classSkillProps) {
      let bonus = allSkillsBonus;
      if (MELEE_WEAPON_SKILLS.has(prop)) bonus += allMeleeBonus;
      if (DUAL_WIELDING_SKILLS.has(prop)) bonus += allDualBonus;
      if (ARCHERY_SKILLS.has(prop)) bonus += allArcheryBonus;
      if (MAGIC_SKILLS.has(prop)) bonus += allMagicBonus;
      if (bonus > 0) {
        bonuses[prop] = (bonuses[prop] ?? 0) + bonus;
      }
    }
  }

  return bonuses;
}

// ─── Sub-components ───────────────────────────────────────────────────────────

interface GemLineProps {
  bonusType: number;
  value: number;
}

function GemLine({ bonusType, value }: GemLineProps) {
  const tag = getTypeTag(bonusType);
  const valStr = gemValStr(bonusType, value);
  const name = getStatName(bonusType);
  return (
    <div className="flex items-center gap-2 py-0.5 min-w-0">
      <span className="text-sm text-neutral-400 w-[46px] flex-shrink-0 italic">
        ({tag})
      </span>
      <span className="text-sm text-[#b28a57] w-[36px] flex-shrink-0 tabular-nums ysabeauBold">
        {valStr}
      </span>
      <span className="text-sm text-neutral-200 truncate">{name}</span>
    </div>
  );
}

interface QualityDropdownProps {
  value: number;
  onChange: (value: number) => void;
  isOpen: boolean;
  onOpenChange: (isOpen: boolean) => void;
}

function QualityDropdown({
  value,
  onChange,
  isOpen,
  onOpenChange,
}: QualityDropdownProps) {
  const [rect, setRect] = useState<DOMRect | null>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const listRef = useRef<HTMLDivElement>(null);
  const selectedLabel =
    QUALITY_DROPDOWN_OPTIONS.find((option) => option.value === value)?.label ??
    `${DEFAULT_QUALITY}%`;
  const dropdownWidth = rect ? Math.max(rect.width, 110) : 110;
  const dropdownHeight = Math.min(
    250,
    QUALITY_DROPDOWN_OPTIONS.length * 34 + 4,
  );
  const viewportMargin = 8;
  const gap = 2;
  const spaceBelow = rect
    ? window.innerHeight - rect.bottom - gap - viewportMargin
    : 0;
  const spaceAbove = rect ? rect.top - gap - viewportMargin : 0;
  const openUpward = rect
    ? spaceBelow < dropdownHeight && spaceAbove > spaceBelow
    : false;
  const maxHeight = rect
    ? Math.max(96, Math.min(250, openUpward ? spaceAbove : spaceBelow))
    : 250;
  const left = rect
    ? Math.min(
        Math.max(viewportMargin, rect.left),
        window.innerWidth - dropdownWidth - viewportMargin,
      )
    : viewportMargin;

  const toggle = () => {
    if (!isOpen) {
      setRect(triggerRef.current?.getBoundingClientRect() ?? null);
    }
    onOpenChange(!isOpen);
  };

  useEffect(() => {
    if (!isOpen) return;
    const close = (event: MouseEvent) => {
      if (
        !listRef.current?.contains(event.target as Node) &&
        !triggerRef.current?.contains(event.target as Node)
      ) {
        onOpenChange(false);
      }
    };
    const handleEscape = (event: KeyboardEvent) => {
      if (event.key === "Escape") onOpenChange(false);
    };
    document.addEventListener("mousedown", close);
    document.addEventListener("keydown", handleEscape);
    return () => {
      document.removeEventListener("mousedown", close);
      document.removeEventListener("keydown", handleEscape);
    };
  }, [isOpen, onOpenChange]);

  return (
    <>
      <button
        ref={triggerRef}
        type="button"
        onClick={toggle}
        className={`bt-border flex items-center justify-between gap-1 py-1 pl-2.5 pr-1.5 text-[13px] transition-colors ${
          isOpen
            ? "bg-neutral-900 text-neutral-100"
            : "bg-black/40 text-neutral-200 hover:bg-neutral-900"
        }`}
        style={{ minWidth: "6.5rem" }}
      >
        <span className="truncate">{selectedLabel}</span>
        <svg
          className={`w-3 h-3 flex-shrink-0 text-neutral-400 transition-transform duration-150 ${isOpen ? "rotate-180" : ""}`}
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
      {isOpen &&
        rect &&
        createPortal(
          <div
            ref={listRef}
            style={{
              position: "fixed",
              ...(openUpward
                ? { bottom: window.innerHeight - rect.top + gap }
                : { top: rect.bottom + gap }),
              left,
              width: dropdownWidth,
              zIndex: 99999,
              maxHeight,
            }}
            className="bt-border overflow-y-auto bg-black py-0.5 shadow-[0_14px_30px_rgba(0,0,0,0.48)]"
          >
            {QUALITY_DROPDOWN_OPTIONS.map((option) => (
              <BTMenuItemButton
                key={option.value}
                onMouseDown={(event) => {
                  event.preventDefault();
                  onChange(option.value);
                  onOpenChange(false);
                }}
                className={
                  option.value === value ? "bg-neutral-900 text-white" : ""
                }
              >
                {option.label}
              </BTMenuItemButton>
            ))}
          </div>,
          document.body,
        )}
    </>
  );
}

interface PieceCardProps {
  slot: eInventorySlot;
  label: string;
  item: InventoryItem | null | undefined;
  craftable: boolean;
  excluded: boolean;
  iconVersion: "old" | "new";
  quality: number;
  onQualityChange: (q: number) => void;
  qualityMenuOpen: boolean;
  onQualityMenuOpenChange: (isOpen: boolean) => void;
  displayGems: GemPlacement[];
  totalImbue: number;
  budget: number;
  hasRunResults: boolean;
}

function PieceCard({
  slot,
  label,
  item,
  craftable,
  excluded,
  iconVersion,
  quality,
  onQualityChange,
  qualityMenuOpen,
  onQualityMenuOpenChange,
  displayGems,
  totalImbue,
  budget,
  hasRunResults,
}: PieceCardProps) {
  const util = computeGemsUtil(displayGems);
  const isDropItem = item != null && !isCraftableItem(item);
  const isFromChatlog = item?.craftedBy === "Chatlog Import";
  const slotModel = getDefaultSlotModel(slot);
  const isEmpty = displayGems.length === 0;
  const ipFull = !excluded && totalImbue >= budget - 0.05;

  return (
    <div
      className={`bt-border mb-2 overflow-hidden transition-opacity ${
        isDropItem || excluded ? "bg-black/45 opacity-45" : "bg-neutral-950/30"
      }`}
    >
      {/* Card header */}
      <div className="bt-border-b flex items-center gap-2 bg-neutral-900/70 px-2.5 py-2">
        <div className="bt-border-strong relative h-[24px] w-[24px] flex-shrink-0 overflow-hidden bg-neutral-900">
          <div
            className="w-[24px] h-[24px] grayscale opacity-30"
            style={{
              background: getItemImageUrl2(slotModel, 0.75, iconVersion),
              backgroundRepeat: "no-repeat",
            }}
          />
          {item?.model && (
            <div
              className="absolute inset-0 pointer-events-none"
              style={{
                background:
                  "linear-gradient(to bottom, rgba(0,0,0,0.12), rgba(0,0,0,0.28))",
              }}
            />
          )}
          {isFromChatlog && (
            <div
              className="absolute inset-0 pointer-events-none"
              style={{
                background:
                  "linear-gradient(to bottom, rgba(168,85,247,0.45), rgba(168,85,247,0.20))",
              }}
            />
          )}
          {(isDropItem || excluded) && (
            <div className="absolute inset-0 pointer-events-none bg-black/35" />
          )}
        </div>
        <span className="text-[13px] ysabeauBold text-neutral-100 flex-1 underline underline-offset-2 decoration-neutral-700">
          {label}
        </span>
        {isDropItem ? (
          <span className="text-[13px] text-neutral-500 italic mr-1">drop</span>
        ) : (
          <QualityDropdown
            value={quality}
            onChange={onQualityChange}
            isOpen={qualityMenuOpen}
            onOpenChange={onQualityMenuOpenChange}
          />
        )}
        <div className="flex flex-col items-end ml-1 flex-shrink-0">
          <span className="text-[13px] text-neutral-400 tabular-nums">
            Util: {fmtUtil(util)}
          </span>
          {excluded ? (
            <span className="text-[13px] tabular-nums ysabeauBold text-neutral-500">
              Excluded
            </span>
          ) : (
            <span
              className={`text-[13px] tabular-nums ysabeauBold ${ipFull ? "text-neutral-300" : "text-neutral-500"}`}
            >
              IP: {fmtImbue(totalImbue)}&nbsp;/&nbsp;{fmtImbue(budget)}
            </span>
          )}
        </div>
      </div>
      {/* Gem lines */}
      <div className="px-2.5 py-1.5 min-h-[40px]">
        {isEmpty ? (
          <span className="text-sm text-neutral-600 italic">
            {isDropItem
              ? "—"
              : craftable && hasRunResults
                ? "No gems needed"
                : "Empty"}
          </span>
        ) : (
          displayGems.map((gem, i) => (
            <GemLine key={i} bonusType={gem.bonusType} value={gem.value} />
          ))
        )}
      </div>
    </div>
  );
}

// ─── Component ───────────────────────────────────────────────────────────────

interface Props {
  onClose: () => void;
  items: Record<string, InventoryItem | null>;
  builderClassId: number;
  templatePreferenceKey?: string;
  activeWeaponSet: "dual" | "twohand" | "ranged";
  disabledSlots: Set<eInventorySlot>;
  templateLevel: number;
  defaultQuality: number;
  onApply: (results: PieceResult[]) => void;
  onClearSlots: (slots: eInventorySlot[]) => void;
}

export function AutoSpellcraft({
  onClose,
  items,
  builderClassId,
  templatePreferenceKey,
  activeWeaponSet,
  disabledSlots,
  templateLevel,
  defaultQuality,
  onApply,
  onClearSlots,
}: Props) {
  const { iconVersion } = useIconVersion();
  const classBasePriorityList = useMemo(
    () => buildStatList(builderClassId, templateLevel),
    [builderClassId, templateLevel],
  );

  const [priorityList, setPriorityList] = useState<StatTarget[]>(() =>
    loadPriorityListForClass(
      builderClassId,
      buildStatList(builderClassId, templateLevel),
      templatePreferenceKey,
    ),
  );
  const [slotQualities, setSlotQualities] = useState<Record<number, number>>(
    () =>
      loadSlotQualitiesForClass(
        builderClassId,
        defaultQuality,
        templatePreferenceKey,
      ),
  );
  const [reseedToken, setReseedToken] = useState(0);
  const appliedSeedQualitiesRef = useRef<Record<number, number> | null>(null);
  const [results, setResults] = useState<PieceResult[] | null>(null);
  const [liveResults, setLiveResults] = useState<PieceResult[] | null>(null);
  const [dragIndex, setDragIndex] = useState<number | null>(null);
  const [dragOverIndex, setDragOverIndex] = useState<number | null>(null);
  const rowRefs = useRef(new Map<number, HTMLDivElement>());
  const [openQualitySlot, setOpenQualitySlot] = useState<eInventorySlot | null>(
    null,
  );
  const [isCalculating, setIsCalculating] = useState(false);
  const [progress, setProgress] = useState<{
    done: number;
    total: number;
  } | null>(null);
  const [excludedStats, setExcludedStats] = useState<Set<number>>(() =>
    loadExcludedStatsForClass(
      builderClassId,
      buildStatList(builderClassId, templateLevel),
      templatePreferenceKey,
    ),
  );
  const abortRef = useRef<AbortController | null>(null);
  const bestSoFarRef = useRef<PieceResult[] | null>(null);
  const itemListRef = useRef<HTMLDivElement>(null);

  const cancelActiveCalculation = useCallback(() => {
    abortRef.current?.abort();
    abortRef.current = null;
    bestSoFarRef.current = null;
    setIsCalculating(false);
    setProgress(null);
    setLiveResults(null);
  }, []);

  useEffect(() => {
    if (openQualitySlot === null) return;
    const list = itemListRef.current;
    if (!list) return;

    const closeOpenDropdown = () => setOpenQualitySlot(null);
    list.addEventListener("scroll", closeOpenDropdown, { passive: true });
    return () => {
      list.removeEventListener("scroll", closeOpenDropdown);
    };
  }, [openQualitySlot]);

  useEffect(() => {
    cancelActiveCalculation();
    setPriorityList(
      loadPriorityListForClass(
        builderClassId,
        classBasePriorityList,
        templatePreferenceKey,
      ),
    );
    setExcludedStats(
      loadExcludedStatsForClass(
        builderClassId,
        classBasePriorityList,
        templatePreferenceKey,
      ),
    );
    setSlotQualities(
      loadSlotQualitiesForClass(
        builderClassId,
        defaultQuality,
        templatePreferenceKey,
      ),
    );
    // Freshly loaded preferences know nothing about the pieces in the slots —
    // make the next seed pass apply to every slot again.
    appliedSeedQualitiesRef.current = null;
    setReseedToken((token) => token + 1);
    setResults(null);
    setLiveResults(null);
  }, [
    builderClassId,
    classBasePriorityList,
    templatePreferenceKey,
    defaultQuality,
    cancelActiveCalculation,
  ]);

  useEffect(() => {
    if (typeof window === "undefined") return;
    try {
      localStorage.setItem(
        getScopedPriorityStorageKey(builderClassId, templatePreferenceKey),
        JSON.stringify(priorityList.map((s) => s.property)),
      );
    } catch {
      // Ignore storage failures (private mode/quota).
    }
  }, [builderClassId, priorityList, templatePreferenceKey]);

  useEffect(() => {
    if (typeof window === "undefined") return;
    try {
      localStorage.setItem(
        getScopedExcludedStorageKey(builderClassId, templatePreferenceKey),
        JSON.stringify([...excludedStats]),
      );
    } catch {
      // Ignore storage failures (private mode/quota).
    }
  }, [builderClassId, excludedStats, templatePreferenceKey]);

  useEffect(() => {
    if (typeof window === "undefined") return;
    try {
      localStorage.setItem(
        getScopedQualityStorageKey(builderClassId, templatePreferenceKey),
        JSON.stringify(slotQualities),
      );
    } catch {
      // Ignore storage failures (private mode/quota).
    }
  }, [builderClassId, slotQualities, templatePreferenceKey]);

  // ── Derived data ─────────────────────────────────────────────────────────────

  const allSCSlots = useMemo(
    () => [...ARMOR_SLOTS, ...getActiveWeaponSlots(activeWeaponSet)],
    [activeWeaponSet],
  );

  useEffect(() => {
    setSlotQualities((prev) => {
      const next = normalizeSlotQualities(prev, allSCSlots, defaultQuality);
      return areSlotQualitiesEqual(prev, next) ? prev : next;
    });
  }, [allSCSlots, defaultQuality]);

  const slotLevels = useMemo(() => {
    const levels: Record<number, number> = {};
    for (const slot of allSCSlots) {
      levels[slot] = getSlotLevel(
        items[slot] as InventoryItem | null | undefined,
        slot,
        templateLevel,
        builderClassId,
      );
    }
    return levels;
  }, [allSCSlots, items, templateLevel, builderClassId]);

  const seedQualities = useMemo(() => {
    const seeds: Record<number, number> = {};
    for (const slot of allSCSlots) {
      seeds[slot] = getSlotSeedQuality(
        items[slot] as InventoryItem | null | undefined,
        defaultQuality,
      );
    }
    return seeds;
  }, [allSCSlots, items, defaultQuality]);

  useEffect(() => {
    setSlotQualities((prev) =>
      applySeedQualities(prev, seedQualities, appliedSeedQualitiesRef.current),
    );
    appliedSeedQualitiesRef.current = seedQualities;
  }, [seedQualities, reseedToken]);

  const craftableSlots = useMemo(
    () =>
      allSCSlots.filter(
        (slot) =>
          !disabledSlots.has(slot) &&
          !isSlotQualityExcluded(slotQualities, slot) &&
          isCraftableItem(items[slot] as InventoryItem | null | undefined),
      ),
    [allSCSlots, items, disabledSlots, slotQualities],
  );

  const fixedExcludedSlots = useMemo(() => {
    const s = new Set<number>(craftableSlots.map((slot) => Number(slot)));
    for (const slot of disabledSlots) s.add(Number(slot));
    return s;
  }, [craftableSlots, disabledSlots]);

  const templateExcludedSlots = useMemo(() => {
    const s = new Set<number>();
    for (const slot of disabledSlots) s.add(Number(slot));
    return s;
  }, [disabledSlots]);

  const fixedBonuses = useMemo(
    () =>
      computeFixedBonuses(
        items,
        fixedExcludedSlots,
        activeWeaponSet,
        builderClassId,
      ),
    [items, fixedExcludedSlots, activeWeaponSet, builderClassId],
  );

  // Current totals from the open template (used for pre-calc UI display).
  const templateBonuses = useMemo(
    () =>
      computeFixedBonuses(
        items,
        templateExcludedSlots,
        activeWeaponSet,
        builderClassId,
      ),
    [items, templateExcludedSlots, activeWeaponSet, builderClassId],
  );

  const realm = getRealmForClass(builderClassId);

  /** Stats the user has not excluded — only these are passed to the algorithm. */
  const effectivePriorityList = useMemo(
    () => priorityList.filter((s) => !excludedStats.has(s.property)),
    [priorityList, excludedStats],
  );

  const templateDeficit = useMemo(() => {
    const d: Record<number, number> = {};
    for (const stat of priorityList) {
      d[stat.property] = Math.max(
        0,
        stat.max - (templateBonuses[stat.property] ?? 0),
      );
    }
    return d;
  }, [templateBonuses, priorityList]);

  const resultBySlot = useMemo(() => {
    if (!results) return {} as Record<number, PieceResult>;
    return Object.fromEntries(results.map((r) => [r.slot, r]));
  }, [results]);

  const previewResults = isCalculating ? liveResults : results;
  const hasPreviewResults = previewResults !== null;

  /** During calculation shows the live best-so-far candidate;
   *  falls back to final confirmed results otherwise. */
  const displayResultBySlot = useMemo(() => {
    if (isCalculating && liveResults)
      return Object.fromEntries(liveResults.map((r) => [r.slot, r]));
    return resultBySlot;
  }, [isCalculating, liveResults, resultBySlot]);

  const previewScUtil = useMemo(() => {
    if (!previewResults) return null;
    return previewResults.reduce((sum, r) => sum + computeGemsUtil(r.gems), 0);
  }, [previewResults]);

  const previewBonuses = useMemo((): Record<number, number> | null => {
    if (!previewResults) return null;

    const replacedOrExcludedSlots = new Set<number>();
    for (const slot of disabledSlots) replacedOrExcludedSlots.add(Number(slot));
    for (const piece of previewResults) {
      replacedOrExcludedSlots.add(Number(piece.slot));
    }

    const mixedBonuses = computeFixedBonuses(
      items,
      replacedOrExcludedSlots,
      activeWeaponSet,
      builderClassId,
    );

    for (const piece of previewResults) {
      for (const gem of piece.gems) {
        mixedBonuses[gem.bonusType] =
          (mixedBonuses[gem.bonusType] ?? 0) + gem.value;
      }
    }

    return mixedBonuses;
  }, [previewResults, disabledSlots, items, activeWeaponSet, builderClassId]);

  const fixedUtil = useMemo(() => {
    let util = 0;
    for (const [prop, val] of Object.entries(fixedBonuses)) {
      util += calcGemUtil(Number(prop), val);
    }
    return util;
  }, [fixedBonuses]);

  const previewRemainingDeficit = useMemo((): Record<number, number> | null => {
    if (!previewBonuses) return null;
    const d: Record<number, number> = {};
    for (const stat of priorityList) {
      d[stat.property] = Math.max(
        0,
        stat.max - (previewBonuses[stat.property] ?? 0),
      );
    }
    return d;
  }, [previewBonuses, priorityList]);

  const previewMissingUtil = useMemo(() => {
    if (!previewRemainingDeficit) return null;
    return effectivePriorityList.reduce((sum, stat) => {
      const def = previewRemainingDeficit[stat.property] ?? 0;
      return sum + (def > 0 ? calcGemUtil(stat.property, def) : 0);
    }, 0);
  }, [previewRemainingDeficit, effectivePriorityList]);

  // ── Handlers ─────────────────────────────────────────────────────────────────

  /** Ends the run early and keeps the best combination found so far. */
  const finishWithBestSoFar = useCallback(() => {
    const controller = abortRef.current;
    if (!controller) return;
    const best = bestSoFarRef.current;
    controller.abort();
    abortRef.current = null;
    setIsCalculating(false);
    setProgress(null);
    setLiveResults(null);
    setResults(best);
  }, []);

  const handleRun = useCallback(async () => {
    // Abort any in-flight calculation.
    cancelActiveCalculation();
    const controller = new AbortController();
    abortRef.current = controller;

    const isCurrentRun = (): boolean =>
      abortRef.current === controller && !controller.signal.aborted;

    setIsCalculating(true);
    setProgress({ done: 0, total: 1 });
    setResults(null);
    setLiveResults(null);
    bestSoFarRef.current = null;

    let stagnationTimer: ReturnType<typeof setTimeout> | undefined;
    const restartStagnationTimer = (): void => {
      clearTimeout(stagnationTimer);
      stagnationTimer = setTimeout(() => {
        if (isCurrentRun()) finishWithBestSoFar();
      }, STAGNATION_TIMEOUT_MS);
    };
    restartStagnationTimer();

    try {
      const best = await runAutoSpellcraftOptimal({
        craftableSlots,
        slotQualities,
        slotLevels,
        fixedBonuses,
        priorityList: effectivePriorityList,
        realm,
        signal: controller.signal,
        onProgress: (done, total) => {
          if (isCurrentRun()) setProgress({ done, total });
        },
        // Keep preview separate from final output. Final results are committed
        // only once the run completes — or when Stop takes the best so far.
        onBestUpdate: (r) => {
          if (!isCurrentRun()) return;
          restartStagnationTimer();
          const snapshot = clonePieceResultsSnapshot(r);
          bestSoFarRef.current = snapshot;
          setLiveResults(snapshot);
        },
        onCurrentUpdate: (r) => {
          if (isCurrentRun()) setLiveResults(clonePieceResultsSnapshot(r));
        },
      });

      if (isCurrentRun()) {
        setResults(clonePieceResultsSnapshot(best));
      }
    } finally {
      clearTimeout(stagnationTimer);
      if (abortRef.current === controller) {
        abortRef.current = null;
        setIsCalculating(false);
        setLiveResults(null);
        setProgress(null);
      }
    }
  }, [
    craftableSlots,
    slotQualities,
    slotLevels,
    fixedBonuses,
    effectivePriorityList,
    realm,
    cancelActiveCalculation,
    finishWithBestSoFar,
  ]);

  const handleStop = finishWithBestSoFar;

  const handleApply = useCallback(() => {
    if (!results) return;
    onApply(results);
    onClose();
  }, [results, onApply, onClose]);

  const handleClear = useCallback(() => {
    cancelActiveCalculation();
    setResults(null);
    // Clear craftable (non-drop) armor and weapon slots in the template
    const slotsToClear = allSCSlots.filter(
      (slot) =>
        !isSlotQualityExcluded(slotQualities, slot) &&
        isCraftableItem(items[slot] as InventoryItem | null | undefined),
    );
    if (slotsToClear.length > 0) onClearSlots(slotsToClear);
  }, [allSCSlots, items, slotQualities, onClearSlots, cancelActiveCalculation]);

  const handleExclude = useCallback(
    (property: number) => {
      cancelActiveCalculation();
      setExcludedStats((prev) => {
        const next = new Set(prev);
        if (next.has(property)) next.delete(property);
        else next.add(property);
        return next;
      });
      setResults(null);
    },
    [cancelActiveCalculation],
  );

  const moveStat = useCallback(
    (from: number, to: number) => {
      if (from === to) return;
      cancelActiveCalculation();
      setPriorityList((prev) => {
        const next = [...prev];
        const [moved] = next.splice(from, 1);
        next.splice(to, 0, moved);
        return next;
      });
      setResults(null);
    },
    [cancelActiveCalculation],
  );

  /** Nearest row to a pointer position, so dragging past either end still
   * resolves to the first/last row. */
  const findRowIndexAt = useCallback((clientY: number) => {
    let best: number | null = null;
    let bestDistance = Infinity;
    rowRefs.current.forEach((el, index) => {
      const rect = el.getBoundingClientRect();
      const distance = Math.abs(clientY - (rect.top + rect.height / 2));
      if (distance < bestDistance) {
        bestDistance = distance;
        best = index;
      }
    });
    return best;
  }, []);

  const handleRowPointerDown = useCallback(
    (origIndex: number, e: React.PointerEvent) => {
      if (isCalculating || e.button !== 0) return;
      const startY = e.clientY;
      let started = false;
      let target = origIndex;

      const onMove = (ev: PointerEvent) => {
        if (!started) {
          if (Math.abs(ev.clientY - startY) < DRAG_START_THRESHOLD_PX) return;
          started = true;
          setDragIndex(origIndex);
        }
        const over = findRowIndexAt(ev.clientY);
        if (over !== null) {
          target = over;
          setDragOverIndex(over);
        }
      };
      const onEnd = () => {
        window.removeEventListener("pointermove", onMove);
        window.removeEventListener("pointerup", onEnd);
        window.removeEventListener("pointercancel", onEnd);
        if (started) moveStat(origIndex, target);
        setDragIndex(null);
        setDragOverIndex(null);
      };

      window.addEventListener("pointermove", onMove);
      window.addEventListener("pointerup", onEnd);
      window.addEventListener("pointercancel", onEnd);
    },
    [findRowIndexAt, isCalculating, moveStat],
  );

  /** Priority list sorted for display:
   * - Active stats with remaining deficit > 0 come first (in priority order)
   * - Excluded stats always appear at the bottom (user may re-include them)
   * - Fully-capped active stats are hidden — nothing left to fill
   */
  const displayList = useMemo(() => {
    const effectiveDeficit = previewRemainingDeficit ?? templateDeficit;
    return [
      ...priorityList
        .map((stat, index) => ({ stat, index }))
        .filter(({ stat }) => !excludedStats.has(stat.property))
        .filter(({ stat }) => (effectiveDeficit[stat.property] ?? 0) > 0),
      ...priorityList
        .map((stat, index) => ({ stat, index }))
        .filter(({ stat }) => excludedStats.has(stat.property)),
    ];
  }, [priorityList, excludedStats, previewRemainingDeficit, templateDeficit]);

  const orderedSCSlots = useMemo(() => {
    return [...allSCSlots].sort((a, b) => {
      const aExcluded = isSlotQualityExcluded(slotQualities, a);
      const bExcluded = isSlotQualityExcluded(slotQualities, b);
      if (aExcluded !== bExcluded) return aExcluded ? 1 : -1;

      const aDrop = !isCraftableItem(
        items[a] as InventoryItem | null | undefined,
      );
      const bDrop = !isCraftableItem(
        items[b] as InventoryItem | null | undefined,
      );
      if (aDrop !== bDrop) return aDrop ? 1 : -1;

      return allSCSlots.indexOf(a) - allSCSlots.indexOf(b);
    });
  }, [allSCSlots, items, slotQualities]);

  const hasResults = results !== null;
  const hasApplicableResults =
    hasResults && results.some((r) => r.gems.length > 0);
  const allCapped = effectivePriorityList.every(
    (s) =>
      ((previewRemainingDeficit ?? templateDeficit)[s.property] ?? 0) === 0,
  );
  const progressRatio = progress
    ? progress.done / Math.max(1, progress.total)
    : 0;
  const progressPctRaw = Math.round(progressRatio * 100);
  const progressPct = progress
    ? progress.done > 0
      ? Math.min(100, Math.max(1, progressPctRaw))
      : 0
    : 0;
  const progressText = progress
    ? progress.done === 0
      ? "0%"
      : progressPctRaw === 0
        ? "<1%"
        : `${Math.min(100, progressPctRaw)}%`
    : "0%";

  // ── Render ───────────────────────────────────────────────────────────────────

  return createPortal(
    <div
      className="fixed inset-0 z-[9999] flex items-center justify-center"
      style={{ background: "rgba(0,0,0,0.55)" }}
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div
        className="nine-slice-frame relative flex flex-col"
        style={
          {
            width: 900,
            aspectRatio: "2500 / 1643",
            maxWidth: "calc(100vw - 48px)",
            maxHeight: "calc(100vh - 48px)",
            "--nine-slice-border": "8px",
          } as CSSProperties
        }
        onMouseDown={(e) => e.stopPropagation()}
      >
        <BTTooltip tooltip="Close">
          <button
            onClick={onClose}
            aria-label="Close"
            className="absolute right-0 top-0 z-30 h-[25px] w-[25px] cursor-pointer"
          />
        </BTTooltip>
        <img
          src="/client/ui/CloseCorner50.webp"
          alt=""
          draggable={false}
          className="pointer-events-none absolute right-0 top-0 z-20 h-[24px] w-[24px]"
        />
        <div className="relative flex h-[34px] flex-shrink-0 items-center justify-between pl-4 pr-[30px] pt-3">
          <div className="relative z-10 flex flex-shrink-0 items-center gap-2">
            <BTTextButton className="w-[110px]" onClick={handleClear}>
              Clear Stats
            </BTTextButton>
            <BTChip
              surface="flat"
              tone="highlight"
              className="bt-border h-[32px] px-2 text-[13px]"
            >
              {craftableSlots.length} items
            </BTChip>
            {hasApplicableResults && (
              <BTTextButton className="w-[90px]" onClick={handleApply}>
                Apply
              </BTTextButton>
            )}
          </div>
          <div className="pointer-events-none absolute inset-0 flex items-center justify-center pt-3">
            <div className="ysabeauBold text-lg text-white outlineText">
              Auto Spellcraft
            </div>
          </div>
          <div className="relative z-10 flex flex-shrink-0 items-center gap-2">
            <BTTextButton
              className="w-[110px]"
              onClick={handleRun}
              disabled={craftableSlots.length === 0 || isCalculating}
            >
              {isCalculating ? (
                <span className="flex items-center justify-center gap-1.5">
                  <svg
                    className="h-3.5 w-3.5 animate-spin"
                    xmlns="http://www.w3.org/2000/svg"
                    fill="none"
                    viewBox="0 0 24 24"
                  >
                    <circle
                      className="opacity-25"
                      cx="12"
                      cy="12"
                      r="10"
                      stroke="currentColor"
                      strokeWidth="4"
                    />
                    <path
                      className="opacity-75"
                      fill="currentColor"
                      d="M4 12a8 8 0 018-8v8z"
                    />
                  </svg>
                  {progressText}
                </span>
              ) : (
                "Calculate"
              )}
            </BTTextButton>
            <BTTextButton
              className="w-[90px]"
              onClick={handleStop}
              disabled={!isCalculating}
            >
              Stop
            </BTTextButton>
          </div>
        </div>

        {/* ── Progress bar (visible while calculating) ── */}
        {isCalculating && progress && (
          <div className="mt-[10px] flex-shrink-0 bg-neutral-900/50 px-3 py-1">
            <div className="flex items-center justify-between">
              <span className="text-[14px] text-neutral-400">
                Optimizing combinations…
              </span>
              <span className="ysabeauBold text-[14px] tabular-nums text-neutral-300">
                {progress.done} / {progress.total}
              </span>
            </div>
            <div className="mb-1.5 text-[14px] leading-tight text-neutral-400">
              <div>
                Stop keeps the best combination so far, and the run ends once a
                minute passes with no improvement.
              </div>
              <div>
                Changing quality/priority/excluded stats cancels the run.
              </div>
            </div>
            <BTProgressBar
              surface="flat"
              percent={progressPct}
              className="bt-border h-[8px] p-0"
              fillClassName="h-full bg-[#705837] bg-none transition-all duration-75"
            />
          </div>
        )}

        <div className="flex flex-1 min-h-0 overflow-hidden pt-3 pb-3">
          <div
            ref={itemListRef}
            className="overflow-y-auto border-r border-[color:var(--bt-border-color-subtle)] py-1.5 pl-5 pr-2"
            style={{ width: 456, flexShrink: 0 }}
          >
            {orderedSCSlots.map((slot) => {
              const item = items[slot] as InventoryItem | null | undefined;
              const craftable = craftableSlots.includes(slot);
              const excluded = isSlotQualityExcluded(slotQualities, slot);
              const result = displayResultBySlot[slot];
              const displayGems: GemPlacement[] = result
                ? result.gems
                : extractGems(item);
              const imbue = result
                ? result.totalImbue
                : totalImbueCostAlgo(displayGems.map((g) => g.imbue));
              const quality =
                slotQualities[slot] ?? seedQualities[slot] ?? defaultQuality;
              const budget = result
                ? result.budget
                : getItemBudget(quality, slotLevels[slot]);
              return (
                <PieceCard
                  key={slot}
                  slot={slot}
                  label={SLOT_LABELS[slot]}
                  item={item}
                  craftable={craftable}
                  excluded={excluded}
                  iconVersion={iconVersion}
                  quality={quality}
                  onQualityChange={(q) => {
                    cancelActiveCalculation();
                    setSlotQualities((prev) => ({ ...prev, [slot]: q }));
                    setResults(null);
                    setOpenQualitySlot(null);
                  }}
                  qualityMenuOpen={openQualitySlot === slot}
                  onQualityMenuOpenChange={(isOpen) =>
                    setOpenQualitySlot(isOpen ? slot : null)
                  }
                  displayGems={displayGems}
                  totalImbue={imbue}
                  budget={budget}
                  hasRunResults={hasPreviewResults}
                />
              );
            })}
          </div>

          {/* Right: utility summary + priority list */}
          <div className="flex flex-col flex-1 min-w-0 overflow-hidden pr-5">
            {hasPreviewResults && previewScUtil !== null && (
              <div className="bt-border-b flex-shrink-0 space-y-1 px-2 py-2">
                <div className="flex items-center justify-between text-sm">
                  <span className="text-neutral-400">
                    {isCalculating
                      ? "Preview Util (Best So Far)"
                      : "Util From Equipped Spellcraft"}
                  </span>
                  <span className="text-neutral-100 tabular-nums ysabeauBold">
                    {fmtUtil(previewScUtil)}
                  </span>
                </div>
                <div className="flex items-center justify-between text-sm">
                  <span className="text-neutral-400">Total Utility</span>
                  <span className="text-neutral-100 tabular-nums ysabeauBold">
                    {fmtUtil(previewScUtil + fixedUtil)}
                  </span>
                </div>
                <div className="flex items-center justify-between text-sm">
                  <span className="text-neutral-400">Missing Utility</span>
                  <span
                    className={`tabular-nums ysabeauBold text-sm ${(previewMissingUtil ?? 0) > 0 ? "text-[#b28a57]" : "text-emerald-400"}`}
                  >
                    {fmtUtil(previewMissingUtil ?? 0)}
                  </span>
                </div>
              </div>
            )}

            <div className="flex-shrink-0 px-2 pb-1 pt-2.5">
              <div className="ysabeauBold text-sm uppercase text-neutral-400">
                Stat Priority
              </div>
              <div className="mt-0.5 text-[14px] text-neutral-400">
                Drag rows to reorder priority — × excludes from spellcraft
              </div>
            </div>

            <div className="flex-1 overflow-y-auto pl-1 pr-2 pb-2">
              <div className="space-y-px">
                {displayList.map(({ stat, index: origIndex }, visualIndex) => {
                  const templateValue = templateBonuses[stat.property] ?? 0;
                  const previewValue =
                    previewBonuses?.[stat.property] ?? templateValue;
                  const shownValue = hasPreviewResults
                    ? previewValue
                    : templateValue;
                  const remaining = Math.max(0, stat.max - shownValue);
                  const templateRemaining = templateDeficit[stat.property] ?? 0;
                  const isCapped = remaining === 0;
                  const isFilledBySC =
                    hasPreviewResults &&
                    templateRemaining > 0 &&
                    remaining === 0;
                  const isDragging = dragIndex === origIndex;
                  const isTarget =
                    dragOverIndex === origIndex && dragIndex !== origIndex;
                  const tag = getTypeTag(stat.property);
                  const isExcluded = excludedStats.has(stat.property);

                  return (
                    <div
                      key={stat.property}
                      ref={(el) => {
                        if (el) rowRefs.current.set(origIndex, el);
                        else rowRefs.current.delete(origIndex);
                      }}
                      onPointerDown={(e) => handleRowPointerDown(origIndex, e)}
                      style={{ touchAction: "none" }}
                      className={[
                        "bt-border flex select-none items-center gap-2 px-2.5 py-2",
                        "cursor-grab transition-colors duration-100 active:cursor-grabbing",
                        isDragging ? "scale-[0.99] opacity-45" : "",
                        isTarget
                          ? "border-neutral-500 bg-neutral-700/45"
                          : isExcluded
                            ? "bg-black/45 hover:bg-black/55"
                            : "bg-neutral-950/25 hover:border-neutral-700 hover:bg-neutral-800/50",
                      ]
                        .filter(Boolean)
                        .join(" ")}
                    >
                      <span className="text-[13px] text-neutral-500 w-6 text-right flex-shrink-0 tabular-nums">
                        {isExcluded ? "-" : `${visualIndex + 1}.`}
                      </span>
                      <span className="text-[13px] text-neutral-500 w-[52px] flex-shrink-0 italic">
                        ({tag})
                      </span>
                      <span
                        className={`text-[13px] ysabeauBold flex-1 min-w-0 truncate ${
                          isExcluded
                            ? "text-red-300/60"
                            : isCapped
                              ? "text-neutral-600"
                              : isFilledBySC
                                ? "text-emerald-400"
                                : "text-neutral-100"
                        }`}
                      >
                        {stat.name}
                      </span>
                      <span className="text-[13px] text-neutral-400 tabular-nums flex-shrink-0 mx-1">
                        {shownValue}/{stat.max}
                      </span>
                      {isExcluded ? (
                        <span className="text-[13px] text-red-400 w-[44px] text-right flex-shrink-0 ysabeauBold">
                          skip
                        </span>
                      ) : isCapped ? (
                        <span className="text-[13px] text-neutral-600 w-[44px] text-right flex-shrink-0">
                          capped
                        </span>
                      ) : isFilledBySC ? (
                        <span className="text-[13px] text-emerald-400 w-[44px] text-right flex-shrink-0 ysabeauBold">
                          done
                        </span>
                      ) : (
                        <span className="text-[13px] text-[#b28a57] w-[44px] text-right flex-shrink-0 tabular-nums ysabeauBold">
                          -{remaining}
                        </span>
                      )}
                      <BTTooltip
                        tooltip={
                          isExcluded
                            ? "Re-include in spellcraft"
                            : "Exclude from spellcraft"
                        }
                      >
                        <button
                          onPointerDown={(e) => e.stopPropagation()}
                          onClick={(e) => {
                            e.stopPropagation();
                            handleExclude(stat.property);
                          }}
                          className={`ml-1 text-sm w-5 h-5 flex items-center justify-center flex-shrink-0 transition-colors ysabeauBold ${
                            isExcluded
                              ? "text-red-400 hover:text-[#b28a57] bg-red-900/40"
                              : "text-neutral-500 hover:text-red-400 hover:bg-neutral-700"
                          }`}
                        >
                          {isExcluded ? "+" : "×"}
                        </button>
                      </BTTooltip>
                    </div>
                  );
                })}
              </div>

              {/* All-capped message */}
              {hasResults && allCapped && (
                <BTEmptyState className="mt-3 px-1 leading-relaxed">
                  All stats already capped by other items — no SC gems required.
                </BTEmptyState>
              )}
            </div>
          </div>
        </div>
      </div>
    </div>,
    document.body,
  );
}
