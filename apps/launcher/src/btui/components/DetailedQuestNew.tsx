import Tooltip from "rc-tooltip";
import { InventoryItem } from "../auctionhouse";
import DAoCGold from "./DAoCGold";
import QuestExperienceReward from "./QuestExperienceReward";
import { getItemImageUrl2 } from "../../util";
import ItemTooltip from "./ItemTooltip";
import DAoCButton from "./DAoCButton";
import { completeQuest } from "../api/player";
import { abandonQuestAndSync } from "../abandonedQuests";
import ConfirmDialog from "./ConfirmDialog";
import { useState } from "react";
import { Quest, QuestStep } from "../../models/Quest";
import { usePlayerInfo } from "./PlayerInfoProvider";
import { useIconVersion } from "../hooks/useIconVersion";
import {
  getQuestStepGroup,
  groupQuestSteps,
  isQuestStepComplete,
} from "../questState";
import QuestShareButtons from "./QuestShareButtons";

interface Props {
  quest?: Quest;
  inventoryItems: InventoryItem[];
  refetchQuests: () => void;
  onClickBack: () => void;
  isGrouped?: boolean;
}

export default function DetailedQuestNew({
  quest,
  inventoryItems,
  refetchQuests,
  onClickBack,
  isGrouped,
}: Props) {
  const { playerInfo } = usePlayerInfo();
  const { iconVersion } = useIconVersion();
  const stepGroups = groupQuestSteps(quest?.steps);
  const currentGroup = getQuestStepGroup(quest, quest?.currentStepId);
  const totalCompleteGroups = stepGroups.filter(
    (group) => group.isComplete,
  ).length;
  const renderStepDescription = (step: QuestStep) => {
    return (
      <div className="flex mb-4 justify-center items-center gap-1 flex-wrap w-full leading-none text-lg">
        {step.description
          .replace("Goal: ", "")
          .split("\\n")
          .map((line, lineIndex) => {
            // Add extra margin for empty lines (representing multiple consecutive newlines)
            const isEmptyLine = line.trim() === "";
            return (
              <div
                key={lineIndex}
                className={`flex justify-center items-center gap-1 flex-wrap w-full ${
                  isEmptyLine ? "mb-4" : ""
                }`}
              >
                {isEmptyLine ? (
                  // Render a non-breaking space for empty lines to ensure they take up space
                  <div>&nbsp;</div>
                ) : (
                  line.split(" ").map((word, wordIndex) => {
                    if (word === "{trashloot}") {
                      const trashloot = inventoryItems.find(
                        (item) => item.isTrash,
                      );
                      if (trashloot) {
                        return (
                          <Tooltip
                            key={wordIndex}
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
                      return (
                        <div key={wordIndex}>
                          you need to find some trash loot
                        </div>
                      );
                    }
                    return <div key={wordIndex}>{word}</div>;
                  })
                )}
              </div>
            );
          })}
      </div>
    ); /*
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
    } catch (error) {
      console.error("[Quest] Failed to abandon quest", error);
    }
  };
  const [showAbandonDialog, setShowAbandonDialog] = useState<boolean>(false);
  const allStepsComplete = quest?.steps?.every((step: QuestStep) =>
    isQuestStepComplete(step),
  );

  if (!quest) {
    return null;
  }

  return (
    <div className="flex h-[627px] max-h-full min-h-0 w-full flex-col border border-[#5c3a18]/45 bg-neutral-950 text-left shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
      {showAbandonDialog && (
        <ConfirmDialog
          title="Abandon Quest"
          text="Are you sure you want to abandon this quest?"
          onCancel={() => setShowAbandonDialog(false)}
          onConfirm={onAbandonQuest}
        />
      )}
      <div className="flex h-[34px] shrink-0 items-center gap-2 border-b border-neutral-800 bg-black px-2">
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
        </div>

        {quest.finishType === 1 && !allStepsComplete && !quest.isFinished && (
          <div
            className="ml-auto mr-[10px] shrink-0 cursor-pointer text-[12px] text-red-400 hover:text-red-300"
            onClick={tryAbandonQuest}
          >
            Abandon
          </div>
        )}
        {quest.finishType === 1 && allStepsComplete && !quest.isFinished ? (
          <DAoCButton
            className="ml-auto shrink-0"
            onClick={() => {
              completeQuest(quest.id);
              console.log("completeQuest called");
            }}
          >
            Complete Quest
          </DAoCButton>
        ) : null}
        {quest.isFinished ? (
          <div className="ml-auto shrink-0 text-[11px] text-btgold">
            Completed
          </div>
        ) : null}
      </div>
      <div className="custom-scrollbar min-h-0 flex-1 overflow-y-auto bg-neutral-950/90">
        {currentGroup && !allStepsComplete && (
          <div>
            <div className="px-2 pt-4">
              <div className="text-center w-full mb-2 ysabeauBold">
                Step {totalCompleteGroups + 1} of {stepGroups.length}
              </div>
              <div
                className={`whitespace-nowrap h-[300px] flex flex-col justify-center items-center ${
                  currentGroup.isComplete ? "opacity-50" : ""
                }`}
              >
                {currentGroup.steps.map((step, index) => (
                  <div
                    key={step.id}
                    className="flex flex-col justify-center items-center w-full"
                  >
                    {index > 0 && (
                      <div className="mb-4 flex w-[240px] items-center gap-2 text-[11px] uppercase tracking-widest text-neutral-500">
                        <span className="h-px flex-1 bg-neutral-800" />
                        or
                        <span className="h-px flex-1 bg-neutral-800" />
                      </div>
                    )}
                    {renderStepDescription(step)}

                    {step.max >= 1 && (
                      <div className="flex justify-start items-center">
                        <div className="w-[200px] bg-black border border-neutral-700 h-[15px] relative">
                          <div
                            className="redbar h-[15px] absolute top-0 left-0"
                            style={{
                              transition: "1s all",
                              width: 200 * Math.min(1, step.current / step.max),
                            }}
                          ></div>
                        </div>
                        <div className="ml-1 text-sm leading-none relative">
                          <div className="absolute left-0 top-0 alignMiddle">
                            {step.current}/{step.max}
                          </div>
                        </div>
                      </div>
                    )}
                  </div>
                ))}
              </div>

              {!quest.isFinished && (
                <div className="mt-2 px-2 py-1 leading-none">
                  <div className="mb-1 flex items-center justify-between gap-2 leading-none">
                    <div className="text-purple-200 leading-none ysabeauBold">
                      QUEST REWARDS:
                    </div>
                    <QuestShareButtons quest={quest} isGrouped={isGrouped} />
                  </div>
                  <div className="text-sm leading-none">You will receive:</div>

                  <div className="flex flex-col gap-2 mt-2">
                    <div className="flex justify-start gap-4">
                      {quest.expReward && quest.expReward > 0 ? (
                        <QuestExperienceReward
                          expPercentage={quest.expReward}
                          hideLowExperienceWarning={
                            quest.category === "Introduction"
                          }
                        />
                      ) : null}
                      <div className="border border-neutral-800 bg-black px-2 py-2 flex justify-end gap-2 items-start">
                        <DAoCGold
                          price={quest.moneyReward || 0}
                          includeText={false}
                        />
                      </div>
                    </div>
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
                  </div>
                </div>
              )}
            </div>
          </div>
        )}

        {allStepsComplete && (
          <div>
            <div className="px-2 pt-4">
              <div className="whitespace-nowrap h-[300px] flex flex-col justify-center items-center">
                <div className="text-center w-full mb-2 ysabeauBold text-yellow-300 text-3xl">
                  Quest Complete
                </div>
                <DAoCButton
                  className="mt-4"
                  onClick={() => {
                    completeQuest(quest.id);
                    console.log("completeQuest called");
                  }}
                >
                  Complete Quest
                </DAoCButton>
              </div>

              {!quest.isFinished && (
                <div className="mt-2 px-2 py-1 leading-none">
                  <div className="mb-1 flex items-center justify-between gap-2 leading-none">
                    <div className="text-purple-200 leading-none ysabeauBold">
                      QUEST REWARDS:
                    </div>
                    <QuestShareButtons quest={quest} isGrouped={isGrouped} />
                  </div>
                  <div className="text-sm leading-none">You will receive:</div>

                  <div className="flex flex-col gap-2 mt-2">
                    <div className="flex justify-start gap-4">
                      {quest.expReward && quest.expReward > 0 ? (
                        <QuestExperienceReward
                          expPercentage={quest.expReward}
                          hideLowExperienceWarning={
                            quest.category === "Introduction"
                          }
                        />
                      ) : null}
                      <div className="border border-neutral-800 bg-black px-2 py-2 flex justify-end gap-2 items-start">
                        <DAoCGold
                          price={quest.moneyReward || 0}
                          includeText={false}
                        />
                      </div>
                    </div>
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
                  </div>
                </div>
              )}
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
