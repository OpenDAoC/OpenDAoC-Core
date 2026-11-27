import "./../shared.css";
import "./../components/tooltip.css";
import "react-toastify/dist/ReactToastify.css";

import { type CSSProperties, useMemo, useState } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { ToastContainer, toast } from "react-toastify";
import { FaSyncAlt } from "react-icons/fa";

import { WindowType } from "../../util";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import DAoCGold from "../components/DAoCGold";
import ConfirmOverlay from "../components/ConfirmOverlay";
import {
  GOLD_BORDER_CLASS,
  REALM_BACKGROUND_CLASS,
  REALM_BORDER_CLASS,
} from "../components/realmColors";
import {
  advanceRealmStanding,
  buyRealmStandingChange,
  chooseRealmStandingBonus,
  forsakeRealmStanding,
  getRealmStanding,
  getRealmStandingCatalog,
  setRealmStandingMode,
  STANDING_MODE,
  swearRealmStanding,
  type RealmStandingActionResponse,
  type RealmStandingBonus,
  type RealmStandingRank,
  type RealmStandingRealm,
  type RealmStandingStatus,
} from "../api/realmStanding";
import {
  BTChip,
  BTContentWell,
  BTIconTextButton,
  BTProgressBar,
  BTTabsN,
  BTTextButton,
  BTTooltip,
  BTWindowShell,
} from "../design-system";
import ObjectivesPanel from "./ObjectivesPanel";

const SIZE = {
  Width: 840,
  Height: 572,
};

const REALMS = [
  { realm: 1, label: "Albion", icon: "/client/ui/albion_cup.webp" },
  { realm: 2, label: "Midgard", icon: "/client/ui/midgard_hammer.webp" },
  { realm: 3, label: "Hibernia", icon: "/client/ui/hibernia_tree.webp" },
];

const REALM_CHOICE_CLASS: Record<number, string> = {
  1: `${REALM_BORDER_CLASS[1]} ${REALM_BACKGROUND_CLASS[1]}`,
  2: `${REALM_BORDER_CLASS[2]} ${REALM_BACKGROUND_CLASS[2]}`,
  3: `${REALM_BORDER_CLASS[3]} ${REALM_BACKGROUND_CLASS[3]}`,
};

// A bonus the player picked but is not holding, because flexible standing sets
// every choice aside. Grey rather than the realm's colour, so one look says the
// pick is remembered without saying it is working.
const INACTIVE_CHOICE_CLASS = "!border-neutral-500/45 bg-neutral-500/10";
const INACTIVE_CHOICE_TEXT_CLASS = "text-neutral-500";

const REALM_CHOICE_TEXT_CLASS: Record<number, string> = {
  1: "text-[#f0a6ab]",
  2: "text-[#a8c4ea]",
  3: "text-[#a9dfa2]",
};

const REALM_BAR_CLASS: Record<number, string> = {
  1: "h-full bg-none !bg-[#a81c24] shadow-[0_0_7px_rgba(168,28,36,0.4)]",
  2: "h-full bg-none !bg-[#2f5fa4] shadow-[0_0_7px_rgba(47,95,164,0.4)]",
  3: "h-full bg-none !bg-[#3c8a34] shadow-[0_0_7px_rgba(60,138,52,0.4)]",
};

const mutedText = "text-neutral-400";

const HOW_TO_TAB = "howto";
const OBJECTIVES_TAB = "objectives";

type StandingPanel = typeof HOW_TO_TAB | typeof OBJECTIVES_TAB;

// Deliberately names only the activities: point values and the daily cap are
// server tuning the player is never shown.
const STANDING_ACTIVITIES = [
  "Group with new players",
  "Enhance another player's item",
  "Another player finishes the enhancement stages of an item you crafted",
  "Fulfill craft orders for another player",
  "Slay Green Knight, Glacier Giant, or Evern",
  "Slay your realm's Dragon",
  "Slay Grand Summoner Govannon",
  "Slay Legion",
  "Reach level 50",
  "Capture a Supply Camp",
  "Capture a Scouting Outpost",
  "Capture or Defend a Keep",
  "Capture a Relic",
  "Contribute to another player's Keep Reforge",
  "Explore all points in a zone (once per zone)",
  "Kill all nameds in a zone (once per zone)",
  "Reach Realm Rank 5",
];

// Split down the middle so the list reads top to bottom in each column.
const STANDING_ACTIVITY_COLUMNS = (() => {
  const half = Math.ceil(STANDING_ACTIVITIES.length / 2);
  return [STANDING_ACTIVITIES.slice(0, half), STANDING_ACTIVITIES.slice(half)];
})();

const fmtCopper = (copper: number) => {
  const platinum = Math.floor(copper / 10_000_000);
  const gold = Math.floor((copper % 10_000_000) / 10_000);
  if (platinum > 0) return gold > 0 ? `${platinum}p ${gold}g` : `${platinum}p`;
  if (gold > 0) return `${gold}g`;
  return `${copper}c`;
};

/**
 * The server writes these moments in UTC, but the serialiser leaves the zone
 * off, and a bare timestamp is read as local time. Without this a cooldown
 * would lift on screen hours before the server agrees it has.
 */
const parseServerDate = (value?: string | null) => {
  if (!value) return null;
  const hasZone = /(?:Z|[+-]\d{2}:?\d{2})$/.test(value);
  const date = new Date(hasZone ? value : `${value}Z`);
  return Number.isNaN(date.getTime()) ? null : date;
};

/** The moment a cooldown lifts, or null when it has already passed. */
const futureDate = (value?: string | null) => {
  const date = parseServerDate(value);
  return date && date.getTime() > Date.now() ? date : null;
};

const fmtDate = (value?: string | null) =>
  parseServerDate(value)?.toLocaleDateString() ?? "-";

const emptyRealm = (realm: number): RealmStandingRealm => ({
  realm,
  realmName: REALMS.find((entry) => entry.realm === realm)?.label ?? "Unknown",
  rank: 0,
  rankName: "Unproven",
  maxReachableRank: 4,
  nextRank: 1,
  progressPercent: 0,
  todayActions: 0,
  pendingDecision: false,
  isSworn: false,
  ranks: [],
});

function StandingWindow() {
  const { authStatus } = usePlayerInfo();
  const queryClient = useQueryClient();
  const [selectedRealm, setSelectedRealm] = useState<number | null>(null);
  const [panel, setPanel] = useState<StandingPanel | null>(null);
  const [confirming, setConfirming] = useState<
    | { kind: "swear" }
    | { kind: "forsake" }
    | { kind: "flexible" }
    | { kind: "neutral" }
    | { kind: "change"; rank: number; rankName: string; cost: number }
    | null
  >(null);
  const [isBusy, setIsBusy] = useState(false);
  const [pendingPick, setPendingPick] = useState<{
    rank: number;
    bonus: RealmStandingBonus;
  } | null>(null);

  const {
    data: standingResponse,
    isLoading: isLoadingStanding,
    isFetching,
    refetch,
  } = useQuery({
    queryKey: ["realm-standing"],
    queryFn: getRealmStanding,
    refetchInterval: 60000,
  });

  const { data: catalog, isLoading: isLoadingCatalog } = useQuery({
    queryKey: ["realm-standing-catalog"],
    queryFn: getRealmStandingCatalog,
    staleTime: Infinity,
  });

  const standing = standingResponse?.standing;
  const maxRank = standing?.maxRank ?? catalog?.maxRank ?? 8;

  const activeRealm =
    standing?.swornRealm ||
    selectedRealm ||
    standing?.characterRealm ||
    REALMS[0].realm;

  const realmTabs = standing?.swornRealm
    ? REALMS.filter((entry) => entry.realm === standing.swornRealm)
    : REALMS;

  const realmData = useMemo<RealmStandingRealm>(
    () =>
      standing?.realms?.find((entry) => entry.realm === activeRealm) ??
      emptyRealm(activeRealm),
    [standing, activeRealm],
  );

  const rows = useMemo<RealmStandingRank[]>(() => {
    if (realmData.ranks?.length) {
      return [...realmData.ranks].sort((a, b) => b.rank - a.rank);
    }
    const catalogRanks = catalog?.ranks ?? [];
    return [...catalogRanks]
      .sort((a, b) => b.rank - a.rank)
      .map((rank) => ({
        ...rank,
        earned: false,
        chosenBonusId: 0,
        chosenBonus: null,
        changeCredit: false,
        canBuyChange: false,
      }));
  }, [realmData, catalog]);

  const isEnabled = standing?.enabled ?? false;

  // Sworn is derived from the oath on the server, so the three standings are
  // mutually exclusive here too and each one offers only the moves it can make.
  const mode = standing?.mode ?? STANDING_MODE.Neutral;
  const isSworn = mode === STANDING_MODE.Sworn;
  const isFlexible = mode === STANDING_MODE.Flexible;
  const isNeutral = !isSworn && !isFlexible;

  // Two clocks run after an oath is broken and they are not the same length:
  // the standing settles in a week, but a new oath waits out the far longer
  // reswear cooldown. Reading only the first would promise a swear the server
  // refuses, so each button watches the clock that actually governs it.
  const modeCooldownAt = futureDate(standing?.canChangeModeAt);
  const swearCooldownAt = futureDate(standing?.canSwearAgainAt);
  const swearBlockedUntil =
    modeCooldownAt && swearCooldownAt
      ? new Date(Math.max(modeCooldownAt.getTime(), swearCooldownAt.getTime()))
      : (swearCooldownAt ?? modeCooldownAt);

  const isSettling = Boolean(modeCooldownAt);

  const neutralTimer = standing?.neutralRvrTimerMinutes ?? 60;
  const flexibleTimer = standing?.flexibleRvrTimerMinutes ?? 5;
  const cooldownDays = standing?.modeCooldownDays ?? 7;

  const settlingNote = modeCooldownAt
    ? `Your standing is settling until ${fmtDate(standing?.canChangeModeAt)}.`
    : undefined;

  const swearNote = swearBlockedUntil
    ? `You may swear loyalty again on ${swearBlockedUntil.toLocaleDateString()}.`
    : undefined;

  // An oath is sworn on a standing already earned, so a realm that has never
  // ranked the player cannot be sworn to.
  const hasSwearableRank = realmData.rank >= 1;

  // The oath is sworn to the trainer standing in front of you, so it is only
  // ever offered on the realm being played, whichever tab is open.
  const isOwnRealm =
    !standing?.characterRealm || standing.characterRealm === activeRealm;

  // The account keeps one streak and one overflow pool, both belonging to the
  // realm it last earned for, so they are shown only on that realm's tab.
  const isStreakRealm = standing?.overflowRealm === activeRealm;

  const progressPercent = realmData.progressPercent;
  const nextRankName =
    rows.find((entry) => entry.rank === realmData.nextRank)?.name ?? "";

  const applyResult = (result: RealmStandingActionResponse) => {
    if (result?.standing) {
      queryClient.setQueryData(["realm-standing"], {
        success: true,
        error: null,
        standing: result.standing as RealmStandingStatus,
      });
    }
    if (result?.success) {
      if (result.message) toast.success(result.message);
    } else {
      toast.error(result?.message || result?.error || "Action failed");
    }
  };

  const runAction = async (
    action: () => Promise<RealmStandingActionResponse>,
  ) => {
    if (isBusy) return;
    setIsBusy(true);
    try {
      applyResult(await action());
    } catch (error) {
      toast.error(error instanceof Error ? error.message : "Action failed");
    } finally {
      setIsBusy(false);
    }
  };

  // An earned rank that was never picked is filled in for free, a rank holding
  // a bought credit can be picked again, and a pending decision only ever buys
  // the next rank, since /advance is refused while an earned rank has no bonus.
  const hasUnfilledRank = rows.some((row) => row.earned && !row.chosenBonusId);

  const canPickRow = (row: RealmStandingRank) => {
    if (!isEnabled || row.rank > realmData.maxReachableRank) return false;
    // Flexible standing chooses nothing, so the rows are read-only: what is
    // shown against each rank is the pick being held for a return to neutral.
    if (isFlexible) return false;
    if (row.earned) return !row.chosenBonusId || row.changeCredit;
    return (
      realmData.pendingDecision &&
      !hasUnfilledRank &&
      row.rank === realmData.rank + 1
    );
  };

  const canPick = (rank: number) => {
    const row = rows.find((entry) => entry.rank === rank);
    return row ? canPickRow(row) : false;
  };

  const hasActionableRank = rows.some(canPickRow);

  const onPick = (rank: number, bonus: RealmStandingBonus) => {
    if (!canPick(rank)) return;
    setPendingPick({ rank, bonus });
  };

  const confirmPick = () => {
    if (!pendingPick || !canPick(pendingPick.rank)) return;
    const { rank, bonus } = pendingPick;
    setPendingPick(null);
    if (rank > realmData.rank) {
      void runAction(() =>
        advanceRealmStanding({ realm: activeRealm, bonus: bonus.bonus }),
      );
      return;
    }
    void runAction(() =>
      chooseRealmStandingBonus({
        realm: activeRealm,
        rank,
        bonus: bonus.bonus,
      }),
    );
  };

  const buyChange = (rank: number) =>
    void runAction(() => buyRealmStandingChange({ realm: activeRealm, rank }));

  const isLoading = isLoadingStanding || isLoadingCatalog;

  const swornRealmName =
    standing?.swornRealmName ??
    REALMS.find((entry) => entry.realm === standing?.swornRealm)?.label ??
    realmData.realmName;

  return (
    <BTWindowShell
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      background="none"
      type={WindowType.Standing}
      contentClassName="relative h-full w-full overflow-hidden p-0"
      showCornerIcons
    >
      <div
        className="ysabeau nine-slice-frame h-full w-full text-neutral-300"
        style={{ "--nine-slice-border": "9px" } as CSSProperties}
      >
        <div className="flex h-full w-full flex-col overflow-hidden">
          <div className="relative flex h-[34px] shrink-0 items-center justify-between px-2">
            <div className="relative z-10 flex items-center" />
            <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
              <div className="ysabeauBold text-lg text-white outlineText">
                Realm Standing
              </div>
            </div>
            <div className="relative z-10" />
          </div>

          <div className="flex shrink-0 items-center justify-between gap-[10px] px-[2px] pb-[6px]">
            <BTTabsN
              bare
              className="standing-realm-tabs"
              value={panel ?? String(activeRealm)}
              onValueChange={(value) => {
                setPendingPick(null);
                if (value === HOW_TO_TAB || value === OBJECTIVES_TAB) {
                  setPanel(value);
                  return;
                }
                setPanel(null);
                setSelectedRealm(Number(value));
              }}
              tabs={[
                ...realmTabs.map((entry) => ({
                  value: String(entry.realm),
                  label:
                    standing?.swornRealm === entry.realm
                      ? `${entry.label} (Sworn)`
                      : entry.label,
                })),
                { value: OBJECTIVES_TAB, label: "Objectives" },
                { value: HOW_TO_TAB, label: "How To" },
              ]}
            />
            {Boolean(standing?.swornRealm) && (
              <img
                src={
                  REALMS.find((entry) => entry.realm === standing?.swornRealm)
                    ?.icon
                }
                alt=""
                draggable={false}
                className="ml-[6px] mr-auto h-[24px] w-[24px] shrink-0 object-contain"
              />
            )}
            {panel !== OBJECTIVES_TAB && (
              <div className="flex items-center gap-[8px] text-sm">
                <BTTooltip tooltip="Times you did something that earns standing today">
                  <BTChip
                    surface="flat"
                    tone="soft"
                    className="px-[7px] py-[1px]"
                  >
                    Today's Actions: {realmData.todayActions}
                  </BTChip>
                </BTTooltip>
                {isStreakRealm && (
                  <>
                    <BTTooltip tooltip="You will not gain any standing until you earn for the same realm over three days. Once you have finished that streak, what you banked is applied, and everything you earn after that is applied at the end of each day you earn it.">
                      <BTChip
                        surface="flat"
                        tone="soft"
                        className="px-[7px] py-[1px]"
                      >
                        Streak {standing?.earnDayStreak ?? 0}/
                        {standing?.qualifyDays ?? 0}
                      </BTChip>
                    </BTTooltip>
                    <BTTooltip
                      tooltip={
                        standing?.overflowDescription ??
                        "You have no overflow realm standing points."
                      }
                    >
                      <BTChip
                        surface="flat"
                        tone="soft"
                        className="px-[7px] py-[1px]"
                      >
                        Overflow: {standing?.overflowLabel ?? "None"}
                      </BTChip>
                    </BTTooltip>
                  </>
                )}
              </div>
            )}
          </div>

          {panel === HOW_TO_TAB ? (
            <HowToPanel qualifyDays={standing?.qualifyDays ?? 3} />
          ) : panel === OBJECTIVES_TAB ? (
            <ObjectivesPanel />
          ) : (
            <>
              <BTContentWell
                surface="embedded"
                className="mb-[6px] shrink-0 px-[9px] py-[6px] text-sm"
              >
                <div className="flex items-center justify-between gap-[10px]">
                  <div className="min-w-0 truncate">
                    <span className="ysabeauBold text-neutral-100">
                      {realmData.rankName}
                    </span>
                    <span className={mutedText}> in {realmData.realmName}</span>
                    {realmData.pendingDecision && (
                      <span className="text-cyan-200"> · decision pending</span>
                    )}
                    {!isEnabled && (
                      <span className="text-amber-200">
                        {" "}
                        · {standingResponse?.error ?? "Feature disabled"}
                      </span>
                    )}
                  </div>
                  <div className="shrink-0 whitespace-nowrap text-neutral-100">
                    {realmData.nextRank > 0
                      ? `${progressPercent}% to Rank ${nextRankName}`
                      : "At its ceiling"}
                  </div>
                </div>
                <BTProgressBar
                  percent={progressPercent}
                  surface="flat"
                  className="mt-[5px] h-[10px] p-[2px]"
                  fillClassName={
                    REALM_BAR_CLASS[activeRealm] ??
                    "h-full bg-none !bg-slate-400 shadow-[0_0_7px_rgba(148,163,184,0.28)]"
                  }
                />
              </BTContentWell>

              <div className="grid shrink-0 grid-cols-[84px_minmax(0,1fr)_minmax(0,1fr)_minmax(0,1fr)_170px] gap-[6px] px-[2px] pb-[4px] text-[13px]">
                <div className={mutedText}>Rank</div>
                <div className={mutedText}>Choice 1</div>
                <div className={mutedText}>Choice 2</div>
                <div className={mutedText}>Choice 3</div>
                <div className={mutedText}>Automatic</div>
              </div>

              <div className="min-h-0 flex-1 overflow-y-auto overflow-x-hidden pr-[2px]">
                {isLoading && (
                  <div className="flex h-full items-center justify-center text-sm text-neutral-300">
                    Reading standing records...
                  </div>
                )}

                {!isLoading &&
                  rows.map((row) => (
                    <RankRow
                      key={row.rank}
                      row={row}
                      locked={row.rank > realmData.maxReachableRank}
                      selectable={canPickRow(row)}
                      dimmed={hasActionableRank && !canPickRow(row)}
                      busy={isBusy}
                      inWorld={Boolean(standing?.characterRealm)}
                      onBuyChange={() =>
                        setConfirming({
                          kind: "change",
                          rank: row.rank,
                          rankName: row.name,
                          cost: row.changeCost,
                        })
                      }
                      realm={activeRealm}
                      pendingBonusId={
                        pendingPick?.rank === row.rank
                          ? pendingPick.bonus.bonusId
                          : 0
                      }
                      inactiveChoices={isFlexible}
                      onPick={onPick}
                    />
                  ))}

                {!isLoading && rows.length === 0 && (
                  <div className="flex h-full items-center justify-center text-sm text-neutral-400">
                    No rank data available.
                  </div>
                )}
              </div>

              <div className="mt-[6px] flex shrink-0 items-center justify-between gap-[8px] px-[2px] pb-[2px]">
                <div className="min-w-0 truncate text-[13px] text-neutral-400">
                  {isSworn
                    ? `Sworn to ${standing?.swornRealmName ?? ""} on ${fmtDate(standing?.swornAt)}`
                    : isFlexible
                      ? `Flexible — automatic bonuses only, ${flexibleTimer} minute wait between RvR realms.`
                      : swearBlockedUntil
                        ? `Can swear again on ${swearBlockedUntil.toLocaleDateString()}`
                        : `Neutral — ranks above ${standing?.unswornMaxRank ?? 4} need an oath (max ${maxRank}).`}
                </div>
                <div className="mr-[30px] flex shrink-0 items-center gap-[8px]">
                  {pendingPick && (
                    <BTTextButton
                      variant="primary"
                      colorScheme="yellow"
                      height={28}
                      className="w-[140px]"
                      disabled={isBusy}
                      tooltip={`Lock in ${pendingPick.bonus.name}.`}
                      onClick={() => confirmPick()}
                    >
                      Confirm Choice
                    </BTTextButton>
                  )}
                  <BTIconTextButton
                    height={28}
                    className="w-[108px]"
                    icon={
                      <FaSyncAlt className={isFetching ? "animate-spin" : ""} />
                    }
                    onClick={() => void refetch()}
                  >
                    Refresh
                  </BTIconTextButton>
                  {isNeutral && (
                    <>
                      <BTTextButton
                        height={28}
                        className="w-[108px]"
                        disabled={
                          !isEnabled ||
                          isBusy ||
                          !isOwnRealm ||
                          !hasSwearableRank ||
                          Boolean(swearBlockedUntil)
                        }
                        tooltip={
                          !isOwnRealm
                            ? `You can only swear loyalty to the realm you are playing. Log into a ${realmData.realmName} character to swear to it.`
                            : !hasSwearableRank
                              ? `Reach rank 1 in ${realmData.realmName} before you can swear loyalty to it.`
                              : (swearNote ??
                                `Swear to ${realmData.realmName} at your class trainer to join /loyalist and unlock ranks ${(standing?.unswornMaxRank ?? 4) + 1}-${maxRank}.`)
                        }
                        onClick={() => setConfirming({ kind: "swear" })}
                      >
                        Swear
                      </BTTextButton>
                      <BTTextButton
                        height={28}
                        className="w-[108px]"
                        disabled={!isEnabled || isBusy || isSettling}
                        tooltip={
                          settlingNote ??
                          `Give up choosing your rank bonuses to cut the wait between RvR realms to ${flexibleTimer} minutes. Done at your class trainer.`
                        }
                        onClick={() => setConfirming({ kind: "flexible" })}
                      >
                        Flexible
                      </BTTextButton>
                    </>
                  )}
                  {isSworn && (
                    <BTTextButton
                      height={28}
                      className="w-[108px]"
                      disabled={!isEnabled || isBusy}
                      tooltip="Break your oath and clamp the sworn realm back to rank 4."
                      onClick={() => setConfirming({ kind: "forsake" })}
                    >
                      Forsake
                    </BTTextButton>
                  )}
                  {isFlexible && (
                    <BTTextButton
                      height={28}
                      className="w-[108px]"
                      disabled={!isEnabled || isBusy || isSettling}
                      tooltip={
                        settlingNote ??
                        `Take back your chosen rank bonuses, with a ${neutralTimer} minute wait between RvR realms. Done at your class trainer.`
                      }
                      onClick={() => setConfirming({ kind: "neutral" })}
                    >
                      Neutral
                    </BTTextButton>
                  )}
                </div>
              </div>
            </>
          )}
        </div>

        {confirming && (
          <ConfirmOverlay
            title={
              confirming.kind === "swear"
                ? "Swear Oath"
                : confirming.kind === "forsake"
                  ? "Forsake Oath"
                  : confirming.kind === "flexible"
                    ? "Flexible Standing"
                    : confirming.kind === "neutral"
                      ? "Neutral Standing"
                      : "Buy a Change"
            }
            body={
              confirming.kind === "swear" ? (
                `Swearing to ${realmData.realmName} immediately grants access to /loyalist and announces your allegiance to the realm. It will unlock ranks 5 and above, but will set your standing in the other realms to 4. You will not be able to play the other realms. You must target your class trainer in your capital city. Do you wish to swear to ${realmData.realmName}?`
              ) : confirming.kind === "forsake" ? (
                `Forsaking your oath to ${swornRealmName} removes your /loyalist access and any ranks above 4. You will not be able to swear to a new realm for 30 days, but you will be able to play on all realms. Do you wish to forsake ${swornRealmName}?`
              ) : confirming.kind === "flexible" ? (
                `Flexible standing keeps only the bonus each rank grants on its own. The bonuses you chose are set aside and come back if you return to neutral, and you still reach rank ${standing?.unswornMaxRank ?? 4}. In exchange, after going into RvR in one realm you need wait only ${flexibleTimer} minutes before you can go into RvR in another, instead of ${neutralTimer}. Your standing locks for ${cooldownDays} days, and you cannot go back to neutral until it settles. You must target your class trainer in your capital city. Do you wish to become flexible?`
              ) : confirming.kind === "neutral" ? (
                `Returning to neutral standing gives you back the bonuses you had chosen and lets you choose the bonus at every rank you earn from here. After going into RvR in one realm you must once more wait ${neutralTimer} minutes before you can go into RvR in another. Your standing locks for ${cooldownDays} days. You must target your class trainer in your capital city. Do you wish to become neutral?`
              ) : (
                <span className="flex flex-wrap items-center gap-[6px]">
                  <span>Changing your {confirming.rankName} bonus costs</span>
                  <DAoCGold price={confirming.cost} />
                  <span>
                    The coin comes off your character straight away, and you
                    then pick the new bonus. Do you wish to buy the change?
                  </span>
                </span>
              )
            }
            busy={isBusy}
            onCancel={() => setConfirming(null)}
            onConfirm={() => {
              const action = confirming;
              setConfirming(null);
              if (action.kind === "change") {
                buyChange(action.rank);
                return;
              }
              void runAction(() => {
                switch (action.kind) {
                  case "swear":
                    return swearRealmStanding({ realm: activeRealm });
                  case "flexible":
                    return setRealmStandingMode({ mode: "flexible" });
                  case "neutral":
                    return setRealmStandingMode({ mode: "neutral" });
                  default:
                    return forsakeRealmStanding({ confirm: true });
                }
              });
            }}
          />
        )}
      </div>
      <ToastContainer position="top-right" autoClose={8000} />
    </BTWindowShell>
  );
}

function HowToPanel({ qualifyDays }: { qualifyDays: number }) {
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-[6px] pb-[4px] text-left">
      <BTContentWell
        surface="embedded"
        className="shrink-0 px-[9px] py-[6px] text-sm"
      >
        <div className="text-neutral-100">
          Realm standing is how much a realm trusts you: rank up by helping it,
          and each rank lets you choose a lasting bonus.
        </div>
        <div className="mt-[6px]">
          <span className="ysabeauBold text-neutral-100">Rollover: </span>
          <span className={mutedText}>
            Points you earn are banked through the day and applied when the day
            closes. Each day only applies up to a daily maximum; anything past
            it goes into overflow, which is added to later days where you earned
            something but fell short of the maximum.
          </span>
        </div>
        <div className="mt-[4px]">
          <span className="ysabeauBold text-neutral-100">Streak: </span>
          <span className={mutedText}>
            Nothing is applied until you have earned points for the same realm
            over {qualifyDays} days in a row. They doesn't need to be
            consecutive days. Earning points for a different realm resets the
            streak and discards the bank (points from enhancement stages won't
            break the streak). Finishing the streak releases what you banked,
            and after that every day you earn points they will be applied at the
            end of the day.
          </span>
        </div>
      </BTContentWell>

      <div className={`shrink-0 px-[2px] text-[14px] ${mutedText}`}>
        Ways to earn standing
      </div>

      <div className="min-h-0 flex-1 overflow-y-auto overflow-x-hidden pr-[2px]">
        <div className="grid grid-cols-2 gap-[6px] px-[2px] text-[13px] text-neutral-300">
          {STANDING_ACTIVITY_COLUMNS.map((column, index) => (
            <ul key={index} className="bt-border bg-black/20 px-[7px] py-[4px]">
              {column.map((activity) => (
                <li key={activity} className="py-[2px]">
                  {activity}
                </li>
              ))}
            </ul>
          ))}
        </div>
      </div>
    </div>
  );
}

function RankRow({
  row,
  locked,
  selectable,
  dimmed,
  busy,
  inWorld,
  realm,
  pendingBonusId,
  inactiveChoices,
  onPick,
  onBuyChange,
}: {
  row: RealmStandingRank;
  locked: boolean;
  selectable: boolean;
  dimmed: boolean;
  busy: boolean;
  inWorld: boolean;
  realm: number;
  pendingBonusId: number;
  /** The pick is held for a return to neutral rather than in force. */
  inactiveChoices: boolean;
  onPick: (rank: number, bonus: RealmStandingBonus) => void;
  onBuyChange: () => void;
}) {
  return (
    <div
      className={`mb-[6px] grid grid-cols-[84px_minmax(0,1fr)_minmax(0,1fr)_minmax(0,1fr)_170px] gap-[6px] px-[2px] ${
        dimmed ? "opacity-40" : ""
      }`}
    >
      <div
        className={`bt-border flex flex-col justify-center bg-black/20 px-[7px] py-[5px] ${
          locked ? "opacity-50" : ""
        }`}
      >
        <div
          className={`ysabeauBold text-sm ${
            row.earned ? "text-neutral-100" : "text-neutral-400"
          }`}
        >
          {row.name}
        </div>
        {row.changeCredit ? (
          <BTChip
            surface="flat"
            tone="highlight"
            className={`mt-[4px] inline-flex justify-center ${GOLD_BORDER_CLASS} bg-[#261706]/90 px-[4px] py-[1px] text-[13px] text-[#f0d58c]`}
          >
            Pick again
          </BTChip>
        ) : row.canBuyChange ? (
          <BTTextButton
            fullWidth
            height={22}
            className="mt-[4px] !px-[5px] !text-[13px]"
            disabled={busy || !inWorld}
            tooltip={
              inWorld
                ? `Buy the right to change this rank's bonus for ${fmtCopper(row.changeCost)}.`
                : "Log into a character to buy a change — the coin comes off that character."
            }
            onClick={onBuyChange}
          >
            {fmtCopper(row.changeCost)}
          </BTTextButton>
        ) : null}
      </div>

      {[0, 1, 2].map((index) => {
        const bonus = row.choices?.[index];
        if (!bonus) {
          return (
            <div
              key={index}
              className="bt-border bg-black/10 px-[7px] py-[5px] text-[13px] text-neutral-600"
            >
              -
            </div>
          );
        }
        return (
          <BonusCell
            key={bonus.bonusId}
            bonus={bonus}
            chosen={row.chosenBonusId === bonus.bonusId}
            drafted={pendingBonusId === bonus.bonusId}
            inactive={inactiveChoices}
            realm={realm}
            locked={locked}
            selectable={selectable}
            onClick={() => onPick(row.rank, bonus)}
          />
        );
      })}

      <div
        className={`bt-border flex flex-col justify-center bg-black/20 px-[7px] py-[5px] text-left ${
          locked || !row.earned ? "opacity-60" : ""
        }`}
      >
        {row.automatic?.length ? (
          row.automatic.map((bonus) => (
            <BTTooltip
              key={bonus.bonusId}
              tooltip={<BonusTooltip bonus={bonus} />}
            >
              <div className="ysabeauBold truncate text-sm text-neutral-100">
                {bonus.shortLabel || bonus.name}
              </div>
            </BTTooltip>
          ))
        ) : (
          <div className="text-[13px] text-neutral-600">-</div>
        )}
      </div>
    </div>
  );
}

// The server writes both strings per bonus: shortLabel for the dense cell,
// description for the tooltip. Neither is composed here.
function BonusTooltip({ bonus }: { bonus: RealmStandingBonus }) {
  return (
    <>
      <div className="ysabeauBold text-neutral-100">{bonus.name}</div>
      <div className="mt-[2px]">{bonus.description}</div>
    </>
  );
}

function BonusCell({
  bonus,
  chosen,
  drafted,
  inactive,
  realm,
  locked,
  selectable,
  onClick,
}: {
  bonus: RealmStandingBonus;
  chosen: boolean;
  drafted: boolean;
  inactive: boolean;
  realm: number;
  locked: boolean;
  selectable: boolean;
  onClick: () => void;
}) {
  const chosenClass = inactive
    ? INACTIVE_CHOICE_CLASS
    : (REALM_CHOICE_CLASS[realm] ?? "border-cyan-200/60 bg-cyan-950/25");
  const chosenTextClass = inactive
    ? INACTIVE_CHOICE_TEXT_CLASS
    : (REALM_CHOICE_TEXT_CLASS[realm] ?? "text-cyan-100");

  const button = (
    <button
      type="button"
      disabled={!selectable}
      onClick={onClick}
      className={`bt-border h-full w-full px-[7px] py-[5px] text-left ${
        drafted
          ? `${GOLD_BORDER_CLASS} bg-[#261706]/90`
          : chosen
            ? chosenClass
            : selectable
              ? "bg-black/20 hover:bg-neutral-800/40"
              : "bg-black/10"
      } ${locked ? "opacity-50" : ""}`}
    >
      <div
        className={`ysabeauBold truncate text-sm ${
          drafted
            ? "text-[#f0d58c]"
            : chosen
              ? chosenTextClass
              : "text-neutral-100"
        }`}
      >
        {bonus.shortLabel || bonus.name}
      </div>
    </button>
  );

  return (
    <BTTooltip tooltip={<BonusTooltip bonus={bonus} />}>
      <div className="grid">{button}</div>
    </BTTooltip>
  );
}

export default StandingWindow;
