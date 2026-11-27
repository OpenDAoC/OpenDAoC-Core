import { useEffect, useState } from "react";
import { FrontierXpBonus, ParticipationInfo, PlayerInfo } from "../api/player";
import { useInterval } from "../../hooks/useInterval";
import { BTTooltip } from "../design-system";

interface Props {
  playerInfo: PlayerInfo;
}

// Participation countdown component
interface ParticipationCountdownProps {
  currentGameLoopTime: number;
  nextTick: number;
  intervalSeconds: number;
}

const ParticipationCountdown: React.FC<ParticipationCountdownProps> = ({
  currentGameLoopTime,
  nextTick,
  intervalSeconds,
}) => {
  const [timeLeft, setTimeLeft] = useState<number>(0);
  const [baseTime, setBaseTime] = useState<number>(0);
  const [startTime, setStartTime] = useState<number>(0);

  // Initialize the countdown when props change
  useEffect(() => {
    const initialDiff = nextTick - currentGameLoopTime;
    const initialSeconds = Math.max(0, Math.floor(initialDiff / 1000));
    const now = Date.now();

    setTimeLeft(initialSeconds);
    setBaseTime(initialSeconds);
    setStartTime(now);
  }, [currentGameLoopTime, nextTick]);

  // Use the useInterval hook for the countdown logic
  useInterval(() => {
    const currentTime = Date.now();
    const elapsedSeconds = Math.floor((currentTime - startTime) / 1000);
    let newTimeLeft = Math.max(0, baseTime - elapsedSeconds);

    // The server pays and starts a new interval when the timer runs out.
    if (newTimeLeft === 0) {
      setBaseTime(intervalSeconds);
      setStartTime(currentTime);
      newTimeLeft = intervalSeconds;
    }

    setTimeLeft(newTimeLeft);
  }, 1000);

  const formatTime = (seconds: number): string => {
    const minutes = Math.floor(seconds / 60);
    const remainingSeconds = seconds % 60;
    return `${minutes.toString().padStart(2, "0")}:${remainingSeconds
      .toString()
      .padStart(2, "0")}`;
  };

  return (
    <BTTooltip tooltip="Until your next participation reward">
      <span className="ysabeauBold text-[13px] leading-none tabular-nums text-neutral-300">
        {formatTime(timeLeft)}
      </span>
    </BTTooltip>
  );
};

const REWARD_LOOKS: Record<string, { icon: string; label: string }> = {
  player: { icon: "icon-sword", label: "Player kill" },
  death: { icon: "icon-skull", label: "Death" },
  guard: { icon: "icon-helmet", label: "Guard kill" },
  lord: { icon: "icon-helmet", label: "Lord kill" },
};

/** Older servers only send the Thidranki fields; these are its real base points. */
function getParticipation(playerInfo: PlayerInfo): ParticipationInfo | null {
  if (playerInfo?.participation) return playerInfo.participation;
  if (playerInfo?.zoneId !== 299) return null;
  return {
    kind: "thidranki",
    effort: playerInfo.thidParticipationEffort || 0,
    nextTick: playerInfo.thidParticipationNextTick || 0,
    intervalMs: 300_000,
    rewards: [
      { key: "player", points: 10 },
      { key: "death", points: 35 },
      { key: "guard", points: 5 },
    ],
  };
}

export default function ParticipationPanel({ playerInfo }: Props) {
  const participation = getParticipation(playerInfo);
  if (!participation) return null;

  const effort = Math.max(0, Math.min(100, participation.effort || 0));
  const rewards = participation.rewards.filter((r) => REWARD_LOOKS[r.key]);
  const xpBonus =
    participation.kind === "frontier" &&
    (participation.xpBonus?.percent ?? 0) > 0
      ? participation.xpBonus!
      : null;

  return (
    <div className="border-b border-neutral-800">
      <div className="flex h-[27px] items-center justify-between bg-neutral-900/80 px-2">
        <span className="ysabeauBold text-[13px] leading-none text-btgold">
          Participation
        </span>
        <ParticipationCountdown
          currentGameLoopTime={playerInfo?.currentGameLoopTime || 0}
          nextTick={participation.nextTick || 0}
          intervalSeconds={Math.max(
            1,
            Math.round((participation.intervalMs || 300_000) / 1000),
          )}
        />
      </div>

      <div className="px-3 pb-2.5 pt-2">
        <div className="flex items-center gap-2">
          <div className="h-[6px] flex-1 overflow-hidden rounded-full bg-neutral-800 shadow-[inset_0_1px_1px_rgba(0,0,0,0.6)]">
            <div
              className="redbar trans h-full rounded-full"
              style={{ width: effort + "%" }}
            />
          </div>
          <span className="ysabeauBold w-7 text-right text-[13px] leading-none tabular-nums text-[#E7C888]">
            {effort}
          </span>
        </div>

        <div className="mt-2 flex items-center justify-between gap-2">
          {rewards.map((reward) => {
            const look = REWARD_LOOKS[reward.key];
            return (
              <div
                key={reward.key}
                className="flex min-w-0 items-center gap-1 text-[12px] leading-none text-neutral-400"
              >
                <span className="relative h-[18px] w-[18px] shrink-0 overflow-hidden">
                  <span
                    className={`${look.icon} absolute left-0 top-0 !m-0 origin-top-left scale-[0.5]`}
                  />
                </span>
                <span className="truncate">{look.label}</span>
                <span className="ysabeauBold text-[#E7C888]">
                  +{reward.points}
                </span>
              </div>
            );
          })}
        </div>

        {xpBonus && <XpBonusRow bonus={xpBonus} />}
      </div>
    </div>
  );
}

function XpBonusRow({ bonus }: { bonus: FrontierXpBonus }) {
  const parts: string[] = [];
  if (bonus.ratePercent > 0) parts.push(`+${bonus.ratePercent}% frontier rate`);
  if (bonus.zonePercent > 0) parts.push(`+${bonus.zonePercent}% zone bonus`);
  if (bonus.enemyRealmPercent > 0) parts.push(`+${bonus.enemyRealmPercent}% enemy realm`);
  if (bonus.keepPercent > 0) parts.push(`+${bonus.keepPercent}% keep`);

  return (
    <BTTooltip
      tooltip={
        <div className="max-w-[220px] text-[12px] leading-snug">
          <div>
            Monster kills here give {bonus.percent}% more experience than in the
            realm's PvE zones.
          </div>
          {parts.length > 0 && (
            <div className="mt-1 text-neutral-400">{parts.join(", ")}</div>
          )}
        </div>
      }
    >
      <div className="mt-2 flex items-center justify-between border-t border-neutral-800 pt-2 text-[12px] leading-none">
        <span className="text-neutral-400">Frontiers Experience Bonus</span>
        <span className="ysabeauBold text-[13px] text-[#E7C888]">
          +{bonus.percent}% XP
        </span>
      </div>
    </BTTooltip>
  );
}
