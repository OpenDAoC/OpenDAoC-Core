import "./../shared.css";
import BTUIWindow from "../components/BTUIWindow";
import { BTPanel, BTTextButton } from "../design-system";
import { WindowType } from "../../util";
import { CSSProperties, useEffect, useState } from "react";
import {
  getPlayerBaseStatsInfo,
  PlayerBaseStatsInfo,
  updatePlayerBaseStats,
} from "../api/player";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import ConfirmDialog from "../components/ConfirmDialog";
import DAoCGold from "../components/DAoCGold";

type StatKey =
  | "Strength"
  | "Constitution"
  | "Dexterity"
  | "Quickness"
  | "Intelligence"
  | "Piety"
  | "Empathy"
  | "Charisma";

type Stats = Record<StatKey, number>;

const FALLBACK_BASE_STATS: Stats = {
  Strength: 50,
  Constitution: 50,
  Dexterity: 70,
  Quickness: 70,
  Intelligence: 60,
  Piety: 60,
  Empathy: 60,
  Charisma: 60,
};

const STAT_ORDER: StatKey[] = [
  "Strength",
  "Constitution",
  "Dexterity",
  "Quickness",
  "Intelligence",
  "Piety",
  "Empathy",
  "Charisma",
];

const DEFAULT_MAX_SPENDABLE_POINTS = 30;

const SIZE = {
  Width: 300,
  Height: 480,
};

const getAllocationCost = (allocatedPoints: number) => {
  if (allocatedPoints <= 0) return 0;
  if (allocatedPoints <= 10) return allocatedPoints;
  if (allocatedPoints <= 15) return 10 + (allocatedPoints - 10) * 2;
  return 20 + (allocatedPoints - 15) * 3;
};

function CharacterCustomiser() {
  const { playerInfo } = usePlayerInfo();
  const [baseStats, setBaseStats] = useState<Stats>(FALLBACK_BASE_STATS);
  const [stats, setStats] = useState<Stats>(FALLBACK_BASE_STATS);
  const [hasLoadedBackendDefaults, setHasLoadedBackendDefaults] =
    useState(false);
  const [isSaving, setIsSaving] = useState(false);
  const [saveMessage, setSaveMessage] = useState("");
  const [saveError, setSaveError] = useState(false);
  const [purchaseInfo, setPurchaseInfo] = useState<PlayerBaseStatsInfo | null>(
    null,
  );
  const [isLoadingPurchaseInfo, setIsLoadingPurchaseInfo] = useState(true);
  const [isConfirmingPurchase, setIsConfirmingPurchase] = useState(false);

  useEffect(() => {
    let cancelled = false;
    getPlayerBaseStatsInfo()
      .then((info) => {
        if (cancelled) return;
        setPurchaseInfo(info);
        if (info?.baseStats) {
          const serverBaseStats: Stats = {
            Strength: info.baseStats.strength,
            Constitution: info.baseStats.constitution,
            Dexterity: info.baseStats.dexterity,
            Quickness: info.baseStats.quickness,
            Intelligence: info.baseStats.intelligence,
            Piety: info.baseStats.piety,
            Empathy: info.baseStats.empathy,
            Charisma: info.baseStats.charisma,
          };
          // An all-zero (or unparsable) payload is not a real distribution, so
          // leave the seed to playerInfo rather than posting zeroed stats back.
          const isUsable = STAT_ORDER.every(
            (stat) =>
              Number.isFinite(serverBaseStats[stat]) &&
              serverBaseStats[stat] > 0,
          );
          if (isUsable) {
            setBaseStats(serverBaseStats);
            setStats(serverBaseStats);
            setHasLoadedBackendDefaults(true);
          }
        }
      })
      .catch(() => {
        if (!cancelled) {
          setSaveError(true);
          setSaveMessage("Could not load attribute costs.");
        }
      })
      .finally(() => {
        if (!cancelled) setIsLoadingPurchaseInfo(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  useEffect(() => {
    if (hasLoadedBackendDefaults || !playerInfo?.startingStats) {
      return;
    }

    const startingStats: Stats = {
      Strength: playerInfo.startingStats.strength,
      Constitution: playerInfo.startingStats.constitution,
      Dexterity: playerInfo.startingStats.dexterity,
      Quickness: playerInfo.startingStats.quickness,
      Intelligence: playerInfo.startingStats.intelligence,
      Piety: playerInfo.startingStats.piety,
      Empathy: playerInfo.startingStats.empathy,
      Charisma: playerInfo.startingStats.charisma,
    };

    setBaseStats(startingStats);
    setStats(startingStats);
    setHasLoadedBackendDefaults(true);
  }, [hasLoadedBackendDefaults, playerInfo]);

  const maxSpendablePoints =
    purchaseInfo?.maxSpendablePoints ?? DEFAULT_MAX_SPENDABLE_POINTS;
  const isUnlocked = purchaseInfo ? purchaseInfo.unlocked : true;
  const costText = purchaseInfo?.costText ?? "";
  const canAfford = purchaseInfo ? purchaseInfo.canAfford : true;

  const spentPoints = STAT_ORDER.reduce((total, stat) => {
    const allocatedPoints = stats[stat] - baseStats[stat];
    return total + getAllocationCost(allocatedPoints);
  }, 0);
  const remainingPoints = maxSpendablePoints - spentPoints;

  const updateStat = (stat: StatKey, delta: number) => {
    setSaveMessage("");
    setSaveError(false);
    setStats((current) => {
      const currentValue = current[stat];
      const nextValue = currentValue + delta;
      const nextStats = {
        ...current,
        [stat]: nextValue,
      };
      const nextSpentPoints = STAT_ORDER.reduce((total, currentStat) => {
        const allocatedPoints = nextStats[currentStat] - baseStats[currentStat];
        return total + getAllocationCost(allocatedPoints);
      }, 0);

      // Prevent going lower than base or spending beyond available points.
      if (nextValue < baseStats[stat]) {
        return current;
      }
      if (delta > 0 && nextSpentPoints > maxSpendablePoints) {
        return current;
      }
      return nextStats;
    });
  };

  const resetStats = () => {
    setStats(baseStats);
    setSaveMessage("");
    setSaveError(false);
  };

  const saveStats = async () => {
    setIsConfirmingPurchase(false);
    setIsSaving(true);
    setSaveMessage("");
    setSaveError(false);

    try {
      console.debug("[Attributes] posting base stats", stats);
      const response = await updatePlayerBaseStats({
        strength: stats.Strength,
        constitution: stats.Constitution,
        dexterity: stats.Dexterity,
        quickness: stats.Quickness,
        intelligence: stats.Intelligence,
        piety: stats.Piety,
        empathy: stats.Empathy,
        charisma: stats.Charisma,
      });

      // The purse and the unlock can both change server-side on a failed
      // attempt, so reconcile from whatever the response carried either way.
      setPurchaseInfo((current) => {
        if (!current) return current;
        const cost = response?.cost ?? current.cost;
        const currentMoney = response?.currentMoney ?? current.currentMoney;
        return {
          ...current,
          cost,
          costText: response?.costText ?? current.costText,
          currentMoney,
          canAfford: currentMoney >= cost,
          unlocked: response?.unlocked ?? current.unlocked,
          lockedReason: response?.lockedReason ?? current.lockedReason,
        };
      });

      if (!response?.success) {
        setSaveError(true);
        setSaveMessage(response?.error || "Could not update stats.");
        return;
      }

      setSaveMessage("Stats updated.");
    } catch (_error) {
      setSaveError(true);
      setSaveMessage("Failed to update stats.");
    } finally {
      setIsSaving(false);
    }
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.CharacterCustomiser}
      containerClassName=""
      showCornerIcons
    >
      <div
        className="ysabeau relative nine-slice-frame select-none text-neutral-300"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": "4px",
          } as CSSProperties
        }
      >
        {isConfirmingPurchase && (
          <ConfirmDialog
            title="Confirm Purchase"
            text={`Applying these attributes will cost ${costText || "coin"}. Continue?`}
            confirmLabel={costText ? `Pay ${costText}` : "Confirm"}
            panelClassName="w-[276px]"
            onConfirm={() => void saveStats()}
            onCancel={() => setIsConfirmingPurchase(false)}
          />
        )}
        <div className="flex h-full w-full flex-col overflow-hidden">
          <div className="relative flex h-[34px] shrink-0 items-center justify-between px-3">
            <div className="relative z-10 flex items-center" />
            <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
              <div className="ysabeauBold text-lg text-white outlineText">
                Attributes
              </div>
            </div>
            <div className="relative z-10 mr-[30px] flex items-center" />
          </div>

          <div className="shrink-0 text-center ysabeauBold text-[15px] text-white outlineText">
            {isUnlocked ? `${remainingPoints} Points Remaining` : "Locked"}
          </div>

          {!isUnlocked ? (
            <div className="flex min-h-0 flex-1 items-start justify-center px-2 pt-2">
              <BTPanel variant="framed" className="w-[236px] px-4 py-3">
                <div className="text-[13px] leading-[17px] text-neutral-300">
                  {purchaseInfo?.lockedReason ||
                    "This window is not available on this character."}
                </div>
              </BTPanel>
            </div>
          ) : (
            <div className="flex min-h-0 flex-1 items-start justify-center px-2 pt-2">
              <BTPanel variant="framed" className="w-[236px] px-4 py-3">
                <div className="flex flex-col gap-[6px]">
                  {STAT_ORDER.map((stat) => {
                    const value = stats[stat];
                    const hasAllocatedPoints = value > baseStats[stat];
                    const canDecrease = value > baseStats[stat];
                    const currentlyAllocated = value - baseStats[stat];
                    const costToAddOne =
                      getAllocationCost(currentlyAllocated + 1) -
                      getAllocationCost(currentlyAllocated);
                    const canIncrease = remainingPoints >= costToAddOne;

                    return (
                      <div
                        key={stat}
                        className="grid grid-cols-[20px_44px_20px_1fr] items-center"
                      >
                        <button
                          className={`text-[15px] leading-none ${
                            canDecrease
                              ? "text-btgold hover:text-yellow-100"
                              : "cursor-not-allowed text-neutral-600"
                          }`}
                          onClick={() => updateStat(stat, -1)}
                          disabled={!canDecrease}
                          aria-label={`Decrease ${stat}`}
                        >
                          ◀
                        </button>
                        <div className="pr-3 text-right text-[15px]">
                          {value}
                        </div>
                        <button
                          className={`text-[15px] leading-none ${
                            canIncrease
                              ? "text-btgold hover:text-yellow-100"
                              : "cursor-not-allowed text-neutral-600"
                          }`}
                          onClick={() => updateStat(stat, 1)}
                          disabled={!canIncrease}
                          aria-label={`Increase ${stat}`}
                        >
                          ▶
                        </button>
                        <div
                          className={`pl-4 text-sm ${
                            hasAllocatedPoints
                              ? "ysabeauBold text-btgold"
                              : "text-neutral-200"
                          }`}
                        >
                          {stat}
                        </div>
                      </div>
                    );
                  })}
                </div>
              </BTPanel>
            </div>
          )}

          {isUnlocked && purchaseInfo && (
            <div className="flex min-h-[26px] shrink-0 items-center justify-center gap-2 pt-[30px] text-[13px] text-neutral-400">
              <span>Purse</span>
              <DAoCGold price={purchaseInfo.currentMoney} small />
            </div>
          )}

          <div
            className={`h-[18px] text-center text-[13px] ${
              saveError ? "text-red-400" : "text-neutral-400"
            }`}
          >
            {saveMessage || " "}
          </div>

          <div className="flex shrink-0 flex-col items-center gap-2 pb-3 pt-[14px]">
            <BTTextButton
              className="w-[190px] whitespace-nowrap px-2"
              onClick={() => setIsConfirmingPurchase(true)}
              disabled={
                isSaving ||
                isLoadingPurchaseInfo ||
                !isUnlocked ||
                !canAfford ||
                remainingPoints !== 0
              }
            >
              {isSaving
                ? "Saving..."
                : costText
                  ? `Apply (${costText})`
                  : "Apply"}
            </BTTextButton>

            <BTTextButton className="w-[190px]" onClick={resetStats}>
              Reset
            </BTTextButton>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}

export default CharacterCustomiser;
