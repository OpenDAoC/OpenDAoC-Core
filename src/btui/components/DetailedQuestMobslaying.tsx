import Tooltip from "rc-tooltip";
import { InventoryItem } from "../auctionhouse";
import BoringCheckbox from "./BoringCheckbox";
import DAoCGold from "./DAoCGold";
import ExperienceBar from "./ExperienceBar";
import { getConLevel, getItemImageUrl2, groupByKey } from "../../util";
import ItemTooltip from "./ItemTooltip";
import DAoCButton from "./DAoCButton";
import { abandonQuest, completeQuest, getMobSlayingGroups, PlayerInfo } from "../api/player";
import ConfirmDialog from "./ConfirmDialog";
import { useState, useEffect, useMemo } from "react";
import { MapMarker, Quest, QuestStep } from "../../models/Quest";
import { useQuery } from "@tanstack/react-query";
import { MapZone } from "../../models/MapZone";



interface Props {
    quest?: Quest;
    inventoryItems: InventoryItem[];
    allQuests: Quest[];
    allZones: MapZone[];
    refetchQuests: () => void;
    onClickBack: () => void;
    onSelectQuest: (quest: Quest) => void;
    playerInfo?: PlayerInfo;
    questMapMarkers: MapMarker[];
    setOverrideMapZone: (zone: MapZone) => void;
}
export default function DetailedQuestMobslaying({ quest, inventoryItems, allQuests, allZones, refetchQuests, onClickBack, onSelectQuest, setOverrideMapZone, questMapMarkers, playerInfo }: Props) {


    const mapMarkersByZone = useMemo(() => {



        const groups = groupByKey(questMapMarkers, "zoneId");
        const keys = Object.keys(groups);
        const items: { zone: MapZone, markers: MapMarker[] }[] = [];
        for (let key of keys) {
            const markers = groups[key];
            const zone = allZones.find(zone => zone.ZoneID === parseInt(key));
            if (zone) {
                items.push({ zone, markers });
            }
        }

        return items;
    }, [questMapMarkers, quest]);

    const renderStepDescription = (step: QuestStep) => {

        if (true) {

            return (
                <div className="flex justify-start items-center gap-1 flex-wrap w-full leading-none">
                    {step.description.split(' ').map((word) => {
                        if (word === "{trashloot}") {

                            const trashloot = inventoryItems.find(item => item.isTrash);
                            if (trashloot) {
                                return (
                                    <Tooltip overlayClassName='pop-in pointer-events-none' destroyTooltipOnHide={true} placement="top" trigger={['hover']} overlay={<ItemTooltip playerLevel={12} showIcon={false} item={trashloot} />}>
                                        <div className="flex justify-start items-center">
                                            <div style={{ background: getItemImageUrl2(trashloot.model, 1) }} className="mr-1 rounded-lg cursor-pointer border border-transparent w-[33px] h-[32px]"></div>
                                            <div>{trashloot.name}</div>
                                        </div>
                                    </Tooltip>
                                )
                            }
                            return <div>you need to find some trash loot</div>
                        }
                        return <div>{word}</div>;
                    })}
                </div>
            )

        }

        return step.description;/*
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
    }

    const tryAbandonQuest = () => {
        setShowAbandonDialog(true);
    }
    const onAbandonQuest = async () => {
        setShowAbandonDialog(false);
        await abandonQuest(quest!.id);
        await refetchQuests();
    }
    const [showAbandonDialog, setShowAbandonDialog] = useState<boolean>(false);
    const [selectedOptionalRewards, setSelectedOptionalRewards] = useState<string[]>([]);
    const allStepsComplete = quest?.steps?.every((step: QuestStep) => step.isComplete);

    // Reset selected rewards when quest changes
    useEffect(() => {
        setSelectedOptionalRewards([]);
    }, [quest?.id]);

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

    const canCompleteQuest = allStepsComplete &&
        (quest?.optionalRewards?.length === 0 ||
            selectedOptionalRewards.length === (quest?.numOptionalRewardsChoice || 0));

    const handleCompleteQuest = async () => {
        if (quest) {
            await completeQuest(quest.id, selectedOptionalRewards);
            console.log("completeQuest called with rewards:", selectedOptionalRewards);
            await refetchQuests();
        }
    };


    if (!quest) {
        return (<div>
            <button onClick={onClickBack}>
                <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="size-6">
                    <path strokeLinecap="round" strokeLinejoin="round" d="M15.75 19.5 8.25 12l7.5-7.5" />
                </svg>

            </button>

            <div>Quest not found</div>
        </div>)
    }

    const getQuestCurrent = (quest: Quest) => {
        return quest.steps[0].current;;
    }
    const getQuestMax = (quest: Quest) => {
        return quest.steps[0].max;;
    }
    const currentStep = quest?.steps?.find(step => step.id === quest?.currentStepId);

    let mobType = quest.name.replace("Slay ", "");

    return (
        <div className="bg-neutral-900 rounded-md w-full h-[620px] overflow-y-auto text-left">
            {showAbandonDialog && (<ConfirmDialog title="Abandon Quest" text="Are you sure you want to abandon this quest?" onCancel={() => setShowAbandonDialog(false)} onConfirm={onAbandonQuest} />)}
            <div className='flex justify-start items-center gap-2 bg-black rounded-t-md py-2 pr-2'>
                <button onClick={onClickBack}>
                    <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="size-6">
                        <path strokeLinecap="round" strokeLinejoin="round" d="M15.75 19.5 8.25 12l7.5-7.5" />
                    </svg>

                </button>
                <div className="leading-none">
                    <div className=' mb-px ysabeauBold text-base leading-none '>{quest?.name}</div>

                </div>

                {(quest.finishType === 1 && !allStepsComplete) && !quest.isFinished && (
                    <div className="ml-auto hover:text-red-500 cursor-pointer text-xs" onClick={tryAbandonQuest}>Abandon Quest</div>
                )}
                {(quest.finishType === 1 && allStepsComplete && !quest.isFinished) ? (
                    <DAoCButton
                        className="ml-auto"
                        onClick={handleCompleteQuest}
                        disabled={!canCompleteQuest}
                    >
                        Finish Quest
                    </DAoCButton>
                ) : null}
                {(quest.isFinished) ? (
                    <div className="ml-auto text-yellow-500">Quest Completed</div>
                ) : null}
            </div>
            <div className="px-2">
                {!quest?.isLocked && (<div className={`mt-2 h-[50px] overflow-y-auto`} style={{ textOverflow: 'ellipsis' }}>Find and slay {mobType} in Old Frontiers!</div>)}
                {(getQuestMax(quest) >= 1) && (
                    <div className="flex justify-start items-center my-4">
                        <div className="w-[200px] bg-black border border-neutral-700 h-[15px] relative">
                            <div className="redbar h-[15px] absolute top-0 left-0" style={{ transition: "1s all", width: (200 * (getQuestCurrent(quest) / getQuestMax(quest))) }}></div>
                        </div>
                        <div className="ml-1 text-sm leading-none relative">
                            <div className='absolute left-0 top-0 alignMiddle'>{getQuestCurrent(quest)}/{getQuestMax(quest)}</div>
                        </div>
                    </div>
                )}
                {quest?.isLocked && (<div className='text-red-500'>{quest.playerRequirementText}</div>)}
                {(!quest?.isLocked) && (
                    <div className="mt-4 border border-neutral-800 bg-black px-2 py-1 pb-2">
                        <div className=' mb-1 font-bold ysabeauBold'>{mobType} locations</div>
                        

                        {mapMarkersByZone.length === 0 && (<div>There are no {mobType} monsters in your level range</div>)}

                        {mapMarkersByZone.map((item) => (
                            <button className="w-full text-left text-sm" key={item.zone.ZoneID} onClick={() => setOverrideMapZone(item.zone)}>
                                <div>{item.zone.ZoneName}</div>
                            </button>
                        ))}
                    </div>
                )}
                

                {(!quest.isFinished) && (
                    <div className="mt-2 px-2 py-1 leading-none">
                        <div className='text-purple-200 mb-1 leading-none ysabeauBold'>REWARDS:</div>
                        <div className="text-sm leading-none">You will receive:</div>

                        <div className="flex flex-col gap-2 mt-2">
                            <div className="flex justify-start gap-4">
                                {(quest.expReward && quest.expReward > 0) ? (
                                    <div className="border border-neutral-800 bg-black px-2 py-2 flex justify-end gap-2 items-start">
                                        <ExperienceBar expPercentage={quest.expReward || 0} />
                                        <div className="ysabeauBold">XP</div>
                                    </div>
                                ) : null}
                                <div className="border border-neutral-800 bg-black px-2 py-2 flex justify-end gap-2 items-start">
                                    <DAoCGold price={quest.moneyReward || 0} includeText={false} />
                                </div>
                            </div>

                            {/* Final Rewards */}
                            {quest.finalRewards && quest.finalRewards.length > 0 && (
                                <div className="border border-neutral-800 bg-black px-2 py-2">
                                    <div className="ysabeauBold text-purple-200 text-xs mb-2">Final Rewards:</div>
                                    <div className="flex flex-wrap gap-2">
                                        {quest.finalRewards.map((reward, index) => (
                                            <Tooltip
                                                key={index}
                                                overlayClassName='pop-in pointer-events-none'
                                                destroyTooltipOnHide={true}
                                                placement="top"
                                                trigger={['hover']}
                                                overlay={<ItemTooltip playerLevel={12} showIcon={false} item={reward} />}
                                            >
                                                <div className="flex flex-col items-center">
                                                    <div
                                                        style={{ background: getItemImageUrl2(reward.model, 1.5) }}
                                                        className="relative mr-px rounded-lg cursor-pointer border border-neutral-600 w-[48px] h-[48px]"
                                                    />
                                                    <div className="text-xs text-center mt-1 max-w-[48px] truncate">{reward.name}</div>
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
                                        Optional Rewards (Choose {quest.numOptionalRewardsChoice || 0} of {quest.optionalRewards.length}):
                                    </div>
                                    <div className="flex flex-wrap gap-2">
                                        {quest.optionalRewards.map((reward, index) => {
                                            const isSelected = selectedOptionalRewards.includes(reward.id_nb);
                                            const canSelect = selectedOptionalRewards.length < (quest.numOptionalRewardsChoice || 0);
                                            return (
                                                <Tooltip
                                                    key={index}
                                                    overlayClassName='pop-in pointer-events-none'
                                                    destroyTooltipOnHide={true}
                                                    placement="top"
                                                    trigger={['hover']}
                                                    overlay={<ItemTooltip playerLevel={12} showIcon={false} item={reward} />}
                                                >
                                                    <div
                                                        className={`flex flex-col items-center cursor-pointer ${isSelected ? 'opacity-100' : canSelect ? 'opacity-70 hover:opacity-100' : 'opacity-40'}`}
                                                        onClick={() => handleOptionalRewardSelection(reward.id_nb)}
                                                    >
                                                        <div
                                                            style={{ background: getItemImageUrl2(reward.model, 1.5) }}
                                                            className={`relative mr-px rounded-lg w-[48px] h-[48px] border-2 ${isSelected ? 'border-purple-500' : 'border-neutral-600'
                                                                }`}
                                                        />
                                                        <div className="text-xs text-center mt-1 max-w-[48px] truncate">{reward.name}</div>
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
                                quest.steps.forEach(step => {
                                    if (step.townInfluenceRewards && step.townInfluenceRewards.length > 0) {
                                        step.townInfluenceRewards.forEach(reward => {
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
                                        <div className="ysabeauBold text-purple-200 text-xs">Town Influence:</div>
                                        <div className="flex gap-2 items-center text-sm">
                                            {townNames.map((name, index) => (
                                                <span key={index}>
                                                    {name}: <span className="text-purple-100">+{townInfluenceTotals[name]}</span>
                                                    {index < townNames.length - 1 ? ', ' : ''}
                                                </span>
                                            ))}
                                        </div>
                                    </div>
                                ) : null;
                            })()}

                            {(quest.finishType === 1 && allStepsComplete && !quest.isFinished) ? (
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
                {(quest.isFinished) && (
                    <div className="m-auto text-center text-yellow-500 text-2xl">Quest Completed</div>
                )}
            </div>
        </div>
    )

}
