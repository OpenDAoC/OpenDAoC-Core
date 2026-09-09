import "./../shared.css";
import "./../components/tooltip.css";
import "react-toastify/dist/ReactToastify.css";

import { type CSSProperties, type ReactNode, useMemo, useState } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { ToastContainer, toast } from "react-toastify";
import { FaSyncAlt } from "react-icons/fa";

import { WindowType } from "../../util";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import DAoCGold from "../components/DAoCGold";
import {
  advanceRealmStanding,
  buyRealmStandingChange,
  chooseRealmStandingBonus,
  forsakeRealmStanding,
  getRealmStanding,
  getRealmStandingCatalog,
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

const SIZE = {
  Width: 840,
  Height: 572,
};

const REALMS = [
  { realm: 1, label: "Albion", icon: "/client/ui/albion_cup.webp" },
  { realm: 2, label: "Midgard", icon: "/client/ui/midgard_hammer.webp" },
  { realm: 3, label: "Hibernia", icon: "/client/ui/hibernia_tree.webp" },
];

// Pulled from the main body colour of each realm icon above.
const REALM_CHOICE_CLASS: Record<number, string> = {
  1: "border-[#a81c24]/70 bg-[#a81c24]/20",
  2: "border-[#2f5fa4]/70 bg-[#2f5fa4]/20",
  3: "border-[#3c8a34]/70 bg-[#3c8a34]/20",
};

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

const fmtCopper = (copper: number) => {
  const platinum = Math.floor(copper / 10_000_000);
  const gold = Math.floor((copper % 10_000_000) / 10_000);
  if (platinum > 0) return gold > 0 ? `${platinum}p ${gold}g` : `${platinum}p`;
  if (gold > 0) return `${gold}g`;
  return `${copper}c`;
};

const fmtDate = (value?: string | null) => {
  if (!value) return "-";
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "-";
  return date.toLocaleDateString();
};

const emptyRealm = (realm: number): RealmStandingRealm => ({
  realm,
  realmName: REALMS.find((entry) => entry.realm === realm)?.label ?? "Unknown",
  rank: 0,
  rankName: "Unproven",
  standingPoints: 0,
  maxReachableRank: 4,
  nextRank: 1,
  nextRankPoints: 0,
  pointsToNextRank: 0,
  pendingDecision: false,
  isSworn: false,
  ranks: [],
});

function StandingWindow() {
  const { authStatus } = usePlayerInfo();
  const queryClient = useQueryClient();
  const [selectedRealm, setSelectedRealm] = useState<number | null>(null);
  const [confirming, setConfirming] = useState<
    | { kind: "swear" }
    | { kind: "forsake" }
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
  // cumulativePoints and standingPoints are both totals across the whole
  // ladder, so the bar has to read against the current rank's own window.
  const currentRankPoints =
    realmData.ranks?.find((entry) => entry.rank === realmData.rank)
      ?.cumulativePoints ?? 0;
  const rankSpan =
    realmData.nextRankPoints > 0
      ? realmData.nextRankPoints - currentRankPoints
      : 0;
  const rankProgress =
    rankSpan > 0
      ? Math.max(
          0,
          Math.min(rankSpan, realmData.standingPoints - currentRankPoints),
        )
      : 0;
  const progressPercent =
    rankSpan > 0 ? Math.round((rankProgress / rankSpan) * 100) : 100;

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
              value={String(activeRealm)}
              onValueChange={(value) => {
                setPendingPick(null);
                setSelectedRealm(Number(value));
              }}
              tabs={realmTabs.map((entry) => ({
                value: String(entry.realm),
                label:
                  standing?.swornRealm === entry.realm
                    ? `${entry.label} (Sworn)`
                    : entry.label,
              }))}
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
            <div className="flex items-center gap-[8px] text-sm">
              <BTChip surface="flat" tone="soft" className="px-[7px] py-[1px]">
                Today {standing?.todayPoints ?? 0}/{standing?.dailyCap ?? 0}
              </BTChip>
              <BTTooltip tooltip="You will not gain any points until you earn points for the same realm over three days. Once you have finished that streak, those points will be gained and future points will be applied and the end of each day that you earn them.">
                <BTChip
                  surface="flat"
                  tone="soft"
                  className="px-[7px] py-[1px]"
                >
                  Streak {standing?.earnDayStreak ?? 0}/
                  {standing?.qualifyDays ?? 0}
                </BTChip>
              </BTTooltip>
              <BTChip surface="flat" tone="soft" className="px-[7px] py-[1px]">
                Overflow {standing?.overflowPoints ?? 0}
              </BTChip>
            </div>
          </div>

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
                {rankSpan > 0
                  ? `${rankProgress} / ${rankSpan} pts`
                  : `${realmData.standingPoints} pts`}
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
              {standing?.swornRealm
                ? `Sworn to ${standing.swornRealmName ?? ""} on ${fmtDate(standing.swornAt)}`
                : standing?.canSwearAgainAt
                  ? `Can swear again on ${fmtDate(standing.canSwearAgainAt)}`
                  : `Unsworn — ranks above ${standing?.unswornMaxRank ?? 4} need an oath (max ${maxRank}).`}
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
              <BTTextButton
                height={28}
                className="w-[108px]"
                disabled={
                  !isEnabled || isBusy || Boolean(standing?.swornRealm) || false
                }
                tooltip={`Swear to ${realmData.realmName} and unlock ranks ${(standing?.unswornMaxRank ?? 4) + 1}-${maxRank}.`}
                onClick={() => setConfirming({ kind: "swear" })}
              >
                Swear
              </BTTextButton>
              <BTTextButton
                height={28}
                className="w-[108px]"
                disabled={!isEnabled || isBusy || !standing?.swornRealm}
                tooltip="Break your oath and clamp the sworn realm back to rank 4."
                onClick={() => setConfirming({ kind: "forsake" })}
              >
                Forsake
              </BTTextButton>
            </div>
          </div>
        </div>

        {confirming && (
          <ConfirmOverlay
            title={
              confirming.kind === "swear"
                ? "Swear Oath"
                : confirming.kind === "forsake"
                  ? "Forsake Oath"
                  : "Buy a Change"
            }
            body={
              confirming.kind === "swear" ? (
                `Swearing to ${realmData.realmName} will unlock ranks 5 and above, but will set your standing in the other realms to 0. You will not be able to play the other realms. Do you wish to swear to ${realmData.realmName}?`
              ) : confirming.kind === "forsake" ? (
                `Forsaking your oath to ${swornRealmName} will lose any ranks above 4. You will not be able to swear to a new realm for 30 days, but you will be able to play on all realms. Do you wish to forsake ${swornRealmName}?`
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
              void runAction(() =>
                action.kind === "swear"
                  ? swearRealmStanding({ realm: activeRealm })
                  : forsakeRealmStanding({ confirm: true }),
              );
            }}
          />
        )}
      </div>
      <ToastContainer position="top-right" autoClose={8000} />
    </BTWindowShell>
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
            className="mt-[4px] inline-flex justify-center border-[#8d6821]/95 bg-[#261706]/90 px-[4px] py-[1px] text-[13px] text-[#f0d58c]"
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
            realm={realm}
            locked={locked}
            selectable={selectable}
            onClick={() => onPick(row.rank, bonus)}
          />
        );
      })}

      <div
        className={`bt-border flex flex-col justify-center bg-black/20 px-[7px] py-[5px] ${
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
  realm,
  locked,
  selectable,
  onClick,
}: {
  bonus: RealmStandingBonus;
  chosen: boolean;
  drafted: boolean;
  realm: number;
  locked: boolean;
  selectable: boolean;
  onClick: () => void;
}) {
  const button = (
    <button
      type="button"
      disabled={!selectable}
      onClick={onClick}
      className={`bt-border h-full w-full px-[7px] py-[5px] text-left ${
        drafted
          ? "border-[#8d6821]/95 bg-[#261706]/90"
          : chosen
            ? (REALM_CHOICE_CLASS[realm] ?? "border-cyan-200/60 bg-cyan-950/25")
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
              ? (REALM_CHOICE_TEXT_CLASS[realm] ?? "text-cyan-100")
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

function ConfirmOverlay({
  title,
  body,
  busy,
  onCancel,
  onConfirm,
}: {
  title: string;
  body: ReactNode;
  busy: boolean;
  onCancel: () => void;
  onConfirm: () => void;
}) {
  return (
    <div className="absolute inset-0 z-[100] flex items-center justify-center bg-black/70">
      <div className="bt-border-strong w-[540px] bg-neutral-950/95 p-[16px]">
        <div className="ysabeauBold bt-border-b mb-[10px] pb-[8px] text-xl text-white">
          {title}
        </div>
        <div className="text-base leading-[22px] text-neutral-300">{body}</div>
        <div className="mt-[16px] flex justify-center gap-[10px]">
          <BTTextButton height={32} className="w-[128px]" onClick={onCancel}>
            Cancel
          </BTTextButton>
          <BTTextButton
            height={32}
            className="w-[128px]"
            disabled={busy}
            onClick={onConfirm}
          >
            Confirm
          </BTTextButton>
        </div>
      </div>
    </div>
  );
}

export default StandingWindow;
