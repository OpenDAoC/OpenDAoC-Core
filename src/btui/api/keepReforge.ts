import { httpGet, httpPost } from "../../http/http";
import { InventoryItem } from "../auctionhouse";

export interface KeepReforgeStatLine {
  property: number;
  value: number;
  locked?: boolean;
}

export interface KeepReforgeOrder {
  orderId: string;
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
  feedBlocksRequired: number;
  feedBlocksCompleted: number;
  feedBlockSeconds: number;
  nextFeedSeconds: number;
  status: number;
  statusName: string;
  crafterName?: string;
  crafterSignature?: string;
  pveDropItemName?: string;
  pveTargetKey?: string;
  priorityContractSeconds: number;
  canBuyPriorityContract: boolean;
  secondsRemaining: number;
  isMine: boolean;
  canDeposit: boolean;
  canStart: boolean;
  canClaim: boolean;
  canCancel: boolean;
  canEditStats: boolean;
  stats: KeepReforgeStatLine[];
  pveBonuses?: KeepReforgePveBonus[];
}

export interface KeepReforgePveBonus {
  targetKey: string;
  sourceItemName?: string;
  targetTokens?: string[];
  power: number;
  damagePercent: number;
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
  enemyRelicEmpowered?: boolean;
  speedMultiplier?: number;
}

export interface KeepReforgeState {
  success: boolean;
  error?: string;
  keep?: {
    keepId: number;
    name: string;
    realm: number;
    reforgeIntel?: KeepReforgeIntel;
  };
  maxLines: number;
  reforgeHours: number;
  inactiveReforgeHours?: number;
  currentReforgeHours?: number;
  initiationSeconds?: number;
  frontierResourceCarryCap?: number;
  crafterBountyReward?: number;
  crafterSkillReward?: number;
  priorityContractCostBp?: number;
  priorityContractHours?: number;
  carriedResources?: {
    albion: number;
    midgard: number;
    hibernia: number;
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
  pveDropItems?: InventoryItem[];
  orders: KeepReforgeOrder[];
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

export const depositKeepReforgeMaterials = async (orderId: string) => {
  return await httpPost("keep-reforge/deposit", { orderId });
};

export const startKeepReforge = async (
  orderId: string,
  pveDropItemId?: string,
) => {
  return await httpPost("keep-reforge/start", { orderId, pveDropItemId });
};

export const buyKeepReforgePriorityContract = async (orderId: string) => {
  return await httpPost("keep-reforge/priority-contract", { orderId });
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
