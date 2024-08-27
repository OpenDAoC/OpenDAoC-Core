import './../shared.css'
import './../components/tooltip.css';

import 'react-toastify/dist/ReactToastify.css';
import { getCurrentWindow } from "@tauri-apps/api/window";
import BTUIWindow from '../components/BTUIWindow';
import { WindowType } from '../../util';
import RealmHonorTreeSkill from '../components/RealmHonorTreeSkill';
import { RealmHonorSkill, useGetRealmHonorSkills } from '../../hooks/useGetRealmHonorSkills';

function RealmHonor() {

  const {   allCategories, refetchSkills, totalPoints, spentPoints } = useGetRealmHonorSkills();
  const onWebsocketMessage = (_message: any) => {
  }
  return (
    <BTUIWindow containerClassName='bg_152p w-[1000px] h-[657px]' type={WindowType.RealmHonor} onWebsocketMessage={onWebsocketMessage}>
      <div id="mainBTUI">
        <div className={` pl-[10px] pr-[33px]  select-none pt-[35px] select-none bg-black  overflow-y-auto  text-white text-base flex flex-col justify-start items-start gap-4`}>
          <button data-tauri-drag-region className='absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move'></button>
          <button onClick={() => getCurrentWindow().close()} className='absolute right-[0px] top-0 w-[30px] h-[30px]'></button>

          <div className="flex justify-start items-start gap-2 w-full m-1 mt-2 ysabeau">
            <div className="bg-neutral-900 h-[570px]   border border-neutral-800 rounded-md w-[900px] p-2" style={{ backgroundImage: "url('/client/card.jpg')", backgroundSize: "contain" }}>

              <div className="flex justify-start items-center w-full text-center flex-col ysabeauBold mb-8 text-xl">
                <div>POINTS AVAILABLE</div>
                <div>{totalPoints - spentPoints}</div>
              </div>

              <div className="w-full flex justify-start items-center">
                {allCategories.map((category, categoryIndex: number) => (
                  <div className=" w-[305px] text-left max-h-[520px] overflow-hidden overflow-y-auto">
                    <div className="text-center ysabeauBold text-lg mb-2 ">{category.name}</div>

                    <div className=" flex flex-wrap justify-start items-center gap-4  overflow-hidden ">
                      {category.skills?.map((skill: RealmHonorSkill, index: number) => (

                        <RealmHonorTreeSkill skill={skill} model={(225 * (categoryIndex + 1)) + (index * index)} has={skill.playerSkill !== undefined} refetchSkills={refetchSkills} />
                      ))}
                    </div>
                  </div>
                ))}
              </div>
            </div>
          </div>


        </div >
      </div>
    </BTUIWindow >
  )
}
export default RealmHonor;