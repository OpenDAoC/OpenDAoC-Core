import Tooltip from "rc-tooltip";
import { useLocalStorage } from "@uidotdev/usehooks";
import BoringCheckbox from "../components/BoringCheckbox";
import ThidrankiParticipation from "../components/ThidrankiParticipation";
import { QuestCategory } from "../journal";
import { Quest, QuestStep } from "../../models/Quest";
import type { ActivePosting } from "../lfg";

interface QuestPanelProps {
  questCategories: QuestCategory[];
  selectedQuestId: number;
  onSelectQuest: (quest: Quest) => void;
  isFetching: boolean;
  isFetched: boolean;
  refetchQuests: () => void;
  playerInfo: any;
  activeGroupsNeedingPlayers: ActivePosting[];
  zoneExploreProgress: {
    percent: string;
    current: number;
    max: number;
  };
  showAllQuests: boolean;
  setShowAllQuests: (value: boolean) => void;
}

const getOpenSlotCount = (posting: ActivePosting) =>
  Math.max(
    0,
    (posting.neededRoles || []).reduce(
      (count, role) =>
        count +
        Math.max(
          0,
          (role.dbRole?.countNeeded || 0) -
            role.joinRequests.filter((request) => request.isAccepted).length,
        ),
      0,
    ),
  );

const QuestPanel: React.FC<QuestPanelProps> = ({
  questCategories,
  selectedQuestId,
  onSelectQuest,
  isFetching,
  isFetched,
  refetchQuests,
  playerInfo,
  activeGroupsNeedingPlayers,
  zoneExploreProgress,
  showAllQuests,
  setShowAllQuests,
}) => {
  const [expandedCategories, setExpandedCategories] = useLocalStorage<
    Record<string, boolean>
  >("mapQuestPanelExpandedCategories", {});

  const isCategoryExpanded = (categoryName: string) => {
    return expandedCategories?.[categoryName] ?? true;
  };

  const toggleCategory = (categoryName: string) => {
    const currentState = expandedCategories ?? {};
    setExpandedCategories({
      ...currentState,
      [categoryName]: !isCategoryExpanded(categoryName),
    });
  };

  return (
    <div className="bg-neutral-900 border border-black border-opacity-50 rounded-md w-full">
      <div className="w-full flex justify-between items-center px-2 mb-2 bg-black rounded-t-md">
        <Tooltip
          overlayClassName="pop-in pointer-events-none"
          destroyTooltipOnHide={true}
          placement="top"
          trigger={["hover"]}
          overlay={
            <div className="px-2 py-1 bg-black text-white">
              Click to refresh quests
            </div>
          }
        >
          <div
            className="text-center ysabeauBold text-lg px-2 py-1 cursor-pointer"
            onClick={() => refetchQuests()}
          >
            {isFetching ? "Refetching Quests..." : "Quests"}
          </div>
        </Tooltip>
        <button
          onClick={() => setShowAllQuests(!showAllQuests)}
          className={`ml-auto rounded-md text-xs px-2 py-1 ${
            showAllQuests
              ? "bg-neutral-800 border border-yellow-900 text-yellow-300"
              : "text-neutral-400 hover:text-white"
          }`}
        >
          All Quests
        </button>
      </div>
      <div className="text-left max-h-[582px] overflow-y-auto">
        {playerInfo?.zoneId === 299 && (
          <ThidrankiParticipation playerInfo={playerInfo} />
        )}

        {activeGroupsNeedingPlayers.length > 0 && (
          <div className="mb-4">
            <div className="flex w-full items-center justify-between bg-black ysabeauBold border border-neutral-800 px-2 py-1 mb-1 text-base">
              <div className="flex justify-start items-center gap-2">
                <div>Groups Needing Players</div>
              </div>
              <div className="text-xs text-gray-300">
                {activeGroupsNeedingPlayers.length}
              </div>
            </div>
            <div className="pl-4">
              {activeGroupsNeedingPlayers.map((posting) => {
                const openSlotCount = getOpenSlotCount(posting);

                return (
                  <div
                    key={posting.postingId}
                    className="bg-black text-left ysabeauBold w-full border border-neutral-800 px-2 py-1 mb-1 text-sm text-gray-300"
                  >
                    <div className="flex items-center justify-between gap-2">
                      <div className="min-w-0 truncate">
                        {posting.creatorName}'s Group
                      </div>
                      <div className="shrink-0 text-xs text-green-300">
                        Lvl {posting.minLevel}-{posting.maxLevel}
                      </div>
                    </div>
                    <div className="mt-0.5 flex items-center justify-between gap-2 text-xs text-amber-100/70">
                      <span className="min-w-0 truncate">
                        {posting.activityType} - {posting.groupSize}
                      </span>
                      <span className="shrink-0">{openSlotCount} open</span>
                    </div>
                    {posting.objective && (
                      <div className="mt-1 line-clamp-2 text-xs text-neutral-400">
                        {posting.objective}
                      </div>
                    )}
                  </div>
                );
              })}
            </div>
          </div>
        )}

        <button className="flex justify-between items-center bg-black ysabeauBold w-full border border-neutral-800 px-2 py-1 mb-1 text-base flex gap-1 justify-start items-center relative">
          <div
            style={{
              width: `${zoneExploreProgress.percent}`,
              zIndex: 0,
              background:
                "linear-gradient(90deg,rgba(144, 0, 255, 1) 33%, rgba(0, 0, 0, 1) 98%)",
            }}
            className="absolute left-0 top-0 w-full h-full bg-purple-5f00 opacity-50"
          ></div>
          <div
            style={{ zIndex: 1 }}
            className="f left-0 top-0 w-full h-full text-left flex justify-between items-center"
          >
            <div>Explore {playerInfo?.zoneName}</div>

            <div className="flex justify-between items-center gap-1">
              {zoneExploreProgress.percent}
            </div>
          </div>
        </button>

        {questCategories.length === 0 && !isFetching && isFetched && (
          <div className="px-4 text-center text-xl py-32 ">
            {(playerInfo?.level ?? 0) < 5
              ? " You need to reach level 5 to start questing!"
              : "There are no current quests or unlocked-area quests to show right now."}
          </div>
        )}
        {questCategories.map((category) => (
          <div className="mb-4" key={category.name}>
            <button
              onClick={() => toggleCategory(category.name)}
              className={`flex w-full items-center justify-between bg-black ysabeauBold border border-neutral-800 px-2 py-1 mb-1 text-base`}
            >
              <div className="flex justify-start items-center gap-2">
                <span className="text-lg leading-none">
                  {isCategoryExpanded(category.name) ? "-" : "+"}
                </span>
                <div>{category.name}</div>
              </div>
              <div className="flex items-center gap-2">
                {!isCategoryExpanded(category.name) && (
                  <span className="text-xs text-gray-300">
                    {category.quests.length}
                  </span>
                )}
                <div>{category.icon}</div>
              </div>
            </button>
            {isCategoryExpanded(category.name) && (
              <div className="pl-4">
                {category.quests.map((quest) => (
                  <button
                    key={quest.id}
                    className={`${
                      selectedQuestId === quest.id ? "text-yellow-300" : ""
                    } bg-black text-left ysabeauBold w-full border border-neutral-800 px-2 py-1 mb-1 text-sm text-gray-300 flex gap-1 justify-start items-center`}
                    onClick={() => onSelectQuest(quest)}
                  >
                    {(!quest.isLocked && !quest.isComplete) ||
                    quest.isFinished ? (
                      <BoringCheckbox
                        defaultValue={quest.isFinished}
                        showHalfValue={quest.steps.some(
                          (a: QuestStep) => a.current > 0,
                        )}
                        onToggled={() => {}}
                      />
                    ) : null}
                    {quest.isLocked && !quest.isComplete ? (
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={1.5}
                        stroke="rgb(85, 85, 85)"
                        className="size-5"
                      >
                        <path
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          d="M16.5 10.5V6.75a4.5 4.5 0 1 0-9 0v3.75m-.75 11.25h10.5a2.25 2.25 0 0 0 2.25-2.25v-6.75a2.25 2.25 0 0 0-2.25-2.25H6.75a2.25 2.25 0 0 0-2.25 2.25v6.75a2.25 2.25 0 0 0 2.25 2.25Z"
                        />
                      </svg>
                    ) : null}
                    {quest.isComplete && !quest.isFinished && (
                      <div className="w-5 h-5 text-center text-yellow-200  text-2xl relative">
                        <div className="handInAnim">!</div>
                      </div>
                    )}
                    <div
                      className={`ml-1 ${
                        quest.isLocked || !quest.playerHas ? "opacity-30" : ""
                      }`}
                    >
                      {quest.name}{" "}
                      {category.name !== "Introduction" ? (
                        <span className={`${quest.nameColor}`}>
                          (Lvl. {quest.recommendedLevel})
                        </span>
                      ) : null}
                    </div>
                  </button>
                ))}
              </div>
            )}
          </div>
        ))}
      </div>
    </div>
  );
};

export default QuestPanel;
