import { httpGet, httpPost } from "../../http/http";
import { InventoryItem } from "../auctionhouse";

export interface KeepReforgeStatLine {
  property: number;
  value: number;
  locked?: boolean;
}

export enum KeepReforgeOrderStatus {
  AwaitingMaterials = 1,
  ReadyForCrafter = 2,
  InProgress = 3,
  Complete = 4,
  Captured = 5,
  Ransomed = 6,
  Spoiled = 7,
  Cancelled = 8,
  Failed = 9,
  Claimed = 10,
  Initiating = 11,
}

export interface KeepReforgeOrder {
  orderId: string;
  timerVersion?: string;
  keepId: number;
  keepName: string;
  ownerName: string;
  itemName: string;
  itemLevel: number;
  itemModel: number;
  originalUtility: number;
  finalUtility: number;
  requiredCraftSkill: number;
  requiredCraftSkillName: string;
  requiredMaterialId: string;
  requiredMaterialName: string;
  materialsRequired: number;
  materialsDeposited: number;
  albionResourcesRequired: number;
  midgardResourcesRequired: number;
  hiberniaResourcesRequired: number;
  albionResourcesStored: number;
  midgardResourcesStored: number;
  hiberniaResourcesStored: number;
  veilDustResourcesRequired: number;
  veilDustResourcesStored: number;
  feedBlocksRequired: number;
  feedBlocksCompleted: number;
  feedBlockSeconds: number;
  nextFeedSeconds: number;
  status: KeepReforgeOrderStatus;
  statusName: string;
  crafterName?: string;
  crafterSignature?: string;
  secondsRemaining: number;
  isMine: boolean;
  canDeposit: boolean;
  canStart: boolean;
  canClaim: boolean;
  canCancel: boolean;
  canEditStats: boolean;
  stats: KeepReforgeStatLine[];
  originalStats?: KeepReforgeStatLine[];
  wantsSkin?: boolean;
  wantsGlow?: boolean;
  appearanceApplierName?: string;
  appliedSkinModel?: number;
  appliedSkinName?: string;
  appliedSkinBy?: string;
  appliedGlowEffect?: number;
  appliedGlowName?: string;
  appliedGlowBy?: string;
  canEditAppearanceRequest?: boolean;
  mayApplySkin?: boolean;
  mayApplyGlow?: boolean;
}

// Matches EExtractionKind on the server.
export enum KeepAppearanceKind {
  Skin = 1,
  Glow = 2,
}

export interface KeepAppearanceDeposit {
  depositId: number;
  kind: KeepAppearanceKind;
  name: string;
  model: number;
}

export interface KeepAppearancePattern {
  objectId: string;
  kind: KeepAppearanceKind;
  name: string;
  model: number;
}

export interface KeepAppearanceGlowChoice {
  id: number;
  name: string;
  effect: number;
  canApply: boolean;
  failureReason?: string;
}

export interface KeepAppearanceOptions {
  success: boolean;
  error?: string;
  canApplySkin: boolean;
  skinFailureReason?: string;
  canApplyGlow: boolean;
  glowFailureReason?: string;
  skins: {
    depositId: number;
    name: string;
    model: number;
    canApply: boolean;
    failureReason?: string;
  }[];
  glows: {
    depositId: number;
    name: string;
    glows: KeepAppearanceGlowChoice[];
  }[];
}

export interface KeepReforgeIntel {
  activeOrderCount: number;
  awaitingMaterialCount: number;
  awaitingCrafterCount: number;
  inProgressCount: number;
  completeCount: number;
  capturedCount: number;
  completionSoonCount: number;
  nextCompletionSeconds: number;
}

export interface KeepReforgeState {
  success: boolean;
  error?: string;
  keep?: {
    keepId: number;
    name: string;
    realm: number;
    isExposed?: boolean;
    reforgeIntel?: KeepReforgeIntel;
    storedResources?: {
      albion: number;
      midgard: number;
      hibernia: number;
    };
    canUseStorage?: boolean;
  };
  maxLines: number;
  reforgeHours: number;
  inactiveReforgeHours?: number;
  currentReforgeHours?: number;
  initiationSeconds?: number;
  frontierResourceCarryCap?: number;
  crafterBountyReward?: number;
  crafterSkillReward?: number;
  carriedResources?: {
    albion: number;
    midgard: number;
    hibernia: number;
    veilDust: number;
    total: number;
  };
  resourceTask?: {
    taskType: string;
    locationName: string;
    locationId: number;
    current: number;
    target: number;
    startedAt: string;
    completedAt: string;
  };
  items: InventoryItem[];
  orders: KeepReforgeOrder[];
  extractionCrafter?: boolean;
  appearanceResourceCost?: number;
  repertoire?: KeepAppearanceDeposit[];
  depositablePatterns?: KeepAppearancePattern[];
}

export interface KeepReforgeValidation {
  success: boolean;
  error?: string;
  finalUtility: number;
  lineCount: number;
  stats: KeepReforgeStatLine[];
}

export const getKeepReforgeState = async (): Promise<KeepReforgeState> => {
  return await httpGet("keep-reforge/state");
};

export const getKeepReforgeCrafterOrders = async (
  requiredCraftSkill?: number,
): Promise<{
  success: boolean;
  error?: string;
  crafterBountyReward?: number;
  crafterSkillReward?: number;
  orders: KeepReforgeOrder[];
}> => {
  return await httpPost("keep-reforge/crafter-orders", {
    requiredCraftSkill,
  });
};

export const previewKeepReforge = async (
  itemId: string,
  stats: KeepReforgeStatLine[],
): Promise<KeepReforgeValidation> => {
  return await httpPost("keep-reforge/preview", { itemId, stats });
};

export const previewKeepReforgeOrder = async (
  orderId: string,
  stats: KeepReforgeStatLine[],
): Promise<KeepReforgeValidation> => {
  return await httpPost("keep-reforge/preview", { orderId, stats });
};

export const createKeepReforge = async (
  itemId: string,
  stats: KeepReforgeStatLine[] = [],
) => {
  return await httpPost("keep-reforge/create", { itemId, stats });
};

export const updateKeepReforge = async (
  orderId: string,
  stats: KeepReforgeStatLine[],
) => {
  return await httpPost("keep-reforge/update", { orderId, stats });
};

export interface KeepReforgeResourceSelection {
  albion: number;
  midgard: number;
  hibernia: number;
}

export const depositKeepReforgeMaterials = async (
  orderId: string,
  resources?: KeepReforgeResourceSelection,
  timerVersion?: string,
) => {
  return await httpPost("keep-reforge/deposit", {
    orderId,
    resources,
    timerVersion,
  });
};

export const depositKeepReforgeStorage = async (orderId: string) => {
  return await httpPost("keep-reforge/deposit-storage", { orderId });
};

export const startKeepReforge = async (orderId: string) => {
  return await httpPost("keep-reforge/start", { orderId });
};

export const claimKeepReforge = async (
  orderId: string,
  stats: KeepReforgeStatLine[],
) => {
  return await httpPost("keep-reforge/claim", { orderId, stats });
};

export const cancelKeepReforge = async (orderId: string) => {
  return await httpPost("keep-reforge/cancel", { orderId });
};

export const setKeepReforgeAppearanceRequest = async (
  orderId: string,
  wantsSkin: boolean,
  wantsGlow: boolean,
  applierName: string,
) => {
  return await httpPost("keep-reforge/appearance-request", {
    orderId,
    wantsSkin,
    wantsGlow,
    applierName,
  });
};

export const getKeepReforgeAppearanceOptions = async (
  orderId: string,
): Promise<KeepAppearanceOptions> => {
  return await httpPost("keep-reforge/appearance-options", { orderId });
};

export const applyKeepReforgeAppearance = async (
  orderId: string,
  depositId: number,
  effectId = 0,
) => {
  return await httpPost("keep-reforge/apply-appearance", {
    orderId,
    depositId,
    effectId,
  });
};

export const depositKeepReforgePattern = async (itemId: string) => {
  return await httpPost("keep-reforge/deposit-pattern", { itemId });
};
