import { useMemo, useState, useCallback, useRef, useEffect } from "react";
import { createPortal } from "react-dom";
import { eInventorySlot, eProperty, getPropertyName } from "../../util";
import { InventoryItem } from "../auctionhouse/types";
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
  getClassManaStat,
  getClassStatImportance,
} from "./shared";
import {
  runAutoSpellcraft,
  runAutoSpellcraftOptimal,
  analyzeAutoSpellcraftResults,
  AUTO_SC_ALGO_VERSION,
  gemCostAlgo,
  totalImbueCostAlgo,
  getItemBudget,
  type StatTarget,
  type PieceResult,
  type GemPlacement,
} from "./autoSpellcraftAlgo";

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

function getActiveWeaponSlots(
  activeWeaponSet: "dual" | "twohand" | "ranged",
): eInventorySlot[] {
  if (activeWeaponSet === "dual")
    return [eInventorySlot.RightHandWeapon, eInventorySlot.LeftHandWeapon];
  if (activeWeaponSet === "twohand") return [eInventorySlot.TwoHandWeapon];
  return [eInventorySlot.DistanceWeapon];
}

const DEFAULT_QUALITY = 100;
const QUALITY_OPTIONS = [94, 95, 96, 97, 98, 99, 100];
const PRIORITY_STORAGE_PREFIX = "templateBuilder_autoSpellcraft_priority_";
const EXCLUDED_STORAGE_PREFIX = "templateBuilder_autoSpellcraft_excluded_";
const QUALITY_STORAGE_PREFIX = "templateBuilder_autoSpellcraft_quality_";
const SKILL_CAP = 11;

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
function buildStatList(classId: number): StatTarget[] {
  const classSkillTargets = (CLASS_SKILLS[classId] ?? []).map((prop) => ({
    property: prop,
    name: SKILL_EXTRA_LABELS.get(prop) ?? getPropertyName(prop),
    max: SKILL_CAP,
  }));
  const classSkillSet = new Set(classSkillTargets.map((s) => s.property));

  const manaStat = getClassManaStat(classId);
  // Remove caster stats that don't belong to this class.
  const filteredBaseStats = AUTO_SC_STAT_LIST.filter((s) => {
    if (!CASTER_STATS.has(s.property)) return true;
    return s.property === manaStat;
  });

  const filtered = [...filteredBaseStats, ...classSkillTargets];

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

function loadExcludedStatsForClass(
  classId: number,
  baseList: StatTarget[],
  templatePreferenceKey?: string,
): Set<number> {
  if (typeof window === "undefined") return new Set<number>();
  try {
    const raw = localStorage.getItem(
      getScopedExcludedStorageKey(classId, templatePreferenceKey),
    );
    // Backward-compatibility with previous class-scoped preference key.
    const legacyRaw =
      raw ?? localStorage.getItem(getExcludedStorageKey(classId));
    if (!legacyRaw) return new Set<number>();
    const parsed = JSON.parse(legacyRaw);
    if (!Array.isArray(parsed)) return new Set<number>();
    const validProps = new Set(baseList.map((s) => s.property));
    const props = parsed.filter(
      (v): v is number => typeof v === "number" && validProps.has(v),
    );
    return new Set<number>(props);
  } catch {
    return new Set<number>();
  }
}

// ─── Helpers ─────────────────────────────────────────────────────────────────

function normalizeSlotQualities(
  raw: unknown,
  slotsToDefault: eInventorySlot[] = [],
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
      if (QUALITY_OPTIONS.includes(quality)) next[slot] = quality;
    }
  }

  for (const slot of slotsToDefault) {
    if (!QUALITY_OPTIONS.includes(next[slot])) next[slot] = DEFAULT_QUALITY;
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
  templatePreferenceKey?: string,
): Record<number, number> {
  const defaults = normalizeSlotQualities({}, ARMOR_SLOTS);
  if (typeof window === "undefined") return defaults;

  try {
    const raw = localStorage.getItem(
      getScopedQualityStorageKey(classId, templatePreferenceKey),
    );
    const legacyRaw =
      raw ?? localStorage.getItem(getQualityStorageKey(classId));
    if (!legacyRaw) return defaults;
    return normalizeSlotQualities(JSON.parse(legacyRaw), ARMOR_SLOTS);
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

async function copyTextToClipboard(text: string): Promise<boolean> {
  if (
    typeof navigator !== "undefined" &&
    navigator.clipboard &&
    typeof navigator.clipboard.writeText === "function"
  ) {
    try {
      await navigator.clipboard.writeText(text);
      return true;
    } catch {
      // Fallback to document copy path.
    }
  }

  if (typeof document === "undefined") return false;

  const textarea = document.createElement("textarea");
  textarea.value = text;
  textarea.setAttribute("readonly", "");
  textarea.style.position = "fixed";
  textarea.style.opacity = "0";
  textarea.style.pointerEvents = "none";
  document.body.appendChild(textarea);
  textarea.select();
  textarea.setSelectionRange(0, text.length);

  let copied = false;
  try {
    copied = document.execCommand("copy");
  } catch {
    copied = false;
  }

  document.body.removeChild(textarea);
  return copied;
}

function isCraftableItem(item: InventoryItem | null | undefined): boolean {
  if (!item) return true; // empty slot = available for SC
  return (
    item.id_nb?.startsWith("crafted_") === true &&
    item.craftedBy !== "Chatlog Import"
  );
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
      <span className="text-xs text-neutral-400 w-[46px] flex-shrink-0 italic">
        ({tag})
      </span>
      <span className="text-xs text-cyan-300 w-[36px] flex-shrink-0 tabular-nums font-semibold">
        {valStr}
      </span>
      <span className="text-xs text-neutral-200 truncate">{name}</span>
    </div>
  );
}

interface PieceCardProps {
  label: string;
  item: InventoryItem | null | undefined;
  craftable: boolean;
  quality: number;
  onQualityChange: (q: number) => void;
  displayGems: GemPlacement[];
  totalImbue: number;
  budget: number;
  hasRunResults: boolean;
}

function PieceCard({
  label,
  item,
  craftable,
  quality,
  onQualityChange,
  displayGems,
  totalImbue,
  budget,
  hasRunResults,
}: PieceCardProps) {
  const util = computeGemsUtil(displayGems);
  const isDropItem = item != null && !isCraftableItem(item);
  const isEmpty = displayGems.length === 0;
  const ipFull = totalImbue >= budget - 0.05;

  return (
    <div
      className={`border border-neutral-800 rounded mb-2 overflow-hidden ${isDropItem ? "opacity-40" : ""}`}
    >
      {/* Card header */}
      <div className="flex items-center gap-2 px-2.5 py-2 bg-neutral-900/70 border-b border-neutral-800">
        <div
          className={`w-2 h-2 rounded-full flex-shrink-0 ${craftable ? "bg-cyan-500" : "bg-neutral-600"}`}
        />
        <span className="text-[13px] font-semibold text-neutral-100 flex-1 underline underline-offset-2 decoration-neutral-700">
          {label}
        </span>
        {isDropItem ? (
          <span className="text-[11px] text-neutral-500 italic mr-1">drop</span>
        ) : (
          <select
            value={quality}
            onChange={(e) => onQualityChange(Number(e.target.value))}
            className="text-xs bg-neutral-800 border border-neutral-700 rounded px-1.5 py-0.5 text-neutral-300 cursor-pointer outline-none hover:border-neutral-500 transition-colors"
          >
            {QUALITY_OPTIONS.map((q) => (
              <option key={q} value={q}>
                {q}%
              </option>
            ))}
          </select>
        )}
        <div className="flex flex-col items-end ml-1 flex-shrink-0">
          <span className="text-[11px] text-neutral-400 tabular-nums">
            Util: {fmtUtil(util)}
          </span>
          <span
            className={`text-[11px] tabular-nums font-semibold ${ipFull ? "text-amber-400" : "text-neutral-500"}`}
          >
            IP: {fmtImbue(totalImbue)}&nbsp;/&nbsp;{fmtImbue(budget)}
          </span>
        </div>
      </div>
      {/* Gem lines */}
      <div className="px-2.5 py-1.5 min-h-[40px]">
        {isEmpty ? (
          <span className="text-xs text-neutral-600 italic">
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
  onApply,
  onClearSlots,
}: Props) {
  const classBasePriorityList = useMemo(
    () => buildStatList(builderClassId),
    [builderClassId],
  );

  const [priorityList, setPriorityList] = useState<StatTarget[]>(() =>
    loadPriorityListForClass(
      builderClassId,
      buildStatList(builderClassId),
      templatePreferenceKey,
    ),
  );
  const [slotQualities, setSlotQualities] = useState<Record<number, number>>(
    () => loadSlotQualitiesForClass(builderClassId, templatePreferenceKey),
  );
  const [results, setResults] = useState<PieceResult[] | null>(null);
  const [liveResults, setLiveResults] = useState<PieceResult[] | null>(null);
  const [dragIndex, setDragIndex] = useState<number | null>(null);
  const [dragOverIndex, setDragOverIndex] = useState<number | null>(null);
  const [isCalculating, setIsCalculating] = useState(false);
  const [progress, setProgress] = useState<{
    done: number;
    total: number;
  } | null>(null);
  const [copyLogStatus, setCopyLogStatus] = useState<
    "idle" | "copied" | "failed"
  >("idle");
  const [copySnapshotStatus, setCopySnapshotStatus] = useState<
    "idle" | "copied" | "failed"
  >("idle");
  const [excludedStats, setExcludedStats] = useState<Set<number>>(() =>
    loadExcludedStatsForClass(
      builderClassId,
      buildStatList(builderClassId),
      templatePreferenceKey,
    ),
  );
  const abortRef = useRef<AbortController | null>(null);

  const cancelActiveCalculation = useCallback(() => {
    abortRef.current?.abort();
    abortRef.current = null;
    setIsCalculating(false);
    setProgress(null);
    setLiveResults(null);
  }, []);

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
      loadSlotQualitiesForClass(builderClassId, templatePreferenceKey),
    );
    setResults(null);
    setLiveResults(null);
  }, [
    builderClassId,
    classBasePriorityList,
    templatePreferenceKey,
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
      const next = normalizeSlotQualities(prev, allSCSlots);
      return areSlotQualitiesEqual(prev, next) ? prev : next;
    });
  }, [allSCSlots]);

  const craftableSlots = useMemo(
    () =>
      allSCSlots.filter(
        (slot) =>
          !disabledSlots.has(slot) &&
          isCraftableItem(items[slot] as InventoryItem | null | undefined),
      ),
    [allSCSlots, items, disabledSlots],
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

  const deficit = useMemo(() => {
    const d: Record<number, number> = {};
    for (const stat of priorityList) {
      d[stat.property] = Math.max(
        0,
        stat.max - (fixedBonuses[stat.property] ?? 0),
      );
    }
    return d;
  }, [fixedBonuses, priorityList]);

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
  const hasFinalResults = results !== null;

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

  const finalScUtil = useMemo(() => {
    if (!results) return null;
    return results.reduce((sum, r) => sum + computeGemsUtil(r.gems), 0);
  }, [results]);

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

  const finalRemainingDeficit = useMemo((): Record<number, number> | null => {
    if (!results) return null;
    const d = { ...deficit };
    for (const r of results)
      for (const gem of r.gems)
        d[gem.bonusType] = Math.max(0, (d[gem.bonusType] ?? 0) - gem.value);
    return d;
  }, [results, deficit]);

  const previewMissingUtil = useMemo(() => {
    if (!previewRemainingDeficit) return null;
    return effectivePriorityList.reduce((sum, stat) => {
      const def = previewRemainingDeficit[stat.property] ?? 0;
      return sum + (def > 0 ? calcGemUtil(stat.property, def) : 0);
    }, 0);
  }, [previewRemainingDeficit, effectivePriorityList]);

  const finalMissingUtil = useMemo(() => {
    if (!finalRemainingDeficit) return null;
    return effectivePriorityList.reduce((sum, stat) => {
      const def = finalRemainingDeficit[stat.property] ?? 0;
      return sum + (def > 0 ? calcGemUtil(stat.property, def) : 0);
    }, 0);
  }, [finalRemainingDeficit, effectivePriorityList]);

  const resultDiagnostics = useMemo(() => {
    if (!results) return null;
    return analyzeAutoSpellcraftResults({
      results,
      priorityList: effectivePriorityList,
      fixedBonuses,
    });
  }, [results, effectivePriorityList, fixedBonuses]);

  const resultLogText = useMemo(() => {
    if (!results) return "";

    const lines: string[] = [];
    const excludedNames = priorityList
      .filter((s) => excludedStats.has(s.property))
      .map((s) => s.name);
    const fixedEntries = effectivePriorityList
      .map((s) => {
        const value = fixedBonuses[s.property] ?? 0;
        return value > 0 ? `${s.name}: ${value}/${s.max}` : null;
      })
      .filter((v): v is string => v !== null);
    const remainingEntries = effectivePriorityList
      .map((s) => {
        const rem = finalRemainingDeficit?.[s.property] ?? 0;
        return rem > 0 ? `${s.name}: ${rem}` : null;
      })
      .filter((v): v is string => v !== null);

    lines.push("=== Auto Spellcraft Result ===");
    lines.push(`AlgoVersion: ${AUTO_SC_ALGO_VERSION}`);
    lines.push(`ClassId: ${builderClassId}`);
    lines.push(`Realm: ${realm}`);
    lines.push(
      `CraftableSlots: ${craftableSlots.map((slot) => SLOT_LABELS[slot] ?? String(slot)).join(", ") || "none"}`,
    );
    lines.push(
      `ExcludedStats: ${excludedNames.length > 0 ? excludedNames.join(", ") : "none"}`,
    );
    lines.push(
      `PriorityOrder: ${effectivePriorityList.map((s, i) => `${i + 1}.${s.name}`).join(" | ") || "none"}`,
    );
    lines.push("");

    lines.push("SlotQualities:");
    for (const slot of craftableSlots) {
      lines.push(
        `- ${SLOT_LABELS[slot] ?? slot}: ${slotQualities[slot] ?? DEFAULT_QUALITY}%`,
      );
    }
    lines.push("");

    lines.push("FixedBonusesBeforeSC:");
    if (fixedEntries.length === 0) {
      lines.push("- none");
    } else {
      for (const entry of fixedEntries) lines.push(`- ${entry}`);
    }
    lines.push("");

    lines.push("PieceResults:");
    for (const piece of results) {
      const slotLabel = SLOT_LABELS[piece.slot] ?? String(piece.slot);
      const pieceUtil = computeGemsUtil(piece.gems);
      lines.push(
        `- ${slotLabel} q${piece.quality} IP ${fmtImbue(piece.totalImbue)}/${fmtImbue(piece.budget)} Util ${fmtUtil(pieceUtil)}`,
      );
      if (piece.gems.length === 0) {
        lines.push("  - no gems needed");
        continue;
      }
      for (const gem of piece.gems) {
        lines.push(
          `  - ${gemValStr(gem.bonusType, gem.value)} ${getStatName(gem.bonusType)} [${getTypeTag(gem.bonusType)}] imbue ${gem.imbue}`,
        );
      }
    }
    lines.push("");

    lines.push("Summary:");
    lines.push(`- SpellcraftUtil: ${fmtUtil(finalScUtil ?? 0)}`);
    lines.push(`- TotalUtil: ${fmtUtil((finalScUtil ?? 0) + fixedUtil)}`);
    lines.push(`- MissingUtil: ${fmtUtil(finalMissingUtil ?? 0)}`);
    if (resultDiagnostics) {
      lines.push(`- Score: ${resultDiagnostics.score.toFixed(4)}`);
      lines.push(
        `- WeightedMissing: ${resultDiagnostics.weightedMissing.toFixed(4)}`,
      );
      lines.push(`- RawMissing: ${resultDiagnostics.rawMissing.toFixed(4)}`);
      lines.push(
        `- HardMissing: ${resultDiagnostics.hardRawMissing.toFixed(4)}`,
      );
      lines.push(
        `- SkillMissing: ${resultDiagnostics.skillRawMissing.toFixed(4)}`,
      );
      lines.push(
        `- PieceQualityPenalty: ${resultDiagnostics.pieceQualityPenalty.toFixed(4)}`,
      );
      lines.push(`- Wasted: ${resultDiagnostics.wasted.toFixed(4)}`);
    }

    lines.push("RemainingDeficits:");
    if (remainingEntries.length === 0) {
      lines.push("- none");
    } else {
      for (const entry of remainingEntries) lines.push(`- ${entry}`);
    }

    return lines.join("\n");
  }, [
    results,
    priorityList,
    excludedStats,
    effectivePriorityList,
    fixedBonuses,
    finalRemainingDeficit,
    builderClassId,
    realm,
    craftableSlots,
    slotQualities,
    finalScUtil,
    fixedUtil,
    finalMissingUtil,
    resultDiagnostics,
  ]);

  const templateSnapshotText = useMemo(() => {
    const serializeItem = (
      slot: string,
      item: InventoryItem | null | undefined,
    ) => {
      if (!item) return null;

      const bonuses = [];
      for (let i = 1; i <= 10; i++) {
        const bonusType = (item as any)[`bonus${i}Type`] as number | undefined;
        const bonusValue = (item as any)[`bonus${i}`] as number | undefined;
        if (!bonusType || !bonusValue) continue;
        bonuses.push({
          index: i,
          bonusType,
          bonusName: getStatName(bonusType),
          value: bonusValue,
          imbue: gemCostAlgo(bonusType, bonusValue),
        });
      }

      return {
        slot: Number(slot),
        slotName: SLOT_LABELS[Number(slot)] ?? String(slot),
        id_nb: item.id_nb,
        objectId: item.objectId,
        name: item.name,
        level: item.level,
        quality: item.quality,
        object_type: item.object_type,
        item_type: item.item_type,
        craftedBy: item.craftedBy,
        utility: item.utility,
        bonuses,
      };
    };

    const snapshot = {
      kind: "BT_TEMPLATE_AUTO_SPELLCRAFT_DEBUG_SNAPSHOT",
      version: 1,
      exportedAt: new Date().toISOString(),
      algoVersion: AUTO_SC_ALGO_VERSION,
      classId: builderClassId,
      realm,
      activeWeaponSet,
      templatePreferenceKey: templatePreferenceKey ?? null,
      craftableSlots: craftableSlots.map((slot) => ({
        slot,
        name: SLOT_LABELS[slot] ?? String(slot),
      })),
      disabledSlots: [...disabledSlots].map((slot) => ({
        slot,
        name: SLOT_LABELS[slot] ?? String(slot),
      })),
      slotQualities,
      priorityOrder: effectivePriorityList.map((stat, index) => ({
        index: index + 1,
        property: stat.property,
        name: stat.name,
        max: stat.max,
      })),
      excludedStats: priorityList
        .filter((stat) => excludedStats.has(stat.property))
        .map((stat) => ({
          property: stat.property,
          name: stat.name,
          max: stat.max,
        })),
      fixedBonusesBeforeAutoSc: effectivePriorityList.map((stat) => ({
        property: stat.property,
        name: stat.name,
        value: fixedBonuses[stat.property] ?? 0,
        max: stat.max,
        deficit: Math.max(0, stat.max - (fixedBonuses[stat.property] ?? 0)),
      })),
      currentTemplateBonuses: effectivePriorityList.map((stat) => ({
        property: stat.property,
        name: stat.name,
        value: templateBonuses[stat.property] ?? 0,
        max: stat.max,
        deficit: Math.max(0, stat.max - (templateBonuses[stat.property] ?? 0)),
      })),
      currentTemplateItems: Object.entries(items)
        .map(([slot, item]) => serializeItem(slot, item))
        .filter((item) => item !== null),
      autoSpellcraftResult: results
        ? {
            log: resultLogText,
            pieces: results,
            diagnostics: resultDiagnostics,
            remainingDeficit: finalRemainingDeficit,
          }
        : null,
    };

    return JSON.stringify(snapshot, null, 2);
  }, [
    activeWeaponSet,
    builderClassId,
    craftableSlots,
    disabledSlots,
    effectivePriorityList,
    excludedStats,
    finalRemainingDeficit,
    fixedBonuses,
    items,
    priorityList,
    realm,
    resultDiagnostics,
    resultLogText,
    results,
    slotQualities,
    templateBonuses,
    templatePreferenceKey,
  ]);

  useEffect(() => {
    setCopyLogStatus("idle");
  }, [resultLogText]);

  useEffect(() => {
    setCopySnapshotStatus("idle");
  }, [templateSnapshotText]);

  // ── Handlers ─────────────────────────────────────────────────────────────────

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

    try {
      const best = await runAutoSpellcraftOptimal({
        craftableSlots,
        slotQualities,
        fixedBonuses,
        priorityList: effectivePriorityList,
        realm,
        signal: controller.signal,
        onProgress: (done, total) => {
          if (isCurrentRun()) setProgress({ done, total });
        },
        // Keep preview separate from final output. Final results are committed
        // only once the run completes.
        onBestUpdate: (r) => {
          if (isCurrentRun()) setLiveResults(clonePieceResultsSnapshot(r));
        },
        onCurrentUpdate: (r) => {
          if (isCurrentRun()) setLiveResults(clonePieceResultsSnapshot(r));
        },
      });

      if (isCurrentRun()) {
        setResults(clonePieceResultsSnapshot(best));
      }
    } finally {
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
    fixedBonuses,
    effectivePriorityList,
    realm,
    cancelActiveCalculation,
  ]);

  const handleApply = useCallback(() => {
    if (!results) return;
    onApply(results);
    onClose();
  }, [results, onApply, onClose]);

  const handleCopyLog = useCallback(async () => {
    if (!resultLogText) return;
    const copied = await copyTextToClipboard(resultLogText);
    setCopyLogStatus(copied ? "copied" : "failed");
  }, [resultLogText]);

  const handleCopySnapshot = useCallback(async () => {
    const copied = await copyTextToClipboard(templateSnapshotText);
    setCopySnapshotStatus(copied ? "copied" : "failed");
  }, [templateSnapshotText]);

  const handleClear = useCallback(() => {
    cancelActiveCalculation();
    setPriorityList(buildStatList(builderClassId));
    setExcludedStats(new Set());
    setResults(null);
    // Clear craftable (non-drop) armor and weapon slots in the template
    const slotsToClear = allSCSlots.filter((slot) =>
      isCraftableItem(items[slot] as InventoryItem | null | undefined),
    );
    if (slotsToClear.length > 0) onClearSlots(slotsToClear);
  }, [
    builderClassId,
    allSCSlots,
    items,
    onClearSlots,
    cancelActiveCalculation,
  ]);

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

  const handleDragStart = (i: number) => setDragIndex(i);
  const handleDragOver = (i: number, e: React.DragEvent) => {
    e.preventDefault();
    setDragOverIndex(i);
  };
  const handleDrop = (target: number) => {
    if (dragIndex !== null && dragIndex !== target) {
      cancelActiveCalculation();
      const next = [...priorityList];
      const [moved] = next.splice(dragIndex, 1);
      next.splice(target, 0, moved);
      setPriorityList(next);
      setResults(null);
    }
    setDragIndex(null);
    setDragOverIndex(null);
  };
  const handleDragEnd = () => {
    setDragIndex(null);
    setDragOverIndex(null);
  };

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

  const hasResults = hasFinalResults;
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
        className="bg-neutral-950 border border-neutral-700 rounded-md shadow-2xl flex flex-col overflow-hidden"
        style={{ width: 880, maxHeight: 550 }}
        onMouseDown={(e) => e.stopPropagation()}
      >
        {/* ── Header bar ── */}
        <div className="flex items-center gap-2 px-3 py-2 border-b border-neutral-700 bg-neutral-900/70 flex-shrink-0">
          <button
            onClick={handleCopySnapshot}
            disabled={isCalculating}
            className="px-2.5 py-1 text-xs text-neutral-300 hover:text-white bg-neutral-800 hover:bg-neutral-700 border border-neutral-700 hover:border-neutral-600 rounded transition-colors flex-shrink-0 disabled:opacity-40 disabled:cursor-not-allowed"
            title="Copy full template and auto spellcraft debug snapshot"
          >
            Copy Snapshot
          </button>
          <button
            onClick={handleClear}
            className="px-2.5 py-1 text-xs text-neutral-400 hover:text-white bg-neutral-800 hover:bg-neutral-700 border border-neutral-700 hover:border-neutral-600 rounded transition-colors flex-shrink-0"
          >
            Clear Stats
          </button>
          <div className="flex-1 text-center">
            <span className="text-[13px] font-semibold text-neutral-200">
              Items for Calculation —{" "}
              <span className="text-cyan-400">{craftableSlots.length}</span>
            </span>
            <span className="text-[11px] text-neutral-500 ml-2 hidden sm:inline">
              Only SC&apos;d 99% and 100% will appear
            </span>
          </div>
          <button
            onClick={handleRun}
            disabled={craftableSlots.length === 0 || isCalculating}
            className="px-3 py-1.5 text-xs font-semibold bg-neutral-700 hover:bg-neutral-600 text-neutral-100 border border-neutral-600 hover:border-neutral-500 rounded disabled:opacity-40 disabled:cursor-not-allowed transition-colors flex-shrink-0 min-w-[90px]"
          >
            {isCalculating ? (
              <span className="flex items-center gap-1.5 justify-center">
                <svg
                  className="w-3.5 h-3.5 animate-spin"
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
          </button>
          <button
            onClick={onClose}
            className="p-1 text-neutral-600 hover:text-white rounded hover:bg-neutral-800 transition-colors flex-shrink-0"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              className="w-3.5 h-3.5"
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
          </button>
        </div>

        {/* ── Progress bar (visible while calculating) ── */}
        {copySnapshotStatus !== "idle" && (
          <div
            className={`flex-shrink-0 px-3 py-1 border-b border-neutral-800 bg-neutral-950 text-[11px] ${copySnapshotStatus === "copied" ? "text-emerald-400" : "text-red-400"}`}
          >
            {copySnapshotStatus === "copied"
              ? "Template snapshot copied to clipboard"
              : "Snapshot copy failed"}
          </div>
        )}

        {isCalculating && progress && (
          <div className="flex-shrink-0 px-3 py-1.5 border-b border-neutral-800 bg-neutral-900/50">
            <div className="flex items-center justify-between mb-1">
              <span className="text-[11px] text-neutral-400">
                Optimizing combinations…
              </span>
              <span className="text-[11px] text-neutral-300 tabular-nums font-semibold">
                {progress.done} / {progress.total}
              </span>
            </div>
            <div className="text-[10px] text-neutral-500 mb-1">
              Changing quality/priority/excluded stats cancels the current run.
            </div>
            <div className="h-[3px] rounded-full bg-neutral-800 overflow-hidden">
              <div
                className="h-full bg-cyan-600 transition-all duration-75 rounded-full"
                style={{ width: `${progressPct}%` }}
              />
            </div>
          </div>
        )}

        {/* ── Body ── */}
        <div className="flex flex-1 min-h-0 overflow-hidden">
          {/* Left: piece cards (scrollable) */}
          <div
            className="overflow-y-auto border-r border-neutral-800 p-2.5"
            style={{ width: 480, flexShrink: 0 }}
          >
            {allSCSlots.map((slot) => {
              const item = items[slot] as InventoryItem | null | undefined;
              const craftable = craftableSlots.includes(slot);
              const result = displayResultBySlot[slot];
              const displayGems: GemPlacement[] = result
                ? result.gems
                : extractGems(item);
              const imbue = result
                ? result.totalImbue
                : totalImbueCostAlgo(displayGems.map((g) => g.imbue));
              const quality = slotQualities[slot] ?? DEFAULT_QUALITY;
              const budget = result ? result.budget : getItemBudget(quality);
              return (
                <PieceCard
                  key={slot}
                  label={SLOT_LABELS[slot]}
                  item={item}
                  craftable={craftable}
                  quality={quality}
                  onQualityChange={(q) => {
                    cancelActiveCalculation();
                    setSlotQualities((prev) => ({ ...prev, [slot]: q }));
                    setResults(null);
                  }}
                  displayGems={displayGems}
                  totalImbue={imbue}
                  budget={budget}
                  hasRunResults={hasPreviewResults}
                />
              );
            })}
          </div>

          {/* Right: utility summary + priority list */}
          <div className="flex flex-col flex-1 min-w-0 overflow-hidden">
            {/* Summary — visible only after running */}
            {hasPreviewResults && previewScUtil !== null && (
              <div className="border-b border-neutral-800 px-3 py-2.5 flex-shrink-0 space-y-1">
                <div className="flex items-center justify-between text-xs">
                  <span className="text-neutral-400">
                    {isCalculating
                      ? "Preview Util (Best So Far)"
                      : "Util From Equipped Spellcraft"}
                  </span>
                  <span className="text-neutral-100 tabular-nums font-semibold">
                    {fmtUtil(previewScUtil)}
                  </span>
                </div>
                <div className="flex items-center justify-between text-xs">
                  <span className="text-neutral-400">Total Utility</span>
                  <span className="text-neutral-100 tabular-nums font-semibold">
                    {fmtUtil(previewScUtil + fixedUtil)}
                  </span>
                </div>
                <div className="flex items-center justify-between text-xs">
                  <span className="text-neutral-400">Missing Utility</span>
                  <span
                    className={`tabular-nums font-bold text-sm ${(previewMissingUtil ?? 0) > 0 ? "text-amber-400" : "text-emerald-400"}`}
                  >
                    {fmtUtil(previewMissingUtil ?? 0)}
                  </span>
                </div>
              </div>
            )}

            {hasFinalResults && !isCalculating && resultLogText.length > 0 && (
              <div className="border-b border-neutral-800 px-3 py-2.5 flex-shrink-0">
                <div className="flex items-center justify-between mb-1.5">
                  <span className="text-[11px] font-semibold uppercase tracking-wider text-neutral-400">
                    Run Log
                  </span>
                  <button
                    onClick={handleCopyLog}
                    className="px-2 py-1 text-[11px] font-semibold bg-neutral-800 hover:bg-neutral-700 text-neutral-100 border border-neutral-700 rounded transition-colors"
                  >
                    Copy Log
                  </button>
                </div>
                <textarea
                  readOnly
                  value={resultLogText}
                  className="w-full h-32 resize-y rounded border border-neutral-700 bg-neutral-950 px-2 py-1.5 text-[11px] leading-relaxed text-neutral-200 font-mono"
                />
                {copyLogStatus !== "idle" && (
                  <div
                    className={`mt-1 text-[11px] ${copyLogStatus === "copied" ? "text-emerald-400" : "text-red-400"}`}
                  >
                    {copyLogStatus === "copied"
                      ? "Log copied to clipboard"
                      : "Clipboard copy failed"}
                  </div>
                )}
              </div>
            )}

            {/* Priority list header */}
            <div className="px-3 pt-2.5 pb-1 flex-shrink-0">
              <div className="text-xs font-semibold uppercase tracking-wider text-neutral-400">
                Stat Priority
              </div>
              <div className="text-[11px] text-neutral-500 mt-0.5">
                Drag to reorder priority — × to exclude from spellcraft
              </div>
            </div>

            {/* Priority list rows */}
            <div className="flex-1 overflow-y-auto px-2 pb-2">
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
                      draggable={!isCalculating}
                      onDragStart={() => handleDragStart(origIndex)}
                      onDragOver={(e) => handleDragOver(origIndex, e)}
                      onDrop={() => handleDrop(origIndex)}
                      onDragEnd={handleDragEnd}
                      className={[
                        "flex items-center gap-1.5 px-2 py-1.5 rounded select-none",
                        "cursor-grab active:cursor-grabbing transition-colors",
                        isDragging ? "opacity-30" : "",
                        isTarget
                          ? "bg-cyan-500/10 border border-cyan-500/25"
                          : isExcluded
                            ? "bg-red-950/70 border border-red-800/60 hover:bg-red-900/40"
                            : "border border-transparent hover:bg-neutral-800/50",
                      ]
                        .filter(Boolean)
                        .join(" ")}
                    >
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        className="w-3 h-3 text-neutral-500 flex-shrink-0"
                        fill="none"
                        viewBox="0 0 24 24"
                        stroke="currentColor"
                        strokeWidth={2}
                      >
                        <path
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          d="M4 6h16M4 12h16M4 18h16"
                        />
                      </svg>
                      <span className="text-[11px] text-neutral-500 w-5 text-right flex-shrink-0 tabular-nums">
                        {isExcluded ? "—" : `${visualIndex + 1}.`}
                      </span>
                      <span className="text-[11px] text-neutral-400 w-[52px] flex-shrink-0 italic">
                        ({tag})
                      </span>
                      <span
                        className={`text-[13px] font-medium flex-1 min-w-0 truncate ${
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
                      <span className="text-[11px] text-neutral-400 tabular-nums flex-shrink-0 mx-1">
                        {shownValue}/{stat.max}
                      </span>
                      {isExcluded ? (
                        <span className="text-[11px] text-red-400 w-[44px] text-right flex-shrink-0 font-semibold">
                          skip
                        </span>
                      ) : isCapped ? (
                        <span className="text-[11px] text-neutral-600 w-[44px] text-right flex-shrink-0">
                          capped
                        </span>
                      ) : isFilledBySC ? (
                        <span className="text-[11px] text-emerald-400 w-[44px] text-right flex-shrink-0 font-semibold">
                          ✓ done
                        </span>
                      ) : (
                        <span className="text-[11px] text-amber-400 w-[44px] text-right flex-shrink-0 tabular-nums font-semibold">
                          −{remaining}
                        </span>
                      )}
                      <button
                        onClick={(e) => {
                          e.stopPropagation();
                          handleExclude(stat.property);
                        }}
                        className={`ml-1 text-sm w-5 h-5 flex items-center justify-center flex-shrink-0 rounded transition-colors font-bold ${
                          isExcluded
                            ? "text-red-400 hover:text-cyan-400 bg-red-900/40"
                            : "text-neutral-500 hover:text-red-400 hover:bg-neutral-700"
                        }`}
                        title={
                          isExcluded
                            ? "Re-include in spellcraft"
                            : "Exclude from spellcraft"
                        }
                      >
                        {isExcluded ? "+" : "×"}
                      </button>
                    </div>
                  );
                })}
              </div>

              {/* All-capped message */}
              {hasResults && allCapped && (
                <p className="mt-3 text-xs text-neutral-500 italic leading-relaxed px-1">
                  All stats already capped by other items —
                  <br />
                  no SC gems required.
                </p>
              )}
            </div>
          </div>
        </div>

        {/* ── Footer ── */}
        <div className="flex items-center justify-between gap-2 px-4 py-2.5 border-t border-neutral-700 flex-shrink-0 bg-neutral-900/40">
          <div>
            {hasApplicableResults && (
              <button
                onClick={handleApply}
                className="px-4 py-1.5 text-sm font-semibold bg-cyan-800 hover:bg-cyan-700 text-white rounded transition-colors"
              >
                Apply to Template
              </button>
            )}
          </div>
          <button
            onClick={onClose}
            className="px-3 py-1.5 text-sm text-neutral-500 hover:text-neutral-200 rounded hover:bg-neutral-800 transition-colors"
          >
            Cancel
          </button>
        </div>
      </div>
    </div>,
    document.body,
  );
}
