import { useEffect, useState } from 'react'
import './../shared.css'
import './../components/tooltip.css';
import DAoCButton from '../components/DAoCButton';

import { toast } from 'react-toastify';
import 'react-toastify/dist/ReactToastify.css';
import { LogicalSize, getCurrent } from "@tauri-apps/api/window";
import { Link } from 'react-router-dom';
import { useClientStore } from '../../store/clientStore';
import { openWindow } from '../../websockets/handlers/OpenWindowHandler';
import BTUIWindow from '../components/BTUIWindow';
import { isInExecutable } from '../../http/http';



function Journal() {
  const error = (msg: string) => {

    toast.error(msg, {
      "position": "top-left",
      theme: "dark",
      autoClose: 3000,
      hideProgressBar: true,
    });
  }

  const [craftData,] = useState<any>([]);

  const isWindowActive = useClientStore((state) => state.isWindowActive);

  const messages = useClientStore((state) => state.messages);
  const setMessages = useClientStore((state) => state.setMessages);

  // const [chosenCraftSkill, setChosenCraftSkill] = useState<CraftSkillType | undefined>(undefined);



  const quests = [
    {
      name: "Welcome",
    },
    {
      name: "Pick a Craftskill",
    },
    {
      name: "Enhancing"
    }
  ]
  return (
    <BTUIWindow width={800}>
      <div id="mainBTUI">
        <div className={`text-sm relative w-[800px] h-[600px] pl-[11px] pr-[34px] select-none bg-black  overflow-y-auto  text-white text-base flex flex-col justify-start items-start gap-4`}>
          <button data-tauri-drag-region className='absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move'></button>
          <button onClick={() => getCurrent().close()} className='absolute right-[0px] top-0 w-[30px] h-[30px]'></button>

          <div className="flex justify-start items-start gap-2 w-full m-1 mt-2">
            <div className="bg-neutral-900 border border-neutral-600 rounded-md w-[400px] p-2">
              <div>Quests</div>
              <div className="text-left">
                {quests.map((quest, index) => (
                  <div key={quest.name}>
                    {quest.name}
                  </div>
                ))}
              </div>
            </div>
            <div className="bg-neutral-900 border border-neutral-600 rounded-md w-[300px] p-2 text-left">
              <div className="text-uppercase text-purple-300 font-bold ">ENHANCE IT</div>
              <div>Take this item and then enhance it using your magical power in your inventory because you are the best Wizard that has ever played on Blackthorn!</div>
            </div>
          </div>


        </div >

        <div className='px-4 flex justify-start items-center'>
          <Link to="/btui/craft">
            <DAoCButton disabled={true} onClick={() => { }} className='w-32 rounded-b-lg'>Craft</DAoCButton>
          </Link>
          <Link to="/btui/salvage">
            <DAoCButton onClick={() => { }} className='ml-4 w-32 rounded-b-lg'>Salvage</DAoCButton>
          </Link>
          <DAoCButton onClick={() => { openWindow({ WindowName: "Enhance" }) }} className='ml-4 w-32 rounded-b-lg'>Enhance</DAoCButton>
        </div>
      </div>
    </BTUIWindow>
  )
}
export default Journal

