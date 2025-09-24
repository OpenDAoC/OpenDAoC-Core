import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import BTUIWindow from "../components/BTUIWindow";
import { JSX, useMemo, useState } from "react";
import BoringCheckbox from "../components/BoringCheckbox";
import { useGetQuests } from "../../hooks/useGetQuests";
import { MessageType } from "../../websockets/MessageType";
import DetailedQuest from "../components/DetailedQuest";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { WindowType } from "../../util";
import { Quest, QuestStep } from "../../models/Quest";

export class QuestCategory {
    name!: string;
    quests!: Quest[];
    icon?: JSX.Element;
}
/*
class Quest {
  name!: string;
  isComplete!: boolean;
  steps!: QuestStep[];
  isLocked?: boolean;

}
class QuestStep {
  text!: string;
  isComplete!: boolean
  showProgressBar?: boolean
}*/
function Journal() {
    const [selectedQuestId, setSelectedQuestId] = useState<number>(-1);
    const { quests, refetchQuests } = useGetQuests();

    console.log("[Journal] Wehave quests", quests);
    /*
  const [questCategories, setQuestCategories] = useState<QuestCategory[]>([{
    name: "Test",
    quests: []
  }]);*/
    const [onlyShowMyQuests, setOnlyShowMyQuests] = useState(false);
    /*
  const visibleCategories = useMemo(() => {

    return questCategories.filter(c => c.quests.some(q => !onlyShowMyQuests || q.playerHas));
  }, [onlyShowMyQuests, questCategories]);*/

    const questCategories = useMemo(() => {
        if (quests) {
            for (let quest of quests) {
                quest.name = quest.name.replace("Introduction to ", "");
                for (let step of quest.steps) {
                    step.description = step.description.replace("Quest Goal: ", "");
                }
            }
            let newCategories: QuestCategory[] = [];
            for (let quest of quests) {
                if (onlyShowMyQuests && !quest.playerHas) continue;

                let category = newCategories.find((c) => c.name === quest.category);
                if (!category) {
                    category = {
                        name: quest.category,
                        quests: [],
                    };
                    newCategories.push(category);
                }
                category.quests.push({ ...quest });
            }
            console.log("[Journal] newCategories", newCategories);

            return newCategories;
        } else {
            return [];
        }
    }, [quests, onlyShowMyQuests]);

    const onWebsocketMessage = (message: any) => {
        console.log(`[Journal] Workaround received new message`, message);
        if (message.payload.Type === MessageType.RefetchQuests) {
            console.log("[Journal] refetching quests");
            refetchQuests().then((_) => {
                console.log("[Journal] Quests successfully refetched!!");
                console.log("[Journal] refetched quests", quests);
                /*
                const selectedId = selectedQuest?.id;
                if (selectedId) {
                  setSelectedQuest(null);
                  const nqu = quests.find(q => q.id === selectedId);
                  if (nqu) {
                    setSelectedQuest(nqu);
                  }
                  console.log("[Journal] successfully reshowed selected quest")
                }*/
            });
        } else if (message.payload.Type == MessageType.UpdateQuestProgress) {
            console.log("[Journal] updating quest progress", message);

            refetchQuests();
            /*
      const { questId, steps, currentStepId } = message.payload.Data;
      const newQuests = [...quests];
      const quest = newQuests.find(q => q.id === questId);
      if (!quest) {
        console.error("[Journal] Could not find quest with id", {
          questId,
          newQuests
        });
        return;
      }
      quest.steps = [...quest.steps];
      quest.currentStepId = currentStepId;
      console.log("[Journal] updatedSteps", steps);

      let isComplete = true;
      for (let step of quest.steps) {
        const updatedStep = steps.find((s: any) => s.stepId === step.id);
        if (!updatedStep) {
          console.error("[Journal] Could not find updatedStep with id", step);
          continue;
        }
        step.current = updatedStep.current;
        console.log(`[Journal] Updating step to ${step.current}`, {
          step, updatedStep
        });
        console.log("[Journal] its now ", step.current, step.max, step.isComplete);
        step.max = updatedStep.target || updatedStep.max;
        step.isComplete = step.current >= step.max;
        if (!step.isComplete) {
          isComplete = false;
        }
      }
      quest.isComplete = isComplete;*/
            /*
      if (selectedQuest?.id === questId) {
        setSelectedQuest(null);
        setSelectedQuest(quest);
      }*/
            /*
      for (let updatedStep of steps) {

        let step = quest.steps.find(s => s.id === stepId);
        if (!step) {
          console.error("[Journal] Could not find step with id", step);
          continue;
        }
        const newCurrent = Number(updatedStep.current);
        step.current = 31;
        step.currenta = newCurrent;
        console.log(`[Journal] Updating step to ${newCurrent}`, {
          step, updatedStep
        });
        console.log("[Journal] its now ", step.current, step.target, step.isComplete);
        step.target = updatedStep.target || updatedStep.max;
        step.isComplete = updatedStep.current >= updatedStep.target;
        step.beenEdited = "yesir";
      }*/
        }
    };

    /*
  const questCategories_old: QuestCategory[] = [
    {
      name: "Introduction",
      icon: (
        <img src="/icon.png" className="w-6 h-6" />
      ),
      quests: [
        {
          name: "Welcome",
          isComplete: true,
          steps: [
            {
              text: "Find Desben",
              isComplete: true,
            },
            {
              text: "Kill 4 Tomte Bastards",
              isComplete: false,
              showProgressBar: true
            },
            {
              text: "Kill Njessi. You need to understand what happens what lorem dipsum happens You need to understand what happens what lorem dipsum happens You need to understand what happens what lorem dipsum happens You need to understand what happens what lorem dipsum happens ",
              isComplete: false,
            }
          ]
        },
        {
          name: "Pick a Craftskill",
          isComplete: false,
          steps: [],
        },
        {
          name: "Enhancing",
          isComplete: false,
          steps: [],
          isLocked: true
        }
      ]
    },
    {
      name: "Journal",
      icon: (
        <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="rgb(185, 185, 185)" className="size-5">
          <path strokeLinecap="round" strokeLinejoin="round" d="M12 6.042A8.967 8.967 0 0 0 6 3.75c-1.052 0-2.062.18-3 .512v14.25A8.987 8.987 0 0 1 6 18c2.305 0 4.408.867 6 2.292m0-14.25a8.966 8.966 0 0 1 6-2.292c1.052 0 2.062.18 3 .512v14.25A8.987 8.987 0 0 0 18 18a8.967 8.967 0 0 0-6 2.292m0-14.25v14.25" />
        </svg>
      ),
      quests: [
        {
          name: "Explore Lough Derg",
          isComplete: true,
          steps: [
            {
              text: "Talk to Desben",
              isComplete: true,
            },
          ]
        },
        {
          name: "Darkness Falls",
          isComplete: true,
          steps: [
            {
              text: "Talk to Desben",
              isComplete: true,
            },
          ]
        },
      ]
    }
  ]*/

    const { inventoryItems } = usePlayerInventory();
    if (questCategories?.length === 0) {
        //return (<div>loading</div>)
    }
    const SIZE = {
        Width: 1000,
        Height: 657,
    };
    return (
        <BTUIWindow
            width={SIZE.Width}
            height={SIZE.Height}
            type={WindowType.Journal}
            onWebsocketMessage={onWebsocketMessage}
            containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
        >
            <div id="mainBTUI">
                <div
                    className={`pl-[10px] pr-[33px]  select-none pt-[35px] select-none  overflow-y-auto  text-white text-base flex flex-col justify-start items-start gap-4`}
                >
                    <button
                        data-tauri-drag-region
                        className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
                    ></button>
                    <button
                        onClick={() => getCurrentWebviewWindow().hide()}
                        className="absolute right-[0px] top-0 w-[30px] h-[30px]"
                    ></button>

                    <div className="flex justify-start items-start gap-2 w-full m-1 mt-2 ysabeau">
                        <div className="bg-neutral-900 h-[570px] border border-neutral-800 rounded-md w-[300px] p-2">
                            <div className="w-full flex justify-between mr-2 mb-2">
                                <div className="text-center ysabeauBold text-lg ">Quests</div>
                                <button
                                    onClick={() => setOnlyShowMyQuests((a) => !a)}
                                    className={`ml-auto   rounded-md text-xs px-2 ${
                                        onlyShowMyQuests
                                            ? "bg-neutral-800 border border-yellow-900"
                                            : ""
                                    }`}
                                >
                                    Only Show My Quests
                                </button>
                            </div>
                            <div className="text-left max-h-[520px] overflow-y-auto">
                                {questCategories.map((category) => (
                                    <div className="mb-4" key={category.name}>
                                        <div
                                            className={`flex justify-between items-center bg-black ysabeauBold w-full border border-neutral-800 px-2 py-1 mb-1 text-base flex gap-1 justify-start items-center`}
                                        >
                                            <div>{category.name}</div>
                                            <div>{category.icon}</div>
                                        </div>
                                        <div className="pl-4">
                                            {category.quests.map((quest) => (
                                                <button
                                                    key={quest.id}
                                                    className={`${
                                                        selectedQuestId === quest.id
                                                            ? "text-yellow-300"
                                                            : ""
                                                    } bg-black text-left ysabeauBold w-full border border-neutral-800 px-2 py-1 mb-1 text-sm text-gray-300 flex gap-1 justify-start items-center`}
                                                    onClick={() => setSelectedQuestId(quest.id)}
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
                                                            quest.isLocked || !quest.playerHas
                                                                ? "opacity-30"
                                                                : ""
                                                        }`}
                                                    >
                                                        {quest.name}{" "}
                                                        {category.name !== "Introduction" ? (
                                                            <span className={`${quest.nameColor}`}>
                                                                ({quest.minLevel}-{quest.maxLevel})
                                                            </span>
                                                        ) : null}
                                                    </div>
                                                </button>
                                            ))}
                                        </div>
                                    </div>
                                ))}
                            </div>
                        </div>
                        {selectedQuestId >= 0 && (
                            <DetailedQuest
                                refetchQuests={refetchQuests}
                                onClickBack={() => {}}
                                quest={quests?.find((a) => a.id === selectedQuestId)}
                                inventoryItems={inventoryItems}
                            />
                        )}
                    </div>
                </div>
            </div>
        </BTUIWindow>
    );
}
export default Journal;
