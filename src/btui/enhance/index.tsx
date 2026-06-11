import { useCallback, useEffect, useRef, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";

import icon_data from "../../data/icon_data.json";
import DAoCButton from "../components/DAoCButton";
import { useIconVersion } from "../hooks/useIconVersion";
import IconVersionPicker from "../components/IconVersionPicker";
import { httpGet, httpPost } from "../../http/http";
import {
  eCraftingSkill,
  getCraftSkillName,
  getItemImageUrl2,
  renderSpellIcon,
} from "../../util";
import Tooltip from "rc-tooltip";
import EnhanceItemTooltip from "../components/EnhanceItemTooltip";
import ExperienceBar from "../components/ExperienceBar";
import EnhanceTimer from "../components/EnhanceTimer";
import { InventoryItem } from "../auctionhouse";
import { PlayerInfo } from "../api/player";

export enum EnhancementError {
  None = 0,

  NoLongerYours = 1,
  TooPowerful = 2,
  NotTrained = 3,

  SalvageMaterialIssue = 4,
  DoesNotHaveMaterials = 5,
  AlreadyHasProc = 6,
  ProcSpellMissing = 7,
  AlreadyEnhanced = 8,
}

export class EnhancePreviewResponse {
  crafterName?: string;
  preview?: EnhancePreview;
  error?: string;
  skill?: eCraftingSkill;
  darknessFallsSealEnhancement?: boolean;
  completedMasterpieceBonus?: boolean;
  rewardMultiplier?: number;
  sealCostId?: string;
  sealCostName?: string;
  sealCostCount?: number;
  sealCount?: number;
  addsVisualGlow?: boolean;
}

export class ItemToEnhance {
  baseEnhancementPreview!: EnhancePreviewResponse;
  spellcraftEnhancementPreview!: EnhancePreviewResponse;
  alchemyEnhancementPreview!: EnhancePreviewResponse;

  baseEnhancement!: CompletedEnhancement;
  alchemyEnhancement!: CompletedEnhancement;
  spellcraftEnhancement!: CompletedEnhancement;

  name!: string;
  model!: number;
  crafterName!: string;
  craftedBy?: string;
  itemCraftName!: string;
  id_nb!: string;
  objectId!: string;
  level!: number;
  slot!: number;
}

export class CompletedEnhancement {
  crafterName!: string;
  enhancedBy!: string;
  enhancementType!: number;
  completed?: boolean;
  progress?: string;
}

class ItemToEnhanceGroup {
  name!: string;
  items!: ItemToEnhance[];
}

const EQUIPPED_SLOT_LABELS: Record<number, string> = {
  7: "Horse Armor",
  8: "Barding",
  9: "Mount",
  10: "Main Hand",
  11: "Off Hand",
  12: "Two Hand",
  13: "Ranged",
  14: "Quiver 1",
  15: "Quiver 2",
  16: "Quiver 3",
  17: "Quiver 4",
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
  33: "Left Bracer",
  34: "Right Bracer",
  35: "Left Ring",
  36: "Right Ring",
  37: "Mythical",
};

export class EnhancePreview {
  expReward!: number;
  expPercentage!: number;
  name!: string;
  model!: number;
  qualityIncrease!: number;
  levelIncrease!: number;
  barsCount!: number;
  barsNeeded!: number;
  tier!: number;
  points!: number;
  enhancerSkillPointsOnCompletion!: number;
  crafterSkillPointsOnCompletion!: number;
  barsId!: string;
  statToAdd?: string;
  statToAddValue?: number;
  procValues?: Record<string, number>;
  spellcraftSpellName?: string;
  spellcraftSpellDescription?: string;
  spellcraftSpellIcon?: number;
}

interface SpellcraftEffectPreview {
  name: string;
  description: string;
  icon: number;
}

interface ChosenEnhancement {
  player: string;
  item: ItemToEnhance;
  skill?: eCraftingSkill;
}

interface ActiveEnhancementTimer {
  title: string;
  detail: string;
  totalMs: number;
  startedAt: number;
}

type ItemListFilter = "all" | "ready" | "blocked" | "enhanced";
export type EnhancementMode = "seals" | "materials";

interface EnhancementRequest {
  requestId: string;
  enhancerName: string;
  itemId: string;
  itemName: string;
  itemSlot: number;
  craftSkillValue: eCraftingSkill;
  secondsRemaining: number;
}

interface Props {
  chosenCraftSkill: eCraftingSkill;
  inventoryItems: InventoryItem[];
  refetchInventory: () => void;
  playerInfo?: PlayerInfo;
  updatePlayerInfo: () => void;
  setChosenCraftSkill: (skill: eCraftingSkill) => void;
}

const getActiveEnhancementSkill = (
  chosenCraftSkill: eCraftingSkill,
  playerInfo?: PlayerInfo,
) =>
  chosenCraftSkill || playerInfo?.craftSkillValue || eCraftingSkill.NoCrafting;

const isPrimaryEnhancementSelection = (
  skill: eCraftingSkill,
  playerInfo?: PlayerInfo,
) => skill === (playerInfo?.craftSkillValue || eCraftingSkill.NoCrafting);

const allowsBlanketEnhancement = (
  playerName: string,
  skill: eCraftingSkill,
  playerInfo?: PlayerInfo,
) =>
  playerName !== playerInfo?.name ||
  isPrimaryEnhancementSelection(skill, playerInfo);

const grantsCompletionXpForSelection = (
  playerName: string,
  skill: eCraftingSkill,
  playerInfo?: PlayerInfo,
) =>
  playerName !== playerInfo?.name ||
  isPrimaryEnhancementSelection(skill, playerInfo);

const getAllEnhancementOptions = (
  item?: ItemToEnhance,
): EnhancePreviewResponse[] => {
  if (!item) return [];

  const options = [
    item.baseEnhancementPreview,
    item.spellcraftEnhancementPreview,
    item.alchemyEnhancementPreview,
  ].filter(
    (option): option is EnhancePreviewResponse =>
      !!option?.preview && !!option?.skill,
  );

  if (hasAnyEnhancement(item)) {
    return options.filter((option) => option.darknessFallsSealEnhancement);
  }

  return options;
};

const hasAnyEnhancement = (item: ItemToEnhance) =>
  !!item.baseEnhancement ||
  !!item.alchemyEnhancement ||
  !!item.spellcraftEnhancement;

const getEnhancementOptionsForSkill = (
  item?: ItemToEnhance,
  skill?: eCraftingSkill,
  mode?: EnhancementMode,
) => {
  let options = getAllEnhancementOptions(item);
  if (mode === "seals") {
    options = options.filter((option) => option.darknessFallsSealEnhancement);
  } else if (mode === "materials") {
    options = options.filter((option) => !option.darknessFallsSealEnhancement);
  }

  if (skill == null || skill === eCraftingSkill.NoCrafting) {
    return options;
  }

  return options.filter((option) => option.skill === skill);
};

export const getPreferredEnhancementOption = (
  item?: ItemToEnhance,
  skill?: eCraftingSkill,
  mode?: EnhancementMode,
) =>
  getEnhancementOptionsForSkill(item, skill, mode)[0] ||
  getEnhancementOptionsForSkill(item, eCraftingSkill.NoCrafting, mode)[0];

const isDarknessFallsOption = (option?: EnhancePreviewResponse) =>
  !!option?.darknessFallsSealEnhancement;

const getSealCostText = (option?: EnhancePreviewResponse) =>
  `${option?.sealCostCount || 0} ${option?.sealCostName || "seals"}`;

const hasEnoughSeals = (option?: EnhancePreviewResponse) =>
  (option?.sealCount || 0) >= (option?.sealCostCount || 0);

const addsVisualGlow = (option?: EnhancePreviewResponse) =>
  !!option?.addsVisualGlow;

const getEnhancementTypeLabels = (item?: ItemToEnhance) =>
  getAllEnhancementOptions(item).map((option) =>
    getCraftSkillName(option.skill || eCraftingSkill.NoCrafting),
  );

const getEnhancementChoiceTitle = (option?: EnhancePreviewResponse) => {
  if (isDarknessFallsOption(option)) {
    return option!.completedMasterpieceBonus
      ? "Darkness Falls seal rite"
      : "Darkness Falls seal enhancement";
  }

  switch (option?.skill) {
    case eCraftingSkill.SpellCrafting:
      return "Spellcraft enhancement";
    case eCraftingSkill.Alchemy:
      return "Alchemy enhancement";
    default:
      return `${getCraftSkillName(option?.skill || eCraftingSkill.NoCrafting)} enhancement`;
  }
};

const getEnhancementChoiceSummary = (option?: EnhancePreviewResponse) => {
  const preview = option?.preview;
  if (!option?.skill || !preview) return "";

  if (isDarknessFallsOption(option)) {
    return option.completedMasterpieceBonus
      ? "Consumes raw Darkness Falls seals to grant the bonus quality assessment rewards this masterpiece would have earned from the start."
      : "Consumes raw Darkness Falls seals instead of materials and doubles quality assessment rewards.";
  }

  switch (option.skill) {
    case eCraftingSkill.SpellCrafting:
      return "Adds spellcraft item power: a stat bonus plus one random magical effect from the tier pool.";
    case eCraftingSkill.Alchemy:
      return "Adds alchemy item power: one proc effect rolled from the available proc pool.";
    default:
      return `Adds the base craft upgrade: +${preview.levelIncrease || 0} item levels and +${preview.qualityIncrease || 0}% quality.`;
  }
};

const getEnhancementChoiceDetails = (option?: EnhancePreviewResponse) => {
  const preview = option?.preview;
  if (!option?.skill || !preview) return [];

  const details: string[] = [];

  switch (option.skill) {
    case eCraftingSkill.SpellCrafting:
      if (preview.statToAdd && preview.statToAddValue) {
        details.push(`+${preview.statToAddValue} ${preview.statToAdd}`);
      }
      details.push(
        getSpellcraftEffects(preview.tier).length > 0
          ? `${getSpellcraftEffects(preview.tier).length} possible spell effects`
          : "1 random spell effect",
      );
      break;
    case eCraftingSkill.Alchemy:
      details.push("+1 proc");
      if (preview.procValues) {
        details.push(
          `${Object.keys(preview.procValues).length} possible proc rolls`,
        );
      }
      break;
    default:
      details.push(`+${preview.levelIncrease || 0} item levels`);
      details.push(`+${preview.qualityIncrease || 0}% quality`);
      break;
  }

  if (isDarknessFallsOption(option)) {
    details.push(`${option.rewardMultiplier || 2}x quality assessment rewards`);
    details.push(
      addsVisualGlow(option) ? "Basic weapon glow" : "No armor glow",
    );
    if (option.completedMasterpieceBonus) details.push("Rewards paid now");
  }

  if ((preview.expPercentage || 0) > 0) {
    details.push(`${preview.expPercentage}% quality assessment progress`);
  }

  if (isDarknessFallsOption(option)) {
    details.push(getSealCostText(option));
  } else if ((preview.barsNeeded || 0) > 0) {
    details.push(`${preview.barsNeeded || 0} ${preview.name || "materials"}`);
  } else {
    details.push("No material cost");
  }

  return details;
};

const getCrafterQaSkillReward = (option?: EnhancePreviewResponse) =>
  option?.preview?.crafterSkillPointsOnCompletion || 0;

const getEnhancerQaSkillReward = (option?: EnhancePreviewResponse) =>
  option?.preview?.enhancerSkillPointsOnCompletion || 0;

const getDisplayedEnhancerQaSkillReward = (option?: EnhancePreviewResponse) => {
  const baseReward = getEnhancerQaSkillReward(option);
  if (isDarknessFallsOption(option)) {
    return baseReward * (option?.rewardMultiplier || 2);
  }

  return baseReward;
};

export const getEnhancementMaterialError = (
  option?: EnhancePreviewResponse,
) => {
  if (!option?.preview) return undefined;
  if (option.error && !isDarknessFallsOption(option)) return option.error;
  if (isDarknessFallsOption(option)) {
    const sealError = hasEnoughSeals(option)
      ? undefined
      : `You need ${getSealCostText(option)} in Darkness Falls, but you only have ${option.sealCount || 0}!`;

    const errors = [option.error, sealError].filter(Boolean);
    return errors.length > 0 ? errors.join(" ") : undefined;
  }
  if ((option.preview.barsNeeded || 0) <= 0) {
    return undefined;
  }
  if ((option.preview.barsCount || 0) >= (option.preview.barsNeeded || 0)) {
    return undefined;
  }

  return `You need ${option.preview.barsNeeded || 0} ${option.preview.name || "materials"} to enhance this item, but you only have ${option.preview.barsCount || 0}!`;
};

const getEnhancementMaterialGuidance = (option?: EnhancePreviewResponse) => {
  const preview = option?.preview;
  if (isDarknessFallsOption(option)) {
    if (option!.error) return option!.error;
    return "Darkness Falls rite: stand near the normal craft station inside DF. No salvage materials are consumed.";
  }

  if (!preview || (preview.barsNeeded || 0) <= 0) {
    return "This route does not consume salvage materials.";
  }

  return `Uses the same material family this item salvages into: ${preview.name || "materials"}.`;
};

const getEnhancementNoRewardReason = (
  option: EnhancePreviewResponse,
  playerName: string,
  playerInfo: PlayerInfo | undefined,
  activeSkill: eCraftingSkill,
) => {
  const skill = option.skill || eCraftingSkill.NoCrafting;

  if (!grantsCompletionXpForSelection(playerName, skill, playerInfo)) {
    return `This selected route is ${getCraftSkillName(skill)}, but your primary crafting skill is ${getCraftSkillName(activeSkill)}. Only your primary craft route grants crafting skill points.`;
  }

  return `This route matches your primary crafting skill, but your ${getCraftSkillName(skill)} skill is already above the skill-up range for this item's level.`;
};

const hasOriginalCrafter = (item?: ItemToEnhance) => !!item?.craftedBy?.trim();

const getItemSlotLabel = (slot?: number) => {
  if (!slot) return "Equipped";
  return EQUIPPED_SLOT_LABELS[slot] || `Slot ${slot}`;
};

const getEligibleItems = (
  items: ItemToEnhance[],
  skill: eCraftingSkill,
  mode?: EnhancementMode,
) =>
  items.filter(
    (item) => getEnhancementOptionsForSkill(item, skill, mode).length > 0,
  );

const getItemReadinessRank = (
  item: ItemToEnhance,
  preferredSkill: eCraftingSkill,
  mode?: EnhancementMode,
): number => {
  const option = getPreferredEnhancementOption(item, preferredSkill, mode);
  if (option && !getEnhancementMaterialError(option)) {
    return 0;
  }

  if (option && getEnhancementMaterialError(option)) {
    return 1;
  }

  if (hasAnyEnhancement(item)) {
    return 2;
  }

  return 3;
};

const sortItemsForEnhancement = (
  items: ItemToEnhance[],
  preferredSkill: eCraftingSkill,
  mode?: EnhancementMode,
) =>
  [...items].sort((a, b) => {
    const readinessDiff =
      getItemReadinessRank(a, preferredSkill, mode) -
      getItemReadinessRank(b, preferredSkill, mode);
    if (readinessDiff !== 0) return readinessDiff;

    return a.name.localeCompare(b.name);
  });

const isEnhanceSelfGroup = (name?: string, playerInfo?: PlayerInfo) => {
  const trimmedName = name?.trim() || "";
  const ownName = playerInfo?.name?.trim();

  return (
    /^empty\d*$/i.test(trimmedName) ||
    (!!ownName && trimmedName.toLowerCase() === ownName.toLowerCase())
  );
};

const getEnhancePlayerDisplayName = (name?: string) => {
  const trimmedName = name?.trim() || "";

  return trimmedName || "Unknown";
};

const getEnhancePlayerLabel = (name?: string, playerInfo?: PlayerInfo) => {
  if (isEnhanceSelfGroup(name, playerInfo)) {
    return "Me";
  }

  return getEnhancePlayerDisplayName(name);
};

const getSpellcraftEffects = (tier?: number): SpellcraftEffectPreview[] => {
  if (!tier || tier < 1) {
    return [];
  }

  const damageValue = tier === 1 ? "0.5" : tier === 2 ? "1.0" : "1.5";
  const healthRegen = tier === 1 ? 4 : tier === 2 ? 6 : 8;
  const travelerSpeed = tier === 1 ? 123 : tier === 2 ? 134 : 145;

  const effects: SpellcraftEffectPreview[] = [
    {
      name: "Spellcraft Damage Add",
      description: `Adds ${damageValue} matter damage to your melee attacks while equipped.`,
      icon: 18,
    },
    {
      name: "Spellcraft Damage Shield",
      description: `Returns ${damageValue} matter damage to attackers while equipped.`,
      icon: 1207,
    },
    {
      name: "Spellcraft Health Regeneration",
      description: `Improves health regeneration by ${healthRegen} while equipped.`,
      icon: 144,
    },
    {
      name: "Spellcraft Traveler's Speed",
      description: `Grants ${travelerSpeed}% out-of-combat movement speed while equipped.`,
      icon: 706,
    },
  ];

  if (tier >= 3) {
    effects.push(
      {
        name: "Spellcraft Power Regeneration",
        description: "Adds power regeneration while equipped.",
        icon: 148,
      },
      {
        name: "Spellcraft Endurance Regeneration",
        description: "Adds endurance regeneration while equipped.",
        icon: 149,
      },
    );
  }

  return effects;
};

const getVisibleItemsForFilter = (
  items: ItemToEnhance[],
  preferredSkill: eCraftingSkill,
  filter: ItemListFilter,
  mode?: EnhancementMode,
) =>
  items.filter((item) => {
    const rank = getItemReadinessRank(item, preferredSkill, mode);

    if (rank >= 2) {
      return false;
    }

    switch (filter) {
      case "ready":
        return rank === 0;
      case "blocked":
        return rank === 1;
      case "enhanced":
        return false;
      default:
        return rank <= 1;
    }
  });

const getNoTargetsMessage = (mode?: EnhancementMode) =>
  mode === "seals"
    ? "No nearby targets have items ready for seal enhancement."
    : "No nearby targets have items ready for enhancement.";

const getNoReadyItemsMessage = (playerName: string, mode?: EnhancementMode) =>
  mode === "seals"
    ? `${playerName} has no equipped or backpack items ready for seal enhancement.`
    : `${playerName} has no equipped or backpack items ready for enhancement.`;

const getNoAffordableItemsMessage = (
  playerName: string,
  mode?: EnhancementMode,
) =>
  mode === "seals"
    ? `${playerName} has no items with enough Darkness Falls seals ready for enhancement.`
    : `${playerName} has no items with materials ready for enhancement.`;

const getFirstPreviewError = (item?: ItemToEnhance) => {
  if (!item) return undefined;

  return [
    item.baseEnhancementPreview?.error,
    item.spellcraftEnhancementPreview?.error,
    item.alchemyEnhancementPreview?.error,
  ].find((value) => !!value);
};

export function ItemToEnhanceError(item: ItemToEnhance) {
  if (!item) return undefined;

  if (getAllEnhancementOptions(item).length > 0) {
    return undefined;
  }

  const previewError = getFirstPreviewError(item);
  if (previewError) {
    return previewError;
  }

  if (hasAnyEnhancement(item)) {
    return "This item is already enhanced.";
  }

  return undefined;
}

function Enhance({ playerInfo, chosenCraftSkill }: Props) {
  const { iconVersion, showPicker, setIconVersion } = useIconVersion();
  const [chosenItem, setChosenItem] = useState<ChosenEnhancement | undefined>(
    undefined,
  );
  const [itemListFilter, setItemListFilter] = useState<ItemListFilter>("all");
  const [enhancementMode, setEnhancementMode] = useState<
    EnhancementMode | undefined
  >(undefined);
  const [enhanceGroups, setEnhanceGroups] = useState<ItemToEnhanceGroup[]>([]);
  const [pendingRequests, setPendingRequests] = useState<EnhancementRequest[]>(
    [],
  );
  const [selectedPlayer, setSelectedPlayer] = useState<string>("");

  const [config] = useState<{
    gamePath: string;
    lastPatchVersion?: string;
    devMode: boolean;
    keyBindings?: {
      craft: string;
      map: string;
      journal: string;
    };
  }>();

  useEffect(() => {
    console.debug("Updated State", config);
  }, [config]);

  const [showHowTo, setShowHowTo] = useState<boolean>(false);
  const [isComplete, setIsComplete] = useState<boolean>(false);
  const [error, setError] = useState<string>("");
  const [enhanceError, setEnhanceError] = useState<string>("");
  const [bulkStatus, setBulkStatusRaw] = useState<string>("");
  const bulkStatusTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const setBulkStatus = useCallback((msg: string) => {
    setBulkStatusRaw(msg);
    if (bulkStatusTimerRef.current) clearTimeout(bulkStatusTimerRef.current);
    if (msg) {
      bulkStatusTimerRef.current = setTimeout(() => setBulkStatusRaw(""), 5000);
    }
  }, []);
  const [bulkBusyPlayer, setBulkBusyPlayer] = useState<string>("");
  const [singleBusy, setSingleBusy] = useState<boolean>(false);
  const [activeTimer, setActiveTimer] = useState<
    ActiveEnhancementTimer | undefined
  >(undefined);
  const [timerProgress, setTimerProgress] = useState<number>(0);
  const [timerSecondsRemaining, setTimerSecondsRemaining] = useState<number>(0);
  const [lastRefreshTime, setLastRefreshTime] = useState<number>(0);
  const [remainingCooldown, setRemainingCooldown] = useState<number>(0);
  const [isRefreshDisabled, setIsRefreshDisabled] = useState<boolean>(false);
  const activeEnhancementSkill = getActiveEnhancementSkill(
    chosenCraftSkill,
    playerInfo,
  );
  const listEnhancementSkill = eCraftingSkill.NoCrafting;

  useEffect(() => {
    getEnhanceGroups(true);
  }, []);

  useEffect(() => {
    let intervalId: ReturnType<typeof setInterval> | null = null;

    if (isRefreshDisabled && remainingCooldown > 0) {
      intervalId = setInterval(() => {
        setRemainingCooldown((prev) => {
          const newCooldown = Math.max(0, prev - 100);
          if (newCooldown === 0) {
            setIsRefreshDisabled(false);
          }
          return newCooldown;
        });
      }, 100);
    }

    return () => {
      if (intervalId) {
        clearInterval(intervalId);
      }
    };
  }, [isRefreshDisabled, remainingCooldown]);

  useEffect(() => {
    if (!activeTimer) {
      setTimerProgress(0);
      setTimerSecondsRemaining(0);
      return;
    }

    const updateTimer = () => {
      const elapsed = Date.now() - activeTimer.startedAt;
      const progress = Math.min(100, (elapsed / activeTimer.totalMs) * 100);
      const remaining = Math.max(0, activeTimer.totalMs - elapsed);
      setTimerProgress(progress);
      setTimerSecondsRemaining(Math.ceil(remaining / 1000));
    };

    updateTimer();
    const intervalId = window.setInterval(updateTimer, 100);

    return () => {
      window.clearInterval(intervalId);
    };
  }, [activeTimer]);

  const startEnhancementTimer = (
    title: string,
    detail: string,
    totalMs: number,
  ) => {
    setActiveTimer({
      title,
      detail,
      totalMs,
      startedAt: Date.now(),
    });
  };

  const clearEnhancementTimer = () => {
    setActiveTimer(undefined);
  };

  const getEnhanceGroups = (force = false) => {
    const currentTime = Date.now();
    const timeSinceLastRefresh = currentTime - lastRefreshTime;
    const cooldownDuration = 5000;

    if (!force && timeSinceLastRefresh < cooldownDuration) {
      return;
    }

    setLastRefreshTime(currentTime);
    setIsRefreshDisabled(true);
    setRemainingCooldown(cooldownDuration);

    const selectedSkill = getActiveEnhancementSkill(
      chosenCraftSkill,
      playerInfo,
    );

    httpGet(`enhance/get-players`).then((response) => {
      if (response.error) {
        setError(response.error);
        return;
      }

      setError("");
      setEnhanceGroups(response.players);
      setPendingRequests(response.pendingRequests || []);
      setChosenItem((current) => {
        if (!current) return current;

        const refreshedGroup = response.players.find(
          (group: ItemToEnhanceGroup) => group.name === current.player,
        );
        const refreshedItem = refreshedGroup?.items.find(
          (item: ItemToEnhance) => item.objectId === current.item.objectId,
        );

        if (!refreshedGroup || !refreshedItem) {
          setIsComplete(false);
          return undefined;
        }

        const refreshedOptions = getEnhancementOptionsForSkill(
          refreshedItem,
          eCraftingSkill.NoCrafting,
          enhancementMode,
        );
        if (refreshedOptions.length === 0) {
          setIsComplete(false);
          return undefined;
        }

        const refreshedOption = current.skill
          ? refreshedOptions.find((option) => option.skill === current.skill)
          : undefined;

        return {
          player: refreshedGroup.name,
          item: refreshedItem,
          skill: refreshedOption?.skill,
        };
      });
    });
  };

  const onClickItem = (player: string, item: ItemToEnhance) => {
    const options = getEnhancementOptionsForSkill(
      item,
      eCraftingSkill.NoCrafting,
      enhancementMode,
    );
    if (options.length === 0) return;

    setEnhanceError("");
    setIsComplete(false);
    const sealOption =
      enhancementMode === "seals"
        ? options.find((option) => !option.error) || options[0]
        : undefined;
    setChosenItem({
      player,
      item,
      skill: sealOption?.skill,
    });
  };

  const selectedOptions = getEnhancementOptionsForSkill(
    chosenItem?.item,
    eCraftingSkill.NoCrafting,
    enhancementMode,
  );
  const selectedOption = selectedOptions.find(
    (option) => option.skill === chosenItem?.skill,
  );
  const selectedAllowsCompletionXp =
    chosenItem && selectedOption
      ? grantsCompletionXpForSelection(
          chosenItem.player,
          selectedOption.skill || activeEnhancementSkill,
          playerInfo,
        )
      : false;

  const enhanceItem = () => {
    if (!chosenItem?.item || !selectedOption?.skill) return;

    setEnhanceError("");
    setBulkStatus("");
    setSingleBusy(true);
    startEnhancementTimer(
      `Enhancing ${chosenItem.item.name}`,
      `${chosenItem.player} / ${getCraftSkillName(selectedOption.skill)}`,
      3000,
    );
    httpPost(`enhance/complete`, {
      player: chosenItem.player,
      itemId: chosenItem.item.objectId,
      craftSkillValue: selectedOption.skill,
    })
      .then((response) => {
        console.log("[Enhance] response", response);
        getEnhanceGroups();
        if (response.error) {
          setEnhanceError(response.error);
          return;
        }

        if (response.pendingApproval) {
          setBulkStatus(response.message || "Enhancement request sent.");
          setChosenItem(undefined);
          return;
        }

        setEnhanceError("");
        setIsComplete(true);
      })
      .finally(() => {
        setSingleBusy(false);
        clearEnhancementTimer();
      });
  };

  const enhanceItems = (group: ItemToEnhanceGroup) => {
    if (
      !allowsBlanketEnhancement(group.name, activeEnhancementSkill, playerInfo)
    ) {
      setBulkStatus(
        "This selection can only enhance your own items one at a time.",
      );
      return;
    }

    const eligibleItems = getEligibleItems(
      group.items,
      activeEnhancementSkill,
      enhancementMode,
    );
    if (eligibleItems.length === 0) {
      setBulkStatus(getNoReadyItemsMessage(group.name, enhancementMode));
      return;
    }

    const readyItems = eligibleItems.filter(
      (item) =>
        !getEnhancementMaterialError(
          getPreferredEnhancementOption(
            item,
            activeEnhancementSkill,
            enhancementMode,
          ),
        ),
    );
    if (readyItems.length === 0) {
      setBulkStatus(getNoAffordableItemsMessage(group.name, enhancementMode));
      return;
    }

    setBulkBusyPlayer(group.name);
    setBulkStatus("");
    setEnhanceError("");

    startEnhancementTimer(
      `Enhancing ${readyItems.length} item${readyItems.length === 1 ? "" : "s"}`,
      `${group.name} / ${readyItems.length} queued`,
      readyItems.length * 3000,
    );

    httpPost(`enhance/complete-equipped`, {
      player: group.name,
      craftSkillValue: activeEnhancementSkill,
    })
      .then((response) => {
        getEnhanceGroups();

        if (response.error) {
          setBulkStatus(response.error);
          return;
        }

        setBulkStatus(
          response.message ||
            `Enhanced ${response.successCount || 0} items for ${group.name}.`,
        );
      })
      .finally(() => {
        setBulkBusyPlayer("");
        clearEnhancementTimer();
      });
  };

  const decideEnhancementRequest = (
    request: EnhancementRequest,
    decision: "accept" | "decline",
  ) => {
    setBulkStatus("");
    setEnhanceError("");
    setSingleBusy(decision === "accept");

    if (decision === "accept") {
      startEnhancementTimer(
        `Enhancing ${request.itemName}`,
        `${request.enhancerName} / ${getCraftSkillName(request.craftSkillValue)}`,
        3000,
      );
    }

    httpPost(`enhance/request/${decision}`, {
      requestId: request.requestId,
    })
      .then((response) => {
        if (response.error) {
          setBulkStatus(response.error);
          return;
        }

        setBulkStatus(
          response.message ||
            (decision === "accept"
              ? `Accepted ${request.enhancerName}'s enhancement request.`
              : `Declined ${request.enhancerName}'s enhancement request.`),
        );
        getEnhanceGroups(true);
      })
      .finally(() => {
        setSingleBusy(false);
        clearEnhancementTimer();
      });
  };

  const renderProc = (preview: EnhancePreview, type: string) => {
    let name = "name " + type;
    let description = "description";
    let spellId = 0;

    switch (type) {
      case "Heal":
        name = "Heal";
        description = `Heals the target for ${preview.procValues?.[type]} points`;
        spellId = 1335;
        break;
      case "DoT":
        name = "Damage over Time";
        description = `Inflicts ${preview.procValues?.[type]} damage every 4.0 seconds for 20.0 seconds`;
        spellId = 3410;
        break;
      case "Lifedrain":
        name = "Lifedrain";
        description = `Drains ${preview.procValues?.[type]} health from the enemy, returning 50% to yourself`;
        spellId = 10073;
        break;
      case "Melee Health Buffer":
        name = "Ablative";
        description = `Adds a shield to yourself which will temporarily absorb ${preview.procValues?.[type]} damage`;
        spellId = 1198;
        break;
      case "Cold DD":
        name = "Cold DD";
        description = `Damages the target for ${preview.procValues?.[type]} damage`;
        spellId = 152;
        break;
      case "Heat DD":
        name = "Heat DD";
        description = `Damages the target for ${preview.procValues?.[type]} damage`;
        spellId = 302;
        break;
      case "Spirit DD":
        name = "Spirit DD";
        description = `Damages the target for ${preview.procValues?.[type]} damage`;
        spellId = 472;
        break;
      case "Energy DD":
        name = "Energy DD";
        description = `Damages the target for ${preview.procValues?.[type]} damage`;
        spellId = 151;
        break;
    }

    return (
      <div
        className="min-w-0"
        key={`${preview.procValues?.[type] || 0}-${type}`}
      >
        <div className="grid h-[48px] grid-cols-[30px_minmax(0,1fr)] items-center gap-2 bg-[rgba(24,24,24,0.72)] px-2 text-left">
          <div
            style={{
              background: renderSpellIcon(
                icon_data.find((a) => a.spellId === spellId)?.iconLocation,
                32,
                iconVersion,
              ),
            }}
            className="h-[30px] w-[30px] flex-none cursor-pointer border border-transparent"
          ></div>
          <div className="min-w-0">
            <div className="truncate text-[11px] leading-none text-white">
              {name}
            </div>
            <div className="truncate text-[10px] text-neutral-400">
              {description}
            </div>
          </div>
        </div>
      </div>
    );
  };

  const renderProcs = (preview?: EnhancePreview) => {
    if (!preview?.procValues) return <></>;

    return (
      <div className="grid w-full grid-cols-2 gap-1.5">
        {Object.keys(preview.procValues).map((key) => renderProc(preview, key))}
      </div>
    );
  };

  const renderSpellcraftEffects = (preview?: EnhancePreview) => {
    const spellcraftEffects = getSpellcraftEffects(preview?.tier);

    if (spellcraftEffects.length === 0) {
      return (
        <div className="w-full">
          <div className="mb-1 text-left text-[10px] uppercase tracking-[0.18em] text-neutral-400">
            Possible Spells
          </div>
          <div className="bg-[rgba(24,24,24,0.72)] p-2 text-left text-xs text-neutral-400">
            Receives 1 random spellcraft spell from this tier while equipped.
          </div>
        </div>
      );
    }

    return (
      <div className="w-full">
        <div className="mb-1 text-left text-[9px] uppercase tracking-[0.16em] text-neutral-400">
          Possible Spells
        </div>
        <div className="mb-1 bg-neutral-800 px-2 py-1 text-left text-[10px] text-yellow-100">
          Receives 1 random spell from the list below while equipped.
        </div>
        <div className="grid max-h-[76px] w-full grid-cols-2 gap-1 overflow-hidden">
          {spellcraftEffects.map((effect) => (
            <div className="w-full" key={effect.name}>
              <div className="grid h-[36px] grid-cols-[26px_minmax(0,1fr)] items-center gap-2 bg-[rgba(24,24,24,0.72)] px-2 text-left">
                <div
                  style={{
                    background: renderSpellIcon(
                      icon_data.find((a) => a.spellId === effect.icon)
                        ?.iconLocation,
                      32,
                      iconVersion,
                    ),
                  }}
                  className="h-[26px] w-[26px] flex-none border border-transparent"
                ></div>
                <div className="min-w-0">
                  <div className="truncate text-[10px] leading-none text-white">
                    {effect.name}
                  </div>
                  <div className="truncate text-[9px] text-neutral-400">
                    {effect.description}
                  </div>
                </div>
              </div>
            </div>
          ))}
        </div>
      </div>
    );
  };

  const renderItemGains = () => {
    switch (selectedOption?.skill) {
      case eCraftingSkill.SpellCrafting:
        return (
          <>
            <div className="text-center text-[18px] leading-none text-white">
              +{selectedOption.preview?.statToAddValue || 0}{" "}
              {selectedOption.preview?.statToAdd}
            </div>
            {(selectedOption.preview?.expPercentage || 0) > 0 && (
              <ExperienceBar
                expPercentage={selectedOption.preview?.expPercentage || 0}
              />
            )}
            {renderSpellcraftEffects(selectedOption.preview)}
          </>
        );
      case eCraftingSkill.Alchemy:
        return (
          <>
            {(selectedOption.preview?.expPercentage || 0) > 0 && (
              <ExperienceBar
                expPercentage={selectedOption.preview?.expPercentage || 0}
              />
            )}
            <div className="text-center text-[18px] leading-none text-white">
              +1 proc
            </div>
            {renderProcs(selectedOption.preview)}
          </>
        );
      default:
        return (
          <>
            <div className="text-center text-[18px] leading-none text-white">
              <span className="text-white">
                +{selectedOption?.preview?.levelIncrease || 0}
              </span>{" "}
              item levels and{" "}
              <span className="text-white">
                +{selectedOption?.preview?.qualityIncrease || 0}
              </span>
              % quality
            </div>
            {(selectedOption?.preview?.expPercentage || 0) > 0 ? (
              <ExperienceBar
                expPercentage={selectedOption?.preview?.expPercentage || 0}
              />
            ) : (
              <></>
            )}
          </>
        );
    }
  };

  const renderDarknessFallsRite = () => {
    if (!selectedOption) return <></>;

    const rewardMultiplier = selectedOption.rewardMultiplier || 2;
    const enhancerReward = getEnhancerQaSkillReward(selectedOption);
    const crafterReward = getCrafterQaSkillReward(selectedOption);
    const preview = selectedOption.preview;
    const displayedEnhancerReward =
      getDisplayedEnhancerQaSkillReward(selectedOption);
    const skillName = getCraftSkillName(
      selectedOption.skill || eCraftingSkill.NoCrafting,
    );

    return (
      <div className="df-seal-panel">
        <div className="df-seal-rune" aria-hidden="true">
          DF
        </div>
        <div className="min-w-0">
          <div className="grid grid-cols-4 gap-2">
            <div className="df-seal-metric">
              <small>Enhancement</small>
              <span>
                +{preview?.levelIncrease || 0} / +
                {preview?.qualityIncrease || 0}%
              </span>
              <em>
                {getCraftSkillName(
                  selectedOption.skill || eCraftingSkill.NoCrafting,
                )}
              </em>
            </div>
            <div className="df-seal-metric">
              <small>Seal Cost</small>
              <span>{getSealCostText(selectedOption)}</span>
              <em
                className={
                  hasEnoughSeals(selectedOption)
                    ? "text-[#bcebd4]"
                    : "text-[#ffb4a8]"
                }
              >
                {selectedOption.sealCount || 0} held
              </em>
            </div>
            <div className="df-seal-metric">
              <small>QA Rewards</small>
              <span>{rewardMultiplier}x</span>
              <em>
                +{displayedEnhancerReward} {skillName} skill pts
              </em>
            </div>
            <div className="df-seal-metric">
              <small>
                {selectedOption.completedMasterpieceBonus ? "Payout" : "Visual"}
              </small>
              <span>
                {selectedOption.completedMasterpieceBonus
                  ? "Now"
                  : addsVisualGlow(selectedOption)
                    ? "Glow"
                    : "None"}
              </span>
              <em>
                {selectedOption.completedMasterpieceBonus
                  ? "100% QA"
                  : addsVisualGlow(selectedOption)
                    ? "basic weapon aura"
                    : "armor cannot glow"}
              </em>
            </div>
          </div>

          <div className="mt-2 grid grid-cols-2 gap-2 text-center text-[10px]">
            <div className="df-seal-strip">
              Enhancer: +{enhancerReward} base / +
              {enhancerReward * rewardMultiplier} total
            </div>
            <div className="df-seal-strip">
              Crafter: +{crafterReward} base / +
              {crafterReward * rewardMultiplier} total
            </div>
          </div>
        </div>
      </div>
    );
  };

  const visibleGroups = enhanceGroups
    .map((group) => ({
      ...group,
      items: getVisibleItemsForFilter(
        sortItemsForEnhancement(
          group.items,
          listEnhancementSkill,
          enhancementMode,
        ),
        listEnhancementSkill,
        itemListFilter,
        enhancementMode,
      ),
    }))
    .filter((group) => group.items.length > 0)
    .sort((a, b) => {
      const aIsSelf = isEnhanceSelfGroup(a.name, playerInfo);
      const bIsSelf = isEnhanceSelfGroup(b.name, playerInfo);

      return Number(bIsSelf) - Number(aIsSelf);
    });

  const selectedGroup =
    visibleGroups.find((group) => group.name === selectedPlayer) ||
    visibleGroups[0];
  const selectedGroupReadyCount = selectedGroup
    ? selectedGroup.items.filter(
        (item) =>
          getItemReadinessRank(item, listEnhancementSkill, enhancementMode) ===
          0,
      ).length
    : 0;
  useEffect(() => {
    if (visibleGroups.length === 0) {
      if (selectedPlayer) setSelectedPlayer("");
      return;
    }

    if (!visibleGroups.some((group) => group.name === selectedPlayer)) {
      setSelectedPlayer(visibleGroups[0].name);
    }
  }, [selectedPlayer, visibleGroups]);

  return (
    <div className="w-full pr-1 text-white mt-[37px] enhance-ui">
      {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
      <div
        data-tauri-drag-region
        className="absolute top-0 left-[11px] right-[18px] flex items-center justify-between pt-3 pb-2 h-[42px]"
      >
        <div className="flex items-center gap-2 -mt-3 ml-3">
          <div className="text-lg font-bold ysabeauBold">Enhance</div>
        </div>
        <div className="-mt-3 flex items-center gap-2">
          <button
            type="button"
            onClick={() => setShowHowTo(true)}
            className="flex h-[28px] items-center gap-1 border border-neutral-600 bg-neutral-900 px-2.5 text-[9px] uppercase tracking-[0.16em] text-neutral-200 transition-colors hover:bg-neutral-800"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              viewBox="0 0 20 20"
              fill="currentColor"
              className="size-3"
            >
              <path
                fillRule="evenodd"
                d="M18 10a8 8 0 1 1-16 0 8 8 0 0 1 16 0Zm-7-4a1 1 0 1 1-2 0 1 1 0 0 1 2 0ZM9 9a.75.75 0 0 0 0 1.5h.253a.25.25 0 0 1 .244.304l-.459 2.066A1.75 1.75 0 0 0 10.747 15H11a.75.75 0 0 0 0-1.5h-.253a.25.25 0 0 1-.244-.304l.459-2.066A1.75 1.75 0 0 0 9.253 9H9Z"
                clipRule="evenodd"
              />
            </svg>
            How To
          </button>
          <button
            onClick={() => {
              getEnhanceGroups();
            }}
            disabled={isRefreshDisabled || singleBusy || !!bulkBusyPlayer}
            className={`flex h-[28px] w-[104px] shrink-0 items-center justify-center gap-1 border px-2 text-[11px] transition-colors ${
              isRefreshDisabled || singleBusy || !!bulkBusyPlayer
                ? "cursor-not-allowed border-neutral-700 bg-neutral-900 text-neutral-500"
                : "border-neutral-600 bg-neutral-900 text-neutral-200 hover:bg-neutral-800"
            }`}
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="size-4"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M16.023 9.348h4.992v-.001M2.985 19.644v-4.992m0 0h4.992m-4.993 0 3.181 3.183a8.25 8.25 0 0 0 13.803-3.7M4.031 9.865a8.25 8.25 0 0 1 13.803-3.7l3.181 3.182m0-4.991v4.99"
              />
            </svg>
            <span>
              {isRefreshDisabled
                ? `Refresh (${Math.ceil(remainingCooldown / 1000)}s)`
                : singleBusy || !!bulkBusyPlayer
                  ? "Busy"
                  : "Refresh"}
            </span>
          </button>
        </div>
      </div>
      <section
        className="h-[503px] overflow-hidden border border-neutral-600 bg-[linear-gradient(180deg,rgba(22,22,22,0.98),rgba(11,11,11,0.96))] shadow-[0_16px_38px_rgba(0,0,0,0.42)] enhance-shell"
        style={{
          backgroundImage:
            "radial-gradient(circle at top, rgba(255,255,255,0.04), transparent 26%), url('/client/card.jpg')",
          backgroundSize: "cover",
        }}
      >
        {/* How To overlay */}
        {showHowTo && (
          <div
            className="fixed inset-0 z-50 flex items-start justify-center"
            style={{ background: "rgba(8,6,4,0.88)" }}
            onClick={() => setShowHowTo(false)}
          >
            <div
              className="mt-10 w-[60%] rounded-2xl border border-neutral-600 bg-[rgba(18,18,18,0.98)] px-4 py-4 text-white shadow-[0_12px_40px_rgba(0,0,0,0.7)]"
              onClick={(e) => e.stopPropagation()}
            >
              <div className="mb-4 flex items-center justify-between">
                <div className="text-[13px] font-bold uppercase tracking-[0.22em] text-[#f6dfb2]">
                  How Enhancement Works
                </div>
                <button
                  type="button"
                  onClick={() => setShowHowTo(false)}
                  className="text-neutral-400 hover:text-white transition-colors"
                >
                  <svg
                    xmlns="http://www.w3.org/2000/svg"
                    viewBox="0 0 20 20"
                    fill="currentColor"
                    className="size-4"
                  >
                    <path d="M6.28 5.22a.75.75 0 0 0-1.06 1.06L8.94 10l-3.72 3.72a.75.75 0 1 0 1.06 1.06L10 11.06l3.72 3.72a.75.75 0 1 0 1.06-1.06L11.06 10l3.72-3.72a.75.75 0 0 0-1.06-1.06L10 8.94 6.28 5.22Z" />
                  </svg>
                </button>
              </div>

              <div className="space-y-3 text-[12px] leading-relaxed">
                <div className="rounded-xl border border-neutral-700 bg-[rgba(14,14,14,0.82)] px-4 py-3">
                  <div className="mb-1 text-[10px] uppercase tracking-[0.2em] text-yellow-200">
                    What items can be enhanced?
                  </div>
                  <div className="text-neutral-300">
                    Any <span className="text-white">armor or weapon</span> at
                    level 1-48 that hasn't been enhanced yet.
                  </div>
                </div>

                <div className="rounded-xl border border-neutral-700 bg-[rgba(14,14,14,0.82)] px-4 py-3">
                  <div className="mb-1 text-[10px] uppercase tracking-[0.2em] text-yellow-200">
                    Skill requirement
                  </div>
                  <div className="text-neutral-300">
                    You need crafting skill to match the item level. Level 30
                    requires <span className="text-white">300 skill</span>,
                    level 40 requires <span className="text-white">500</span>,
                    level 45 requires <span className="text-white">600</span>,
                    and level 48 requires{" "}
                    <span className="text-white">660</span>.
                  </div>
                </div>

                <div className="rounded-xl border border-neutral-700 bg-[rgba(14,14,14,0.82)] px-4 py-3">
                  <div className="mb-1 text-[10px] uppercase tracking-[0.2em] text-yellow-200">
                    Materials
                  </div>
                  <div className="text-neutral-300">
                    Enhancing items costs the material the item salvages into.
                    You can buy those at a merchant.
                  </div>
                </div>

                <div className="rounded-xl border border-neutral-700 bg-[rgba(14,14,14,0.82)] px-4 py-3">
                  <div className="mb-1 text-[10px] uppercase tracking-[0.2em] text-yellow-200">
                    After enhancing
                  </div>
                  <div className="text-neutral-300">
                    <span className="text-white">Equip the item</span> and kill
                    green+ monsters. The item builds progress and unlocks its
                    bonuses once complete.
                  </div>
                </div>
              </div>

              <button
                type="button"
                onClick={() => setShowHowTo(false)}
                className="mt-5 w-full rounded-lg border border-neutral-600 bg-neutral-900 py-2 text-[11px] uppercase tracking-[0.2em] text-neutral-200 transition-colors hover:bg-neutral-800"
              >
                Got it
              </button>
            </div>
          </div>
        )}

        {!chosenItem && (
          <div className="flex h-full flex-col overflow-y-auto p-3">
            {error && (
              <div className="mb-2 border border-red-900/70 bg-red-950/35 px-3 py-2 text-[11px] text-red-200">
                {error}
              </div>
            )}
            {activeTimer && (
              <div className="mb-3">
                <EnhanceTimer
                  title={activeTimer.title}
                  detail={activeTimer.detail}
                  progress={timerProgress}
                  secondsRemaining={timerSecondsRemaining}
                />
              </div>
            )}
            {bulkStatus && (
              <div className="mb-3 rounded-lg border border-neutral-700 bg-neutral-950 px-3 py-2 text-sm text-red-400">
                {bulkStatus}
              </div>
            )}
            {pendingRequests.length > 0 && (
              <div className="mb-3 rounded-xl border border-neutral-700 bg-[rgba(14,14,14,0.9)] px-3 py-3">
                <div className="mb-2 text-[10px] uppercase tracking-[0.22em] text-yellow-200">
                  Enhancement Requests
                </div>
                <div className="space-y-2">
                  {pendingRequests.map((request) => (
                    <div
                      key={request.requestId}
                      className="flex items-center gap-3 rounded-lg border border-neutral-700 bg-[rgba(10,10,10,0.7)] px-3 py-2"
                    >
                      <div className="min-w-0 flex-1">
                        <div className="truncate text-[13px] font-semibold text-white">
                          {request.enhancerName} wants to enhance{" "}
                          {request.itemName}
                        </div>
                        <div className="mt-1 text-[10px] uppercase tracking-[0.18em] text-neutral-400">
                          {getCraftSkillName(request.craftSkillValue)} /{" "}
                          {request.secondsRemaining}s remaining
                        </div>
                      </div>
                      <button
                        type="button"
                        disabled={singleBusy || !!bulkBusyPlayer}
                        onClick={() =>
                          decideEnhancementRequest(request, "decline")
                        }
                        className="rounded-lg border border-neutral-700 bg-neutral-900 px-3 py-1.5 text-[10px] uppercase tracking-[0.16em] text-neutral-300 hover:border-red-700 hover:text-red-200 disabled:cursor-not-allowed disabled:text-neutral-600"
                      >
                        Decline
                      </button>
                      <button
                        type="button"
                        disabled={singleBusy || !!bulkBusyPlayer}
                        onClick={() =>
                          decideEnhancementRequest(request, "accept")
                        }
                        className="rounded-lg border border-neutral-600 bg-neutral-900 px-3 py-1.5 text-[10px] uppercase tracking-[0.16em] text-neutral-200 hover:bg-neutral-800 disabled:cursor-not-allowed disabled:border-neutral-700 disabled:bg-neutral-900 disabled:text-neutral-600"
                      >
                        Accept
                      </button>
                    </div>
                  ))}
                </div>
              </div>
            )}

            <div className="mb-2 grid grid-cols-2 gap-2">
              <button
                type="button"
                onClick={() => {
                  setEnhancementMode("seals");
                  setChosenItem(undefined);
                  setEnhanceError("");
                  setItemListFilter("all");
                }}
                className={`enhance-path-card ${
                  enhancementMode === "seals"
                    ? "df-seal-option is-active text-neutral-100"
                    : "text-neutral-300 hover:border-[#c08a36]/60"
                }`}
              >
                <div className="flex items-center justify-between gap-2">
                  <div className="text-[12px] font-semibold uppercase tracking-[0.16em] text-[#ffe0a3]">
                    Enhance with Seals
                  </div>
                  <span className="enhance-path-pill">DF</span>
                </div>
                <div className="mt-1 text-[10px] leading-snug text-neutral-400">
                  Uses raw Darkness Falls seals, consumes no salvage materials,
                  and doubles QA craft rewards. Weapon glows only apply to
                  weapons and instruments.
                </div>
              </button>
              <button
                type="button"
                onClick={() => {
                  setEnhancementMode("materials");
                  setChosenItem(undefined);
                  setEnhanceError("");
                  setItemListFilter("all");
                }}
                className={`enhance-path-card ${
                  enhancementMode === "materials"
                    ? "is-active border-neutral-500 bg-[rgba(34,34,34,0.9)] text-white shadow-[inset_0_-2px_0_rgba(246,239,0,0.58)]"
                    : "text-neutral-300 hover:border-neutral-500"
                }`}
              >
                <div className="flex items-center justify-between gap-2">
                  <div className="text-[12px] font-semibold uppercase tracking-[0.16em] text-yellow-200">
                    Enhance with Materials
                  </div>
                  <span className="enhance-path-pill">Mat</span>
                </div>
                <div className="mt-1 text-[10px] leading-snug text-neutral-400">
                  Uses the item&apos;s salvage material family and applies the
                  normal enhancement benefits with standard QA rewards.
                </div>
              </button>
            </div>

            {!enhancementMode && (
              <div className="border border-dashed border-neutral-700 bg-[rgba(8,8,8,0.55)] px-4 py-6 text-center text-sm text-neutral-400">
                Choose a seal or material enhancement path to begin.
              </div>
            )}

            {enhancementMode &&
              visibleGroups.length === 0 &&
              pendingRequests.length === 0 && (
                <div className="border border-dashed border-neutral-700 bg-[rgba(8,8,8,0.55)] px-4 py-8 text-center text-sm text-neutral-400">
                  {getNoTargetsMessage(enhancementMode)}
                </div>
              )}

            {enhancementMode && selectedGroup && (
              <div className="enhance-browser">
                <div className="enhance-tabs flex min-h-0 overflow-x-auto overflow-y-hidden bg-black/25">
                  {visibleGroups.map((group) => (
                    <button
                      key={group.name}
                      type="button"
                      onClick={() => setSelectedPlayer(group.name)}
                      className={
                        selectedGroup.name === group.name ? "is-active" : ""
                      }
                    >
                      <span>
                        {getEnhancePlayerLabel(group.name, playerInfo)}
                      </span>
                      <small>{group.items.length}</small>
                    </button>
                  ))}
                </div>

                <div className="border-b border-neutral-700 bg-[rgba(16,16,16,0.82)] px-3 py-2">
                  <div className="flex items-center justify-end gap-3">
                    <button
                      type="button"
                      disabled={
                        !!bulkBusyPlayer ||
                        singleBusy ||
                        selectedGroupReadyCount === 0 ||
                        !allowsBlanketEnhancement(
                          selectedGroup.name,
                          activeEnhancementSkill,
                          playerInfo,
                        )
                      }
                      onClick={() => enhanceItems(selectedGroup)}
                      className={`h-[28px] min-w-[116px] border px-3 text-[10px] uppercase tracking-[0.16em] ${
                        !!bulkBusyPlayer ||
                        singleBusy ||
                        selectedGroupReadyCount === 0 ||
                        !allowsBlanketEnhancement(
                          selectedGroup.name,
                          activeEnhancementSkill,
                          playerInfo,
                        )
                          ? "cursor-not-allowed border-neutral-700 bg-neutral-900 text-neutral-500"
                          : "border-neutral-600 bg-neutral-900 text-neutral-200 hover:bg-neutral-800"
                      }`}
                    >
                      {bulkBusyPlayer === selectedGroup.name
                        ? "Enhancing..."
                        : allowsBlanketEnhancement(
                              selectedGroup.name,
                              activeEnhancementSkill,
                              playerInfo,
                            )
                          ? "Enhance All"
                          : "Single Only"}
                    </button>
                  </div>
                </div>

                <div className="min-h-0 overflow-y-auto">
                  {selectedGroup.items.map((item, itemKey) => {
                    const itemError = ItemToEnhanceError(item);
                    const optionBadges = getEnhancementOptionsForSkill(
                      item,
                      eCraftingSkill.NoCrafting,
                      enhancementMode,
                    );
                    const preferredOption = getPreferredEnhancementOption(
                      item,
                      listEnhancementSkill,
                      enhancementMode,
                    );
                    const optionError =
                      getEnhancementMaterialError(preferredOption);
                    const isSelectable = !itemError && optionBadges.length > 0;
                    const hasEnoughMaterials =
                      getItemReadinessRank(
                        item,
                        listEnhancementSkill,
                        enhancementMode,
                      ) === 0;

                    return (
                      <Tooltip
                        key={`${item.objectId}-${itemKey}`}
                        overlayClassName="pop-in pointer-events-none"
                        destroyTooltipOnHide={true}
                        placement="top"
                        trigger={["hover"]}
                        overlay={
                          optionError ? (
                            <div className="max-w-[260px] border border-neutral-600 bg-[rgba(8,8,8,0.96)] px-3 py-2 text-xs leading-snug text-neutral-200 shadow-[0_8px_24px_rgba(0,0,0,0.55)]">
                              {optionError}
                            </div>
                          ) : (
                            <EnhanceItemTooltip
                              playerCrafterName={
                                item?.baseEnhancementPreview?.crafterName ||
                                item?.alchemyEnhancementPreview?.crafterName ||
                                item?.spellcraftEnhancementPreview
                                  ?.crafterName ||
                                ""
                              }
                              item={item}
                              preferredSkill={listEnhancementSkill}
                              mode={enhancementMode}
                            />
                          )
                        }
                      >
                        <button
                          type="button"
                          disabled={
                            !isSelectable || singleBusy || !!bulkBusyPlayer
                          }
                          onClick={() => onClickItem(selectedGroup.name, item)}
                          className={`grid w-full grid-cols-[36px_minmax(0,1fr)] items-center gap-3 px-2 py-2 text-left enhance-item-row ${
                            isDarknessFallsOption(preferredOption)
                              ? "df-seal-item-row"
                              : hasEnoughMaterials
                                ? "enhance-item-row-ready"
                                : ""
                          } ${
                            isSelectable && !singleBusy && !bulkBusyPlayer
                              ? "text-white hover:bg-[rgba(36,36,36,0.62)]"
                              : "text-white/35"
                          }`}
                        >
                          <div
                            style={{
                              background: getItemImageUrl2(
                                item?.model,
                                1,
                                iconVersion,
                              ),
                            }}
                            className="slot h-[32px] w-[32px] shrink-0 border border-transparent"
                          ></div>

                          <div className="enhance-item-copy min-w-0 flex-1 overflow-hidden">
                            <div className="enhance-item-title-line">
                              <div className="truncate text-[13px] font-semibold text-white">
                                {item.name}
                              </div>
                            </div>
                          </div>
                        </button>
                      </Tooltip>
                    );
                  })}
                </div>
              </div>
            )}
          </div>
        )}

        {chosenItem && (
          <div className="flex h-full flex-col overflow-hidden p-3 text-white">
            <div className="mb-1 flex h-[31px] shrink-0 items-center justify-between gap-3">
              <button
                type="button"
                onClick={() => {
                  setChosenItem(undefined);
                  setIsComplete(false);
                  setEnhanceError("");
                }}
                className="h-[30px] border border-neutral-600 bg-[rgba(20,20,20,0.82)] px-3 text-xs uppercase tracking-[0.16em] text-neutral-200 hover:bg-[rgba(32,32,32,0.96)]"
              >
                Back To Targets
              </button>

              {isComplete && (
                <div className="border border-emerald-700/60 bg-emerald-950/60 px-3 py-1 text-[11px] font-semibold uppercase tracking-[0.16em] text-emerald-200">
                  Enhancement Complete
                </div>
              )}
            </div>

            <div
              className={`grid min-h-0 flex-1 border border-neutral-700 bg-[rgba(12,12,12,0.78)] px-3 py-2 shadow-[0_10px_30px_rgba(0,0,0,0.22)] enhance-detail ${
                selectedOption
                  ? "grid-rows-[72px_minmax(0,1fr)_34px]"
                  : "grid-rows-[72px_minmax(0,1fr)]"
              }`}
            >
              <div className="relative grid grid-cols-[54px_minmax(0,1fr)] items-center gap-3">
                <div
                  style={{
                    background: getItemImageUrl2(
                      chosenItem.item.model || 1,
                      1.5,
                      iconVersion,
                    ),
                  }}
                  className="slot h-[48px] w-[48px] shrink-0 border border-transparent"
                ></div>

                <div className="min-w-0 w-full text-left">
                  <div className="truncate text-[16px] font-bold leading-none text-white">
                    {chosenItem.item.name}
                  </div>
                  <div className="mt-1 text-[10px] uppercase tracking-[0.14em] text-yellow-200">
                    {getEnhancePlayerLabel(chosenItem.player, playerInfo)}
                  </div>
                </div>
              </div>

              <div className="min-h-0 overflow-hidden bg-[rgba(14,14,14,0.62)] px-3 py-2 text-[11px] leading-relaxed text-neutral-300">
                {!selectedOption ? (
                  <div className="flex h-full min-h-0 flex-col">
                    <div className="min-h-0 flex-1 space-y-1.5 overflow-hidden">
                      {selectedOptions.map((option) => {
                        const isDfOption = isDarknessFallsOption(option);

                        return (
                          <button
                            key={`${chosenItem.item.objectId}-${option.skill}`}
                            type="button"
                            disabled={singleBusy || !!bulkBusyPlayer}
                            onClick={() => {
                              if (!option.skill) return;
                              setChosenItem((current) =>
                                current
                                  ? {
                                      ...current,
                                      skill: option.skill,
                                    }
                                  : current,
                              );
                              setEnhanceError("");
                              setIsComplete(false);
                            }}
                            className={`enhance-choice-card grid min-h-[74px] w-full grid-cols-[minmax(0,1fr)_84px] gap-3 border px-3 py-2 text-left transition-colors ${
                              singleBusy || !!bulkBusyPlayer
                                ? "cursor-not-allowed border-neutral-800 bg-neutral-950/60 text-neutral-500"
                                : isDfOption
                                  ? "df-seal-option text-neutral-200"
                                  : "border-neutral-700 bg-[rgba(16,16,16,0.82)] text-neutral-300 hover:border-neutral-500 hover:bg-[rgba(34,34,34,0.82)]"
                            }`}
                          >
                            <div className="min-w-0 self-center">
                              <div className="min-w-0">
                                <div className="text-[13px] font-semibold leading-none text-white">
                                  {getEnhancementChoiceTitle(option)}
                                </div>
                                {isDfOption && (
                                  <div
                                    className={`mt-1 grid gap-1 text-[10px] leading-none ${
                                      option.error
                                        ? "grid-cols-1"
                                        : "grid-cols-[minmax(0,1fr)_88px]"
                                    }`}
                                  >
                                    <div
                                      className={`truncate border px-2 py-1 ${
                                        option.error
                                          ? "border-[#c08a36]/60 bg-[#22170c] text-[#ffe0a3]"
                                          : hasEnoughSeals(option)
                                            ? "border-[#c08a36]/60 bg-[#22170c] text-[#ffe0a3]"
                                            : "border-red-700/60 bg-red-950/40 text-red-200"
                                      }`}
                                    >
                                      {option.error
                                        ? `DF seal rite: ${option.error}`
                                        : `Seal cost: ${getSealCostText(option)}`}
                                    </div>
                                    {!option.error && (
                                      <div
                                        className={`truncate border px-2 py-1 text-center ${
                                          hasEnoughSeals(option)
                                            ? "border-[#2f7a68]/70 bg-[#08241f] text-[#bcebd4]"
                                            : "border-red-700/60 bg-red-950/40 text-red-200"
                                        }`}
                                      >
                                        Have {option.sealCount || 0}
                                      </div>
                                    )}
                                  </div>
                                )}
                                <div className="mt-1 text-[10px] leading-snug text-neutral-400">
                                  {getEnhancementChoiceSummary(option)}
                                </div>
                              </div>
                            </div>

                            <div className="flex items-center justify-end">
                              <div
                                className={`enhance-choice-action border px-2 py-1 text-[10px] uppercase tracking-[0.14em] ${
                                  isDfOption
                                    ? "border-[#c08a36]/70 bg-[#24170c] text-[#ffd891]"
                                    : "border-neutral-600 bg-[rgba(20,20,20,0.82)] text-neutral-300"
                                }`}
                              >
                                {isDfOption ? "Invoke" : "Select"}
                              </div>
                            </div>
                          </button>
                        );
                      })}
                    </div>
                  </div>
                ) : (
                  <div className="grid h-full min-h-0 grid-rows-[48px_minmax(0,1fr)] gap-2">
                    <div
                      className={`border-b pb-1 text-center ${
                        isDarknessFallsOption(selectedOption)
                          ? "border-[#8a6833]"
                          : "border-neutral-700"
                      }`}
                    >
                      <div className="text-[9px] uppercase tracking-[0.18em] text-yellow-200">
                        {getEnhancementChoiceTitle(selectedOption)}
                      </div>
                      <div className="mx-auto mt-1 max-w-[680px] text-[10px] leading-snug text-neutral-300">
                        {isDarknessFallsOption(selectedOption)
                          ? selectedOption.completedMasterpieceBonus
                            ? `Seal cost: ${getSealCostText(selectedOption)}. The missed quality assessment rewards pay immediately.`
                            : `Seal cost: ${getSealCostText(selectedOption)}. The item gains +${selectedOption.preview?.levelIncrease || 0} levels and +${selectedOption.preview?.qualityIncrease || 0}% quality, earns doubled quality assessment rewards, and ${addsVisualGlow(selectedOption) ? "takes a basic weapon glow." : "does not receive a glow because armor cannot glow."}`
                          : `Kills with this item equipped feed quality assessment progress.${
                              selectedAllowsCompletionXp
                                ? " Keeps normal completion experience."
                                : " without extra completion experience."
                            }`}
                      </div>
                    </div>

                    <div className="flex min-h-0 items-center justify-center px-3">
                      <div className="w-full max-w-[620px]">
                        {isDarknessFallsOption(selectedOption) ? (
                          renderDarknessFallsRite()
                        ) : (
                          <div className="flex min-h-[116px] flex-col justify-center border border-neutral-700 bg-[rgba(11,11,11,0.72)] px-5 py-2 text-center">
                            {renderItemGains()}
                          </div>
                        )}

                        <div className="mt-2 grid grid-cols-2 gap-2 text-center text-[10px]">
                          <div className="bg-[rgba(24,24,24,0.86)] px-3 py-1.5 text-neutral-200">
                            {isDarknessFallsOption(selectedOption)
                              ? `Cost: ${getSealCostText(selectedOption)}`
                              : (selectedOption.preview?.barsNeeded || 0) > 0
                                ? `Cost: ${selectedOption.preview?.barsNeeded || 0} ${selectedOption.preview?.name || "materials"}`
                                : "Cost: none"}
                          </div>
                          {getDisplayedEnhancerQaSkillReward(selectedOption) >
                          0 ? (
                            <div className="bg-[rgba(24,24,24,0.86)] px-3 py-1.5 text-neutral-200">
                              {`Reward: +${getDisplayedEnhancerQaSkillReward(selectedOption)} ${getCraftSkillName(
                                selectedOption?.skill ||
                                  eCraftingSkill.NoCrafting,
                              )} skill point${
                                getDisplayedEnhancerQaSkillReward(
                                  selectedOption,
                                ) === 1
                                  ? ""
                                  : "s"
                              }`}
                            </div>
                          ) : (
                            <Tooltip
                              overlayClassName="pop-in pointer-events-none"
                              destroyTooltipOnHide={true}
                              placement="top"
                              trigger={["hover"]}
                              overlay={
                                <div className="max-w-[260px] border border-neutral-600 bg-[rgba(8,8,8,0.96)] px-3 py-2 text-xs leading-snug text-neutral-200 shadow-[0_8px_24px_rgba(0,0,0,0.55)]">
                                  {getEnhancementNoRewardReason(
                                    selectedOption,
                                    chosenItem.player,
                                    playerInfo,
                                    activeEnhancementSkill,
                                  )}
                                </div>
                              }
                            >
                              <div className="cursor-help bg-[rgba(24,24,24,0.86)] px-3 py-1.5 text-neutral-200 underline decoration-dotted underline-offset-2">
                                Reward: no crafting skill points
                              </div>
                            </Tooltip>
                          )}
                        </div>
                        {hasOriginalCrafter(chosenItem?.item) &&
                          getCrafterQaSkillReward(selectedOption) > 0 && (
                            <div className="mt-1 bg-[rgba(24,24,24,0.86)] px-3 py-1.5 text-center text-[10px] text-neutral-200">
                              Crafter reward at full completion: +
                              {getCrafterQaSkillReward(selectedOption)}{" "}
                              {getCraftSkillName(
                                selectedOption?.skill ||
                                  eCraftingSkill.NoCrafting,
                              )}{" "}
                              skill point
                              {getCrafterQaSkillReward(selectedOption) === 1
                                ? ""
                                : "s"}
                            </div>
                          )}
                        {getEnhancerQaSkillReward(selectedOption) > 0 && (
                          <div className="mt-1 text-center text-[10px] text-neutral-400">
                            Skill points are earned as quality assessment
                            advances.
                          </div>
                        )}
                        <div className="mt-1 text-center text-[10px] leading-snug text-neutral-500">
                          {getEnhancementMaterialGuidance(selectedOption)}
                        </div>
                      </div>
                    </div>
                  </div>
                )}
              </div>

              {selectedOption && (
                <div className="enhance-detail-actions">
                  <div className="min-w-0 truncate pr-2 text-[11px] leading-none text-red-500">
                    {enhanceError}
                  </div>
                  <button
                    type="button"
                    disabled={singleBusy || !!bulkBusyPlayer}
                    onClick={() => {
                      if (enhancementMode === "seals") {
                        setChosenItem(undefined);
                      } else {
                        setChosenItem((current) =>
                          current ? { ...current, skill: undefined } : current,
                        );
                      }
                      setEnhanceError("");
                      setIsComplete(false);
                    }}
                    className={`h-[26px] w-[126px] border px-2 text-[9px] uppercase tracking-[0.12em] ${
                      singleBusy || !!bulkBusyPlayer
                        ? "cursor-not-allowed border-neutral-700 bg-neutral-900 text-neutral-500"
                        : "border-neutral-600 bg-neutral-900 text-neutral-200 hover:bg-neutral-800"
                    }`}
                  >
                    {enhancementMode === "seals"
                      ? "Back To Targets"
                      : "Back To Options"}
                  </button>
                  {!isComplete && (
                    <Tooltip
                      overlayClassName="pop-in pointer-events-none"
                      destroyTooltipOnHide={true}
                      placement="top"
                      trigger={["hover"]}
                      overlay={
                        getEnhancementMaterialError(selectedOption) ? (
                          <div className="max-w-[260px] border border-neutral-600 bg-[rgba(8,8,8,0.96)] px-3 py-2 text-xs leading-snug text-neutral-200 shadow-[0_8px_24px_rgba(0,0,0,0.55)]">
                            {getEnhancementMaterialError(selectedOption)}
                          </div>
                        ) : (
                          <></>
                        )
                      }
                    >
                      <span>
                        <DAoCButton
                          onClick={() => {
                            enhanceItem();
                          }}
                          disabled={
                            singleBusy ||
                            !!bulkBusyPlayer ||
                            !!getEnhancementMaterialError(selectedOption)
                          }
                          className="h-[28px] w-[190px] whitespace-nowrap border border-neutral-600 px-3 py-1 text-[11px]"
                        >
                          {singleBusy
                            ? "Enhancing..."
                            : isDarknessFallsOption(selectedOption)
                              ? "Invoke Seal Rite"
                              : `Enhance ${getCraftSkillName(
                                  selectedOption.skill ||
                                    eCraftingSkill.NoCrafting,
                                )}`}
                        </DAoCButton>
                      </span>
                    </Tooltip>
                  )}
                </div>
              )}
            </div>
          </div>
        )}
      </section>
    </div>
  );
}

export default Enhance;
