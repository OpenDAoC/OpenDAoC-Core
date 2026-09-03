import ExperienceBar from "./ExperienceBar";

interface Props {
  expPercentage: number;
  hideLowExperienceWarning?: boolean;
}

const LOW_EXPERIENCE_LEVEL_THRESHOLD = 1;

export const isVeryLowQuestExperienceReward = (expPercentage?: number) =>
  typeof expPercentage === "number" &&
  expPercentage < LOW_EXPERIENCE_LEVEL_THRESHOLD;

export default function QuestExperienceReward({
  expPercentage,
  hideLowExperienceWarning = false,
}: Props) {
  const showLowExperienceWarning =
    !hideLowExperienceWarning && isVeryLowQuestExperienceReward(expPercentage);

  return (
    <div className="flex w-[254px] flex-col gap-1">
      <div className="flex items-start justify-end gap-2 border border-neutral-800 bg-black px-2 py-2">
        <ExperienceBar expPercentage={expPercentage} />
        <div className="ysabeauBold">XP</div>
      </div>
      {showLowExperienceWarning && (
        <div className="border border-red-900/70 bg-red-950/45 px-2 py-1 text-[12px] leading-[14px] text-red-300">
          Tip: This quest will give very little experience and is not worth
          doing.
        </div>
      )}
    </div>
  );
}
