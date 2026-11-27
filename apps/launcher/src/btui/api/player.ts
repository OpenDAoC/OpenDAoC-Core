import { RealmHonorSkill } from "../../hooks/useGetRealmHonorSkills";
import { httpGet, httpPost } from "../../http/http";
import { eCraftingSkill } from "../../util";
import { InventoryItem } from "../auctionhouse";

export interface EntityInfluence {
  entityName: string;
  value: number;
  tier: string;
  tierValue: number;
}

export interface PlayerBaseStats {
  strength: number;
  constitution: number;
  dexterity: number;
  quickness: number;
  intelligence: number;
  piety: number;
  empathy: number;
  charisma: number;
}

export interface PlayerSpecialisation {
  name: string;
  level: number;
  effectiveLevel: number;
}

export interface PlayerSpecSwapInfo {
  activeSpecSwapId: number;
  unlockedSlots: number;
  maximumSlots: number;
  thirdSlotUnlocked: boolean;
  thirdSlotRequiresRealmLoyalty: boolean;
  isRealmLoyalToCurrentRealm: boolean;
}

export interface ParticipationInfo {
  kind: "thidranki" | "frontier";
  effort: number;
  nextTick: number;
  intervalMs: number;
  rewards: { key: string; points: number }[];
  /** Frontier only: extra experience over PvE zones; missing when there is none. */
  xpBonus?: FrontierXpBonus | null;
}

export interface FrontierXpBonus {
  /** Total extra experience, e.g. 50 = +50%. */
  percent: number;
  /** From the RvR zone XP rate over the normal rate. */
  ratePercent: number;
  /** From the zone's own configured bonus. */
  zonePercent: number;
  /** From being in an enemy realm's frontier zone. */
  enemyRealmPercent: number;
  /** From the best guild/alliance/realm keep in this zone for the player or their XP group. */
  keepPercent: number;
}

export class PlayerInfo {
  name?: string;
  guildId?: string;
  guildName?: string;
  level!: number;
  realm!: number;
  realmLevel?: number;
  realmPoints?: number;
  classId!: number;
  className!: string;
  craftSkill!: string;
  craftSkills!: any;
  error?: string;
  isValid?: boolean;
  isVeteran?: boolean;
  isTipsEnabled?: boolean;
  isBtuiMenuEnabled?: boolean;
  isHidingClientEffects?: boolean;
  isScoutWindowAutoOpen?: boolean;
  playerMoney?: number;
  inventoryWeight?: number;
  inventoryWeightMax?: number;
  privLevel?: number;
  isGm?: boolean;
  craftSkillValue: number = 0;
  // Zone 0 is Camelot Hills, so "no zone" has to be a value no zone uses.
  zoneId: number = -1;
  inKeepArea?: boolean;
  thidParticipationEffort: number = 0;
  thidParticipationNextTick: number = 0;
  /** The participation panel for the player's zone (Thidranki or the frontiers); missing elsewhere. */
  participation?: ParticipationInfo | null;
  inRvr: boolean = false;
  currentGameLoopTime: number = 0;
  regionName?: string;
  zoneName?: string;
  frontierMonsterSlayingPoints?: number;
  heatmap?: {
    x: number;
    y: number;
    color: number;
  }[];
  exploreZones?: {
    [zoneId: string]: {
      current: number;
      max: number;
    };
  };
  allCharactersInfo: {
    id: string;
    name: string;
    level: number;
    classId: number;
    realm: number;
  }[] = [];
  // The weapon set the player has drawn (eActiveWeaponSlot). Seeds the client;
  // ActiveWeaponSlotUpdated keeps it live from there.
  activeWeaponSlot?: number;
  currentStats?: PlayerBaseStats;
  baseStats?: PlayerBaseStats;
  startingStats?: PlayerBaseStats;
  specialisations?: PlayerSpecialisation[];
  activeSpecSwapId?: number;
  specSwap?: PlayerSpecSwapInfo;
}

export interface PublicPlayerInfo {
  name: string;
  level?: number;
  zoneName?: string;
  anonymous?: boolean;
  isAnonymous?: boolean;
  error?: string;
}

export const getPublicPlayerInfo = async (
  name: string,
): Promise<PublicPlayerInfo> => {
  return await httpPost(`player-info/lookup`, { name });
};

export class ZoneEchoMob {
  mobName!: string;
  coords: {
    x: number;
    y: number;
  }[] = [];
}
export class LootRecommendation {
  mobName!: string;
  item!: InventoryItem;
  coords: {
    x: number;
    y: number;
  }[] = [];
}
export const getPlayerInfo = async (): Promise<PlayerInfo> => {
  //console.debug(`[API Plyr]: Fetching Player info`);

  let data = await httpGet(`player-info`);
  //console.debug(`[API Plyr]: ${JSON.stringify(data)}`);
  return data;
};
export interface PlayerBaseStatsInfo {
  success: boolean;
  unlocked: boolean;
  lockedReason?: string;
  cost: number;
  costText?: string;
  currentMoney: number;
  canAfford: boolean;
  inCapitalCity: boolean;
  maxSpendablePoints: number;
  /** Starting stats above this may be lowered to it, for more points to spend. */
  statLowerFloor?: number;
  /** How many points may be taken off starting stats in all (0 or missing: none). */
  maxLoweredPoints?: number;
  /** The race's stats before any creation points were spent: the floor. */
  startingStats?: PlayerBaseStats;
  /** The character's current distribution: the floor plus spent points. */
  baseStats?: PlayerBaseStats;
  error?: string;
}

export interface UpdatePlayerBaseStatsResponse {
  success: boolean;
  unlocked?: boolean;
  lockedReason?: string;
  error?: string;
  cost?: number;
  costText?: string;
  currentMoney?: number;
}

export const getPlayerBaseStatsInfo =
  async (): Promise<PlayerBaseStatsInfo> => {
    return await httpGet(`player/base-stats`);
  };

export const updatePlayerBaseStats = async (
  baseStats: PlayerBaseStats,
): Promise<UpdatePlayerBaseStatsResponse> => {
  return await httpPost(`player/base-stats`, baseStats);
};
export const changeCraftSkill = async (skill: eCraftingSkill) => {
  return await httpPost(`choose-craft-skill`, {
    craftSkill: skill,
  });
};
export const requestDynamicMapUpdate = async (includeMapObjects = false) => {
  return await httpPost(`map/request-dynamic`, {
    includeMapObjects,
  });
};
export const teleportToGuildKeep = async (): Promise<{
  success: boolean;
  error?: string;
  keepId?: number;
  keepName?: string;
}> => {
  return await httpPost(`map/teleport-guild-keep`, {});
};
export const getQuests = async () => {
  let data = await httpGet(`quests/get`);
  return data;
};
export const getQuestCatalog = async () => {
  return await httpGet(`quests/catalog`);
};
export const completeQuest = async (
  questId: number,
  selectedOptionalRewards?: string[],
) => {
  let data = await httpPost(`quests/finish`, {
    questId,
    selectedOptionalRewards,
    newSystem: true,
  });
  console.debug("[API Plyr] completeQuest response", data);
  return data;
};
export const abandonQuest = async (questId: number) => {
  let data = await httpPost(`quests/abandon`, {
    questId,
  });
  return data;
};

export interface ShareQuestsResponse {
  success: boolean;
  error?: string;
  sharedCount?: number;
  questCount?: number;
  alreadyHasCount?: number;
  ineligibleCount?: number;
  message?: string;
}

export const shareQuests = async (
  target: { questId: number } | { shareAll: true },
): Promise<ShareQuestsResponse> => {
  return await httpPost(`quests/share`, target);
};
export const getAllRealmHonorSkills = async () => {
  let data = await httpGet(`realmhonor/all-skills`);
  return data;
};
export const getPlayerRealmHonorSkills = async () => {
  let data = await httpGet(`realmhonor/player-skills`);
  return data;
};
export const buyRealmHonorSkill = async (skill: RealmHonorSkill) => {
  let data = await httpPost(`realmhonor/purchase-skill`, {
    type: skill.type,
  });
  return data;
};

export interface RealmLoyaltyPerk {
  tier: number;
  tierName: string;
  name: string;
  description?: string;
  command?: string;
  isUnlocked: boolean;
}

export interface RealmLoyaltyState {
  accountName: string;
  characterRealm: number;
  characterLevel: number;
  hasDevice: boolean;
  isActive: boolean;
  realm: number;
  status: string;
  declaredAt?: string;
  canRedeclareSameRealmAt?: string;
  canDeclareOtherRealmAt?: string;
  warningExpiresAt?: string;
  conflictStatus?: string;
  conflictSummary?: string;
  canDeclare: boolean;
  declareBlockedReason?: string;
  loyaltyPoints?: number;
  todayPlayedPoint?: boolean;
  todayGroupedPoint?: boolean;
  todayNewContactPoint?: boolean;
  uniqueSocialContacts?: number;
  tier?: number;
  tierName?: string;
  pointsRequired?: number;
  socialContactsRequired?: number;
  nextTier?: number;
  nextTierName?: string;
  nextTierPointsRequired?: number;
  nextTierSocialContactsRequired?: number;
  pointsToNextTier?: number;
  socialContactsToNextTier?: number;
  perks?: RealmLoyaltyPerk[];
}

export const getRealmLoyalty = async (): Promise<{
  success: boolean;
  loyalty?: RealmLoyaltyState;
  error?: string;
}> => {
  return await httpGet(`realm/loyalty`);
};

export const getEntityInfluences = async () => {
  let data = await httpGet(`player/influence`);
  return data;
};

export const getEchoesOfZone = async (zoneId: number) => {
  let data = await httpPost(`player/echo-mobs-in-zone`, {
    zoneId,
  });
  return data;
};

export const getLootRecommendations = async (zoneId: number) => {
  let data = await httpPost(`player/loot-recommendations`, {
    zoneId,
  });
  return data;
};

export const takeLootChestItem = async (chestId: string, itemId: string) => {
  return await httpPost(`loot-chest/take`, {
    chestId,
    itemId,
  });
};

export const chooseLootRoll = async (
  rollId: string,
  choice: "Roll" | "Pass" | "Need" | "Greed",
) => {
  return await httpPost(`loot-roll/choice`, {
    rollId,
    choice,
  });
};

export const getActiveLootRolls = async () => {
  return await httpGet(`loot-roll/active`);
};

export type LootRollSettingsMode = "raid" | "needgreed" | "treasurer";

export interface LootRollSettings {
  mode?: string;
  timer?: number;
  maxRolls?: number;
  // The mob level chosen for the current mode, or null when it's using the
  // mode default. The per-mode defaults are supplied alongside so the UI can
  // display and reset to the right value for whichever mode is selected.
  levelOverride?: number | null;
  raidDefaultLevel?: number;
  needGreedDefaultLevel?: number;
  // The minimum item utility a raid drop needs to start a roll (Raid mode
  // only). minUtility is the effective value; minUtilityDefault is the server
  // constant used when nothing has been set.
  minUtility?: number;
  minUtilityDefault?: number;
  // Raid mode only: whether the leader has paused new loot rolls, and how many
  // items are queued waiting to roll while paused.
  isPaused?: boolean;
  pausedCount?: number;
}

// Partial-update payload for the loot-roll settings window. Any null/undefined
// field is left unchanged; an empty mode is likewise ignored. A negative level
// resets it to the mode default. Leadership is enforced entirely server-side.
export interface LootRollSettingsDto {
  mode?: string | null;
  timer?: number | null;
  maxRolls?: number | null;
  level?: number | null;
  minUtility?: number | null;
}

export interface LootRollSettingsResponse {
  success: boolean;
  errors?: string[];
  settings?: LootRollSettings;
}

export const updateLootRollSettings = async (
  settings: LootRollSettingsDto,
): Promise<LootRollSettingsResponse> => {
  return await httpPost(`loot-roll/settings`, settings);
};

export const setLootRollPaused = async (
  paused: boolean,
): Promise<LootRollSettingsResponse> => {
  return await httpPost(`loot-roll/pause`, { paused });
};
export const getQuestMapMarkers = async (questId: number) => {
  let data = await httpPost(`map/map-markers`, {
    questId,
    type: "quest",
  });
  return data;
};
export interface MobSlayingGroup {
  bodyType: string;
  minLevel: number;
  maxLevel: number;
  conColors: string[];
}
export interface MobSlayingResponse {
  groups: MobSlayingGroup[];
}
export const getMobSlayingGroups = async (): Promise<MobSlayingResponse> => {
  let data = await httpPost(`map/map-markers`, {
    type: "mobslaying",
  });
  return data;
};

export interface ExplorationPolygon {
  npcId: string;
  name: string;
  discovered: boolean;
  aggroRange: number;
  cx: number;
  cy: number;
  tooltip: {
    quests: {
      inRangeCount: number;
      areaQuestCount?: number;
      areaQuestDiscoveredCount?: number;
    };
    monsters: {
      greyCount: number;
      greenCount: number;
      blueCount: number;
      yellowCount: number;
      orangeCount: number;
      redCount: number;
      purpleCount: number;
      namedCount?: number;
      namedDiscoveredCount?: number;
    };
  };
  progress?: {
    current: number;
    max: number;
    percent: number;
    missing?: {
      type: string;
      name: string;
    }[];
  };
  points: { x: number; y: number }[];
}

export interface TomeRedeemerInfo {
  objectId: string;
  name: string;
  zoneId: number;
  zoneName: string;
  x: number;
  y: number;
  z: number;
}

export interface NamedTomeStatus {
  status: "unavailable" | "incomplete" | "ready" | "redeemed";
  tomeName: string;
  current: number;
  max: number;
  redeemer?: TomeRedeemerInfo | null;
}

export const getExplorationPolygons = async (
  zoneId: number,
): Promise<{
  success: boolean;
  polygons: ExplorationPolygon[];
  tome?: NamedTomeStatus;
}> => {
  return await httpPost(`map/exploration-polygons`, { zoneId });
};

/** One static BT Map fog region (zone units, see GameServer/blackthorn/mapfog/MapRegions.cs). */
export interface MapFogRegion {
  id: number;
  name: string;
  kind: "town" | "camp" | "settlement" | "water" | "wild" | string;
  x: number;
  y: number;
  /** Outer ring first, then holes; each point is [x, y]. */
  rings: [number, number][][];
}

/** [found, total] pairs and the monsters by con colour (grey .. purple). */
export interface MapFogTerritoryInfo {
  id: number;
  places: [number, number];
  nameds: [number, number];
  threat: [number, number, number, number, number, number, number];
}

export interface MapFogResponse {
  success: boolean;
  error?: string;
  zoneId?: number;
  /** False for zones without fog (dungeons, cities) and for bots. */
  enabled?: boolean;
  regionCount?: number;
  /** Ids of the regions this character has entered. */
  revealed?: number[];
  /** Only when asked for: the zone's regions never change. */
  regions?: MapFogRegion[];
  /** Hover info per territory for this character. */
  territories?: MapFogTerritoryInfo[];
  /** Territories to chart for the experience and money (half the zone). */
  halfwayAt?: number;
  /** True once the experience and money for half the zone were paid. */
  halfwayRewarded?: boolean;
  /** True once the Veil Dust for charting the whole zone was paid. */
  completionRewarded?: boolean;
  /** Experience and money at halfwayAt, Veil Dust at every territory (experience 0 at level 50). */
  bonus?: {
    experience: number;
    /** The experience as a percent of the player's current level. */
    experiencePercent: number;
    money: number;
    moneyText: string;
    /** Veil Dust paid (0 while downlevelled). */
    veilDust?: number;
  };
}

export const getMapFog = async (
  zoneId: number,
  regions: boolean,
): Promise<MapFogResponse> => {
  return await httpPost(`map/fog`, { zoneId, regions });
};

export const discoverArea = async (
  npcId: string,
): Promise<{ success: boolean; alreadyDiscovered?: boolean }> => {
  return await httpPost(`map/discover-area`, { npcId });
};
