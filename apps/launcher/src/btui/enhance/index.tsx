import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactElement,
} from "react";
import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";

import { useIconVersion } from "../hooks/useIconVersion";
import IconVersionPicker from "../components/IconVersionPicker";
import { httpGet, httpPost } from "../../http/http";
import { iconBackground } from "../../icons";
import {
  eCraftingSkill,
  getCraftSkillName,
  getItemImageUrl2,
} from "../../util";
import Tooltip from "rc-tooltip";
import { FaSyncAlt } from "react-icons/fa";
import { BTIconTextButton, BTTextButton } from "../design-system";
import EnhanceItemTooltip from "../components/EnhanceItemTooltip";
import OverlayItemTooltip from "../components/OverlayItemTooltip";
import ExperienceBar from "../components/ExperienceBar";
import EnhanceTimer from "../components/EnhanceTimer";
import { useEquippedGear } from "../hooks/useEquippedGear";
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
interface EnhancementRequest {
  requestId: string;
  enhancerName: string;
  itemId: string;
  itemName: string;
  itemSlot: number;
  craftSkillValue: eCraftingSkill;
  secondsRemaining: number;
  targetName?: string;
  // Client-side deadline so the countdown keeps ticking between polls.
  expiresAt: number;
}

const ENHANCEMENT_REQUEST_POLL_MS = 2000;

const withRequestDeadlines = (
  requests: Omit<EnhancementRequest, "expiresAt">[] | undefined,
): EnhancementRequest[] => {
  const now = Date.now();
  return (requests || []).map((request) => ({
    ...request,
    expiresAt: now + request.secondsRemaining * 1000,
  }));
};

const getRequestSecondsRemaining = (request: EnhancementRequest, now: number) =>
  Math.max(0, Math.ceil((request.expiresAt - now) / 1000));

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

  return options;
};

const hasAnyEnhancement = (item: ItemToEnhance) =>
  !!item.baseEnhancement ||
  !!item.alchemyEnhancement ||
  !!item.spellcraftEnhancement;

const getEnhancementOptionsForSkill = (
  item?: ItemToEnhance,
  skill?: eCraftingSkill,
) => {
  const options = getAllEnhancementOptions(item);

  if (skill == null || skill === eCraftingSkill.NoCrafting) {
    return options;
  }

  return options.filter((option) => option.skill === skill);
};

export const getPreferredEnhancementOption = (
  item?: ItemToEnhance,
  skill?: eCraftingSkill,
) =>
  getEnhancementOptionsForSkill(item, skill)[0] ||
  getEnhancementOptionsForSkill(item, eCraftingSkill.NoCrafting)[0];

const isDarknessFallsOption = (option?: EnhancePreviewResponse) =>
  !!option?.darknessFallsSealEnhancement;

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

export const getEnhancementRouteCostText = (
  option?: EnhancePreviewResponse,
) => {
  if (!option?.preview) return "Unavailable";
  if (isDarknessFallsOption(option)) {
    return `DF · ${getSealCostText(option)}`;
  }

  return (option.preview.barsNeeded || 0) > 0
    ? `Materials · ${option.preview.barsNeeded} ${option.preview.name || "materials"}`
    : "Materials · No cost";
};

const getMissingCostText = (count: number, name: string) => {
  const displayName =
    count === 1
      ? name.replace(/\b(bars|boards|squares|seals)$/i, (word) =>
          word.slice(0, -1),
        )
      : name;
  return `Missing ${count} ${displayName}`;
};

const hasEnoughSeals = (option?: EnhancePreviewResponse) =>
  (option?.sealCount || 0) >= (option?.sealCostCount || 0);

const getEnhancementTypeLabels = (item?: ItemToEnhance) =>
  getAllEnhancementOptions(item).map((option) =>
    getCraftSkillName(option.skill || eCraftingSkill.NoCrafting),
  );

const getSealRouteName = (option?: EnhancePreviewResponse) => {
  switch (option?.skill) {
    case eCraftingSkill.WeaponCrafting:
      return "Weaponcraft";
    case eCraftingSkill.ArmorCrafting:
      return "Armorcraft";
    case eCraftingSkill.Fletching:
      return "Fletching";
    case eCraftingSkill.Tailoring:
      return "Tailoring";
    case eCraftingSkill.SpellCrafting:
      return "Spellcraft";
    case eCraftingSkill.Alchemy:
      return "Alchemy";
    default:
      return getCraftSkillName(option?.skill || eCraftingSkill.NoCrafting);
  }
};

const getSealRouteIconUrl = (option?: EnhancePreviewResponse) => {
  switch (option?.skill) {
    case eCraftingSkill.SpellCrafting:
      return "/client/btui/enhance/seal-route-spellcraft.webp";
    case eCraftingSkill.Alchemy:
      return "/client/btui/enhance/seal-route-alchemy.webp";
    default:
      return "/client/btui/enhance/seal-route-weaponcraft.webp";
  }
};

const getEnhancementChoiceTitle = (option?: EnhancePreviewResponse) => {
  if (isDarknessFallsOption(option)) {
    return option!.completedMasterpieceBonus
      ? `${getSealRouteName(option)} Seal Reward`
      : `${getSealRouteName(option)} Seal Enhancement`;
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

export const getEnhancementChoiceSummary = (
  option?: EnhancePreviewResponse,
) => {
  const preview = option?.preview;
  if (!option?.skill || !preview) return "";

  if (isDarknessFallsOption(option)) {
    return "Activates item leveling. Qualifying kills will raise this item to its Seal-tier maximum.";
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

export const getEnhancementChoiceDetails = (
  option?: EnhancePreviewResponse,
) => {
  const preview = option?.preview;
  if (!option?.skill || !preview) return [];

  const details: string[] = [];

  if (isDarknessFallsOption(option)) {
    details.push("Crafter rewarded whenever the item gains a level");
    details.push(getSealCostText(option));
    return details;
  }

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

  if ((preview.expPercentage || 0) > 0) {
    details.push(`${preview.expPercentage}% quality assessment progress`);
  }

  if ((preview.barsNeeded || 0) > 0) {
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

export const getEnhancementMaterialError = (
  option?: EnhancePreviewResponse,
) => {
  if (!option?.preview) return undefined;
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

// Sized for the longest label the pair can show, "Enhance Weaponcrafting",
// which measures 275px at the BTTextButton 15px/0.08em.
const ENHANCE_ACTION_WIDTH = "w-[220px]";

const getEnhancementNoRewardReason = (
  option: EnhancePreviewResponse,
  playerName: string,
  playerInfo: PlayerInfo | undefined,
) => {
  const skill = option.skill || eCraftingSkill.NoCrafting;
  const primarySkill = playerInfo?.craftSkillValue || eCraftingSkill.NoCrafting;

  if (!grantsCompletionXpForSelection(playerName, skill, playerInfo)) {
    return `This selected route is ${getCraftSkillName(skill)}, but your primary crafting skill is ${getCraftSkillName(primarySkill)}. Only your primary craft route grants crafting skill points.`;
  }

  return `This route matches your primary crafting skill, but your ${getCraftSkillName(skill)} skill is already above the skill-up range for this item's level.`;
};

const getItemSlotLabel = (slot?: number) => {
  if (!slot) return "Equipped";
  return EQUIPPED_SLOT_LABELS[slot] || `Slot ${slot}`;
};

const getEligibleItems = (items: ItemToEnhance[], skill: eCraftingSkill) =>
  items.filter((item) => getEnhancementOptionsForSkill(item, skill).length > 0);

const getItemReadinessRank = (
  item: ItemToEnhance,
  preferredSkill: eCraftingSkill,
): number => {
  const option = getPreferredEnhancementOption(item, preferredSkill);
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
) =>
  [...items].sort((a, b) => {
    const readinessDiff =
      getItemReadinessRank(a, preferredSkill) -
      getItemReadinessRank(b, preferredSkill);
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
      icon: 10304,
    },
    {
      name: "Spellcraft Health Regeneration",
      description: `Improves health regeneration by ${healthRegen} while equipped.`,
      icon: 1302,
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
        icon: 4435,
      },
      {
        name: "Spellcraft Endurance Regeneration",
        description: "Adds endurance regeneration while equipped.",
        icon: 3294,
      },
    );
  }

  return effects;
};

const getVisibleItemsForFilter = (
  items: ItemToEnhance[],
  preferredSkill: eCraftingSkill,
  filter: ItemListFilter,
) =>
  items.filter((item) => {
    const rank = getItemReadinessRank(item, preferredSkill);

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

const getNoTargetsMessage = () =>
  "No nearby targets have items ready for enhancement.";

const getNoReadyItemsMessage = (playerName: string) =>
  `${playerName} has no equipped or backpack items ready for enhancement.`;

const getNoAffordableItemsMessage = (playerName: string) =>
  `${playerName} has no items with the required seals or materials ready for enhancement.`;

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

function Enhance({ playerInfo, chosenCraftSkill, inventoryItems }: Props) {
  const { iconVersion, showPicker, setIconVersion } = useIconVersion();
  const { gear } = useEquippedGear(true);
  const [chosenItem, setChosenItem] = useState<ChosenEnhancement | undefined>(
    undefined,
  );
  const [itemListFilter, setItemListFilter] = useState<ItemListFilter>("all");
  const [enhanceGroups, setEnhanceGroups] = useState<ItemToEnhanceGroup[]>([]);
  const [pendingRequests, setPendingRequests] = useState<EnhancementRequest[]>(
    [],
  );
  const [outgoingRequests, setOutgoingRequests] = useState<
    EnhancementRequest[]
  >([]);
  const [requestClock, setRequestClock] = useState<number>(() => Date.now());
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

  // The enhance payload carries only enough of an item to describe the
  // enhancement itself, so a full delve has to be matched back to the item the
  // player already holds. That only covers our own backpack and equipped gear —
  // other players' items have no client-side source and keep the plain tooltip.
  const ownItemsByObjectId = useMemo(() => {
    const byObjectId = new Map<string, InventoryItem>();
    for (const item of [...inventoryItems, ...Object.values(gear)]) {
      if (item?.objectId) byObjectId.set(item.objectId, item);
    }
    return byObjectId;
  }, [inventoryItems, gear]);

  const getOwnDelveItem = (playerName: string, item: ItemToEnhance) =>
    isEnhanceSelfGroup(playerName, playerInfo)
      ? ownItemsByObjectId.get(item.objectId)
      : undefined;

  // The tooltip anchors to the item's icon rather than its row: a row spans the
  // full width of the list, so anchoring there would place the tooltip against
  // the far edge of the window instead of next to the item being hovered.
  const withDelveTooltip = (
    playerName: string,
    item: ItemToEnhance,
    icon: ReactElement,
  ) => {
    const delveItem = getOwnDelveItem(playerName, item);
    if (!delveItem) return icon;

    return (
      <OverlayItemTooltip
        item={delveItem}
        playerLevel={playerInfo?.level || 0}
        placement="right"
      >
        {icon}
      </OverlayItemTooltip>
    );
  };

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

    httpGet("enhance/get-players").then((response) => {
      if (response.error) {
        setError(response.error);
        return;
      }

      setError("");
      setEnhanceGroups(response.players);
      setPendingRequests(withRequestDeadlines(response.pendingRequests));
      if (response.outgoingRequests)
        setOutgoingRequests(withRequestDeadlines(response.outgoingRequests));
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

  // Requests live on the server for a fixed window, so keep both sides in sync
  // while the window is open: the target sees requests that arrive after they
  // opened /enhance, and the enhancer sees what is still awaiting approval.
  const getEnhanceGroupsRef = useRef(getEnhanceGroups);
  getEnhanceGroupsRef.current = getEnhanceGroups;
  const outgoingRequestIdsRef = useRef<string[]>([]);

  const pollEnhancementRequests = useCallback(() => {
    httpGet("enhance/requests").then((response) => {
      if (!response?.success) return;

      const outgoing = withRequestDeadlines(response.outgoingRequests);
      const outgoingIds = outgoing.map((request) => request.requestId);
      const resolvedOutgoing = outgoingRequestIdsRef.current.some(
        (requestId) => !outgoingIds.includes(requestId),
      );
      outgoingRequestIdsRef.current = outgoingIds;

      setPendingRequests(withRequestDeadlines(response.pendingRequests));
      setOutgoingRequests(outgoing);

      // An accepted request changes the target's item, so refresh the list.
      if (resolvedOutgoing) getEnhanceGroupsRef.current(true);
    });
  }, []);

  useEffect(() => {
    pollEnhancementRequests();
    const intervalId = window.setInterval(
      pollEnhancementRequests,
      ENHANCEMENT_REQUEST_POLL_MS,
    );
    return () => window.clearInterval(intervalId);
  }, [pollEnhancementRequests]);

  const hasLiveRequests =
    pendingRequests.length > 0 || outgoingRequests.length > 0;
  useEffect(() => {
    if (!hasLiveRequests) return;
    setRequestClock(Date.now());
    const intervalId = window.setInterval(
      () => setRequestClock(Date.now()),
      250,
    );
    return () => window.clearInterval(intervalId);
  }, [hasLiveRequests]);

  const onClickItem = (player: string, item: ItemToEnhance) => {
    if (
      getEnhancementOptionsForSkill(item, eCraftingSkill.NoCrafting).length ===
      0
    )
      return;

    setEnhanceError("");
    setIsComplete(false);
    setChosenItem({ player, item });
  };

  const selectedOptions = getEnhancementOptionsForSkill(
    chosenItem?.item,
    eCraftingSkill.NoCrafting,
  );
  const selectedOption = selectedOptions.find(
    (option) => option.skill === chosenItem?.skill,
  );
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
          pollEnhancementRequests();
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

    const eligibleItems = getEligibleItems(group.items, activeEnhancementSkill);
    if (eligibleItems.length === 0) {
      setBulkStatus(getNoReadyItemsMessage(group.name));
      return;
    }

    const readyItems = eligibleItems.filter(
      (item) =>
        !getEnhancementMaterialError(
          getPreferredEnhancementOption(item, activeEnhancementSkill),
        ),
    );
    if (readyItems.length === 0) {
      setBulkStatus(getNoAffordableItemsMessage(group.name));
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
        if (response.pendingApproval) pollEnhancementRequests();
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
          getEnhanceGroups(true);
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
              background: iconBackground("spell", spellId, 30, iconVersion),
            }}
            className="h-[30px] w-[30px] flex-none cursor-pointer border border-transparent"
          ></div>
          <div className="min-w-0">
            <div className="truncate text-[16px] leading-none text-white">
              {name}
            </div>
            <div className="truncate text-[14px] text-neutral-400">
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
      <div className="grid max-h-[156px] w-full grid-cols-2 gap-1.5 overflow-y-auto">
        {Object.keys(preview.procValues).map((key) => renderProc(preview, key))}
      </div>
    );
  };

  const renderSpellcraftEffects = (preview?: EnhancePreview) => {
    const spellcraftEffects = getSpellcraftEffects(preview?.tier);

    if (spellcraftEffects.length === 0) {
      return (
        <div className="w-full">
          <div className="mb-1 text-left text-[14px] uppercase text-neutral-400">
            Possible Spells
          </div>
          <div className="bg-[rgba(24,24,24,0.72)] p-2 text-left text-[17px] text-neutral-400">
            Receives 1 random spellcraft spell from this tier while equipped.
          </div>
        </div>
      );
    }

    return (
      <div className="w-full">
        <div className="mb-1 text-left text-[13px] uppercase text-neutral-400">
          Possible Spells
        </div>
        <div className="mb-1 bg-neutral-800 px-2 py-1 text-left text-[14px] text-yellow-100">
          Receives 1 random spell from the list below while equipped.
        </div>
        <div className="grid max-h-[120px] w-full grid-cols-2 gap-1 overflow-hidden">
          {spellcraftEffects.map((effect) => (
            <div className="w-full" key={effect.name}>
              <div className="grid h-[36px] grid-cols-[26px_minmax(0,1fr)] items-center gap-2 bg-[rgba(24,24,24,0.72)] px-2 text-left">
                <div
                  style={{
                    background: iconBackground(
                      "spell",
                      effect.icon,
                      26,
                      iconVersion,
                    ),
                  }}
                  className="h-[26px] w-[26px] flex-none border border-transparent"
                ></div>
                <div className="min-w-0">
                  <div className="truncate text-[14px] leading-none text-white">
                    {effect.name}
                  </div>
                  <div className="truncate text-[13px] text-neutral-400">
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
            <div className="text-center text-[26px] leading-none text-white">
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
            {renderProcs(selectedOption.preview)}
          </>
        );
      default:
        return (
          <>
            <div className="text-center text-[26px] leading-none text-white">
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

    return (
      <div className="df-seal-panel">
        <div className="df-seal-rune" aria-hidden="true">
          <img src={getSealRouteIconUrl(selectedOption)} alt="" />
        </div>
        <div className="min-w-0">
          <div className="grid grid-cols-3 gap-2">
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
              <em>+{enhancerReward * (rewardMultiplier - 1)} skill bonus</em>
            </div>
            <div className="df-seal-metric">
              <small>
                {selectedOption.completedMasterpieceBonus ? "Payout" : "Rite"}
              </small>
              <span>
                {selectedOption.completedMasterpieceBonus ? "Now" : "Sealed"}
              </span>
              <em>
                {selectedOption.completedMasterpieceBonus
                  ? "100% QA"
                  : "DF reward bonus"}
              </em>
            </div>
          </div>

          <div className="mt-2 grid grid-cols-2 gap-2 text-center text-[14px]">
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
        sortItemsForEnhancement(group.items, listEnhancementSkill),
        listEnhancementSkill,
        itemListFilter,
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
        (item) => getItemReadinessRank(item, listEnhancementSkill) === 0,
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
    <div className="w-full pr-1 text-white mt-[43px] enhance-ui">
      {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
      <div
        data-tauri-drag-region
        className="absolute top-0 left-[11px] right-[18px] flex items-center justify-between pt-3 pb-2 h-[42px]"
      >
        <div className="hidden items-center gap-2 -mt-3 ml-3">
          <div className="text-[26px] font-bold ysabeauBold">Enhance</div>
        </div>
        <div className="mt-[4px] ml-auto flex items-center gap-2">
          <BTTextButton height={28} onClick={() => setShowHowTo(true)}>
            How To
          </BTTextButton>
          {/* Sized for the longest label, the "Refresh (5s)" cooldown (143px
              at the button's 15px/0.08em), plus the leading refresh icon. */}
          <BTIconTextButton
            height={28}
            className="w-[172px] shrink-0"
            icon={<FaSyncAlt />}
            onClick={() => {
              getEnhanceGroups();
            }}
            disabled={isRefreshDisabled || singleBusy || !!bulkBusyPlayer}
          >
            {isRefreshDisabled
              ? `Refresh (${Math.ceil(remainingCooldown / 1000)}s)`
              : singleBusy || !!bulkBusyPlayer
                ? "Busy"
                : "Refresh"}
          </BTIconTextButton>
        </div>
      </div>
      <section
        className="h-[467px] overflow-hidden border border-neutral-600 shadow-[0_16px_38px_rgba(0,0,0,0.42)] enhance-shell"
        style={{
          backgroundImage:
            "radial-gradient(circle at top, rgba(255,255,255,0.04), transparent 26%), linear-gradient(180deg, rgba(22,22,22,0.98), rgba(11,11,11,0.96))",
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
              className="mt-10 max-h-[calc(100vh-5rem)] w-[60%] overflow-y-auto border border-neutral-600 bg-[rgba(18,18,18,0.98)] px-4 py-4 text-white shadow-[0_12px_40px_rgba(0,0,0,0.7)]"
              onClick={(e) => e.stopPropagation()}
            >
              <div className="mb-4 flex items-center justify-between">
                <div className="text-[19px] font-bold uppercase text-[#f6dfb2]">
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

              <div className="space-y-3 text-[17px] leading-relaxed">
                <div className="rounded-xl border border-neutral-700 bg-[rgba(14,14,14,0.82)] px-4 py-3">
                  <div className="mb-1 text-[14px] uppercase text-yellow-200">
                    What items can be enhanced?
                  </div>
                  <div className="text-neutral-300">
                    Eligible armor and weapons use materials. Recovered Darkness
                    Falls items use their matching seals instead. The item
                    determines the route automatically.
                  </div>
                </div>

                <div className="rounded-xl border border-neutral-700 bg-[rgba(14,14,14,0.82)] px-4 py-3">
                  <div className="mb-1 text-[14px] uppercase text-yellow-200">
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
                  <div className="mb-1 text-[14px] uppercase text-yellow-200">
                    Materials
                  </div>
                  <div className="text-neutral-300">
                    Ordinary items cost the material they salvage into.
                    Recovered Darkness Falls items can only be enhanced with
                    five seals matching their persisted seal tier, at a valid
                    crafting station inside Darkness Falls.
                  </div>
                </div>

                <div className="rounded-xl border border-neutral-700 bg-[rgba(14,14,14,0.82)] px-4 py-3">
                  <div className="mb-1 text-[14px] uppercase text-yellow-200">
                    After enhancing
                  </div>
                  <div className="text-neutral-300">
                    <span className="text-white">Equip the item</span> and kill
                    green+ monsters. The item builds progress and unlocks its
                    bonuses once complete.
                  </div>
                </div>
              </div>

              <BTTextButton
                fullWidth
                className="mt-5"
                onClick={() => setShowHowTo(false)}
              >
                Got it
              </BTTextButton>
            </div>
          </div>
        )}

        {!chosenItem && (
          <div className="flex h-full flex-col overflow-y-auto p-3">
            {error && (
              <div className="mb-2 border border-red-900/70 bg-red-950/35 px-3 py-2 text-[16px] text-red-200">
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
              <div className="mb-3 rounded-lg border border-neutral-700 bg-neutral-950 px-3 py-2 text-[20px] text-red-400">
                {bulkStatus}
              </div>
            )}
            {pendingRequests.length > 0 && (
              <div className="mb-3 rounded-xl border border-neutral-700 bg-[rgba(14,14,14,0.9)] px-3 py-3">
                <div className="mb-2 text-[14px] uppercase text-yellow-200">
                  Enhancement Requests
                </div>
                <div className="space-y-2">
                  {pendingRequests.map((request) => (
                    <div
                      key={request.requestId}
                      className="flex items-center gap-3 rounded-lg border border-neutral-700 bg-[rgba(10,10,10,0.7)] px-3 py-2"
                    >
                      <div className="min-w-0 flex-1">
                        <div className="truncate text-[19px] font-semibold text-white">
                          {request.enhancerName} wants to enhance{" "}
                          {request.itemName}
                        </div>
                        <div className="mt-1 text-[14px] uppercase text-neutral-400">
                          {getCraftSkillName(request.craftSkillValue)} /{" "}
                          {getRequestSecondsRemaining(request, requestClock)}s
                          remaining
                        </div>
                      </div>
                      <BTTextButton
                        variant="danger"
                        height={28}
                        disabled={singleBusy || !!bulkBusyPlayer}
                        onClick={() =>
                          decideEnhancementRequest(request, "decline")
                        }
                      >
                        Decline
                      </BTTextButton>
                      <BTTextButton
                        height={28}
                        disabled={singleBusy || !!bulkBusyPlayer}
                        onClick={() =>
                          decideEnhancementRequest(request, "accept")
                        }
                      >
                        Accept
                      </BTTextButton>
                    </div>
                  ))}
                </div>
              </div>
            )}
            {outgoingRequests.length > 0 && (
              <div className="mb-3 rounded-xl border border-neutral-700 bg-[rgba(14,14,14,0.9)] px-3 py-3">
                <div className="mb-2 text-[14px] uppercase text-yellow-200">
                  Awaiting Approval
                </div>
                <div className="space-y-2">
                  {outgoingRequests.map((request) => (
                    <div
                      key={request.requestId}
                      className="rounded-lg border border-neutral-700 bg-[rgba(10,10,10,0.7)] px-3 py-2"
                    >
                      <div className="truncate text-[19px] font-semibold text-white">
                        Waiting for {request.targetName} to approve{" "}
                        {request.itemName}
                      </div>
                      <div className="mt-1 text-[14px] uppercase text-neutral-400">
                        {getCraftSkillName(request.craftSkillValue)} /{" "}
                        {getRequestSecondsRemaining(request, requestClock)}s
                        remaining
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            )}

            <div className="mb-2 border border-neutral-700 bg-[rgba(14,14,14,0.72)] px-3 py-2 text-[15px] text-neutral-300">
              Select an item. Recovered Darkness Falls items require matching
              seals; other eligible items require crafting materials.
            </div>

            {visibleGroups.length === 0 && pendingRequests.length === 0 && (
              <div className="border border-dashed border-neutral-700 bg-[rgba(8,8,8,0.55)] px-4 py-8 text-center text-[20px] text-neutral-400">
                {getNoTargetsMessage()}
              </div>
            )}

            {selectedGroup && (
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
                    <BTTextButton
                      height={28}
                      className="min-w-[116px]"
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
                    </BTTextButton>
                  </div>
                </div>

                <div className="min-h-0 overflow-y-auto">
                  {selectedGroup.items.map((item, itemKey) => {
                    const itemError = ItemToEnhanceError(item);
                    const optionBadges = getEnhancementOptionsForSkill(
                      item,
                      eCraftingSkill.NoCrafting,
                    );
                    const preferredOption = getPreferredEnhancementOption(
                      item,
                      listEnhancementSkill,
                    );
                    const isSelectable = !itemError && optionBadges.length > 0;
                    const hasEnoughMaterials =
                      getItemReadinessRank(item, listEnhancementSkill) === 0;
                    return (
                      <Tooltip
                        key={`${item.objectId}-${itemKey}`}
                        overlayClassName="pop-in pointer-events-none"
                        destroyTooltipOnHide={true}
                        placement="topRight"
                        trigger={["hover"]}
                        getTooltipContainer={() => document.body}
                        overlay={
                          <EnhanceItemTooltip
                            playerCrafterName={
                              item?.baseEnhancementPreview?.crafterName ||
                              item?.alchemyEnhancementPreview?.crafterName ||
                              item?.spellcraftEnhancementPreview?.crafterName ||
                              ""
                            }
                            item={item}
                            preferredSkill={listEnhancementSkill}
                          />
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
                          {withDelveTooltip(
                            selectedGroup.name,
                            item,
                            <div
                              style={{
                                background: getItemImageUrl2(
                                  item?.model,
                                  1,
                                  iconVersion,
                                ),
                              }}
                              className="slot h-[32px] w-[32px] shrink-0 border border-transparent"
                            ></div>,
                          )}

                          <div className="enhance-item-copy min-w-0 flex-1 overflow-hidden">
                            <div className="enhance-item-title-line">
                              <div className="truncate text-[19px] font-semibold text-white">
                                {item.name}
                              </div>
                            </div>
                            <div
                              className={`mt-0.5 truncate text-[13px] uppercase ${
                                isDarknessFallsOption(preferredOption)
                                  ? "text-[#e9bd72]"
                                  : "text-neutral-400"
                              }`}
                            >
                              {getEnhancementRouteCostText(preferredOption)}
                              {getEnhancementMaterialError(preferredOption)
                                ? " · Blocked"
                                : ""}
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
          <div className="enhance-detail-page flex h-full flex-col overflow-hidden p-3 text-white">
            <div className="mb-2 flex h-[31px] shrink-0 items-center justify-between gap-3">
              <BTTextButton
                height={30}
                onClick={() => {
                  setChosenItem(undefined);
                  setIsComplete(false);
                  setEnhanceError("");
                }}
              >
                Back To Targets
              </BTTextButton>

              {isComplete && (
                <div className="border border-emerald-700/60 bg-emerald-950/60 px-3 py-1 text-[16px] font-semibold uppercase text-emerald-200">
                  Enhancement Complete
                </div>
              )}
            </div>

            <div
              className={`grid min-h-0 flex-1 overflow-hidden border border-neutral-700 enhance-detail ${
                selectedOption
                  ? "grid-rows-[72px_minmax(0,1fr)_auto]"
                  : "grid-rows-[72px_minmax(0,1fr)]"
              }`}
            >
              <div className="enhance-detail-hero craft-recipe-hero relative grid grid-cols-[62px_minmax(0,1fr)_auto] items-center gap-4 px-4">
                {withDelveTooltip(
                  chosenItem.player,
                  chosenItem.item,
                  <div
                    style={{
                      background: getItemImageUrl2(
                        chosenItem.item.model || 1,
                        1.5,
                        iconVersion,
                      ),
                    }}
                    className="slot craft-recipe-main-slot h-[52px] w-[52px] shrink-0 border border-transparent"
                  ></div>,
                )}

                <div className="min-w-0 w-full text-left">
                  <div className="truncate text-[22px] font-bold leading-none text-[#f1dfb3]">
                    {chosenItem.item.name}
                  </div>
                  <div className="mt-2 flex items-center gap-1.5 text-[12px]">
                    <span className="craft-recipe-badge bt-border text-[#bbab88]">
                      {getEnhancePlayerLabel(chosenItem.player, playerInfo)}
                    </span>
                    <span className="craft-recipe-badge bt-border text-[#bbab88]">
                      {isDarknessFallsOption(
                        getPreferredEnhancementOption(chosenItem.item),
                      )
                        ? "Recovered DF item"
                        : "Material enhancement"}
                    </span>
                  </div>
                </div>

                {selectedOption && enhanceError && (
                  <div
                    className="max-w-[280px] text-right text-[16px] leading-tight text-red-500"
                    role="alert"
                  >
                    {enhanceError}
                  </div>
                )}
              </div>

              <div
                className={`relative z-10 min-h-0 px-4 py-3 text-[16px] leading-relaxed text-neutral-300 ${
                  selectedOption ? "overflow-visible" : "overflow-hidden"
                }`}
              >
                {!selectedOption ? (
                  <div className="flex h-full min-h-0 flex-col">
                    <div className="mb-2 flex shrink-0 items-end justify-between">
                      <div>
                        <div className="text-[18px] font-semibold text-white">
                          Choose a craft discipline
                        </div>
                        <div className="text-[13px] text-neutral-500">
                          The item determines the cost; the discipline
                          determines the reward.
                        </div>
                      </div>
                      <div className="text-[12px] uppercase tracking-[0.12em] text-neutral-600">
                        {selectedOptions.length} option
                        {selectedOptions.length === 1 ? "" : "s"}
                      </div>
                    </div>
                    <div className="enhance-route-list min-h-0 flex-1 space-y-2 overflow-y-auto pr-4">
                      {selectedOptions.map((option) => {
                        const isDfOption = isDarknessFallsOption(option);
                        const routeError = getEnhancementMaterialError(option);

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
                            className={`enhance-choice-card grid min-h-[82px] w-full gap-x-3 border px-3 py-2.5 text-left transition-colors ${
                              singleBusy || !!bulkBusyPlayer
                                ? "cursor-not-allowed border-neutral-800 bg-neutral-950/60 text-neutral-500"
                                : isDfOption
                                  ? `df-seal-option text-neutral-200 ${routeError ? "is-blocked" : ""}`
                                  : "border-neutral-700 bg-[rgba(16,16,16,0.82)] text-neutral-300 hover:border-neutral-500 hover:bg-[rgba(34,34,34,0.82)]"
                            }`}
                          >
                            <div className="enhance-route-crest">
                              <img
                                src={getSealRouteIconUrl(option)}
                                alt=""
                                aria-hidden="true"
                              />
                            </div>
                            <div className="min-w-0 self-center">
                              <div className="enhance-choice-heading">
                                <div className="min-w-0 truncate text-[18px] font-semibold leading-none text-white">
                                  {getEnhancementChoiceTitle(option)}
                                </div>
                                <div
                                  className={`enhance-choice-state ${routeError ? "is-unavailable" : "is-ready"}`}
                                >
                                  <span>
                                    {isDfOption
                                      ? getSealCostText(option)
                                      : getEnhancementRouteCostText(
                                          option,
                                        ).replace("Materials · ", "")}
                                  </span>
                                  <span aria-hidden="true">·</span>
                                  <span>
                                    {routeError ? "Unavailable" : "Ready"}
                                  </span>
                                </div>
                              </div>
                              <div className="mt-1 line-clamp-2 text-[13px] leading-snug text-neutral-400">
                                {routeError ||
                                  getEnhancementChoiceSummary(option)}
                              </div>
                            </div>
                          </button>
                        );
                      })}
                    </div>
                  </div>
                ) : (
                  <div className="enhance-recipe-sheet flex h-full min-h-0 flex-col gap-2 overflow-y-auto">
                    <div className="flex shrink-0 items-center justify-between px-0.5">
                      <div className="text-[13px] font-bold uppercase tracking-[0.08em] text-[#cdb783]">
                        {getEnhancementChoiceTitle(selectedOption)}
                      </div>
                      <button
                        type="button"
                        className="craft-recipe-badge bt-border text-[12px] text-[#bbab88]"
                        onClick={() => {
                          setChosenItem((current) =>
                            current
                              ? { ...current, skill: undefined }
                              : current,
                          );
                          setEnhanceError("");
                          setIsComplete(false);
                        }}
                      >
                        Change discipline
                      </button>
                    </div>

                    <div
                      className={`enhance-simple-summary bt-border ${
                        getEnhancementMaterialError(selectedOption)
                          ? "is-blocked"
                          : "is-ready"
                      }`}
                    >
                      <div className="enhance-route-crest">
                        <img
                          src={getSealRouteIconUrl(selectedOption)}
                          alt=""
                          aria-hidden="true"
                        />
                      </div>
                      <div className="min-w-0">
                        <div className="text-[17px] font-semibold text-neutral-100">
                          {getEnhancementMaterialError(selectedOption) ||
                            getEnhancementChoiceSummary(selectedOption)}
                        </div>
                        <div className="mt-1 text-[13px] text-neutral-400">
                          {getEnhancementChoiceDetails(selectedOption)
                            .slice(0, -1)
                            .join(" · ")}
                        </div>
                      </div>
                      <div className="enhance-simple-cost">
                        <div>
                          {isDarknessFallsOption(selectedOption)
                            ? getSealCostText(selectedOption)
                            : getEnhancementRouteCostText(
                                selectedOption,
                              ).replace("Materials · ", "")}
                        </div>
                        <div
                          className={
                            getEnhancementMaterialError(selectedOption)
                              ? "text-[#e88674]"
                              : "text-[#9fd2aa]"
                          }
                        >
                          {getEnhancementMaterialError(selectedOption)
                            ? "Unavailable"
                            : `${
                                isDarknessFallsOption(selectedOption)
                                  ? selectedOption.sealCount || 0
                                  : selectedOption.preview?.barsCount || 0
                              } held · Ready`}
                        </div>
                      </div>
                    </div>
                  </div>
                )}
              </div>

              {selectedOption && (
                <div className="enhance-detail-actions craft-command-bar">
                  <div className="enhance-detail-buttons">
                    {!isComplete && (
                      <BTTextButton
                        variant="action"
                        className={ENHANCE_ACTION_WIDTH}
                        height={35}
                        onClick={() => {
                          enhanceItem();
                        }}
                        disabled={
                          singleBusy ||
                          !!bulkBusyPlayer ||
                          !!getEnhancementMaterialError(selectedOption)
                        }
                      >
                        {singleBusy
                          ? "Enhancing..."
                          : isDarknessFallsOption(selectedOption)
                            ? "Enhance with Seals"
                            : "Enhance with Materials"}
                      </BTTextButton>
                    )}
                  </div>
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
