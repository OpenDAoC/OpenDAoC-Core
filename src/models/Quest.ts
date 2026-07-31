import { MapMarkerType } from "../btui/components/MapMarker";
import { InventoryItem } from "../btui/auctionhouse";

export class Quest {
  id!: number;
  name!: string;
  description!: string;
  playerRequirementText?: string;
  steps: QuestStep[] = [];
  category!: string;
  currentStepId!: number;

  isComplete!: boolean;
  isLocked?: boolean;
  playerHas?: boolean;
  showProgressBar?: boolean;
  expReward?: number;
  moneyReward?: number;
  finishType?: number;
  isFinished?: boolean;
  position?: number;
  minLevel?: number;
  maxLevel?: number;
  recommendedLevel?: number;
  customDesign?: string;
  type?: string;
  questType?: string;
  isAreaQuest?: boolean;

  nameColor?: string;

  markers: MapMarker[] = [];

  // Reward properties
  finalRewards?: InventoryItem[];
  optionalRewards?: InventoryItem[];
  finalRewardCount?: number;
  optionalRewardCount?: number;
  numOptionalRewardsChoice?: number;
  rewardBP?: number;
  rewardRP?: number;
  rewardCLXP?: number;
  zone?: string;
  zoneId?: number;
}
export class QuestStep {
  id!: number;
  description!: string;
  current!: number;
  max!: number;
  showProgressBar?: boolean;
  isComplete?: boolean;
  isActive?: boolean;
  townInfluenceRewards?: { name: string; value: number }[];
}

export interface QuestProgressStepUpdate {
  stepId: number;
  current: number;
  max: number;
  isActive: boolean;
  isComplete?: boolean;
  stepText?: string;
  stepDisplayText?: string;
}

export interface QuestProgressUpdate {
  questId: number;
  currentStepId: number;
  activeStepIds: number[];
  isComplete: boolean;
  steps: QuestProgressStepUpdate[];
}

export class MapMarker {
  id!: string;
  name!: string;
  type!: MapMarkerType;
  x!: number;
  y!: number;
  z?: number;
  zoneId?: number;
  objectId?: string;
  zoneWidth?: number;
  zoneHeight?: number;
  heading?: number;
  mapAreaX?: number;
  mapAreaY?: number;
  mapAreaWidth?: number;
  mapAreaHeight?: number;
  metadata?: any;
  questId?: number;
  imagePath?: string | null;
  remove?: boolean;
}
