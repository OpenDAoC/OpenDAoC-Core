import './../shared.css'
import './../components/tooltip.css';
import DAoCButton from '../components/DAoCButton';

import 'react-toastify/dist/ReactToastify.css';
import { getCurrent } from "@tauri-apps/api/window";
import { Link } from 'react-router-dom';
import { openWindow } from '../../websockets/handlers/OpenWindowHandler';
import BTUIWindow from '../components/BTUIWindow';
import DAoCCheckbox from '../components/DAoCCheckbox';
import ExperienceBar from '../components/ExperienceBar';
import DAoCGold from '../components/DAoCGold';
import { useEffect, useState } from 'react';
import BoringCheckbox from '../components/BoringCheckbox';
import { useGetQuests } from '../../hooks/useGetQuests';
import { useClientStore } from '../../store/clientStore';
import { MessageType } from '../../websockets/MessageType';
import { isInExecutable } from '../../http/http';
import { listen } from '@tauri-apps/api/event';

class QuestCategory {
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



  const [selectedQuest, setSelectedQuest] = useState<Quest | null>(null);
  const { questsError, quests, refetchQuests, forceSetQuests } = useGetQuests();


  console.log("Wehave quests", quests);

  const [questCategories, setQuestCategories] = useState<QuestCategory[]>([{
    name: "Test",
    quests: []
  }]);

  useEffect(() => {
    console.log("Quests change, recalc categories");

    for (let quest of quests) {
      quest.name = quest.name.replace("Introduction to ", "");
      for (let step of quest.steps) {

        step.description = step.description.replace("Quest Goal: ", "");
      }
    }
    let newCategories: QuestCategory[] = [];
    for (let quest of quests) {
      let category = newCategories.find(c => c.name === quest.category);
      if (!category) {
        category = {
          name: quest.category,
          quests: []
        };
        newCategories.push(category);
      }
      category.quests.push(quest);
    }

    setQuestCategories(newCategories);

  }, [quests]);

  const messages = useClientStore((state) => state.messages);
  const setMessages = useClientStore((state) => state.setMessages);
  useEffect(() => {

    if (messages.length === 0) return;
    const newMessage = messages[messages.length - 1];
    if (newMessage.payload.Type === MessageType.RefetchQuests) {
      console.log("refetching quests");
      refetchQuests();
    } else if (newMessage.payload.Type == MessageType.UpdateQuestProgress) {
      console.log("updating quest progress", newMessage);

      const { questId, stepId, steps, currentStepId } = newMessage.payload.Data;
      const newQuests = [...quests];
      const quest = newQuests.find(q => q.id === questId);
      if (!quest) {
        console.error("Could not find quest with id", questId);
        return;
      }
      quest.steps = [...quest.steps];
      quest.currentStepId = currentStepId;
      console.log("updatedSteps", steps);
      for (let step of quest.steps) {
        const updatedStep = steps.find((s: any) => s.stepId === step.id);
        if (!updatedStep) {
          console.error("Could not find updatedStep with id", step);
          continue;
        }
        step.current = updatedStep.current;
        console.log(`Updating step to ${step.current}`, {
          step, updatedStep
        });
        console.log("its now ", step.current, step.max, step.isComplete);
        step.max = updatedStep.target || updatedStep.max;
        step.isComplete = step.current >= step.max;
      }
      /*
      for (let updatedStep of steps) {

        let step = quest.steps.find(s => s.id === stepId);
        if (!step) {
          console.error("Could not find step with id", step);
          continue;
        }
        const newCurrent = Number(updatedStep.current);
        step.current = 31;
        step.currenta = newCurrent;
        console.log(`Updating step to ${newCurrent}`, {
          step, updatedStep
        });
        console.log("its now ", step.current, step.target, step.isComplete);
        step.target = updatedStep.target || updatedStep.max;
        step.isComplete = updatedStep.current >= updatedStep.target;
        step.beenEdited = "yesir";
      }*/
      console.log("newQuests", newQuests);
      forceSetQuests(newQuests);

    }

  }, [messages]);

  useEffect(() => {

    let unlisten: any = null;
    if (isInExecutable()) {
      const subscribeEvent = async () => {
        unlisten = listen("websocketmessage", async (message: any) => {

          const nn = [...messages, message];
          if (nn.length > 50) {
            nn.shift();
          }
          setMessages(nn);

        });
      };
      subscribeEvent();
    }
    return () => {

      if (unlisten) {
        unlisten.then((f: any) => f());
      }
    }
  }, []);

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

  if (questCategories?.length === 0) {
    return (<div>loading</div>)
  }
  return (
    <BTUIWindow width={1000}>
      <div id="mainBTUI">
        <div className={`bg_152p pl-[10px] pr-[33px]  select-none w-[1000px] h-[657px] pt-[35px] select-none bg-black  overflow-y-auto  text-white text-base flex flex-col justify-start items-start gap-4`}>
          <button data-tauri-drag-region className='absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move'></button>
          <button onClick={() => getCurrent().close()} className='absolute right-[0px] top-0 w-[30px] h-[30px]'></button>

          <div className="flex justify-start items-start gap-2 w-full m-1 mt-2 ysabeau">
            <div className="bg-neutral-900 h-[570px] border border-neutral-800 rounded-md w-[300px] p-2">
              <div className="text-center ysabeauBold text-lg mb-2 ">Quests</div>
              <div className="text-left">


                {questCategories.map((category) => (
                  <div className='mb-4' key={category.name}>
                    <div className={`flex justify-between items-center bg-black ysabeauBold w-full border border-neutral-800 px-2 py-1 mb-1 text-base flex gap-1 justify-start items-center`}>
                      <div>{category.name}</div>
                      <div>{category.icon}</div>
                    </div>
                    <div className="pl-4">
                      {
                        category.quests.map((quest) => (

                          <button key={quest.id} className={`${selectedQuest?.name === quest.name ? 'text-yellow-300' : ''} bg-black ysabeauBold w-full border border-neutral-800 px-2 py-1 mb-1 text-base flex gap-1 justify-start items-center`} onClick={() => setSelectedQuest(quest)}>
                            {!quest.isLocked && (<BoringCheckbox defaultValue={quest.isComplete} onToggled={() => { }} />)}
                            {quest.isLocked && (
                              <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="rgb(85, 85, 85)" className="size-5">
                                <path strokeLinecap="round" strokeLinejoin="round" d="M16.5 10.5V6.75a4.5 4.5 0 1 0-9 0v3.75m-.75 11.25h10.5a2.25 2.25 0 0 0 2.25-2.25v-6.75a2.25 2.25 0 0 0-2.25-2.25H6.75a2.25 2.25 0 0 0-2.25 2.25v6.75a2.25 2.25 0 0 0 2.25 2.25Z" />
                              </svg>

                            )}
                            <div className={`ml-1 ${quest.isLocked ? 'opacity-30' : ''}`}>{quest.name}</div>
                          </button>

                        ))
                      }
                    </div>
                  </div>
                ))}
              </div>
            </div>
            <div className="bg-neutral-900 rounded-md w-[635px] max-h-[570px] overflow-y-auto p-2 text-left">
              <div className='flex justify-start items-center gap-2'>
                <div className="w-16 h-16 border border-neutral-800 relative">
                  <img src="/client/mid.png" className='w-12 h-12 absolute' style={{ left: "50%", top: "50%", transform: "translateX(-50%) translateY(-50%)" }} />
                </div>
                <div className="leading-none">
                  <div className=' mb-px ysabeauBold'>Blackthorn</div>
                  <div>{selectedQuest?.name}</div>

                </div>
              </div>
              <div className="mt-2">{selectedQuest?.description}</div>
              <div className="mt-2 border border-neutral-800 bg-black px-2 py-1">
                <div className=' mb-1 font-bold ysabeauBold'>OBJECTIVES:</div>
                <div className="mb-3 border-b border-neutral-700 border-opacity-80 pb-4">
                  <div className='flex justify-start items-center gap-2' >
                    <div>
                      <div className='text-green-500'>Quest complete, return to Desben in Mularn for your reward.</div>
                    </div>
                  </div>

                </div>
                {selectedQuest?.steps!.map((step, index) => (
                  <div key={step.id} className="mb-3 border-b border-neutral-700 border-opacity-80 pb-4">
                    <div className={`flex justify-start items-center gap-2 ${step.id !== selectedQuest?.currentStepId && step.current < step.max ? 'opacity-20' : ''}`} key={index}>
                      <BoringCheckbox defaultValue={step.isComplete} onToggled={() => { }} />
                      <div>
                        <div>{step.description}</div>
                        {(step.max > 1) && (
                          <div className="flex justify-start items-center">
                            <div className="w-[200px] bg-black border border-neutral-800 h-[5px] relative">
                              <div className="bg-gradient-to-r from-fuchsia-600 to-pink-600 h-[5px] absolute top-0 left-0" style={{transition:"1s all", width: (200 * (step.current / step.max))}}></div>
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
              <div className="mt-2 px-2 py-1 leading-none">
                <div className='text-purple-200 mb-1 leading-none ysabeauBold'>REWARDS:</div>
                <div className="text-sm leading-none">You will receive:</div>

                <div className="flex justify-start gap-4 mt-2">
                  <div className="border border-neutral-800 bg-black px-2 py-2 flex justify-end gap-2 items-start">
                    <ExperienceBar expPercentage={1} />
                    <div className="ysabeauBold">XP</div>

                  </div>
                  <div className="border border-neutral-800 bg-black px-2 py-2 flex justify-end gap-2 items-start">

                    <DAoCGold price={1000} includeText={false} />


                  </div>
                </div>
              </div>
            </div>
          </div>


        </div >
      </div>
    </BTUIWindow >
  )
}
export default Journal

