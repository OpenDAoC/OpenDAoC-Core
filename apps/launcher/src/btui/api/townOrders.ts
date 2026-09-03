import { httpPost } from "../../http/http";

export interface TownOrderNeed {
  orderId: string;
  recipeId: string;
  displayName: string;
  itemId?: string;
  itemName: string;
  model: number;
  objectType: number;
  itemLevel: number;
  slot: number;
  slotName: string;
  craftSkill: number;
  craftSkillName: string;
  craftSkillValue: number;
  recipeCraftLevel: number;
  minimumItemLevel: number;
  rewardMoney: number;
  rewardText: string;
  craftPointReward: number;
}

export interface TownOrderNpc {
  npcId: string;
  npcName: string;
  guildName?: string;
  level: number;
  regionId: number;
  x: number;
  y: number;
  z: number;
  distance: number;
  isFocused: boolean;
  isHighCraftReferral: boolean;
  message?: string;
  needs: TownOrderNeed[];
}

export interface TownOrdersResponse {
  success: boolean;
  error?: string;
  inTown: boolean;
  townName?: string;
  searchRadius: number;
  highCraftReferralMessage?: string;
  npcs: TownOrderNpc[];
}

export const getTownCraftOrders = async (
  targetNpcId?: string | null,
  requiredCraftSkill?: number,
): Promise<TownOrdersResponse> => {
  return await httpPost("craft/town-orders", {
    targetNpcId: targetNpcId || undefined,
    requiredCraftSkill,
  });
};
