import Tooltip from "rc-tooltip";
import { InventoryItem } from "../auctionhouse";
import BoringCheckbox from "./BoringCheckbox";
import DAoCGold from "./DAoCGold";
import ExperienceBar from "./ExperienceBar";
import { getItemImageUrl2 } from "../../util";
import ItemTooltip from "./ItemTooltip";
import DAoCButton from "./DAoCButton";
import { abandonQuest, completeQuest } from "../api/player";
import ConfirmDialog from "./ConfirmDialog";
import { useState } from "react";
import { Quest, QuestStep } from "../../models/Quest";



interface Props {
    quest?: Quest;
    inventoryItems: InventoryItem[];
    refetchQuests: () => void;
    onClickBack: () => void;
}

export default function DetailedQuest({ quest, inventoryItems, refetchQuests, onClickBack }: Props) {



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
    const allStepsComplete = quest?.steps?.every((step: QuestStep) => step.isComplete);

   
    if (!quest) {
        return null;
    }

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
                    <DAoCButton className="ml-auto" onClick={() => { completeQuest(quest.id); console.log("completeQuest called"); }}>Complete Quest</DAoCButton>
                ) : null}
                {(quest.isFinished) ? (
                    <div className="ml-auto text-yellow-500">Quest Completed</div>
                ) : null}
            </div>
            <div className="px-2">
                {!quest?.isLocked && (<div className="mt-2">{quest?.description}</div>)}
                {quest?.isLocked && (<div className='text-red-500'>{quest.playerRequirementText}</div>)}
                {(!quest?.isLocked) && (
                    <div className="mt-4 border border-neutral-800 bg-black px-2 py-1">
                        <div className=' mb-1 font-bold ysabeauBold'>OBJECTIVES:</div>
                        {/*<div className="mb-3 border-b border-neutral-700 border-opacity-80 pb-4">
                        <div className='flex justify-start items-center gap-2' >
                            <div>
                                <div className='text-green-500'>Quest complete, return to Desben in Mularn for your reward.</div>
                            </div>
                        </div>

                    </div>*/}
                        {quest?.steps!.map((step: QuestStep, index: number) => (
                            <div key={step.id} className="mb-3 border-b border-neutral-700 border-opacity-80 pb-4">
                                <div className={`flex justify-start items-center gap-2 ${step.id !== quest?.currentStepId && step.current < step.max ? 'opacity-20' : ''}`} key={index}>
                                    <BoringCheckbox defaultValue={step.isComplete} onToggled={() => { }} />
                                    <div className="whitespace-nowrap">

                                        <div className="mb-2 text-sm">{renderStepDescription(step)}</div>
                            
                                        {(step.max > 1) && (
                                            <div className="flex justify-start items-center">
                                                <div className="w-[200px] bg-black border border-neutral-800 h-[5px] relative">
                                                    <div className="bg-gradient-to-r from-fuchsia-600 to-pink-600 h-[5px] absolute top-0 left-0" style={{ transition: "1s all", width: (200 * (step.current / step.max)) }}></div>
                                                </div>
                                                <div className="ml-1 text-sm leading-none relative">
                                                    <div className='absolute left-0 top-0 alignMiddle'>{step.current}/{step.max}</div>
                                                </div>
                                            </div>
                                        )}
                                    </div>
                                </div>

                            </div>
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
                        </div>
                    </div>
                )}
            </div>
        </div>
    )

}
