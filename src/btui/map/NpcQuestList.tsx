import { useEffect } from "react";
import { Quest } from "../../models/Quest";
import QuestStepCount from "../components/QuestStepCount";
import { isCompanionWindow } from "../../http/http";

interface NpcQuestListProps {
  npcName: string;
  quests: Quest[];
  onSelectQuest: (quest: Quest) => void;
  onPreviewQuestHeatmap: (quest: Quest | undefined) => void;
  onClickBack: () => void;
}

const getQuestStatusLabel = (quest: Quest) => {
  if (quest.isFinished) return "Done";
  if (quest.playerHas) return "Accepted";
  return null;
};

const NpcQuestList: React.FC<NpcQuestListProps> = ({
  npcName,
  quests,
  onSelectQuest,
  onPreviewQuestHeatmap,
  onClickBack,
}) => {
  useEffect(
    () => () => onPreviewQuestHeatmap(undefined),
    [onPreviewQuestHeatmap],
  );

  return (
    <div
      className={`w-full ${
        isCompanionWindow ? "" : "border border-[#4a4540]/45"
      } bg-neutral-950 text-left shadow-[0_8px_18px_rgba(0,0,0,0.55)]`}
    >
      <div className="flex h-[34px] items-center gap-2 border-b border-neutral-800 bg-black px-2">
        <button
          onClick={onClickBack}
          className="flex h-[24px] w-[24px] shrink-0 items-center justify-center border border-neutral-700 bg-neutral-950 text-neutral-200 hover:border-neutral-500 hover:bg-neutral-900"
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
              d="M15.75 19.5 8.25 12l7.5-7.5"
            />
          </svg>
        </button>
        <div className="min-w-0 flex-1 leading-none">
          <div className="truncate ysabeauBold text-sm leading-none text-btgold">
            {npcName}
          </div>
        </div>
        <span className="shrink-0 text-[13px] text-neutral-500">
          {quests.length} quests
        </span>
      </div>
      <div className="custom-scrollbar h-[586px] overflow-y-auto bg-neutral-950/90">
        {quests.map((quest) => {
          const statusLabel = getQuestStatusLabel(quest);

          return (
            <button
              key={quest.id}
              type="button"
              onClick={() => onSelectQuest(quest)}
              onMouseEnter={() => onPreviewQuestHeatmap(quest)}
              onMouseLeave={() => onPreviewQuestHeatmap(undefined)}
              className="flex w-full items-center gap-2 border-b border-neutral-900 bg-black/55 px-3 py-2 text-left transition-colors last:border-b-0 hover:bg-neutral-900"
            >
              <span className="min-w-0 flex-1 truncate text-sm text-neutral-300">
                {quest.name}{" "}
                {quest.recommendedLevel != null && (
                  <span className={quest.nameColor}>
                    (Lvl. {quest.recommendedLevel})
                  </span>
                )}
                <QuestStepCount quest={quest} />
              </span>
              {statusLabel && (
                <span className="shrink-0 border border-neutral-700 bg-black px-1.5 py-0.5 text-[13px] uppercase leading-none text-neutral-400">
                  {statusLabel}
                </span>
              )}
            </button>
          );
        })}
      </div>
    </div>
  );
};

export default NpcQuestList;
