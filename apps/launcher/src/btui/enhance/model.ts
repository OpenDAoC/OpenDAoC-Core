import { eCraftingSkill, getCraftSkillName } from "../../util";

/**
 * Data shapes and pure helpers for the Enhance pane. An item can carry three
 * enhancements, one of each: its base craft (Weaponcrafting, Armorcrafting,
 * Fletching or Tailoring), Spellcrafting and Alchemy. Each crafter adds only their main craft's enhancement, for
 * free. The first enhancement starts Awakening; later ones join it.
 */

export interface EnhancePreview {
  name?: string;
  model?: number;
  barsId?: string;
  barsCount?: number;
  barsNeeded?: number;
  levelIncrease?: number;
  qualityIncrease?: number;
  tier?: number;
  statToAdd?: string;
  statToAddValue?: number;
  procType?: string;
  procName?: string;
  procValue?: number;
  spellcraftSpellName?: string;
  spellcraftSpellDescription?: string;
  spellcraftSpellIcon?: number;
}

export interface EnhancePreviewResponse {
  skill?: eCraftingSkill;
  crafterName?: string;
  error?: string;
  preview?: EnhancePreview;
  resultText?: string;
  darknessFallsSealEnhancement?: boolean;
  sealCostId?: string;
  sealCostName?: string;
  sealCostCount?: number;
  sealCount?: number;
}

export interface CompletedEnhancement {
  crafterName?: string;
  enhancedBy?: string;
  enhancementType?: eCraftingSkill;
  completed?: boolean;
  progress?: string;
  result?: string;
}

export interface Awakening {
  step: number;
  steps: number;
  points: number;
  pointsNeeded: number;
}

export interface ItemToEnhance {
  name: string;
  model: number;
  objectId: string;
  level: number;
  quality?: number;
  slot: number;
  baseEnhancementPreview?: EnhancePreviewResponse;
  spellcraftEnhancementPreview?: EnhancePreviewResponse;
  alchemyEnhancementPreview?: EnhancePreviewResponse;
  baseEnhancement?: CompletedEnhancement;
  alchemyEnhancement?: CompletedEnhancement;
  spellcraftEnhancement?: CompletedEnhancement;
  awakening?: Awakening;
}

export interface ItemToEnhanceGroup {
  name: string;
  items: ItemToEnhance[];
}

export interface EnhancementRequest {
  requestId: string;
  enhancerName: string;
  targetName?: string;
  itemId: string;
  itemName: string;
  itemSlot: number;
  craftSkillValue: eCraftingSkill;
  secondsRemaining: number;
  resultText?: string;
  /** Client-side deadline so the countdown keeps ticking between updates. */
  expiresAt: number;
}

export type SlotKind = "base" | "spellcraft" | "alchemy";

export type SlotState =
  /** You can add it now: it is your main craft. */
  | "ready"
  /** Someone whose main craft is this one can add it. */
  | "other"
  /** Already on the item. */
  | "done"
  /** This item can't take it (e.g. jewelry has no base craft, or the item already has a proc). */
  | "none";

export interface SlotView {
  kind: SlotKind;
  state: SlotState;
  /** The craft that adds this enhancement (the item's own base craft for the base enhancement). */
  skill?: eCraftingSkill;
  /** What it grants at full strength. */
  result: string;
  /** A second line: the exact change, who can add it, or why not. */
  detail: string;
  enhancedBy?: string;
}

export const AWAKENING_STEPS = 3;

export const SLOT_SKILLS: Record<Exclude<SlotKind, "base">, eCraftingSkill> = {
  spellcraft: eCraftingSkill.SpellCrafting,
  alchemy: eCraftingSkill.Alchemy,
};

const SLOT_LABELS: Record<number, string> = {
  10: "Main hand",
  11: "Off hand",
  12: "Two hand",
  13: "Ranged",
  21: "Head",
  22: "Hands",
  23: "Feet",
  24: "Jewelry",
  25: "Chest",
  26: "Cloak",
  27: "Legs",
  28: "Arms",
  29: "Neck",
  32: "Waist",
  33: "Left wrist",
  34: "Right wrist",
  35: "Left ring",
  36: "Right ring",
  37: "Mythical",
};

export const getItemSlotLabel = (slot?: number) => {
  if (!slot) return "Backpack";
  return SLOT_LABELS[slot] || "Backpack";
};

export const withRequestDeadlines = (
  requests: Omit<EnhancementRequest, "expiresAt">[] | undefined,
): EnhancementRequest[] => {
  const now = Date.now();
  return (requests || []).map((request) => ({
    ...request,
    expiresAt: now + request.secondsRemaining * 1000,
  }));
};

export const getRequestSecondsRemaining = (
  request: EnhancementRequest,
  now: number,
) => Math.max(0, Math.ceil((request.expiresAt - now) / 1000));

export const isSelfGroup = (name?: string, ownName?: string) => {
  const trimmed = name?.trim() || "";
  return (
    /^empty\d*$/i.test(trimmed) ||
    (!!ownName && trimmed.toLowerCase() === ownName.trim().toLowerCase())
  );
};

export const getSealCostText = (option?: EnhancePreviewResponse) => {
  const sealName =
    option?.sealCostName ||
    (option?.sealCostId === "EmeraldSeal"
      ? "emerald seals"
      : option?.sealCostId === "SapphireSeal"
        ? "sapphire seals"
        : option?.sealCostId === "DiamondSeal"
          ? "diamond seals"
          : "seals");

  return `${option?.sealCostCount || 0} ${sealName}`;
};

export const hasEnoughSeals = (option?: EnhancePreviewResponse) =>
  (option?.sealCount || 0) >= (option?.sealCostCount || 0);

/** Recovered Darkness Falls items awaken with seals instead of being enhanced. */
export const getSealOption = (item?: ItemToEnhance) =>
  [
    item?.baseEnhancementPreview,
    item?.spellcraftEnhancementPreview,
    item?.alchemyEnhancementPreview,
  ].find((option) => option?.darknessFallsSealEnhancement);

export const isSealItem = (item?: ItemToEnhance) => !!getSealOption(item);

export const getEnhancementRouteCostText = (
  option?: EnhancePreviewResponse,
) => {
  if (!option?.preview) return "Unavailable";
  if (option.darknessFallsSealEnhancement)
    return `Seals · ${getSealCostText(option)}`;
  return "Free · main craft";
};

/** Why an option cannot be used right now, or undefined when it can. */
export const getOptionError = (option?: EnhancePreviewResponse) => {
  if (!option) return undefined;
  if (option.error) return option.error;
  if (!option.preview) return "Not available for this item.";
  if (option.darknessFallsSealEnhancement && !hasEnoughSeals(option))
    return `You need ${getSealCostText(option)} but have ${option.sealCount || 0}.`;
  return undefined;
};

/** The server refuses an enhancement that isn't the viewer's main craft. */
const needsAnotherCraft = (option?: EnhancePreviewResponse) =>
  /main craft is/i.test(option?.error || "");

const crafterLabel = (skill?: eCraftingSkill) =>
  getCraftSkillName(skill ?? eCraftingSkill.NoCrafting);

const otherCrafterDetail = (skill?: eCraftingSkill) =>
  `A crafter who specializes in ${crafterLabel(skill)} can add this.`;

const baseResult = (item: ItemToEnhance, option?: EnhancePreviewResponse) => {
  // The server caps both gains at the level and quality limits, so the preview never promises more.
  const levels = option?.preview?.levelIncrease ?? AWAKENING_STEPS;
  const quality = option?.preview?.qualityIncrease ?? AWAKENING_STEPS;
  const startQuality = item.quality ?? 0;
  const changes = [
    levels > 0 ? `Level ${item.level} → ${item.level + levels}` : "",
    quality > 0 && startQuality > 0
      ? `Quality ${startQuality}% → ${startQuality + quality}%`
      : "",
  ].filter(Boolean);
  return {
    result: option?.resultText || `+${levels} levels · +${quality}% quality`,
    detail: changes.join(" · ") || "No room left to grow.",
  };
};

export const getBaseSlot = (item: ItemToEnhance): SlotView => {
  if (item.baseEnhancement) {
    return {
      kind: "base",
      state: "done",
      skill: item.baseEnhancement.enhancementType,
      result: "+3 levels · +3% quality",
      detail: "",
      enhancedBy: item.baseEnhancement.enhancedBy,
    };
  }

  const option = item.baseEnhancementPreview;
  if (!option || (!option.preview && !needsAnotherCraft(option))) {
    return {
      kind: "base",
      state: "none",
      result: "No base craft enhancement",
      detail:
        option?.error || "This item has no base craft to enhance it with.",
    };
  }

  const { result, detail } = baseResult(item, option);
  if (needsAnotherCraft(option)) {
    return {
      kind: "base",
      state: "other",
      skill: option.skill,
      result,
      detail: otherCrafterDetail(option.skill),
    };
  }

  const error = getOptionError(option);
  return {
    kind: "base",
    state: error ? "none" : "ready",
    skill: option.skill,
    result,
    detail: error || detail,
  };
};

const SPECIAL_DETAIL: Record<Exclude<SlotKind, "base">, string> = {
  spellcraft: "Works while worn; the stat goes where you need it most.",
  alchemy: "A chance on hit (or when hit) to fire this proc.",
};

export const getSpecialSlot = (
  item: ItemToEnhance,
  kind: Exclude<SlotKind, "base">,
): SlotView => {
  const skill = SLOT_SKILLS[kind];
  const done =
    kind === "alchemy" ? item.alchemyEnhancement : item.spellcraftEnhancement;
  if (done) {
    return {
      kind,
      state: "done",
      skill,
      result: done.result || crafterLabel(skill),
      detail: "",
      enhancedBy: done.enhancedBy,
    };
  }

  const option =
    kind === "alchemy"
      ? item.alchemyEnhancementPreview
      : item.spellcraftEnhancementPreview;
  if (needsAnotherCraft(option)) {
    return {
      kind,
      state: "other",
      skill,
      result: kind === "alchemy" ? "A combat proc" : "A worn buff and a stat",
      detail: otherCrafterDetail(skill),
    };
  }

  const error = getOptionError(option);
  const result = option?.resultText;
  if (error || !result) {
    return {
      kind,
      state: "none",
      skill,
      result:
        kind === "alchemy"
          ? "No proc for this item"
          : "No spellcraft for this item",
      detail: error || "This item can't take it.",
    };
  }

  return { kind, state: "ready", skill, result, detail: SPECIAL_DETAIL[kind] };
};

export const getSlots = (item: ItemToEnhance): SlotView[] => [
  getBaseSlot(item),
  getSpecialSlot(item, "spellcraft"),
  getSpecialSlot(item, "alchemy"),
];

export type ItemStatus = "ready" | "blocked" | "done" | "waiting";

export const getItemStatus = (
  item: ItemToEnhance,
  waiting: boolean,
): { status: ItemStatus; label: string } => {
  if (waiting) return { status: "waiting", label: "Waiting for approval" };

  if (isSealItem(item)) {
    const seal = getSealOption(item);
    return getOptionError(seal)
      ? { status: "blocked", label: "Seal item · not ready" }
      : { status: "ready", label: "Seal item · ready" };
  }

  const slots = getSlots(item);
  if (slots.some((slot) => slot.state === "ready"))
    return { status: "ready", label: "Ready to enhance" };

  const step = item.awakening?.step ?? 0;
  if (slots.some((slot) => slot.state === "done")) {
    return step >= AWAKENING_STEPS
      ? { status: "done", label: "All stages complete" }
      : { status: "done", label: `Stage ${step}/${AWAKENING_STEPS}` };
  }
  return { status: "done", label: "Nothing you can add" };
};

/** Items worth listing: anything that is enhanced or can be. */
export const isListedItem = (item: ItemToEnhance) =>
  isSealItem(item) || getSlots(item).some((slot) => slot.state !== "none");

const STATUS_ORDER: Record<ItemStatus, number> = {
  waiting: 0,
  ready: 1,
  blocked: 2,
  done: 3,
};

export const sortItems = (items: ItemToEnhance[], waitingIds: Set<string>) =>
  [...items].sort((a, b) => {
    const diff =
      STATUS_ORDER[getItemStatus(a, waitingIds.has(a.objectId)).status] -
      STATUS_ORDER[getItemStatus(b, waitingIds.has(b.objectId)).status];
    return diff !== 0
      ? diff
      : a.name.localeCompare(b.name, undefined, { numeric: true });
  });

/** Items "Enhance all" would enhance with the viewer's main craft. */
export const getEnhanceAllItems = (items: ItemToEnhance[]) =>
  items.filter(
    (item) =>
      !isSealItem(item) &&
      getSlots(item).some((slot) => slot.state === "ready"),
  );
