import { ReactNode, useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  GiCrossedSwords,
  GiDungeonGate,
  GiExitDoor,
  GiInfo,
  GiSandsOfTime,
  GiWaveCrest,
} from "react-icons/gi";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import {
  getTimeTrialLeaderboard,
  getTimeTrialWindow,
  returnToTimeTrial,
  startTimeTrial,
  TimeTrialGroupMember,
  TimeTrialLeaderboardEntry,
  TimeTrialObjective,
  TimeTrialSummary,
} from "../api/timeTrials";
import {
  BTEmptyState,
  BTTabsN,
  BTTextButton,
  BTTooltip,
} from "../design-system";
import { guildPanelClass, SectionTitle, Stat } from "../guild/ui";
import {
  formatMonsterLevel,
  formatClosesIn,
  formatThreshold,
  formatTimeLimit,
  getMedal,
  Medal,
  medalUnit,
  OBJECTIVE_LABEL,
  RANKED_BY,
} from "./format";

interface Props {
  authStatus: AuthStatus;
}

type Tab = "trials" | "leaderboard" | "how";

const OBJECTIVE_ICON: Record<TimeTrialObjective, ReactNode> = {
  kill_all_mobs: <GiDungeonGate size={22} />,
  kill_count: <GiCrossedSwords size={22} />,
  wave_survival: <GiWaveCrest size={22} />,
};

const MEDAL_STYLE: Record<Medal, { coin: string; text: string }> = {
  Gold: { coin: "bg-[#e6c46f]", text: "text-[#f1d08a]" },
  Silver: { coin: "bg-[#cfccc6]", text: "text-neutral-200" },
  Bronze: { coin: "bg-[#c08a5a]", text: "text-[#d9a77c]" },
  None: { coin: "", text: "text-neutral-500" },
};

const coinClass =
  "inline-flex h-[22px] w-[22px] shrink-0 items-center justify-center rounded-full text-[11px] font-bold text-[#1a1408] shadow-[inset_0_-2px_0_rgba(0,0,0,0.25),inset_0_1px_0_rgba(255,255,255,0.45)]";

const errorText = (error: unknown, fallback: string) =>
  error instanceof Error ? error.message : fallback;

function TimeTrialsWindow({ authStatus }: Props) {
  const queryClient = useQueryClient();
  const [tab, setTab] = useState<Tab>("trials");
  const [selectedId, setSelectedId] = useState("");

  const windowQuery = useQuery({
    queryKey: ["time-trials-window"],
    queryFn: getTimeTrialWindow,
    // Group readiness changes as members move, fight and die.
    refetchInterval: 5000,
    retry: false,
    enabled: authStatus === AuthStatus.Valid,
  });

  const snapshot = windowQuery.data?.success ? windowQuery.data : undefined;
  const trials = snapshot?.trials ?? [];
  const selected =
    trials.find((trial) => trial.definitionId === selectedId) ?? trials[0];

  useEffect(() => {
    if (!selectedId && trials[0]) setSelectedId(trials[0].definitionId);
  }, [selectedId, trials]);

  const leaderboardQuery = useQuery({
    queryKey: ["time-trials-leaderboard", selected?.definitionId],
    queryFn: () => getTimeTrialLeaderboard(selected!.definitionId),
    refetchInterval: 30000,
    retry: false,
    enabled: authStatus === AuthStatus.Valid && Boolean(selected),
  });
  const entries = leaderboardQuery.data?.success
    ? leaderboardQuery.data.entries
    : [];

  // Outcomes show in the window itself: success through the refreshed snapshot (the
  // "ready" banner), failures inline next to the button that caused them.
  const [returnError, setReturnError] = useState("");
  const [startError, setStartError] = useState("");

  const rejoin = useMutation({
    mutationFn: returnToTimeTrial,
    onMutate: () => setReturnError(""),
    onSuccess: (result) => {
      if (!result?.success)
        setReturnError(
          result?.message || "Could not return to the Time Trial.",
        );
      void queryClient.invalidateQueries({ queryKey: ["time-trials-window"] });
    },
    onError: (error) =>
      setReturnError(errorText(error, "Could not return to the Time Trial.")),
  });

  const start = useMutation({
    mutationFn: (definitionId: string) => startTimeTrial(definitionId),
    onMutate: () => setStartError(""),
    onSuccess: (result) => {
      if (!result?.success)
        setStartError(result?.message || "Could not start the Time Trial.");
      void queryClient.invalidateQueries({ queryKey: ["time-trials-window"] });
    },
    onError: (error) =>
      setStartError(errorText(error, "Could not start the Time Trial.")),
  });

  if (windowQuery.isLoading) {
    return (
      <div className="flex h-full w-full items-center justify-center text-neutral-400">
        Loading Time Trials…
      </div>
    );
  }

  if (!snapshot) {
    return (
      <div className="flex h-full w-full items-center justify-center">
        <BTEmptyState className="flex-col gap-1">
          <span className="ysabeauBold text-base text-[#d9b770]">
            Time Trials unavailable
          </span>
          <span>
            {errorText(
              windowQuery.error,
              "The trial guide could not be reached.",
            )}
          </span>
        </BTEmptyState>
      </div>
    );
  }

  return (
    <div className="flex h-full w-full flex-col gap-[10px] px-[10px] pb-[6px] pt-[10px] text-left">
      <header className="flex shrink-0 items-center gap-[14px] px-3 pt-1">
        <div className="flex h-[54px] w-[54px] shrink-0 items-center justify-center border border-[#d9b770]/70 bg-black/60 p-[3px] shadow-[0_0_12px_rgba(217,183,112,0.18)]">
          <div className="flex h-full w-full items-center justify-center border border-[#d9b770]/35 bg-[radial-gradient(circle_at_50%_40%,rgba(155,104,35,0.45),rgba(0,0,0,0.2)_70%)] text-[#f1d08a]">
            <GiSandsOfTime
              size={34}
              className="drop-shadow-[0_1px_2px_rgba(0,0,0,0.9)]"
            />
          </div>
        </div>
        <div className="flex min-w-0 flex-1 flex-col gap-[3px]">
          <div className="ysabeauBold outlineText truncate text-2xl leading-[1.1] text-white">
            Time Trials
          </div>
          <div className="text-sm text-neutral-400">
            Race your group through an instanced dungeon for a place on the
            leaderboard.
          </div>
        </div>
      </header>

      {snapshot.returnable && (
        <div className="mx-3 flex shrink-0 items-center gap-3 border border-[#d9b770]/50 bg-[#9b6823]/15 px-4 py-2">
          <div className="flex min-w-0 flex-1 flex-col">
            <span className="ysabeauBold truncate text-[15px] text-[#f1d08a]">
              {snapshot.returnable.awaitingPortal
                ? `Your Time Trial is ready: ${snapshot.returnable.displayName}`
                : `Your Time Trial is still running: ${snapshot.returnable.displayName}`}
            </span>
            <span className="truncate text-[13px] text-neutral-300">
              {returnError ||
                (snapshot.returnable.canReturn
                  ? "Return to pick up where you left off."
                  : snapshot.returnable.reason)}
            </span>
          </div>
          {!snapshot.returnable.awaitingPortal && (
            <BTTextButton
              className="w-[140px]"
              colorScheme="yellow"
              disabled={!snapshot.returnable.canReturn || rejoin.isPending}
              onClick={() => rejoin.mutate()}
            >
              Return
            </BTTextButton>
          )}
        </div>
      )}

      <div className="flex shrink-0 items-center gap-3 px-3">
        <BTTabsN
          bare
          className="craft-top-tabs"
          value={tab}
          onValueChange={(value) => setTab(value as Tab)}
          tabs={[
            { value: "trials", label: "Trials" },
            { value: "leaderboard", label: "Leaderboard" },
            { value: "how", label: "How it works" },
          ]}
        />
      </div>

      <div className="flex min-h-0 flex-1 gap-[10px]">
        {tab === "how" ? (
          <HowItWorks />
        ) : trials.length === 0 ? (
          <div
            className={`${guildPanelClass} flex flex-1 items-center justify-center`}
          >
            <BTEmptyState className="flex-col gap-1">
              <span className="ysabeauBold text-base text-[#d9b770]">
                No trials open
              </span>
              <span>
                No Time Trials are open to your realm right now. Check back
                later.
              </span>
            </BTEmptyState>
          </div>
        ) : (
          <>
            <TrialList
              trials={trials}
              selectedId={selected?.definitionId}
              onSelect={setSelectedId}
            />
            {tab === "trials" && selected && (
              <TrialDetail
                trial={selected}
                record={entries[0]?.duration}
                group={snapshot.group}
                isLeader={snapshot.viewer.isLeader}
                inTrial={snapshot.viewer.inTrial}
                starting={start.isPending}
                error={startError}
                onEnter={() => start.mutate(selected.definitionId)}
                onLeaderboard={() => setTab("leaderboard")}
              />
            )}
            {tab === "leaderboard" && selected && (
              <Leaderboard
                trial={selected}
                entries={entries}
                loading={leaderboardQuery.isLoading}
                viewerName={snapshot.viewer.name}
              />
            )}
          </>
        )}
      </div>
    </div>
  );
}

function TrialList({
  trials,
  selectedId,
  onSelect,
}: {
  trials: TimeTrialSummary[];
  selectedId?: string;
  onSelect: (id: string) => void;
}) {
  return (
    <aside className={`${guildPanelClass} flex w-[270px] shrink-0 flex-col`}>
      <div className="bt-border-b px-3 pb-2 pt-3">
        <SectionTitle>Available now</SectionTitle>
      </div>
      <div className="min-h-0 flex-1 overflow-y-auto">
        {trials.map((trial) => {
          const on = trial.definitionId === selectedId;
          return (
            <button
              key={trial.definitionId}
              type="button"
              aria-pressed={on}
              onClick={() => onSelect(trial.definitionId)}
              className={`flex w-full items-center gap-[10px] border-b border-neutral-700/35 px-3 py-[10px] text-left ${
                on
                  ? "bg-[#d9b770]/[0.08] shadow-[inset_0_0_0_1px_rgba(217,183,112,0.45)]"
                  : "hover:bg-white/5"
              }`}
            >
              <span
                className={`flex h-[38px] w-[38px] shrink-0 items-center justify-center border bg-black/50 ${
                  on
                    ? "border-[#d9b770]/60 text-[#f1d08a]"
                    : "border-neutral-600/80 text-neutral-400"
                }`}
              >
                {OBJECTIVE_ICON[trial.objectiveType]}
              </span>
              <span className="flex min-w-0 flex-col gap-[2px]">
                <span className="ysabeauBold truncate text-[15px] text-[#f2efe8]">
                  {trial.displayName}
                </span>
                <span className="text-[13px] text-neutral-400">
                  {OBJECTIVE_LABEL[trial.objectiveType]} · {trial.minPlayers}–
                  {trial.maxPlayers} players
                </span>
                {trial.endsAtUtc && (
                  <span className="text-xs text-[#d9a77c]">
                    Closes in {formatClosesIn(trial.endsAtUtc)}
                  </span>
                )}
              </span>
            </button>
          );
        })}
      </div>
      <div className="bt-border-b border-t border-neutral-700/55 px-3 py-[10px] text-[13px] leading-snug text-neutral-500">
        Each attempt runs in an instanced copy of the zone.
      </div>
    </aside>
  );
}

function TrialDetail({
  trial,
  record,
  group,
  isLeader,
  inTrial,
  starting,
  error,
  onEnter,
  onLeaderboard,
}: {
  trial: TimeTrialSummary;
  record?: string;
  group: TimeTrialGroupMember[];
  isLeader: boolean;
  inTrial: boolean;
  starting: boolean;
  /** Why the last Enter trial failed, shown in place of the hint. */
  error?: string;
  onEnter: () => void;
  onLeaderboard: () => void;
}) {
  // The server's group check plus this trial's minimum level.
  const members = group.map((member) =>
    member.ready && member.level < trial.minLevel
      ? { ...member, ready: false, reason: `Needs level ${trial.minLevel}` }
      : member,
  );
  const readyCount = members.filter((member) => member.ready).length;
  const sizeOk =
    members.length >= trial.minPlayers && members.length <= trial.maxPlayers;
  const canEnter =
    isLeader && !inTrial && sizeOk && readyCount === members.length;

  const hint = inTrial
    ? "You are already in a Time Trial."
    : !isLeader
      ? "Only your group leader can take the group in."
      : !sizeOk
        ? `This trial needs ${trial.minPlayers}–${trial.maxPlayers} players; your group has ${members.length}.`
        : readyCount < members.length
          ? "Every member must be alive, out of combat and near you."
          : "Everyone is ready. After you press Enter trial, each of you runs into the Time Trials Portal to go in.";

  return (
    <section className="flex min-w-0 flex-1 flex-col gap-[10px]">
      <div
        className={`${guildPanelClass} flex flex-col gap-3 border-t-2 border-t-[#d9b770]/55 px-4 py-[14px]`}
      >
        <div className="flex items-center gap-[10px]">
          <div className="ysabeauBold outlineText truncate text-2xl text-white">
            {trial.displayName}
          </div>
          <span className="inline-flex h-[20px] shrink-0 items-center border border-[#d9b770]/50 px-2 text-xs text-[#f1d08a]">
            {OBJECTIVE_LABEL[trial.objectiveType]}
          </span>
          <div className="ml-auto flex flex-col items-end">
            <span className="text-xs text-neutral-500">Record</span>
            <span className="ysabeauBold text-lg tabular-nums text-[#f1d08a]">
              {record ?? "—"}
            </span>
          </div>
        </div>
        <div className="text-sm leading-relaxed text-[#cfc6ba]">
          {trial.description}
        </div>
        <div className="grid grid-cols-4 gap-3">
          <Stat label="Group size">
            {trial.minPlayers}–{trial.maxPlayers}
          </Stat>
          <Stat label="Min. level">{trial.minLevel}</Stat>
          <Stat label="Monsters">
            {trial.objectiveType === "wave_survival"
              ? `${trial.waveCount} waves, ${trial.waveInitialMobs} → ${trial.waveFinalMobs}`
              : formatMonsterLevel(trial)}
          </Stat>
          <Stat label="Time limit">{formatTimeLimit(trial)}</Stat>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <span className="mr-1 text-[13px] text-neutral-500">
            Medals by {medalUnit(trial.objectiveType)}
          </span>
          {(["Gold", "Silver", "Bronze"] as const).map((medal) => (
            <div
              key={medal}
              className="flex items-center gap-2 border border-neutral-700/65 bg-white/[0.025] px-[10px] py-[5px]"
            >
              <span className={`${coinClass} ${MEDAL_STYLE[medal].coin}`}>
                {medal[0]}
              </span>
              <span
                className={`text-sm tabular-nums ${MEDAL_STYLE[medal].text}`}
              >
                {formatThreshold(
                  trial,
                  medal === "Gold"
                    ? trial.gold
                    : medal === "Silver"
                      ? trial.silver
                      : trial.bronze,
                )}
              </span>
            </div>
          ))}
        </div>
        {trial.mechanics.length > 0 && (
          <div className="flex flex-wrap items-center gap-[6px]">
            <span className="mr-1 text-[13px] text-neutral-500">
              Special rules
            </span>
            {trial.mechanics.map((mechanic) => (
              <BTTooltip
                key={mechanic.label}
                tooltip={
                  <div className="flex max-w-[300px] flex-col gap-1 text-left">
                    <span className="ysabeauBold text-[#f1d08a]">
                      {mechanic.label}
                    </span>
                    <span className="text-[13px] leading-snug text-neutral-200">
                      {mechanic.description}
                    </span>
                  </div>
                }
              >
                <button
                  type="button"
                  aria-label={`${mechanic.label}: ${mechanic.description}`}
                  className="inline-flex h-[24px] cursor-help items-center gap-[6px] border border-neutral-600/80 bg-black/30 px-2 text-xs text-[#cfc6ba] hover:border-[#d9b770]/60 hover:text-[#f1d08a]"
                >
                  {mechanic.label}
                  <GiInfo size={12} aria-hidden="true" />
                </button>
              </BTTooltip>
            ))}
          </div>
        )}
      </div>

      <div className={`${guildPanelClass} flex min-h-0 flex-1 flex-col`}>
        <div className="bt-border-b flex items-center px-4 pb-2 pt-[10px]">
          <SectionTitle>Your group</SectionTitle>
          <span className="ml-auto text-[13px] text-neutral-400">
            {readyCount} of {members.length} ready
          </span>
        </div>
        <div className="min-h-0 flex-1 overflow-y-auto">
          {members.map((member) => (
            <div
              key={member.name}
              className="grid h-[32px] grid-cols-[16px_1.4fr_44px_1.2fr_1.6fr] items-center gap-[10px] border-b border-neutral-700/35 px-4 text-sm"
            >
              <span
                aria-hidden="true"
                className={`inline-block h-[8px] w-[8px] rounded-full ${member.ready ? "bg-green-400" : "bg-neutral-500"}`}
              />
              <span className="ysabeauBold truncate text-[#f2efe8]">
                {member.name}
                {member.isLeader && (
                  <span className="text-neutral-500"> (leader)</span>
                )}
              </span>
              <span className="text-[#cfc6ba]">{member.level}</span>
              <span className="truncate text-neutral-400">
                {member.className}
              </span>
              <span
                className={`truncate text-[13px] ${member.ready ? "text-green-300" : "text-[#fbbf77]"}`}
              >
                {member.ready ? "Ready" : member.reason}
              </span>
            </div>
          ))}
        </div>
        <div className="flex items-center gap-3 border-t border-neutral-700/55 px-4 py-[10px]">
          <div
            className={`flex-1 text-[13px] leading-snug ${error ? "text-[#fbbf77]" : "text-neutral-400"}`}
          >
            {error || hint}
          </div>
          <BTTextButton onClick={onLeaderboard}>View leaderboard</BTTextButton>
          <BTTextButton
            className="w-[160px]"
            colorScheme="yellow"
            height={36}
            disabled={!canEnter || starting}
            onClick={onEnter}
          >
            <span className="flex items-center justify-center gap-2">
              <GiExitDoor size={17} />
              {starting ? "Entering…" : "Enter trial"}
            </span>
          </BTTextButton>
        </div>
      </div>
    </section>
  );
}

function Leaderboard({
  trial,
  entries,
  loading,
  viewerName,
}: {
  trial: TimeTrialSummary;
  entries: TimeTrialLeaderboardEntry[];
  loading: boolean;
  viewerName: string;
}) {
  const wave = trial.objectiveType === "wave_survival";
  const columns = "grid-cols-[40px_2.6fr_1fr_64px_64px_80px]";
  return (
    <section className="flex min-w-0 flex-1 flex-col gap-2">
      <div className="flex items-center px-1">
        <SectionTitle>{trial.displayName}</SectionTitle>
        <span className="ml-auto text-[13px] text-neutral-500">
          Ranked by {RANKED_BY[trial.objectiveType]}
        </span>
      </div>
      <div className={`${guildPanelClass} flex min-h-0 flex-1 flex-col`}>
        <div
          className={`bt-border-b grid h-[30px] shrink-0 items-center gap-[10px] px-[10px] text-[13px] text-neutral-500 ${columns}`}
        >
          <span>#</span>
          <span>Group</span>
          <span>Time</span>
          <span>Kills</span>
          <span>{wave ? "Waves" : ""}</span>
          <span>Medal</span>
        </div>
        <div className="min-h-0 flex-1 overflow-y-auto">
          {entries.map((entry, index) => {
            const medal = getMedal(trial, entry);
            const mine =
              entry.participantNames.includes(viewerName) ||
              entry.leaderName === viewerName;
            const others = entry.participantNames.filter(
              (name) => name !== entry.leaderName,
            );
            return (
              <div
                key={entry.runId}
                className={`grid min-h-[40px] items-center gap-[10px] border-b border-neutral-700/35 px-[10px] text-sm hover:bg-white/[0.03] ${columns} ${
                  mine
                    ? "bg-[#d9b770]/[0.07] shadow-[inset_2px_0_0_#d9b770]"
                    : ""
                }`}
              >
                <span
                  className={
                    index < 3
                      ? `${coinClass} ${[MEDAL_STYLE.Gold, MEDAL_STYLE.Silver, MEDAL_STYLE.Bronze][index].coin}`
                      : "pl-[6px] text-neutral-400"
                  }
                >
                  {entry.rank}
                </span>
                <span className="flex min-w-0 flex-col py-1">
                  <span className="ysabeauBold truncate text-[#f2efe8]">
                    {entry.leaderName}
                  </span>
                  <span className="truncate text-xs text-neutral-500">
                    {others.length > 0 ? others.join(", ") : "Solo"}
                  </span>
                </span>
                <span className="font-semibold tabular-nums text-neutral-100">
                  {entry.duration}
                  {entry.forfeitedMobs > 0 && (
                    <span className="block text-[11px] font-normal text-[#fbbf77]">
                      {entry.forfeitedMobs} missed
                    </span>
                  )}
                </span>
                <span className="text-[#cfc6ba]">{entry.killedMobs}</span>
                <span className="text-[#cfc6ba]">
                  {wave ? entry.wavesCompleted : ""}
                </span>
                <span className={MEDAL_STYLE[medal].text}>
                  {medal === "None" ? "—" : medal}
                </span>
              </div>
            );
          })}
          {!loading && entries.length === 0 && (
            <div className="p-8 text-center text-sm text-neutral-400">
              No completed runs yet. Be the first.
            </div>
          )}
        </div>
      </div>
      <div className="px-1 text-xs text-neutral-500">
        Abandoned and GM-assisted runs are not ranked. Each completed attempt is
        its own entry.
      </div>
    </section>
  );
}

const STEPS = [
  "Form a group and gather near the guide. Only the group leader can start.",
  "Choose a trial and press Enter trial, then run into the Time Trials Portal. It takes you into an instanced copy of the zone.",
  "The clock starts when the first of your group arrives. Progress shows in your journal.",
  "Finish the objective to post your time and medal to the leaderboard.",
  "Leaving returns everyone to where they entered.",
];

const COMMANDS: [string, string][] = [
  ["/timetrial", "Trials open to your realm"],
  ["/timetrial lb", "Leaderboard for the current trial"],
  ["/timetrial leave", "Leader returns the group"],
  ["/timetrial finish", "Leader ends a clear early, with a penalty"],
];

const MODES: [TimeTrialObjective, string, string][] = [
  [
    "kill_all_mobs",
    "Slay every objective monster in the dungeon. Fastest time wins.",
    "Can't find the last few? The leader can finish early with a time penalty per missing monster.",
  ],
  [
    "kill_count",
    "Kill as many objective monsters as you can before the clock runs out.",
    "Ranked by kills, then time.",
  ],
  [
    "wave_survival",
    "Hold the arena against growing, stronger waves. Some waves bring a boss.",
    "A full wipe ends the run. Ranked by waves, kills, then time.",
  ],
];

function HowItWorks() {
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-[10px] overflow-y-auto">
      <div className="grid grid-cols-3 gap-[10px]">
        {MODES.map(([objective, body, note]) => (
          <div
            key={objective}
            className={`${guildPanelClass} flex flex-col gap-2 p-[14px]`}
          >
            <div className="flex items-center gap-2 text-[#d9b770]">
              {OBJECTIVE_ICON[objective]}
              <SectionTitle>{OBJECTIVE_LABEL[objective]}</SectionTitle>
            </div>
            <div className="text-sm leading-relaxed text-[#cfc6ba]">{body}</div>
            <div className="text-xs leading-snug text-neutral-500">{note}</div>
          </div>
        ))}
      </div>
      <div className="grid grid-cols-2 gap-[10px]">
        <div className={`${guildPanelClass} flex flex-col gap-[10px] p-[14px]`}>
          <SectionTitle>Running a trial</SectionTitle>
          {STEPS.map((step, index) => (
            <div
              key={step}
              className="flex gap-[10px] text-sm leading-snug text-[#cfc6ba]"
            >
              <span className="flex h-[22px] w-[22px] shrink-0 items-center justify-center border border-[#d9b770]/60 text-xs text-[#f1d08a]">
                {index + 1}
              </span>
              <span>{step}</span>
            </div>
          ))}
        </div>
        <div className={`${guildPanelClass} flex flex-col gap-2 p-[14px]`}>
          <SectionTitle>Good to know</SectionTitle>
          <div className="text-sm leading-relaxed text-[#cfc6ba]">
            Trial monsters drop no loot and give no experience.
          </div>
          <div className="text-sm leading-relaxed text-[#cfc6ba]">
            Leaving early, the whole group disconnecting, or a server restart
            abandons the run.
          </div>
          <div className="mt-1">
            <SectionTitle>Commands</SectionTitle>
          </div>
          {COMMANDS.map(([command, what]) => (
            <div key={command} className="flex gap-[10px] text-[13px]">
              <span className="w-[130px] shrink-0 text-[#f1d08a]">
                {command}
              </span>
              <span className="text-neutral-400">{what}</span>
            </div>
          ))}
        </div>
      </div>
    </div>
  );
}

export default TimeTrialsWindow;
