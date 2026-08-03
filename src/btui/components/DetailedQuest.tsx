import Tooltip from "rc-tooltip";
import { InventoryItem } from "../auctionhouse";
import BoringCheckbox from "./BoringCheckbox";
import DAoCGold from "./DAoCGold";
import QuestExperienceReward from "./QuestExperienceReward";
import { getItemImageUrl2 } from "../../util";
import ItemTooltip from "./ItemTooltip";
import DAoCButton from "./DAoCButton";
import { completeQuest } from "../api/player";
import { abandonQuestAndSync } from "../abandonedQuests";
import ConfirmDialog from "./ConfirmDialog";
import { useState, useEffect } from "react";
import { Quest, QuestStep } from "../../models/Quest";
import { usePlayerInfo } from "./PlayerInfoProvider";
import QuestStepCount from "./QuestStepCount";
import { useIconVersion } from "../hooks/useIconVersion";
import { HEATMAP_ACTIVE_ICON_FILTER } from "../map/QuestPanel";

interface Props {
  quest?: Quest;
  inventoryItems: InventoryItem[];
  refetchQuests: () => void;
  onClickBack: () => void;
  isHeatmapEnabled?: boolean;
  onToggleHeatmap?: (quest: Quest) => void;
}

export default function DetailedQuest({
  quest,
  inventoryItems,
  refetchQuests,
  onClickBack,
  isHeatmapEnabled,
  onToggleHeatmap,
}: Props) {
  const { playerInfo } = usePlayerInfo();
  const { iconVersion } = useIconVersion();
  const renderStepDescription = (step: QuestStep) => {
    if (true) {
      return (
        <div className="flex justify-start items-center gap-1 flex-wrap w-full leading-none">
          {step.description.split(" ").map((word) => {
            if (word === "{trashloot}") {
              const trashloot = inventoryItems.find((item) => item.isTrash);
              if (trashloot) {
                return (
                  <Tooltip
                    overlayClassName="pop-in pointer-events-none"
                    destroyTooltipOnHide={true}
                    placement="top"
                    trigger={["hover"]}
                    overlay={
                      <ItemTooltip
                        playerLevel={playerInfo ? playerInfo.level : 12}
                        showIcon={false}
                        item={trashloot}
                      />
                    }
                  >
                    <div className="flex justify-start items-center">
                      <div
                        style={{
                          background: getItemImageUrl2(
                            trashloot.model,
                            1,
                            iconVersion,
                          ),
                        }}
                        className="mr-1 rounded-lg cursor-pointer border border-transparent w-[33px] h-[32px]"
                      ></div>
                      <div>{trashloot.name}</div>
                    </div>
                  </Tooltip>
                );
              }
              return <div>you need to find some trash loot</div>;
            }
            return <div>{word}</div>;
          })}
        </div>
      );
    }

    return step.description; /*
    return (
      <div className="flex justify-start items-center gap-1">
        <div>Salvage the </div>
        <div className=''>
          <Tooltip overlayClassName='pop-in pointer-events-none' destroyTooltipOnHide={true} placement="top" trigger={['hover']} overlay={<ItemTooltip playerLevel={12} showIcon={false} item={item} />}>
            <div  className="flex justify-start items-center">
              <div style={{ background: getItemImageUrl2(113, 1) }} className="mr-1 rounded-lg cursor-pointer border border-transparent w-[33px] h-[32px]"></div>
              <div>{item.name}</div>
            </div>
          </Tooltip>
        </div>
        <div>in your inventory</div>
      </div >
    )*/
  };

  const tryAbandonQuest = () => {
    setShowAbandonDialog(true);
  };
  const onAbandonQuest = async () => {
    setShowAbandonDialog(false);
    try {
      await abandonQuestAndSync(quest!.id, refetchQuests);
      onClickBack();
    } catch (error) {
      console.error("[Quest] Failed to abandon quest", error);
    }
  };
  const [showAbandonDialog, setShowAbandonDialog] = useState<boolean>(false);
  const [selectedOptionalRewards, setSelectedOptionalRewards] = useState<
    string[]
  >([]);
  const allStepsComplete = quest?.steps?.every(
    (step: QuestStep) => step.isComplete,
  );

  // Reset selected rewards when quest changes
  useEffect(() => {
    setSelectedOptionalRewards([]);
  }, [quest?.id]);

  const handleOptionalRewardSelection = (rewardId: string) => {
    if (selectedOptionalRewards.includes(rewardId)) {
      setSelectedOptionalRewards((prev) =>
        prev.filter((id) => id !== rewardId),
      );
    } else {
      const maxSelections = quest?.numOptionalRewardsChoice || 0;
      if (selectedOptionalRewards.length < maxSelections) {
        setSelectedOptionalRewards((prev) => [...prev, rewardId]);
      }
    }
  };

  const canCompleteQuest =
    allStepsComplete &&
    (quest?.optionalRewards?.length === 0 ||
      selectedOptionalRewards.length ===
        (quest?.numOptionalRewardsChoice || 0));

  const handleCompleteQuest = async () => {
    if (quest) {
      await completeQuest(quest.id, selectedOptionalRewards);
      console.log(
        "completeQuest called with rewards:",
        selectedOptionalRewards,
      );
      await refetchQuests();
      onClickBack();
    }
  };

  if (!quest) {
    return (
      <div>
        <button onClick={onClickBack}>
          <svg
            xmlns="http://www.w3.org/2000/svg"
            fill="none"
            viewBox="0 0 24 24"
            strokeWidth={1.5}
            stroke="currentColor"
            className="size-6"
          >
            <path
              strokeLinecap="round"
              strokeLinejoin="round"
              d="M15.75 19.5 8.25 12l7.5-7.5"
            />
          </svg>
        </button>

        <div>Quest not found</div>
      </div>
    );
  }

  const currentStep = quest?.steps?.find(
    (step) => step.id === quest?.currentStepId,
  );
  const showAbandonButton =
    quest.finishType === 1 && !allStepsComplete && !quest.isFinished;
  const showHeatmapToggle =
    !!onToggleHeatmap && !!quest.playerHas && !quest.isFinished;
  return (
    <div className="w-full border border-[#4a4540]/45 bg-neutral-950 text-left shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
      {showAbandonDialog && (
        <ConfirmDialog
          title="Abandon Quest"
          text="Are you sure you want to abandon this quest?"
          onCancel={() => setShowAbandonDialog(false)}
          onConfirm={onAbandonQuest}
        />
      )}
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
            {quest?.name}
          </div>
          {quest.recommendedLevel && (
            <div
              className={`text-[13px] leading-none mt-0.5 ${quest.nameColor ?? "text-neutral-500"}`}
            >
              Lvl. {quest.recommendedLevel}
            </div>
          )}
        </div>

        {(showHeatmapToggle || showAbandonButton) && (
          <div className="ml-auto mr-[10px] flex shrink-0 items-center gap-5">
            {showHeatmapToggle && (
              <Tooltip
                overlayClassName="pop-in pointer-events-none"
                destroyTooltipOnHide={true}
                placement="top"
                trigger={["hover"]}
                getTooltipContainer={() => document.body}
                overlay={
                  <div className="px-2 py-1 bg-black text-white">
                    {isHeatmapEnabled
                      ? "Hide this quest's heatmap."
                      : "Show this quest's heatmap on the map. Several quests can be shown at once."}
                  </div>
                }
              >
                <button
                  type="button"
                  onClick={() => onToggleHeatmap!(quest)}
                  className="flex h-[22px] w-[22px] shrink-0 items-center justify-center"
                >
                  <img
                    src="/client/ui/eye.webp"
                    alt="Toggle quest heatmap"
                    draggable={false}
                    className={`h-[22px] w-[22px] object-contain ${
                      isHeatmapEnabled
                        ? HEATMAP_ACTIVE_ICON_FILTER
                        : "opacity-60 hover:opacity-100"
                    }`}
                  />
                </button>
              </Tooltip>
            )}
            {showAbandonButton && (
              <div
                className="cursor-pointer text-[12px] text-red-400 hover:text-red-300"
                onClick={tryAbandonQuest}
              >
                Abandon
              </div>
            )}
          </div>
        )}
        {/*{quest.finishType === 1 && allStepsComplete && !quest.isFinished ? (
          <DAoCButton
            className="ml-auto shrink-0"
            onClick={handleCompleteQuest}
            disabled={!canCompleteQuest}
          >
            Finish Quest
          </DAoCButton>
        ) : null} */}
        {quest.isFinished ? (
          <div className="ml-auto shrink-0 text-[11px] text-btgold">
            Completed
          </div>
        ) : null}
      </div>
      <div className="custom-scrollbar h-[591px] overflow-y-auto bg-neutral-950/90 px-3 py-2">
        {!quest?.isLocked && (
          <div
            className={`mt-2 h-[100px] overflow-y-auto`}
            style={{ textOverflow: "ellipsis" }}
          >
            {quest?.description}
          </div>
        )}
        {quest?.isLocked && (
          <div className="text-red-500">{quest.playerRequirementText}</div>
        )}
        {!quest?.isLocked && (
          <div className="mt-4 border border-neutral-800 bg-black px-2 py-1">
            <div className=" mb-1 font-bold ysabeauBold">
              Current Objective:
              <QuestStepCount quest={quest} />
            </div>
            {/*<div className="mb-3 border-b border-neutral-700 border-opacity-80 pb-4">
                        <div className='flex justify-start items-center gap-2' >
                            <div>
                                <div className='text-green-500'>Quest complete, return to Desben in Mularn for your reward.</div>
                            </div>
                        </div>

                    </div>*/}
            {currentStep && (
              <div className="mb-3 border-b border-neutral-700 border-opacity-80 pb-4">
                <div
                  className={`flex justify-start items-center gap-2 ${
                    currentStep?.id !== quest?.currentStepId &&
                    currentStep?.current < currentStep?.max
                      ? "opacity-20"
                      : ""
                  }`}
                >
                  <BoringCheckbox
                    defaultValue={currentStep?.isComplete}
                    onToggled={() => {}}
                  />
                  <div className="whitespace-nowrap">
                    <div className="mb-2 text-sm">
                      {renderStepDescription(currentStep)}
                    </div>

                    {currentStep?.max > 1 && (
                      <div className="flex justify-start items-center">
                        <div className="w-[200px] bg-black border border-neutral-800 h-[5px] relative">
                          <div
                            className="redbar h-[5px] absolute top-0 left-0"
                            style={{
                              transition: "1s all",
                              width:
                                200 * (currentStep?.current / currentStep?.max),
                            }}
                          ></div>
                        </div>
                        <div className="ml-1 text-sm leading-none relative">
                          <div className="absolute left-0 top-0 alignMiddle">
                            {currentStep?.current}/{currentStep?.max}
                          </div>
                        </div>
                      </div>
                    )}
                  </div>
                </div>
              </div>
            )}
            {!currentStep && <div>Quest Finished</div>}
          </div>
        )}
        {!quest.isFinished && (
          <div className="mt-2 py-1 leading-none">
            <div className="text-purple-200 mb-1 leading-none ysabeauBold">
              REWARDS:
            </div>
            <div className="text-sm leading-none">You will receive:</div>

            <div className="flex flex-col gap-2 mt-2">
              <div className="flex justify-start gap-4">
                {quest.expReward !== undefined ? (
                  <QuestExperienceReward
                    expPercentage={quest.expReward}
                    hideLowExperienceWarning={quest.category === "Introduction"}
                  />
                ) : null}
                <div className="border border-neutral-800 bg-black px-2 py-2 flex justify-end gap-2 items-start">
                  <DAoCGold
                    price={quest.moneyReward || 0}
                    includeText={false}
                  />
                </div>
              </div>

              {/* Final Rewards */}
              {quest.finalRewards && quest.finalRewards.length > 0 && (
                <div className="border border-neutral-800 bg-black px-2 py-2">
                  <div className="ysabeauBold text-purple-200 text-xs mb-2">
                    Final Rewards:
                  </div>
                  <div className="flex flex-wrap gap-2">
                    {quest.finalRewards.map((reward, index) => (
                      <Tooltip
                        key={index}
                        overlayClassName="pop-in pointer-events-none"
                        destroyTooltipOnHide={true}
                        placement="top"
                        trigger={["hover"]}
                        overlay={
                          <ItemTooltip
                            playerLevel={playerInfo ? playerInfo.level : 12}
                            showIcon={false}
                            item={reward}
                          />
                        }
                      >
                        <div className="flex flex-col items-center">
                          <div
                            style={{
                              background: getItemImageUrl2(
                                reward.model,
                                1.5,
                                iconVersion,
                              ),
                            }}
                            className="relative mr-px rounded-lg cursor-pointer border border-neutral-600 w-[48px] h-[48px]"
                          />
                          <div className="text-xs text-center mt-1 max-w-[48px] truncate">
                            {reward.name}
                          </div>
                        </div>
                      </Tooltip>
                    ))}
                  </div>
                </div>
              )}

              {/* Optional Rewards */}
              {quest.optionalRewards && quest.optionalRewards.length > 0 && (
                <div className="border border-neutral-800 bg-black px-2 py-2">
                  <div className="ysabeauBold text-purple-200 text-xs mb-2">
                    Optional Rewards (Choose{" "}
                    {quest.numOptionalRewardsChoice || 0} of{" "}
                    {quest.optionalRewards.length}):
                  </div>
                  <div className="custom-scrollbar grid max-h-[152px] grid-cols-4 gap-2 overflow-y-auto pb-1">
                    {quest.optionalRewards.map((reward, index) => {
                      const isSelected = selectedOptionalRewards.includes(
                        reward.id_nb,
                      );
                      const canSelect =
                        selectedOptionalRewards.length <
                        (quest.numOptionalRewardsChoice || 0);
                      return (
                        <Tooltip
                          key={index}
                          overlayClassName="pop-in pointer-events-none"
                          destroyTooltipOnHide={true}
                          placement="top"
                          trigger={["hover"]}
                          overlay={
                            <ItemTooltip
                              playerLevel={playerInfo ? playerInfo.level : 12}
                              showIcon={false}
                              item={reward}
                            />
                          }
                        >
                          <div
                            className={`flex w-full min-w-0 flex-col items-center cursor-pointer ${
                              isSelected
                                ? "opacity-100"
                                : canSelect
                                  ? "opacity-70 hover:opacity-100"
                                  : "opacity-40"
                            }`}
                            onClick={() =>
                              handleOptionalRewardSelection(reward.id_nb)
                            }
                          >
                            <div
                              style={{
                                background: getItemImageUrl2(
                                  reward.model,
                                  1.5,
                                  iconVersion,
                                ),
                              }}
                              className={`relative rounded-lg w-[48px] h-[48px] border-2 ${
                                isSelected
                                  ? "border-purple-500"
                                  : "border-neutral-600"
                              }`}
                            />
                            <div className="text-xs text-center mt-1 w-full truncate">
                              {reward.name}
                            </div>
                          </div>
                        </Tooltip>
                      );
                    })}
                  </div>
                </div>
              )}

              {(() => {
                // Calculate total town influence rewards across all steps
                const townInfluenceTotals: Record<string, number> = {};
                quest.steps.forEach((step) => {
                  if (
                    step.townInfluenceRewards &&
                    step.townInfluenceRewards.length > 0
                  ) {
                    step.townInfluenceRewards.forEach((reward) => {
                      if (townInfluenceTotals[reward.name]) {
                        townInfluenceTotals[reward.name] += reward.value;
                      } else {
                        townInfluenceTotals[reward.name] = reward.value;
                      }
                    });
                  }
                });

                // Return town influence rewards summary if any exist
                const townNames = Object.keys(townInfluenceTotals);
                return townNames.length > 0 ? (
                  <div className="border border-neutral-800 bg-black px-2 py-1 flex items-center gap-2">
                    <div className="ysabeauBold text-purple-200 text-xs">
                      Town Influence:
                    </div>
                    <div className="flex gap-2 items-center text-sm">
                      {townNames.map((name, index) => (
                        <span key={index}>
                          {name}:{" "}
                          <span className="text-purple-100">
                            +{townInfluenceTotals[name]}
                          </span>
                          {index < townNames.length - 1 ? ", " : ""}
                        </span>
                      ))}
                    </div>
                  </div>
                ) : null;
              })()}

              {quest.finishType === 1 &&
              allStepsComplete &&
              !quest.isFinished ? (
                <div className="flex w-full justify-center items-center">
                  <DAoCButton
                    className="ml-auto"
                    onClick={handleCompleteQuest}
                    disabled={!canCompleteQuest}
                  >
                    Finish Quest
                  </DAoCButton>
                </div>
              ) : null}
            </div>
          </div>
        )}
        {quest.isFinished && (
          <div className="m-auto text-center text-yellow-500 text-2xl">
            Quest Completed
          </div>
        )}
      </div>
    </div>
  );
}
