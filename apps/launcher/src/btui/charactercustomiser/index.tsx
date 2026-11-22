import "./../shared.css";
import BTUIWindow from "../components/BTUIWindow";
import { BTPanel, BTTextButton, BTTooltip } from "../design-system";
import { WindowType } from "../../util";
import { CSSProperties, useEffect, useRef, useState } from "react";
import {
  getPlayerBaseStatsInfo,
  PlayerBaseStats,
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

/**
 * Converts a server stat payload, or returns undefined when it is missing or
 * has an all-zero or unparsable stat, which is not a real set of stats.
 */
const toStats = (source?: PlayerBaseStats): Stats | undefined => {
  if (!source) return undefined;
  const converted: Stats = {
    Strength: source.strength,
    Constitution: source.constitution,
    Dexterity: source.dexterity,
    Quickness: source.quickness,
    Intelligence: source.intelligence,
    Piety: source.piety,
    Empathy: source.empathy,
    Charisma: source.charisma,
  };
  const isUsable = STAT_ORDER.every(
    (stat) => Number.isFinite(converted[stat]) && converted[stat] > 0,
  );
  return isUsable ? converted : undefined;
};

const DEFAULT_STAT_LOWER_FLOOR = 60;

const reallocateHelp = (status: string, open: boolean) => (
  <div className="w-[230px] space-y-[6px]">
    <div>
      A stat that starts above 60 can be lowered. Each point taken off is one
      more point to spend on other stats, at the usual cost. You may re-allocate
      up to 10 points in this way.
    </div>
    <div className="text-btgold">
      A re-allocated stat may not be lowered below 60.
    </div>
    <div>
      Press ◀ on a stat at its starting value to take a point from it; ▶ gives
      it back. Lowered stats show in red.
    </div>
    <div className={open ? "text-btgold" : "text-neutral-500"}>{status}</div>
  </div>
);

/** Points taken off starting stats, in all. */
const getLoweredPoints = (stats: Stats, floor: Stats) =>
  STAT_ORDER.reduce(
    (total, stat) => total + Math.max(0, floor[stat] - stats[stat]),
    0,
  );

/** Points spent, less the points freed by lowering starting stats. */
const getSpentPoints = (stats: Stats, floor: Stats) =>
  STAT_ORDER.reduce(
    (total, stat) => total + getAllocationCost(stats[stat] - floor[stat]),
    0,
  ) - getLoweredPoints(stats, floor);

/** The lowest this stat may go: its starting value, or down to the lowering floor. */
const getStatMinimum = (
  start: number,
  lowerFloor: number,
  maxLowered: number,
) => (start > lowerFloor ? Math.max(lowerFloor, start - maxLowered) : start);

const isLegalDistribution = (
  stats: Stats,
  floor: Stats,
  maxPoints: number,
  lowerFloor: number,
  maxLowered: number,
) =>
  STAT_ORDER.every(
    (stat) =>
      stats[stat] >= getStatMinimum(floor[stat], lowerFloor, maxLowered),
  ) &&
  getLoweredPoints(stats, floor) <= maxLowered &&
  getSpentPoints(stats, floor) === maxPoints;

function CharacterCustomiser() {
  const { playerInfo } = usePlayerInfo();
  // The race's starting stats: the floor the creation points are spent on top of.
  const [baseStats, setBaseStats] = useState<Stats>(FALLBACK_BASE_STATS);
  const [stats, setStats] = useState<Stats>(FALLBACK_BASE_STATS);
  const [isSaving, setIsSaving] = useState(false);
  const [saveMessage, setSaveMessage] = useState("");
  const [saveError, setSaveError] = useState(false);
  const [purchaseInfo, setPurchaseInfo] = useState<PlayerBaseStatsInfo | null>(
    null,
  );
  const [isLoadingPurchaseInfo, setIsLoadingPurchaseInfo] = useState(true);
  const [isConfirmingPurchase, setIsConfirmingPurchase] = useState(false);

  // The CEF window outlives a character switch, so everything is reloaded
  // whenever the logged-in character changes rather than once on mount.
  const characterName = playerInfo?.name;
  const playerStartingStatsRef = useRef(playerInfo?.startingStats);
  playerStartingStatsRef.current = playerInfo?.startingStats;

  useEffect(() => {
    if (!characterName) return;

    let cancelled = false;
    setIsLoadingPurchaseInfo(true);
    setPurchaseInfo(null);
    setSaveMessage("");
    setSaveError(false);

    getPlayerBaseStatsInfo()
      .then((info) => {
        if (cancelled) return;
        setPurchaseInfo(info);

        // Older servers do not send startingStats; playerInfo carries the same
        // race stats.
        const floor =
          toStats(info?.startingStats) ??
          toStats(playerStartingStatsRef.current);
        if (!floor) {
          setSaveError(true);
          setSaveMessage("Could not load your race's starting stats.");
          return;
        }

        // Open on the character's current distribution when it is a legal one,
        // so they can move points around rather than starting from scratch.
        const current = toStats(info?.baseStats);
        const maxPoints =
          info?.maxSpendablePoints ?? DEFAULT_MAX_SPENDABLE_POINTS;
        const currentIsLegal =
          !!current &&
          isLegalDistribution(
            current,
            floor,
            maxPoints,
            info?.statLowerFloor ?? DEFAULT_STAT_LOWER_FLOOR,
            info?.maxLoweredPoints ?? 0,
          );

        setBaseStats(floor);
        setStats(currentIsLegal ? current : floor);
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
  }, [characterName]);

  const maxSpendablePoints =
    purchaseInfo?.maxSpendablePoints ?? DEFAULT_MAX_SPENDABLE_POINTS;
  const isUnlocked = purchaseInfo ? purchaseInfo.unlocked : true;
  const costText = purchaseInfo?.costText ?? "";
  const canAfford = purchaseInfo ? purchaseInfo.canAfford : true;

  // Older servers send no lowering limits and do not accept lowered stats.
  const statLowerFloor =
    purchaseInfo?.statLowerFloor ?? DEFAULT_STAT_LOWER_FLOOR;
  const maxLoweredPoints = purchaseInfo?.maxLoweredPoints ?? 0;

  // Points still to be freed by lowering stats over the floor, or null for a
  // server that does not allow lowering. A race with nothing over the floor
  // shows 0, greyed.
  const loweredPoints = getLoweredPoints(stats, baseStats);
  const loweringRoom = STAT_ORDER.reduce(
    (total, stat) =>
      total +
      Math.max(
        0,
        stats[stat] -
          getStatMinimum(baseStats[stat], statLowerFloor, maxLoweredPoints),
      ) -
      Math.max(0, stats[stat] - baseStats[stat]),
    0,
  );
  const canLowerPoints =
    maxLoweredPoints > 0
      ? Math.max(0, Math.min(maxLoweredPoints - loweredPoints, loweringRoom))
      : null;
  const reallocateStatus =
    loweringRoom + loweredPoints === 0
      ? "This race has no stat above 60, so it has nothing to re-allocate."
      : canLowerPoints
        ? `${canLowerPoints} ${canLowerPoints === 1 ? "point" : "points"} can still be freed.`
        : loweredPoints >= maxLoweredPoints
          ? `All ${maxLoweredPoints} are taken. Raise a lowered stat to free one again.`
          : "Every stat over 60 is already lowered as far as it can go.";

  const spentPoints = getSpentPoints(stats, baseStats);
  const remainingPoints = maxSpendablePoints - spentPoints;

  const canLower = (current: Stats, stat: StatKey) =>
    current[stat] > baseStats[stat] ||
    (current[stat] - 1 >=
      getStatMinimum(baseStats[stat], statLowerFloor, maxLoweredPoints) &&
      getLoweredPoints(current, baseStats) < maxLoweredPoints);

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
      const nextSpentPoints = getSpentPoints(nextStats, baseStats);

      // Prevent going lower than allowed or spending beyond available points.
      if (delta < 0 && !canLower(current, stat)) {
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
          {isUnlocked && canLowerPoints !== null && (
            <BTTooltip
              tooltip={reallocateHelp(reallocateStatus, canLowerPoints > 0)}
              placement="bottom"
            >
              <div
                className="mx-auto mt-[6px] flex w-fit shrink-0 cursor-help items-center gap-2"
                aria-label={`Re-allocate ${canLowerPoints}`}
              >
                <span
                  className={`text-[13px] ${
                    canLowerPoints > 0 ? "text-btgold" : "text-neutral-500"
                  }`}
                >
                  Re-allocate
                </span>
                <span
                  className={`ysabeauBold min-w-[26px] border border-neutral-600 bg-black/70 px-[6px] text-center text-[13px] leading-[18px] ${
                    canLowerPoints > 0 ? "text-btgold" : "text-neutral-500"
                  }`}
                >
                  {canLowerPoints}
                </span>
              </div>
            </BTTooltip>
          )}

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
                    const isLowered = value < baseStats[stat];
                    const canDecrease = canLower(stats, stat);
                    const currentlyAllocated = value - baseStats[stat];
                    // Raising a lowered stat takes back the one point it freed.
                    const costToAddOne = isLowered
                      ? 1
                      : getAllocationCost(currentlyAllocated + 1) -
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
                              : isLowered
                                ? "text-red-300"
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
