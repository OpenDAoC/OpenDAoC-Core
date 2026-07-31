import Tooltip from "rc-tooltip";
import { useState } from "react";
import { useLocalStorage } from "@uidotdev/usehooks";
import BoringCheckbox from "../components/BoringCheckbox";
import ConfirmDialog from "../components/ConfirmDialog";
import ThidrankiParticipation from "../components/ThidrankiParticipation";
import QuestStepCount from "../components/QuestStepCount";
import { QuestCategory } from "../journal";
import { Quest, QuestStep } from "../../models/Quest";
import { isQuestReadyToFinish } from "../questState";
import { abandonQuestAndSync } from "../abandonedQuests";
import { getConLevel, getItemImageUrl2 } from "../../util";
import { useIconVersion } from "../hooks/useIconVersion";

const TOME_ITEM_MODEL = 499;

// Tints the eye icon to match the red the heatmap draws with.
const HEATMAP_ACTIVE_ICON_FILTER =
  "[filter:brightness(0)_saturate(100%)_invert(45%)_sepia(72%)_saturate(2476%)_hue-rotate(343deg)_brightness(97%)_contrast(96%)]";

interface QuestPanelProps {
  questCategories: QuestCategory[];
  selectedQuestId: number;
  onSelectQuest: (quest: Quest) => void;
  heatmapQuestIds: number[];
  onToggleQuestHeatmap: (quest: Quest) => void;
  onClearQuestHeatmaps: () => void;
  isFetching: boolean;
  isFetched: boolean;
  refetchQuests: () => void;
  playerInfo: any;
  zoneExploreProgress: {
    percent: string;
    current: number;
    max: number;
  };
  onShowMissingExploration: () => void;
  namedTomeProgress: {
    current: number;
    max: number;
    loading: boolean;
    highlighted: boolean;
    status?: "unavailable" | "incomplete" | "ready" | "redeemed";
    tomeName?: string;
    redeemer?: {
      objectId: string;
      name: string;
      zoneId: number;
      zoneName: string;
      x: number;
      y: number;
      z: number;
    } | null;
  };
  onToggleNamedTomeHighlight: () => void;
  showAllQuests: boolean;
  setShowAllQuests: (value: boolean) => void;
}

const QuestPanel: React.FC<QuestPanelProps> = ({
  questCategories,
  selectedQuestId,
  onSelectQuest,
  heatmapQuestIds,
  onToggleQuestHeatmap,
  onClearQuestHeatmaps,
  isFetching,
  isFetched,
  refetchQuests,
  playerInfo,
  zoneExploreProgress,
  onShowMissingExploration,
  namedTomeProgress,
  onToggleNamedTomeHighlight,
  showAllQuests,
  setShowAllQuests,
}) => {
  const { iconVersion } = useIconVersion();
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

  const [questPendingAbandon, setQuestPendingAbandon] = useState<Quest | null>(
    null,
  );
  const [isAbandoning, setIsAbandoning] = useState(false);

  const isActiveQuest = (quest: Quest) =>
    !!quest.playerHas && !quest.isFinished;

  const isHeatmapEnabled = (quest: Quest) => heatmapQuestIds.includes(quest.id);

  // A finished quest that still owes the player a reward choice can only be
  // handed in from the detail view, so the button advertises that instead.
  const isPendingRewardClaim = (quest: Quest) =>
    isQuestReadyToFinish(quest) &&
    (quest.optionalRewards?.length ?? 0) > 0 &&
    (quest.numOptionalRewardsChoice ?? 0) > 0;

  // Grey-con quests award no experience, so abandoning them needs no warning.
  // Without both levels the con is unknown, so treat the quest as rewarding.
  const awardsNoExperience = (quest: Quest) => {
    const playerLevel = playerInfo?.level;
    if (!quest.recommendedLevel || !playerLevel) {
      return false;
    }

    return getConLevel(quest.recommendedLevel, playerLevel) === "daoc-gray";
  };

  const abandonQuests = async (questsToAbandon: Quest[]) => {
    if (isAbandoning || questsToAbandon.length === 0) {
      return;
    }

    setIsAbandoning(true);
    try {
      // One quest the server refuses to drop shouldn't strand the rest.
      for (const quest of questsToAbandon) {
        try {
          await abandonQuestAndSync(quest.id, refetchQuests);
        } catch (error) {
          console.error("[QuestPanel] Failed to abandon quest", {
            questId: quest.id,
            name: quest.name,
            error,
          });
        }
      }
    } finally {
      setIsAbandoning(false);
    }
  };

  const onAbandonQuestClick = (quest: Quest) => {
    if (awardsNoExperience(quest)) {
      void abandonQuests([quest]);
      return;
    }

    setQuestPendingAbandon(quest);
  };

  const confirmAbandonQuest = () => {
    const quest = questPendingAbandon;
    setQuestPendingAbandon(null);
    if (quest) {
      void abandonQuests([quest]);
    }
  };
  const showNamedTomeProgress = Boolean(
    playerInfo?.zoneId && playerInfo?.zoneName,
  );
  const hasNamedTome = namedTomeProgress.max > 0;
  const namedTomePercent = hasNamedTome
    ? `${Math.min(
        100,
        Math.round((namedTomeProgress.current / namedTomeProgress.max) * 100),
      )}%`
    : "0%";
  const tomeName =
    namedTomeProgress.tomeName ??
    `Tome of ${playerInfo?.zoneName || "This Zone"}`;
  const isNamedTomeReady = namedTomeProgress.status === "ready";

  let tomeSubtext = "Kill all named in this zone";
  if (namedTomeProgress.loading) {
    tomeSubtext = "Checking named tome progress";
  } else if (!hasNamedTome || namedTomeProgress.status === "unavailable") {
    tomeSubtext = "No named tome in this zone";
  } else if (namedTomeProgress.status === "redeemed") {
    tomeSubtext = "Redeemed";
  } else if (isNamedTomeReady && namedTomeProgress.redeemer) {
    tomeSubtext = `Claim from ${namedTomeProgress.redeemer.name} in ${namedTomeProgress.redeemer.zoneName}`;
  } else if (namedTomeProgress.highlighted) {
    tomeSubtext = "Unkilled areas highlighted";
  }

  let tomeBadgeLabel = "Named";
  if (!hasNamedTome || namedTomeProgress.status === "unavailable") {
    tomeBadgeLabel = "Tome";
  } else if (namedTomeProgress.status === "redeemed") {
    tomeBadgeLabel = "Done";
  } else if (isNamedTomeReady) {
    tomeBadgeLabel = "Complete";
  }

  return (
    <div className="w-full border border-[#4a4540]/45 bg-neutral-950 text-left shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
      {questPendingAbandon && (
        <ConfirmDialog
          title="Abandon Quest"
          text={`Are you sure you want to abandon ${questPendingAbandon.name}?`}
          onCancel={() => setQuestPendingAbandon(null)}
          onConfirm={confirmAbandonQuest}
        />
      )}
      {/* Header */}
      <div className="flex h-[34px] items-center justify-between border-b border-neutral-800 bg-black px-3">
        <div className="flex min-w-0 items-center gap-2">
          <Tooltip
            overlayClassName="pop-in pointer-events-none"
            destroyTooltipOnHide={true}
            placement="top"
            trigger={["hover"]}
            getTooltipContainer={() => document.body}
            overlay={
              <div className="px-2 py-1 bg-black text-white">
                Click to refresh quests
              </div>
            }
          >
            <button
              className="ysabeauBold text-base text-btgold transition-[filter]"
              onClick={() => refetchQuests()}
            >
              {isFetching ? "Refreshing..." : "Quests"}
            </button>
          </Tooltip>
          {heatmapQuestIds.length > 0 && (
            <button
              type="button"
              onClick={onClearQuestHeatmaps}
              className="shrink-0 border border-red-500/50 px-1.5 py-0.5 text-[12px] leading-none text-red-300 transition-colors hover:border-red-400 hover:text-red-200"
            >
              Clear {heatmapQuestIds.length} Heatmap
              {heatmapQuestIds.length > 1 ? "s" : ""}
            </button>
          )}
        </div>
        <div className="-mr-2 flex items-center gap-1.5 -translate-x-[15px]">
          <span
            className={`text-xs ${showAllQuests ? "text-white" : "text-neutral-500"}`}
          >
            All Quests
          </span>
          <button
            type="button"
            onClick={() => setShowAllQuests(!showAllQuests)}
            className="flex h-[20px] w-[20px] shrink-0 items-center justify-center opacity-60 transition-opacity hover:opacity-100"
          >
            <img
              src={
                showAllQuests
                  ? "/client/checked.webp"
                  : "/client/unchecked.webp"
              }
              alt="Toggle all quests"
              className="h-[16px] w-[16px]"
            />
          </button>
        </div>
      </div>

      {/* Zone explore progress */}
      <div className="relative h-[30px] w-full overflow-hidden border-b border-neutral-800 bg-black">
        <div
          style={{
            width: zoneExploreProgress.percent,
            background:
              zoneExploreProgress.percent === "100%"
                ? "rgba(88,28,135,0.7)"
                : "linear-gradient(to right, rgba(88,28,135,0.7) 0%, rgba(88,28,135,0.7) 65%, rgba(88,28,135,0.0) 100%)",
          }}
          className="absolute inset-y-0 left-0"
        />
        <div className="relative flex h-full items-center justify-between pl-3 pr-1">
          <span className="-translate-y-px text-xs text-neutral-400">
            Explore {playerInfo?.zoneName}
          </span>
          <div className="flex items-center gap-1.5 -translate-x-[15px]">
            <span className="text-xs leading-none text-neutral-500">
              {zoneExploreProgress.percent}
            </span>
            <Tooltip
              overlayClassName="pop-in pointer-events-none"
              destroyTooltipOnHide={true}
              placement="top"
              trigger={["hover"]}
              getTooltipContainer={() => document.body}
              overlay={
                <div className="px-2 py-1 bg-black text-white">
                  Show missing exploration
                </div>
              }
            >
              <button
                type="button"
                onClick={onShowMissingExploration}
                className="flex h-[20px] w-[20px] shrink-0 items-center justify-center opacity-60 transition-opacity hover:opacity-100"
              >
                <img
                  src="/client/magnifying_glass.webp"
                  alt="Show missing"
                  className="h-[18px] w-[18px]"
                />
              </button>
            </Tooltip>
          </div>
        </div>
      </div>

      {showNamedTomeProgress && (
        <div
          className={`relative h-[52px] w-full overflow-hidden border-b text-left transition-colors ${
            namedTomeProgress.highlighted
              ? "border-red-400/70 bg-[#2a0707] shadow-[inset_0_0_16px_rgba(185,28,28,0.55)]"
              : isNamedTomeReady
                ? "border-[#7755b8]/70 bg-[#130c22] shadow-[inset_0_0_18px_rgba(124,58,237,0.2)]"
                : "border-neutral-800 bg-[#090706]"
          }`}
        >
          <div
            style={{
              width: namedTomePercent,
              background:
                hasNamedTome &&
                namedTomeProgress.current >= namedTomeProgress.max
                  ? "linear-gradient(to right, rgba(88,28,135,0.86), rgba(109,40,217,0.64) 68%, rgba(109,40,217,0.16))"
                  : "linear-gradient(to right, rgba(127,29,29,0.86), rgba(202,138,4,0.46) 74%, rgba(202,138,4,0))",
            }}
            className="absolute inset-y-0 left-0"
          />
          <div className="absolute inset-y-0 left-0 w-[3px] bg-red-500/80" />
          {isNamedTomeReady && (
            <div className="absolute inset-0 bg-[linear-gradient(90deg,rgba(12,8,24,0.12)_0%,rgba(12,8,24,0.5)_72%,rgba(12,8,24,0.7)_100%)]" />
          )}
          <div className="relative flex h-full items-center justify-between gap-3 pl-3 pr-1">
            <div className="flex min-w-0 items-center gap-2">
              <div
                className="slot h-[32px] w-[32px] shrink-0 border border-[#6d5740]/65 bg-black/75 shadow-[0_0_8px_rgba(0,0,0,0.65)]"
                style={{
                  background: getItemImageUrl2(TOME_ITEM_MODEL, 1, iconVersion),
                }}
              />
              <div className="min-w-0">
                <div className="ysabeauBold truncate text-[13px] leading-none text-btgold">
                  {tomeName}
                </div>
                {isNamedTomeReady && namedTomeProgress.redeemer ? (
                  <div className="mt-1 min-w-0 leading-none">
                    <div className="truncate text-[11px] text-neutral-200">
                      Claim from{" "}
                      <span className="ysabeauBold text-[12px] text-yellow-100">
                        {namedTomeProgress.redeemer.name}
                      </span>
                    </div>
                    <div className="mt-0.5 truncate text-[10px] text-neutral-300">
                      {namedTomeProgress.redeemer.zoneName}
                    </div>
                  </div>
                ) : (
                  <div className="mt-1 truncate text-[11px] leading-none text-neutral-400">
                    {tomeSubtext}
                  </div>
                )}
              </div>
            </div>
            <div className="flex shrink-0 items-center gap-2 -translate-x-[15px]">
              <div className="text-right">
                <div
                  className={`text-[10px] uppercase leading-none ${
                    isNamedTomeReady ? "text-purple-100" : "text-neutral-500"
                  }`}
                >
                  {tomeBadgeLabel}
                </div>
                <div
                  className={`mt-0.5 text-xs font-semibold leading-none ${
                    isNamedTomeReady ? "text-white" : "text-red-100"
                  }`}
                >
                  {namedTomeProgress.loading
                    ? "..."
                    : hasNamedTome
                      ? `${namedTomeProgress.current}/${namedTomeProgress.max}`
                      : "-"}
                </div>
              </div>
              <Tooltip
                overlayClassName="pop-in pointer-events-none"
                destroyTooltipOnHide={true}
                placement="top"
                trigger={["hover"]}
                getTooltipContainer={() => document.body}
                overlay={
                  <div className="px-2 py-1 bg-black text-white">
                    {hasNamedTome
                      ? "Highlight polygons with unkilled named monsters"
                      : "Named tome progress"}
                  </div>
                }
              >
                <button
                  type="button"
                  onClick={onToggleNamedTomeHighlight}
                  className="flex h-[20px] w-[20px] shrink-0 items-center justify-center opacity-60 transition-opacity hover:opacity-100"
                >
                  <img
                    src={
                      namedTomeProgress.highlighted
                        ? "/client/checked.webp"
                        : "/client/unchecked.webp"
                    }
                    alt="Toggle highlight"
                    className="h-[16px] w-[16px]"
                  />
                </button>
              </Tooltip>
            </div>
          </div>
        </div>
      )}
      {/* Scrollable content */}
      <div
        className={`custom-scrollbar overflow-y-auto bg-neutral-950/90 ${
          showNamedTomeProgress ? "h-[508px]" : "h-[560px]"
        }`}
      >
        {playerInfo?.zoneId === 299 && (
          <ThidrankiParticipation playerInfo={playerInfo} />
        )}

        {/* Empty state */}
        {questCategories.length === 0 && !isFetching && isFetched && (
          <div className="flex h-[140px] items-center justify-center px-4 text-center text-sm text-neutral-400">
            {(playerInfo?.level ?? 0) < 5
              ? "You need to reach level 5 to start questing!"
              : "There are no current quests or unlocked-area quests to show right now."}
          </div>
        )}

        {/* Quest categories */}
        {questCategories.map((category) => {
          const greyActiveQuests = category.quests.filter(
            (quest) => isActiveQuest(quest) && awardsNoExperience(quest),
          );

          return (
            <div
              key={category.name}
              className="border-b border-neutral-800 last:border-b-0"
            >
              <div className="flex h-[27px] w-full items-center bg-neutral-900/80 transition-colors hover:bg-neutral-800/80">
                <button
                  onClick={() => toggleCategory(category.name)}
                  className="flex h-full min-w-0 flex-1 items-center justify-between px-2"
                >
                  <div className="flex items-center gap-2">
                    <span className="flex w-2 translate-y-[-2px] items-center justify-center text-xs text-neutral-500">
                      {isCategoryExpanded(category.name) ? "-" : "+"}
                    </span>
                    <span className="ysabeauBold text-[13px] leading-none text-btgold">
                      {category.name}
                    </span>
                  </div>
                  <div className="flex items-center gap-2">
                    {category.icon && (
                      <span className="text-sm leading-none">
                        {category.icon}
                      </span>
                    )}
                  </div>
                </button>
                {greyActiveQuests.length > 0 && (
                  <Tooltip
                    overlayClassName="pop-in pointer-events-none"
                    destroyTooltipOnHide={true}
                    placement="top"
                    trigger={["hover"]}
                    getTooltipContainer={() => document.body}
                    overlay={
                      <div className="px-2 py-1 bg-black text-white">
                        Abandon all quests that award no experience.
                      </div>
                    }
                  >
                    <button
                      type="button"
                      disabled={isAbandoning}
                      onClick={() => void abandonQuests(greyActiveQuests)}
                      className="mr-2 shrink-0 border border-neutral-700 px-1.5 py-0.5 text-[11px] leading-none text-red-400 transition-colors hover:border-red-500/60 hover:text-red-300 disabled:cursor-not-allowed disabled:opacity-40"
                    >
                      Abandon Grey Quests
                    </button>
                  </Tooltip>
                )}
              </div>
              {isCategoryExpanded(category.name) && (
                <div className="flex flex-col">
                  {category.quests.map((quest) => (
                    <div
                      key={quest.id}
                      className="flex w-full items-center gap-1.5 border-b border-neutral-900 bg-black/55 pr-2 transition-colors last:border-b-0 hover:bg-neutral-900"
                    >
                      <div
                        className={`flex min-h-[34px] min-w-0 flex-1 items-center gap-2 py-1 pl-3 pr-1 text-left text-sm ${
                          selectedQuestId === quest.id
                            ? "text-yellow-300"
                            : "text-neutral-300"
                        } ${
                          quest.isLocked || !quest.playerHas ? "opacity-40" : ""
                        }`}
                      >
                        <span className="relative flex h-5 w-5 shrink-0 items-center justify-center">
                          {isQuestReadyToFinish(quest) ? (
                            <span className="handInAnim text-base leading-none text-yellow-200">
                              !
                            </span>
                          ) : (!quest.isLocked &&
                              !isQuestReadyToFinish(quest)) ||
                            quest.isFinished ? (
                            <BoringCheckbox
                              defaultValue={quest.isFinished}
                              showHalfValue={quest.steps.some(
                                (a: QuestStep) => a.current > 0,
                              )}
                              onToggled={() => {}}
                            />
                          ) : quest.isLocked && !quest.isComplete ? (
                            <svg
                              xmlns="http://www.w3.org/2000/svg"
                              fill="none"
                              viewBox="0 0 24 24"
                              strokeWidth={1.5}
                              stroke="rgb(85,85,85)"
                              className="size-4"
                            >
                              <path
                                strokeLinecap="round"
                                strokeLinejoin="round"
                                d="M16.5 10.5V6.75a4.5 4.5 0 1 0-9 0v3.75m-.75 11.25h10.5a2.25 2.25 0 0 0 2.25-2.25v-6.75a2.25 2.25 0 0 0-2.25-2.25H6.75a2.25 2.25 0 0 0-2.25 2.25v6.75a2.25 2.25 0 0 0 2.25 2.25Z"
                              />
                            </svg>
                          ) : null}
                        </span>
                        <span className="min-w-0 flex-1 truncate">
                          {quest.name}{" "}
                          {category.name !== "Introduction" && (
                            <span className={quest.nameColor}>
                              (Lvl. {quest.recommendedLevel})
                            </span>
                          )}
                          <QuestStepCount quest={quest} />
                        </span>
                      </div>
                      <Tooltip
                        overlayClassName="pop-in pointer-events-none"
                        destroyTooltipOnHide={true}
                        placement="top"
                        trigger={["hover"]}
                        getTooltipContainer={() => document.body}
                        overlay={
                          <div className="px-2 py-1 bg-black text-white">
                            {isHeatmapEnabled(quest)
                              ? "Hide this quest's heatmap."
                              : "Show this quest's heatmap on the map. Several quests can be shown at once."}
                          </div>
                        }
                      >
                        <button
                          type="button"
                          onClick={() => onToggleQuestHeatmap(quest)}
                          className="flex h-[22px] w-[22px] shrink-0 items-center justify-center"
                        >
                          <img
                            src="/client/ui/eye.webp"
                            alt="Toggle quest heatmap"
                            draggable={false}
                            className={`h-[22px] w-[22px] object-contain ${
                              isHeatmapEnabled(quest)
                                ? HEATMAP_ACTIVE_ICON_FILTER
                                : "opacity-60 hover:opacity-100"
                            }`}
                          />
                        </button>
                      </Tooltip>
                      <button
                        type="button"
                        onClick={() => onSelectQuest(quest)}
                        className={`shrink-0 border px-1.5 py-0.5 text-[12px] leading-none transition-colors ${
                          isPendingRewardClaim(quest)
                            ? "border-yellow-400/80 bg-yellow-500/10 text-yellow-200 hover:border-yellow-300 hover:text-yellow-100"
                            : selectedQuestId === quest.id
                              ? "border-yellow-500/70 text-yellow-200 hover:border-yellow-400"
                              : "border-neutral-700 text-neutral-400 hover:border-neutral-500 hover:text-white"
                        }`}
                      >
                        {isPendingRewardClaim(quest) ? "Claim" : "Info"}
                      </button>
                      {!isActiveQuest(quest) && (
                        <span className="h-[22px] w-[22px] shrink-0" />
                      )}
                      {isActiveQuest(quest) && (
                        <Tooltip
                          overlayClassName="pop-in pointer-events-none"
                          destroyTooltipOnHide={true}
                          placement="top"
                          trigger={["hover"]}
                          getTooltipContainer={() => document.body}
                          overlay={
                            <div className="px-2 py-1 bg-black text-white">
                              Abandon this quest.
                            </div>
                          }
                        >
                          <button
                            type="button"
                            disabled={isAbandoning}
                            onClick={() => onAbandonQuestClick(quest)}
                            className="flex h-[22px] w-[22px] shrink-0 items-center justify-center opacity-70 transition-opacity hover:opacity-100 disabled:cursor-not-allowed disabled:opacity-30"
                          >
                            <img
                              src="/client/ui/destroy.webp"
                              alt="Abandon quest"
                              draggable={false}
                              className="h-[18px] w-[18px] shrink-0 object-contain"
                            />
                          </button>
                        </Tooltip>
                      )}
                    </div>
                  ))}
                </div>
              )}
            </div>
          );
        })}
      </div>
    </div>
  );
};

export default QuestPanel;
