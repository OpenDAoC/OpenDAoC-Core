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
  isTimeTrial?: boolean;
  // Quest Director chain name (e.g. "Realm Follies"); such quests get a small accent in BTMap.
  storyline?: string;
  questType?: string;
  isAreaQuest?: boolean;

  nameColor?: string;

  markers: MapMarker[] = [];
  // Set only by a live QuestProgressUpdated replacement. In particular, an
  // authoritative empty array means a previous fetched marker cloud must not
  // be shown while an older request is still in flight.
  markersAreAuthoritative?: boolean;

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
  // 0 (or missing) is an ordinary required step. Steps sharing the same
  // non-zero value are alternatives - completing any one of them satisfies
  // all of them, and the server then reports isComplete on every member.
  goalGroup?: number;
  townInfluenceRewards?: { name: string; value: number }[];
}

export interface QuestProgressStepUpdate {
  stepId: number;
  current: number;
  max: number;
  isActive: boolean;
  isComplete?: boolean;
  goalGroup?: number;
  stepText?: string;
  stepDisplayText?: string;
}

export interface QuestProgressUpdate {
  questId: number;
  // -1 when the quest has no current goal (e.g. between steps).
  currentStepId: number;
  activeStepIds: number[];
  isComplete: boolean;
  // The quest-level description is dynamic for Quest Director quests and must
  // advance together with currentStepId rather than remaining from the fetch.
  description?: string;
  steps: QuestProgressStepUpdate[];
  // Full replacement for this quest's markers, not a delta - an empty array
  // is meaningful (the quest currently has none) and must not be treated as
  // "no data, keep the old markers".
  markers: MapMarker[];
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
  // Populated on QuestStepGoal/QuestFinish markers. id is a group key shared
  // by every marker in a step's cloud, not a unique identifier - use
  // objectId for per-marker identity and questStepId to bucket by step.
  questStepId?: number;
  imagePath?: string | null;
  remove?: boolean;
}
