import { useCallback, useEffect, useRef, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";

import icon_data from "../../data/icon_data.json";
import DAoCButton from "../components/DAoCButton";
import { useIconVersion } from "../hooks/useIconVersion";
import IconVersionPicker from "../components/IconVersionPicker";
import {
  Disclosure,
  DisclosureButton,
  DisclosurePanel,
} from "@headlessui/react";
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
}

export class ItemToEnhance {
  primaryEnhancementPreview!: EnhancePreviewResponse;
  secondaryEnhancementSpellcraftPreview!: EnhancePreviewResponse;
  secondaryEnhancementAlchemyPreview!: EnhancePreviewResponse;

  primaryEnhancement!: CompletedEnhancement;
  secondaryEnhancement!: CompletedEnhancement;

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
  skill: eCraftingSkill;
}

interface ActiveEnhancementTimer {
  title: string;
  detail: string;
  totalMs: number;
  startedAt: number;
}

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

  return [
    item.primaryEnhancementPreview,
    item.secondaryEnhancementSpellcraftPreview,
    item.secondaryEnhancementAlchemyPreview,
  ].filter(
    (option): option is EnhancePreviewResponse =>
      !!option?.preview && !!option?.skill && !item.primaryEnhancement,
  );
};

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

const getPreferredEnhancementOption = (
  item?: ItemToEnhance,
  skill?: eCraftingSkill,
) =>
  getEnhancementOptionsForSkill(item, skill)[0] ||
  getAllEnhancementOptions(item)[0];

const getEnhancementTypeLabels = (item?: ItemToEnhance) =>
  getAllEnhancementOptions(item).map((option) =>
    getCraftSkillName(option.skill || eCraftingSkill.NoCrafting),
  );

const getCrafterQaSkillReward = (option?: EnhancePreviewResponse) =>
  option?.preview?.crafterSkillPointsOnCompletion || 0;

const getEnhancerQaSkillReward = (option?: EnhancePreviewResponse) =>
  option?.preview?.enhancerSkillPointsOnCompletion || 0;

const getEnhancementMaterialError = (option?: EnhancePreviewResponse) => {
  if (!option?.preview) return undefined;
  if ((option.preview.barsNeeded || 0) <= 0) {
    return undefined;
  }
  if ((option.preview.barsCount || 0) >= (option.preview.barsNeeded || 0)) {
    return undefined;
  }

  return `You need ${option.preview.barsNeeded || 0} ${option.preview.name || "materials"} to enhance this item, but you only have ${option.preview.barsCount || 0}!`;
};

const hasOriginalCrafter = (item?: ItemToEnhance) => !!item?.craftedBy?.trim();

const getItemSlotLabel = (slot?: number) => {
  if (!slot) return "Equipped";
  return EQUIPPED_SLOT_LABELS[slot] || `Slot ${slot}`;
};

const getEligibleItems = (items: ItemToEnhance[], skill: eCraftingSkill) =>
  items.filter((item) => getEnhancementOptionsForSkill(item, skill).length > 0);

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

const getPotentialBenefitBadges = (
  item?: ItemToEnhance,
  preferredSkill?: eCraftingSkill,
) => {
  const option = getPreferredEnhancementOption(item, preferredSkill);
  const preview = option?.preview;
  if (!option || !preview) return [];

  const badges: string[] = [];

  switch (option.skill) {
    case eCraftingSkill.SpellCrafting:
      if (preview.statToAdd && preview.statToAddValue) {
        badges.push(`+${preview.statToAddValue} ${preview.statToAdd}`);
      }
      badges.push(
        getSpellcraftEffects(preview.tier).length > 0
          ? `Random spell from ${getSpellcraftEffects(preview.tier).length} options`
          : "1 random spell",
      );
      break;
    case eCraftingSkill.Alchemy:
      badges.push("1 proc");
      if (preview.procValues) {
        badges.push(`${Object.keys(preview.procValues).length} proc rolls`);
      }
      break;
    default:
      if (preview.levelIncrease > 0 || preview.qualityIncrease > 0) {
        badges.push(
          `+${preview.levelIncrease || 0} item levels • +${preview.qualityIncrease || 0}% quality`,
        );
      }
      break;
  }

  return badges.slice(0, 3);
};

const getItemStatusSummary = (item: ItemToEnhance) => {
  if (getAllEnhancementOptions(item).length > 0) {
    return undefined;
  }

  if (item.primaryEnhancement) {
    return item.primaryEnhancement.completed
      ? `Enhancement complete • ${item.primaryEnhancement.progress}`
      : `Enhancement in progress • ${item.primaryEnhancement.progress}`;
  }

  if (item.secondaryEnhancement) {
    return item.secondaryEnhancement.completed
      ? `Migrated enhancement complete • ${item.secondaryEnhancement.progress}`
      : `Migrated enhancement in progress • ${item.secondaryEnhancement.progress}`;
  }

  return ItemToEnhanceError(item);
};

const getFirstPreviewError = (item?: ItemToEnhance) => {
  if (!item) return undefined;

  return [
    item.primaryEnhancementPreview?.error,
    item.secondaryEnhancementSpellcraftPreview?.error,
    item.secondaryEnhancementAlchemyPreview?.error,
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

  if (item.primaryEnhancement || item.secondaryEnhancement) {
    return "This item is already enhanced.";
  }

  return undefined;
}

function Enhance({ playerInfo, chosenCraftSkill }: Props) {
  const { iconVersion, showPicker, setIconVersion } = useIconVersion();
  const [chosenItem, setChosenItem] = useState<ChosenEnhancement | undefined>(
    undefined,
  );
  const [enhanceGroups, setEnhanceGroups] = useState<ItemToEnhanceGroup[]>([]);
  const [pendingRequests, setPendingRequests] = useState<EnhancementRequest[]>(
    [],
  );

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

        const refreshedOption = getPreferredEnhancementOption(
          refreshedItem,
          current.skill,
        );
        if (!refreshedOption) {
          setIsComplete(false);
          return undefined;
        }

        return {
          player: refreshedGroup.name,
          item: refreshedItem,
          skill: refreshedOption.skill || current.skill,
        };
      });
    });
  };

  const onClickItem = (player: string, item: ItemToEnhance) => {
    const defaultOption = getPreferredEnhancementOption(
      item,
      activeEnhancementSkill,
    );
    if (!defaultOption?.skill) return;

    setEnhanceError("");
    setIsComplete(false);
    setChosenItem({ player, item, skill: defaultOption.skill });
  };

  const selectedOptions = getAllEnhancementOptions(chosenItem?.item);
  const selectedOption =
    selectedOptions.find((option) => option.skill === chosenItem?.skill) ||
    selectedOptions[0];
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
      `${chosenItem.player} • ${getCraftSkillName(selectedOption.skill)}`,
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

    const eligibleItems = getEligibleItems(group.items, activeEnhancementSkill);
    if (eligibleItems.length === 0) {
      setBulkStatus(
        `${group.name} has no equipped or backpack items ready for enhancement.`,
      );
      return;
    }

    setBulkBusyPlayer(group.name);
    setBulkStatus("");
    setEnhanceError("");

    const materialBlockedItem = eligibleItems.find(
      (item) =>
        !!getEnhancementMaterialError(
          getPreferredEnhancementOption(item, activeEnhancementSkill),
        ),
    );
    if (materialBlockedItem) {
      setBulkBusyPlayer("");
      setBulkStatus(
        getEnhancementMaterialError(
          getPreferredEnhancementOption(
            materialBlockedItem,
            activeEnhancementSkill,
          ),
        ) || "Missing materials for enhancement.",
      );
      return;
    }

    startEnhancementTimer(
      `Enhancing ${eligibleItems.length} item${eligibleItems.length === 1 ? "" : "s"}`,
      `${group.name} • ${eligibleItems.length} queued`,
      eligibleItems.length * 3000,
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
        `${request.enhancerName} • ${getCraftSkillName(request.craftSkillValue)}`,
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
        className="mt-1 px-4 w-full"
        key={`${preview.procValues?.[type] || 0}-${type}`}
      >
        <div className="text-sm text-left flex justify-start items-center bg-neutral-900 p-2 border border-neutral-600 rounded-lg">
          <div
            style={{
              background: renderSpellIcon(
                icon_data.find((a) => a.spellId === spellId)?.iconLocation,
                32,
                iconVersion,
              ),
            }}
            className="mr-2 flex-none cursor-pointer border border-transparent w-[32px] h-[32px]"
          ></div>
          <div>
            <div>{name}</div>
            <div className="text-xs text-gray-300">{description}</div>
          </div>
        </div>
      </div>
    );
  };

  const renderProcs = (preview?: EnhancePreview) => {
    if (!preview?.procValues) return <></>;

    return (
      <div className="w-full overflow-y-auto max-h-[300px]">
        {Object.keys(preview.procValues).map((key) => renderProc(preview, key))}
      </div>
    );
  };

  const renderSpellcraftEffects = (preview?: EnhancePreview) => {
    const spellcraftEffects = getSpellcraftEffects(preview?.tier);

    if (spellcraftEffects.length === 0) {
      return (
        <div className="w-full px-4">
          <div className="mb-2 text-left text-xs uppercase tracking-[0.25em] text-neutral-400">
            Possible Spells
          </div>
          <div className="rounded-lg border border-neutral-600 bg-neutral-900 p-2 text-left text-xs text-gray-300">
            Receives 1 random spellcraft spell from this tier while equipped.
          </div>
        </div>
      );
    }

    return (
      <div className="w-full px-4">
        <div className="mb-2 text-left text-xs uppercase tracking-[0.25em] text-neutral-400">
          Possible Spells
        </div>
        <div className="mb-3 rounded-lg border border-amber-500/30 bg-amber-500/10 p-2 text-left text-xs text-amber-100">
          Receives 1 random spell from the list below while equipped.
        </div>
        <div className="w-full overflow-y-auto max-h-[300px]">
          {spellcraftEffects.map((effect) => (
            <div className="mt-1 w-full" key={effect.name}>
              <div className="flex items-center gap-2 rounded-lg border border-neutral-600 bg-neutral-900 p-2 text-left">
                <div
                  style={{
                    background: renderSpellIcon(
                      icon_data.find((a) => a.spellId === effect.icon)
                        ?.iconLocation,
                      32,
                      iconVersion,
                    ),
                  }}
                  className="h-[32px] w-[32px] flex-none border border-transparent"
                ></div>
                <div>
                  <div className="text-sm text-white">{effect.name}</div>
                  <div className="text-xs text-gray-300">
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
    const materialCostLine = (preview?: EnhancePreview) => {
      if ((preview?.barsNeeded || 0) <= 0) {
        return (
          <div className="text-emerald-400 text-base ">No material cost</div>
        );
      }

      return (
        <div className="text-red-500 text-base ">
          -{preview?.barsNeeded || 0} {preview?.name}
        </div>
      );
    };

    switch (selectedOption?.skill) {
      case eCraftingSkill.SpellCrafting:
        return (
          <>
            <div className="text-gray-300 text-base">
              +{selectedOption.preview?.statToAddValue || 0}{" "}
              {selectedOption.preview?.statToAdd}
            </div>
            {(selectedOption.preview?.expPercentage || 0) > 0 && (
              <ExperienceBar
                expPercentage={selectedOption.preview?.expPercentage || 0}
              />
            )}
            {renderSpellcraftEffects(selectedOption.preview)}
            {materialCostLine(selectedOption.preview)}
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
            <div className="text-gray-300 text-base ">+1 proc</div>
            {renderProcs(selectedOption.preview)}
            {materialCostLine(selectedOption.preview)}
          </>
        );
      default:
        return (
          <>
            <div className="text-gray-300 text-base">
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
            {materialCostLine(selectedOption?.preview)}
          </>
        );
    }
  };

  const visibleGroups = enhanceGroups
    .map((group) => ({
      ...group,
      items: getEligibleItems(group.items, eCraftingSkill.NoCrafting),
    }))
    .filter((group) => group.items.length > 0);

  const totalReadyItems = visibleGroups.reduce(
    (count, group) => count + group.items.length,
    0,
  );

  return (
    <div className="w-full pr-1 text-white mt-[37px] ">
      {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
      <div
        data-tauri-drag-region
        className="absolute top-0 left-[11px] right-0 flex justify-start items-center pt-3 pb-2 gap-12 h-[42px]"
      >
        <div className="flex items-center gap-2 -mt-3 ml-3">
          <div className="text-lg font-bold ysabeauBold">Enhance</div>
        </div>
      </div>
      <section
        className="h-[503px] overflow-hidden border border-[#5b4926] bg-[linear-gradient(180deg,rgba(28,22,16,0.98),rgba(13,13,13,0.96))] shadow-[0_16px_38px_rgba(0,0,0,0.42)] -mr-[26px]"
        style={{
          backgroundImage:
            "radial-gradient(circle at top, rgba(194,149,78,0.08), transparent 30%), url('/client/card.jpg')",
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
              className="mt-10 w-[60%] rounded-2xl border border-[#5b4926] bg-[rgba(20,15,9,0.98)] px-4 py-4 text-white shadow-[0_12px_40px_rgba(0,0,0,0.7)]"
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
                <div className="rounded-xl border border-[#4d3f28] bg-[rgba(15,12,8,0.8)] px-4 py-3">
                  <div className="mb-1 text-[10px] uppercase tracking-[0.2em] text-[#f2d39e]">
                    What items can be enhanced?
                  </div>
                  <div className="text-neutral-300">
                    Any <span className="text-white">armor or weapon</span> at
                    level 1–48 that hasn't been enhanced yet.
                  </div>
                </div>

                <div className="rounded-xl border border-[#4d3f28] bg-[rgba(15,12,8,0.8)] px-4 py-3">
                  <div className="mb-1 text-[10px] uppercase tracking-[0.2em] text-[#f2d39e]">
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

                <div className="rounded-xl border border-[#4d3f28] bg-[rgba(15,12,8,0.8)] px-4 py-3">
                  <div className="mb-1 text-[10px] uppercase tracking-[0.2em] text-[#f2d39e]">
                    Materials
                  </div>
                  <div className="text-neutral-300">
                    Enhancing items costs the material the item salvages into.
                    You can buy those at a merchant.
                  </div>
                </div>

                <div className="rounded-xl border border-[#4d3f28] bg-[rgba(15,12,8,0.8)] px-4 py-3">
                  <div className="mb-1 text-[10px] uppercase tracking-[0.2em] text-[#f2d39e]">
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
                className="mt-5 w-full rounded-lg border border-[#7d6332] bg-[#21170f] py-2 text-[11px] uppercase tracking-[0.2em] text-[#f7deb0] hover:bg-[#2b1e13] transition-colors"
              >
                Got it
              </button>
            </div>
          </div>
        )}

        {error && (
          <div className="flex h-full items-center justify-center px-8 text-red-400">
            <div className="text-center text-lg">{error}</div>
          </div>
        )}

        {!error && !chosenItem && (
          <div className="flex h-full flex-col overflow-y-auto p-3">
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
              <div className="mb-3 rounded-lg border border-[#6a4d24] bg-[#1a130d] px-3 py-2 text-sm text-red-400">
                {bulkStatus}
              </div>
            )}
            <div className="relative mb-3 border-b border-[#5b4926]/60 pb-1 pt-4 text-center">
              <button
                type="button"
                onClick={() => setShowHowTo(true)}
                className="absolute left-0 top-0 flex items-center gap-1 rounded-full border border-[#5b4926] bg-[#1a130d] px-2.5 py-1 text-[9px] uppercase tracking-[0.18em] transition-colors hover:bg-[#261b10] text-[#f7deb0]"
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
              <div className="min-w-0">
                <div className="mt-3 text-[16px] ysabeauBold text-[#f6dfb2]">
                  Enhance
                </div>
                <div className="mt-1 text-[10px] uppercase tracking-[0.2em] text-neutral-400">
                  {totalReadyItems} ready piece
                  {totalReadyItems === 1 ? "" : "s"}
                </div>
                {/*
                <div className="mt-1 text-[11px] text-neutral-300">
                  Selected enhancement skill:{" "}
                  {getCraftSkillName(activeEnhancementSkill)}
                </div>
                <div className="mt-1 text-[11px] text-neutral-400">
                  Primary craft: {playerInfo?.craftSkill || "Unselected"}
                </div>*/}
                <div className="mt-1 text-[11px] text-neutral-400">
                  Enhance items to increase their level and quality. Each
                  enhanced item needs to be leveled to gain its full benefits.
                </div>
                <div className="mt-1 text-[11px] text-neutral-400">
                  Only items with a live enhancement opportunity are shown.
                </div>
              </div>

              <button
                onClick={() => {
                  getEnhanceGroups();
                }}
                disabled={isRefreshDisabled || singleBusy || !!bulkBusyPlayer}
                className={`absolute right-0 top-0 flex shrink-0 items-center gap-2 rounded-lg border px-3 py-2 text-xs transition-colors ${
                  isRefreshDisabled || singleBusy || !!bulkBusyPlayer
                    ? "cursor-not-allowed border-neutral-700 bg-neutral-900 text-neutral-500"
                    : "border-[#7d6332] bg-[#21170f] text-[#f7deb0] hover:bg-[#2b1e13]"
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

            {pendingRequests.length > 0 && (
              <div className="mb-3 rounded-xl border border-[#7a5a2b] bg-[rgba(24,17,10,0.88)] px-3 py-3">
                <div className="mb-2 text-[10px] uppercase tracking-[0.22em] text-[#f2d39e]">
                  Enhancement Requests
                </div>
                <div className="space-y-2">
                  {pendingRequests.map((request) => (
                    <div
                      key={request.requestId}
                      className="flex items-center gap-3 rounded-lg border border-[#4f3d22] bg-[rgba(10,10,10,0.58)] px-3 py-2"
                    >
                      <div className="min-w-0 flex-1">
                        <div className="truncate text-[13px] font-semibold text-[#f6efe0]">
                          {request.enhancerName} wants to enhance{" "}
                          {request.itemName}
                        </div>
                        <div className="mt-1 text-[10px] uppercase tracking-[0.18em] text-neutral-400">
                          {getCraftSkillName(request.craftSkillValue)} •{" "}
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
                        className="rounded-lg border border-[#8a6830] bg-[#24180f] px-3 py-1.5 text-[10px] uppercase tracking-[0.16em] text-[#f7deb0] hover:bg-[#312013] disabled:cursor-not-allowed disabled:border-neutral-700 disabled:bg-neutral-900 disabled:text-neutral-600"
                      >
                        Accept
                      </button>
                    </div>
                  ))}
                </div>
              </div>
            )}

            {visibleGroups.length === 0 && pendingRequests.length === 0 && (
              <div className="rounded-xl border border-dashed border-neutral-700 bg-[rgba(8,8,8,0.55)] px-4 py-6 text-center text-sm text-neutral-400">
                No nearby targets have items ready for enhancement.
              </div>
            )}

            {visibleGroups.map((group, key) => (
              <Disclosure
                as="div"
                defaultOpen={true}
                key={key}
                className="mb-3"
              >
                {({ open }) => (
                  <>
                    <DisclosureButton className="w-full rounded-[18px] border border-[#5c4725] bg-[rgba(16,16,16,0.88)] px-3 py-2.5 text-left transition-colors hover:bg-[rgba(24,24,24,0.94)] focus:outline-none">
                      <div className="flex items-start justify-between gap-3">
                        <div className="min-w-0 flex-1">
                          <div className="text-[15px] ysabeauBold text-[#f4d5a1]">
                            {group.name}
                          </div>
                          <div className="mt-1 text-[10px] uppercase tracking-[0.2em] text-neutral-400">
                            {group.items.length} ready item
                            {group.items.length === 1 ? "" : "s"}
                          </div>
                        </div>

                        <svg
                          xmlns="http://www.w3.org/2000/svg"
                          fill="none"
                          viewBox="0 0 24 24"
                          strokeWidth={1.5}
                          stroke="currentColor"
                          className={`mt-1 h-5 w-5 shrink-0 transition-transform ${open ? "rotate-180" : ""}`}
                        >
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="m19.5 8.25-7.5 7.5-7.5-7.5"
                          />
                        </svg>
                      </div>

                      <div className="mt-3 flex justify-end">
                        <button
                          type="button"
                          disabled={
                            !!bulkBusyPlayer ||
                            singleBusy ||
                            group.items.length === 0 ||
                            !allowsBlanketEnhancement(
                              group.name,
                              activeEnhancementSkill,
                              playerInfo,
                            )
                          }
                          onClick={(event) => {
                            event.preventDefault();
                            event.stopPropagation();
                            enhanceItems(group);
                          }}
                          className={`rounded-lg border px-3 py-1.5 text-[11px] uppercase tracking-[0.18em] ${
                            !!bulkBusyPlayer ||
                            singleBusy ||
                            group.items.length === 0 ||
                            !allowsBlanketEnhancement(
                              group.name,
                              activeEnhancementSkill,
                              playerInfo,
                            )
                              ? "cursor-not-allowed border-neutral-700 bg-neutral-900 text-neutral-500"
                              : "border-[#8a6830] bg-[#24180f] text-[#f7deb0] hover:bg-[#312013]"
                          }`}
                        >
                          {bulkBusyPlayer === group.name
                            ? "Enhancing..."
                            : allowsBlanketEnhancement(
                                  group.name,
                                  activeEnhancementSkill,
                                  playerInfo,
                                )
                              ? "Enhance All"
                              : "Single Only"}
                        </button>
                      </div>
                    </DisclosureButton>

                    <DisclosurePanel className="px-1 pb-1 pt-2 text-sm text-gray-500">
                      {group.items.map((item, itemKey) => {
                        const itemError = ItemToEnhanceError(item);
                        const optionBadges = getEnhancementOptionsForSkill(
                          item,
                          eCraftingSkill.NoCrafting,
                        );
                        const benefitBadges = getPotentialBenefitBadges(
                          item,
                          activeEnhancementSkill,
                        );
                        const enhancementTypeBadges =
                          getEnhancementTypeLabels(item);
                        const slotLabel = EQUIPPED_SLOT_LABELS[item.slot];
                        const isSelectable =
                          !itemError && optionBadges.length > 0;

                        return (
                          <Tooltip
                            key={itemKey}
                            overlayClassName="pop-in pointer-events-none"
                            destroyTooltipOnHide={true}
                            placement="top"
                            trigger={["hover"]}
                            overlay={
                              <EnhanceItemTooltip
                                playerCrafterName={
                                  item?.primaryEnhancementPreview
                                    ?.crafterName || ""
                                }
                                item={item}
                              />
                            }
                          >
                            <button
                              type="button"
                              disabled={
                                !isSelectable || singleBusy || !!bulkBusyPlayer
                              }
                              onClick={() => onClickItem(group.name, item)}
                              className={`mb-2 flex w-full items-center gap-2.5 rounded-[16px] border px-2.5 py-2 text-left ${
                                isSelectable && !singleBusy && !bulkBusyPlayer
                                  ? "border-[#62502d] bg-[rgba(11,11,11,0.86)] text-white hover:border-[#b28641] hover:bg-[rgba(20,20,20,0.95)]"
                                  : "border-neutral-800 bg-[rgba(10,10,10,0.65)] text-white/35"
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
                                className="h-[34px] w-[34px] shrink-0 border border-transparent"
                              ></div>

                              <div className="min-w-0 flex-1">
                                <div className="flex items-center gap-1.5">
                                  <div className="truncate text-[13px] font-semibold text-[#f6efe0]">
                                    {item.name}
                                  </div>
                                  {slotLabel && (
                                    <span className="shrink-0 rounded-full border border-[#735a2f] bg-[#1f160f] px-2 py-0.5 text-[9px] uppercase tracking-[0.18em] text-[#f7deb0]">
                                      {slotLabel}
                                    </span>
                                  )}
                                </div>
                                {getItemStatusSummary(item) && (
                                  <div className="mt-1 flex flex-wrap items-center gap-1.5 text-[10px] uppercase tracking-[0.18em] text-neutral-400">
                                    <span>{getItemStatusSummary(item)}</span>
                                  </div>
                                )}
                                {enhancementTypeBadges.length > 0 && (
                                  <div className="mt-1.5 flex flex-wrap gap-1">
                                    {enhancementTypeBadges.map((badge) => (
                                      <span
                                        key={`${item.objectId}-type-${badge}`}
                                        className="rounded-full border border-[#735a2f] bg-[#1f160f] px-2 py-0.5 text-[9px] uppercase tracking-[0.18em] text-[#f7deb0]"
                                      >
                                        {badge}
                                      </span>
                                    ))}
                                  </div>
                                )}
                                {benefitBadges.length > 0 && (
                                  <div className="mt-1.5 flex flex-wrap gap-1">
                                    {benefitBadges.map((badge) => (
                                      <span
                                        key={`${item.objectId}-${badge}`}
                                        className="rounded-full border border-[#4d412c] bg-[#18130f] px-2 py-0.5 text-[10px] text-[#e7d0a4]"
                                      >
                                        {badge}
                                      </span>
                                    ))}
                                  </div>
                                )}
                              </div>
                            </button>
                          </Tooltip>
                        );
                      })}
                    </DisclosurePanel>
                  </>
                )}
              </Disclosure>
            ))}
          </div>
        )}

        {!error && chosenItem && (
          <div className="flex h-full flex-col overflow-y-auto p-4 text-white">
            <div className="mb-3 flex items-center justify-between gap-3">
              <button
                type="button"
                onClick={() => {
                  setChosenItem(undefined);
                  setIsComplete(false);
                  setEnhanceError("");
                }}
                className="rounded-lg border border-[#5b4926] bg-[rgba(20,20,20,0.75)] px-3 py-2 text-xs uppercase tracking-[0.18em] text-[#f7deb0] hover:bg-[rgba(32,32,32,0.9)]"
              >
                Back To Targets
              </button>

              {isComplete && (
                <div className="rounded-full border border-emerald-700/60 bg-emerald-950/60 px-3 py-1 text-[11px] font-semibold uppercase tracking-[0.18em] text-emerald-200">
                  Enhancement Complete
                </div>
              )}
            </div>

            <div className="rounded-2xl border border-[#5b4926] bg-[rgba(12,12,12,0.7)] px-4 py-5 shadow-[0_10px_30px_rgba(0,0,0,0.22)]">
              <div className="relative flex items-center">
                <div
                  style={{
                    background: getItemImageUrl2(
                      chosenItem.item.model || 1,
                      2,
                      iconVersion,
                    ),
                  }}
                  className="absolute left-0 h-[64px] w-[64px] shrink-0 border border-transparent"
                ></div>

                <div className="min-w-0 w-full text-center">
                  <div className="text-lg font-bold text-white">
                    {chosenItem.item.name}
                  </div>
                  <div className="mt-1 text-[11px] uppercase tracking-[0.2em] text-[#f7deb0]">
                    {chosenItem.player}
                    {EQUIPPED_SLOT_LABELS[chosenItem.item.slot]
                      ? ` • ${EQUIPPED_SLOT_LABELS[chosenItem.item.slot]}`
                      : ""}
                  </div>
                  <div className="mt-2 text-xs text-neutral-400">
                    Equip this item and kill green-or-higher monsters to build
                    quality assessment progress and unlock its enhancement
                    benefits.
                  </div>
                </div>
              </div>

              <div className="mt-4 rounded-xl border border-[#4d3f28] bg-[rgba(15,13,10,0.72)] px-3 py-3 text-[11px] leading-relaxed text-neutral-300">
                {selectedOptions.length > 1 && (
                  <div className="mb-4 rounded-xl border border-[#5b4926] bg-[rgba(11,11,11,0.72)] px-3 py-3">
                    <div className="text-[10px] uppercase tracking-[0.22em] text-[#f2d39e]">
                      Enhancement Type
                    </div>
                    <div className="mt-2 flex flex-wrap gap-2">
                      {selectedOptions.map((option) => {
                        const isSelected =
                          option.skill === selectedOption?.skill;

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
                                      skill: option.skill || current.skill,
                                    }
                                  : current,
                              );
                              setEnhanceError("");
                              setIsComplete(false);
                            }}
                            className={`rounded-full border px-3 py-1.5 text-[10px] uppercase tracking-[0.18em] ${
                              isSelected
                                ? "border-[#b98a3f] bg-[#2a1d10] text-[#f7deb0]"
                                : singleBusy || !!bulkBusyPlayer
                                  ? "cursor-not-allowed border-neutral-700 bg-neutral-900 text-neutral-500"
                                  : "border-[#5b4926] bg-[rgba(20,20,20,0.75)] text-neutral-300 hover:border-[#8a6830] hover:text-[#f7deb0]"
                            }`}
                          >
                            {getCraftSkillName(
                              option.skill || eCraftingSkill.NoCrafting,
                            )}
                          </button>
                        );
                      })}
                    </div>
                  </div>
                )}
                <div className="text-[10px] uppercase tracking-[0.22em] text-[#f2d39e]">
                  On Completion
                </div>
                <div className="mt-2">
                  While this item is equipped, killing green-or-higher monsters
                  feeds quality assessment progress into it. Once that progress
                  reaches full completion, the item gains the benefits shown
                  below
                  {selectedAllowsCompletionXp
                    ? " and still grants the usual quality-assessment completion experience."
                    : ". This route does not grant additional completion experience."}
                </div>
                {getEnhancerQaSkillReward(selectedOption) > 0 ? (
                  <div className="mt-2 rounded-lg border border-[#5f4a25] bg-[rgba(24,18,11,0.76)] px-3 py-2 text-[#f4e3bf]">
                    Your reward at full completion: +
                    {getEnhancerQaSkillReward(selectedOption)}{" "}
                    {getCraftSkillName(
                      selectedOption?.skill || eCraftingSkill.NoCrafting,
                    )}{" "}
                    skill point
                    {getEnhancerQaSkillReward(selectedOption) === 1 ? "" : "s"}
                  </div>
                ) : (
                  <div className="mt-2 rounded-lg border border-neutral-700 bg-[rgba(18,18,18,0.76)] px-3 py-2 text-neutral-300">
                    This enhancement route does not award crafting skill points.
                  </div>
                )}
                {hasOriginalCrafter(chosenItem?.item) &&
                  getCrafterQaSkillReward(selectedOption) > 0 && (
                    <div className="mt-2 rounded-lg border border-[#5f4a25] bg-[rgba(24,18,11,0.76)] px-3 py-2 text-[#f4e3bf]">
                      Crafter reward at full completion: +
                      {getCrafterQaSkillReward(selectedOption)}{" "}
                      {getCraftSkillName(
                        selectedOption?.skill || eCraftingSkill.NoCrafting,
                      )}{" "}
                      skill point
                      {getCrafterQaSkillReward(selectedOption) === 1 ? "" : "s"}
                    </div>
                  )}
                {getEnhancerQaSkillReward(selectedOption) > 0 && (
                  <div className="mt-1 text-neutral-400">
                    Craft skill points are earned along the way as quality
                    assessment advances, with the final skill-up tick landing
                    when the item fully completes if it is still eligible for
                    gains.
                  </div>
                )}
                <div className="mt-4 rounded-xl border border-[#5b4926] bg-[rgba(11,11,11,0.72)] px-4 py-4">
                  {renderItemGains()}
                </div>
              </div>

              {!isComplete && selectedOption && (
                <div className="mt-5 flex justify-center">
                  <DAoCButton
                    onClick={() => {
                      enhanceItem();
                    }}
                    disabled={singleBusy || !!bulkBusyPlayer}
                    className="rounded-lg border border-[#493416] px-6 py-3"
                  >
                    {singleBusy ? "Enhancing..." : "Enhance"}
                  </DAoCButton>
                </div>
              )}

              {enhanceError && (
                <div className="mt-4 text-center text-sm text-red-500">
                  {enhanceError}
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
