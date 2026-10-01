import { useState } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "react-toastify";
import { FaSyncAlt } from "react-icons/fa";

import DAoCGold from "../components/DAoCGold";
import ConfirmOverlay from "../components/ConfirmOverlay";
import {
  getRealmObjectives,
  startRealmObjective,
  voteRealmObjective,
  type RealmObjectiveActionResponse,
  type RealmObjectiveCategory,
  type RealmObjectiveOption,
  type RealmObjectiveStatus,
  type RealmObjectivesResponse,
} from "../api/realmObjectives";
import {
  BTChip,
  BTContentWell,
  BTIconTextButton,
  BTTabsN,
  BTTextButton,
  BTTooltip,
} from "../design-system";

const mutedText = "text-neutral-400";

const HOW_TO_TAB = "howto";

type ObjectivesTab = RealmObjectiveCategory | typeof HOW_TO_TAB;

const CATEGORY_TABS = [
  { value: "rvr", label: "RvR" },
  { value: "pve", label: "PvE" },
  { value: HOW_TO_TAB, label: "How To" },
];

const HOW_TO_SECTIONS: { title: string; lines: string[] }[] = [
  {
    title: "Choosing an objective",
    lines: [
      "Each realm runs one RvR objective and one PvE objective at a time, each for up to 12 hours.",
      "Only players who chose the RvR Objective or PvE Objective bonus at realm standing rank 8 may choose them, in their respective category.",
      "When none are running, a player can start one at once. While one runs, players can vote for what follows it. Only you can see your vote, and you can change it until the objective changes.",
      "When an objective ends, the objective with the most votes that is still possible starts and every vote is cleared. If nothing was voted for, the slot waits for a player to start one.",
    ],
  },
  {
    title: "Rewards",
    lines: [
      "Anyone of your realm who takes part is rewarded. You don't need to accept anything.",
      "Each objective pays a share of the full reward, shown beside it. Being sworn to the realm adds 25%.",
      "Whoever started or voted for the objective earns 10% more for taking part, or 25% of its value without taking part.",
      "Each account is rewarded once per objective, on the first of its characters to take part. A character that is offline collects the reward the next time they enter the world.",
    ],
  },
  {
    title: "RvR objectives",
    lines: [
      "Take a keep, retake every keep of your homeland, win Darkness Falls, capture an enemy relic, or bring home one of your own.",
      "You take part by being near the lord when your realm takes a keep that counts, or near the relic when it is mounted.",
      "An RvR objective is won the moment its goal is met, and pays realm points, bounty points, gold and experience.",
      "An objective your realm has already achieved can't be started, and is passed over when votes are counted.",
      "If any character on your account earned realm points for another realm in the last 12 hours, your help doesn't count towards this realm's RvR objective until those 12 hours have passed. You are told how long is left.",
    ],
  },
  {
    title: "PvE objectives",
    lines: [
      "A clear asks you to participate in killing every named of a dungeon or epic zone. Your kills count across all of your characters. Everyone who finishes the list is rewarded when the 12 hours run out.",
      "A kill asks your realm to slay a set of bosses, such as the Princes or Legion. Sharing in any one of those kills is enough, and the objectives ends when the last boss is killed by your realm.",
      "PvE objectives pay gold, experience and a chance at an amplification, acceleration or deceleration pattern for your realm. The chance equals the objective's share of the full reward, and the pattern is rare 25% of the time, or 35% while sworn.",
      "A low level dungeon objective gives those inside 15 minutes' grace. After that, everyone in the dungeon's level is downleveled to it until they leave or the objective ends, and they cannot change their level while inside.",
    ],
  },
];

const CATEGORY_LABEL: Record<RealmObjectiveCategory, string> = {
  rvr: "RvR",
  pve: "PvE",
};

const ROW_GRID =
  "grid grid-cols-[minmax(0,1fr)_64px_104px_92px] items-center gap-[6px]";

const fmtPercent = (fraction: number) => `${Math.round(fraction * 100)}%`;

const fmtTimeLeft = (seconds: number) => {
  const hours = Math.floor(seconds / 3600);
  const minutes = Math.floor((seconds % 3600) / 60);
  return hours > 0 ? `${hours}h ${minutes}m left` : `${minutes}m left`;
};

/**
 * The realm's objectives, one sub-tab per category. Everything shown is for the
 * realm of the character being played, which the server reads off the login.
 */
export default function ObjectivesPanel() {
  const [tab, setTab] = useState<ObjectivesTab>("rvr");

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-[6px] pb-[4px] text-left">
      <BTTabsN
        bare
        className="standing-realm-tabs shrink-0"
        value={tab}
        onValueChange={(value) => setTab(value as ObjectivesTab)}
        tabs={CATEGORY_TABS}
      />
      {tab === HOW_TO_TAB ? (
        <ObjectivesHowTo />
      ) : (
        <CategoryObjectives key={tab} category={tab} />
      )}
    </div>
  );
}

function ObjectivesHowTo() {
  return (
    <div className="min-h-0 flex-1 overflow-y-auto overflow-x-hidden pr-[2px]">
      <div className="flex flex-col gap-[6px] px-[2px] text-[13px]">
        {HOW_TO_SECTIONS.map((section) => (
          <BTContentWell
            key={section.title}
            surface="embedded"
            className="px-[9px] py-[6px]"
          >
            <div className="ysabeauBold text-sm text-neutral-100">
              {section.title}
            </div>
            <ul className="mt-[3px] list-disc pl-[16px]">
              {section.lines.map((line) => (
                <li key={line} className={`py-[1px] ${mutedText}`}>
                  {line}
                </li>
              ))}
            </ul>
          </BTContentWell>
        ))}
      </div>
    </div>
  );
}

function Notice({ text }: { text: string }) {
  return (
    <div className="flex min-h-0 flex-1 items-center justify-center text-sm text-neutral-400">
      {text}
    </div>
  );
}

function CategoryObjectives({
  category,
}: {
  category: RealmObjectiveCategory;
}) {
  const queryClient = useQueryClient();
  const queryKey = ["realm-objectives", category];
  const [isBusy, setIsBusy] = useState(false);
  const [confirmStart, setConfirmStart] = useState<RealmObjectiveOption | null>(
    null,
  );

  const { data, isLoading, isFetching, refetch } = useQuery({
    queryKey,
    queryFn: () => getRealmObjectives(category),
    refetchInterval: 30000,
  });

  const runAction = async (
    action: () => Promise<RealmObjectiveActionResponse>,
  ) => {
    if (isBusy) return;
    setIsBusy(true);
    try {
      const result = await action();
      if (result?.objectives) {
        queryClient.setQueryData<RealmObjectivesResponse>(queryKey, {
          success: true,
          needsCharacter: false,
          objectives: result.objectives,
        });
      }
      if (result?.success) {
        if (result.message) toast.success(result.message);
      } else {
        toast.error(result?.message || result?.error || "Action failed");
      }
    } catch (error) {
      toast.error(error instanceof Error ? error.message : "Action failed");
    } finally {
      setIsBusy(false);
    }
  };

  if (isLoading) return <Notice text="Reading your realm's orders..." />;
  if (!data?.success) {
    return <Notice text={data?.error ?? "Objectives could not be read."} />;
  }
  if (data.needsCharacter || !data.objectives) {
    return (
      <Notice text="Log into a character to see your realm's objectives." />
    );
  }

  const status: RealmObjectiveStatus = data.objectives;
  if (!status.available) {
    return <Notice text="These objectives are coming soon." />;
  }

  const active = status.active ?? null;
  const canChoose = Boolean(status.canChoose);
  const options = status.options ?? [];
  const reward = status.fullReward;
  const swornBonus = Math.round(((status.swornMultiplier ?? 1) - 1) * 100);
  const sponsorBonus = Math.round(((status.sponsorMultiplier ?? 1) - 1) * 100);
  const absentShare = Math.round((status.absentSponsorShare ?? 0) * 100);
  const categoryLabel = CATEGORY_LABEL[category];
  const targets = active?.targets ?? null;
  const settlesAtExpiry = Boolean(active?.objective.settlesAtExpiry);
  const downlevelLevel = active?.objective.downlevelLevel ?? 0;

  const standingLabel = !active
    ? ""
    : settlesAtExpiry
      ? active.qualified
        ? "Cleared"
        : active.participating
          ? `Clearing ${targets?.filter((target) => target.done).length ?? 0}/${targets?.length ?? 0}`
          : "Not yet taking part"
      : active.participating
        ? "Taking part"
        : "Not yet taking part";

  const standingTooltip = settlesAtExpiry
    ? "Participate in killing every target listed, across any of your characters, to be rewarded when the objective ends. Only the first of your characters to take part is rewarded."
    : active?.participating
      ? "One of your characters has played its part. It is rewarded if the objective is won in time."
      : "Take part to be rewarded when it is won. Only the first of your characters to take part is rewarded.";

  const rewardParts: string[] = [];
  if (reward?.realmPoints)
    rewardParts.push(`${reward.realmPoints.toLocaleString()} RP`);
  if (reward?.bountyPoints)
    rewardParts.push(`${reward.bountyPoints.toLocaleString()} BP`);

  return (
    <>
      <BTContentWell
        surface="embedded"
        className="shrink-0 px-[9px] py-[6px] text-sm"
      >
        {active ? (
          <div className="flex items-start justify-between gap-[10px]">
            <div className="min-w-0">
              <div>
                <span className="ysabeauBold text-neutral-100">
                  {active.objective.name}
                </span>
                <span className={mutedText}>
                  {" "}
                  · {fmtPercent(active.objective.valueFraction)} reward
                </span>
              </div>
              {targets ? (
                <div className="mt-[4px] flex flex-wrap gap-[4px]">
                  {targets.map((target) => (
                    <span
                      key={target.name}
                      className={`bt-border px-[5px] py-[0px] text-[12px] ${
                        target.done
                          ? "bg-cyan-950/30 text-cyan-100"
                          : "bg-black/20 text-neutral-400"
                      }`}
                    >
                      {target.done ? "✓ " : ""}
                      {target.name}
                    </span>
                  ))}
                </div>
              ) : (
                <div className={`mt-[2px] text-[13px] ${mutedText}`}>
                  {active.objective.description}
                </div>
              )}
              {downlevelLevel > 0 && (
                <div className="mt-[4px] text-[13px] text-amber-200">
                  {active.downlevelSecondsLeft
                    ? `Everyone above level ${downlevelLevel} inside is downleveled to level ${downlevelLevel} in ${Math.ceil(active.downlevelSecondsLeft / 60)} minutes.`
                    : `Everyone above level ${downlevelLevel} inside is downleveled to level ${downlevelLevel}.`}
                </div>
              )}
            </div>
            <div className="flex shrink-0 flex-col items-end gap-[4px]">
              <BTChip surface="flat" tone="soft" className="px-[7px] py-[1px]">
                {fmtTimeLeft(active.secondsLeft)}
              </BTChip>
              <BTTooltip tooltip={standingTooltip}>
                <BTChip
                  surface="flat"
                  tone={
                    active.qualified ||
                    (!settlesAtExpiry && active.participating)
                      ? "highlight"
                      : "soft"
                  }
                  className="px-[7px] py-[1px]"
                >
                  {standingLabel}
                </BTChip>
              </BTTooltip>
              {active.sponsoring && (
                <BTTooltip
                  tooltip={`You called for or voted for this objective: ${sponsorBonus}% more if you take part, or ${absentShare}% of its value if you do not.`}
                >
                  <BTChip
                    surface="flat"
                    tone="soft"
                    className="px-[7px] py-[1px]"
                  >
                    Your call
                  </BTChip>
                </BTTooltip>
              )}
            </div>
          </div>
        ) : (
          <div>
            <span className="ysabeauBold text-neutral-100">
              Your realm has no {categoryLabel} objective.
            </span>
            <span className={mutedText}>
              {" "}
              {canChoose
                ? "Start one below and it runs at once."
                : `Anyone holding the ${status.bonusName ?? `${categoryLabel} Objective`} standing bonus may start one.`}
            </span>
          </div>
        )}
      </BTContentWell>

      <div className={`${ROW_GRID} shrink-0 px-[2px] text-[13px]`}>
        <div className={mutedText}>
          {active && canChoose
            ? "Vote for what follows. Only you see your vote."
            : "Objective"}
        </div>
        <div className={mutedText}>Reward</div>
        <div className={mutedText}>Status</div>
        <div />
      </div>

      <div className="min-h-0 flex-1 overflow-y-auto overflow-x-hidden pr-[2px]">
        {options.map((option) => (
          <ObjectiveRow
            key={option.key}
            option={option}
            running={active?.objective.key === option.key}
            voted={status.myVote === option.key}
            canChoose={canChoose}
            hasActive={Boolean(active)}
            busy={isBusy}
            onStart={() => setConfirmStart(option)}
            onVote={() =>
              void runAction(() =>
                voteRealmObjective({ category, objective: option.key }),
              )
            }
          />
        ))}
      </div>

      <div className="mt-[2px] flex shrink-0 items-center justify-between gap-[8px] px-[2px] pb-[2px]">
        <div className="flex min-w-0 flex-wrap items-center gap-x-[6px] text-[13px] text-neutral-400">
          {reward && (
            <>
              <span>
                Full reward:{" "}
                {rewardParts.length > 0 ? `${rewardParts.join(" · ")} ·` : ""}
              </span>
              <DAoCGold price={reward.money} />
              <span>
                · {reward.experienceBubbles} bubbles of XP
                {reward.itemChance > 0
                  ? " · a chance at a common or rare pattern"
                  : ""}
                . Sworn +{swornBonus}%.
              </span>
            </>
          )}
        </div>
        <div className="mr-[30px] shrink-0">
          <BTIconTextButton
            height={28}
            className="w-[108px]"
            icon={<FaSyncAlt className={isFetching ? "animate-spin" : ""} />}
            onClick={() => void refetch()}
          >
            Refresh
          </BTIconTextButton>
        </div>
      </div>

      {confirmStart && (
        <ConfirmOverlay
          title="Start Objective"
          body={`Call your realm to ${confirmStart.name}? It starts at once and stands for ${status.durationHours ?? 12} hours${confirmStart.settlesAtExpiry ? "" : " or until it is won"}, and it cannot be taken back.${confirmStart.downlevelLevel > 0 ? ` Fifteen minutes after it starts, everyone of your realm in the dungeon above level ${confirmStart.downlevelLevel} is downleveled to level ${confirmStart.downlevelLevel}.` : ""}`}
          busy={isBusy}
          onCancel={() => setConfirmStart(null)}
          onConfirm={() => {
            const option = confirmStart;
            setConfirmStart(null);
            void runAction(() =>
              startRealmObjective({ category, objective: option.key }),
            );
          }}
        />
      )}
    </>
  );
}

function ObjectiveRow({
  option,
  running,
  voted,
  canChoose,
  hasActive,
  busy,
  onStart,
  onVote,
}: {
  option: RealmObjectiveOption;
  running: boolean;
  voted: boolean;
  canChoose: boolean;
  hasActive: boolean;
  busy: boolean;
  onStart: () => void;
  onVote: () => void;
}) {
  const statusLabel = running
    ? "Running"
    : voted
      ? "Your vote"
      : !option.possible
        ? "Already held"
        : option.downlevelLevel > 0
          ? `Downlevel to ${option.downlevelLevel}`
          : "";

  return (
    <div className={`${ROW_GRID} mb-[4px] px-[2px]`}>
      <BTTooltip
        tooltip={
          <>
            <div className="ysabeauBold text-neutral-100">{option.name}</div>
            <div className="mt-[2px]">{option.description}</div>
          </>
        }
      >
        <div
          className={`bt-border truncate px-[7px] py-[4px] text-sm ${
            running
              ? "bg-cyan-950/30 text-cyan-100"
              : voted
                ? "bg-[#261706]/90 text-[#f0d58c]"
                : "bg-black/20 text-neutral-100"
          }`}
        >
          {option.name}
        </div>
      </BTTooltip>
      <div className="text-[13px] text-neutral-300">
        {fmtPercent(option.valueFraction)}
      </div>
      <div className={`truncate text-[13px] ${mutedText}`}>{statusLabel}</div>
      <div>
        {canChoose &&
          (hasActive ? (
            <BTTextButton
              fullWidth
              height={24}
              className="!text-[13px]"
              disabled={busy || voted}
              tooltip={
                voted
                  ? "Your vote is on this objective."
                  : "Vote for this to follow the running objective. You may change your vote until the objective changes."
              }
              onClick={onVote}
            >
              Vote
            </BTTextButton>
          ) : (
            <BTTextButton
              fullWidth
              height={24}
              className="!text-[13px]"
              disabled={busy || !option.possible}
              tooltip={
                option.possible
                  ? "Start this objective now."
                  : "Your realm already has what this objective asks for."
              }
              onClick={onStart}
            >
              Start
            </BTTextButton>
          ))}
      </div>
    </div>
  );
}
