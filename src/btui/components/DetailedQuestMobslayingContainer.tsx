import Tooltip from "rc-tooltip";
import { InventoryItem } from "../auctionhouse";
import BoringCheckbox from "./BoringCheckbox";
import { getItemImageUrl2 } from "../../util";
import ItemTooltip from "./ItemTooltip";
import DAoCButton from "./DAoCButton";
import { completeQuest, getMobSlayingGroups, PlayerInfo } from "../api/player";
import { abandonQuestAndSync } from "../abandonedQuests";
import ConfirmDialog from "./ConfirmDialog";
import { useState, useEffect } from "react";
import { Quest, QuestStep } from "../../models/Quest";
import { useQuery } from "@tanstack/react-query";
import { useIconVersion } from "../hooks/useIconVersion";

interface Props {
  quest?: Quest;
  inventoryItems: InventoryItem[];
  allQuests: Quest[];
  refetchQuests: () => void;
  onClickBack: () => void;
  onSelectQuest: (quest: Quest) => void;
  playerInfo?: PlayerInfo;
}
export default function DetailedQuestMobslayingContainer({
  quest,
  inventoryItems,
  allQuests,
  refetchQuests,
  onClickBack,
  onSelectQuest,
  playerInfo,
}: Props) {
  const { iconVersion } = useIconVersion();
  const { data: mobSlayingGroups } = useQuery({
    queryKey: [`mob_slaying_groups`],
    queryFn: async () => {
      console.log("useQuery refetch mobSlayingGroups");
      return getMobSlayingGroups();
    },
    staleTime: 10000,
    enabled: true,
  });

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

  /*
    const handleOptionalRewardSelection = (rewardId: string) => {
        if (selectedOptionalRewards.includes(rewardId)) {
            setSelectedOptionalRewards(prev => prev.filter(id => id !== rewardId));
        } else {
            const maxSelections = quest?.numOptionalRewardsChoice || 0;
            if (selectedOptionalRewards.length < maxSelections) {
                setSelectedOptionalRewards(prev => [...prev, rewardId]);
            }
        }
    };
*/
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

  const getQuestCurrent = (quest: Quest) => {
    return quest.steps[0].current;
  };
  const getQuestMax = (quest: Quest) => {
    return quest.steps[0].max;
  };
  const currentStep = quest?.steps?.find(
    (step) => step.id === quest?.currentStepId,
  );
  return (
    <div className="w-full border border-[#5c3a18]/45 bg-neutral-950 text-left shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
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
            onClick={handleCompleteQuest}
            disabled={!canCompleteQuest}
          >
            Finish Quest
          </DAoCButton>
        ) : null}
        {quest.isFinished ? (
          <div className="ml-auto shrink-0 text-[11px] text-btgold">
            Completed
          </div>
        ) : null}
      </div>
      <div className="custom-scrollbar h-[591px] overflow-y-auto bg-neutral-950/90 px-2 py-2">
        <div className="text-sm">
          Complete Frontiers Mob Slaying Tasks and gain points, these points can
          be exchanged at Thidranki Faste, Caer Benowyc, Bledmeer Faste or Dun
          Crauchon for rewards.
        </div>

        {playerInfo?.frontierMonsterSlayingPoints && (
          <div className="">
            <div className="my-2 font-bold ysabeauBold bg-black px-2 py-1">
              {playerInfo?.frontierMonsterSlayingPoints} Mob Slaying Points
            </div>
          </div>
        )}
        {!quest?.isLocked && (
          <div className="mt-4 border border-neutral-800 bg-black px-2 py-1">
            <div className=" mb-1 font-bold ysabeauBold">Task Progress</div>
            {/*<div className="mb-3 border-b border-neutral-700 border-opacity-80 pb-4">
                        <div className='flex justify-start items-center gap-2' >
                            <div>
                                <div className='text-green-500'>Quest complete, return to Desben in Mularn for your reward.</div>
                            </div>
                        </div>

                    </div>*/}

            {allQuests
              ?.filter((a) => a.category === "Mob Tasks")
              .map((quest: Quest) => {
                //do this in a smarter way...
                let mobType = quest.name.replace("Slay ", "");
                mobType = mobType.substring(0, mobType.length - 1);
                console.log("mobType", mobType);
                const group = mobSlayingGroups?.groups.find(
                  (g) => g.bodyType === mobType,
                );

                const getQuestTextColor = () => {
                  if (!group) return "text-gray-500";

                  return `daoc-${group.conColors[0].toLowerCase()}`;
                };
                return (
                  <div
                    key={quest.id}
                    className={`text-sm flex justify-start items-center gap-1 mb-1  cursor-pointer `}
                    onClick={() => onSelectQuest(quest)}
                  >
                    <div
                      className={`border border-neutral-900 bg-neutral-800 px-1 py-px rounded-md text-xs hover:text-yellow-500 ${
                        getQuestCurrent(quest) > 0 ? "bg-purple-900" : ""
                      }`}
                    >
                      {getQuestCurrent(quest)}/{getQuestMax(quest)}{" "}
                    </div>
                    <div className={`${getQuestTextColor()}`}>{quest.name}</div>
                    {group?.conColors.map((color, index) => (
                      <div
                        key={index}
                        className={`w-[8px] h-[8px] flex-none rounded-full bg-daoc-${color.toLowerCase()}`}
                      ></div>
                    ))}
                  </div>
                );
              })}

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
