import './../shared.css'
import './../components/tooltip.css';

import 'react-toastify/dist/ReactToastify.css';
import { getCurrent } from "@tauri-apps/api/window";
import BTUIWindow from '../components/BTUIWindow';
import { WindowType } from '../../util';

function RealmHonor() {

  const onWebsocketMessage = (_message: any) => {
  }
  return (
    <BTUIWindow containerClassName='bg_152p w-[1000px] h-[657px]' type={WindowType.RealmHonor} onWebsocketMessage={onWebsocketMessage}>
      <div id="mainBTUI">
        <div className={` pl-[10px] pr-[33px]  select-none pt-[35px] select-none bg-black  overflow-y-auto  text-white text-base flex flex-col justify-start items-start gap-4`}>
          <button data-tauri-drag-region className='absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move'></button>
          <button onClick={() => getCurrent().close()} className='absolute right-[0px] top-0 w-[30px] h-[30px]'></button>

          <div className="flex justify-start items-start gap-2 w-full m-1 mt-2 ysabeau">
            <div className="bg-neutral-900 h-[570px] border border-neutral-800 rounded-md w-[300px] p-2">
              <div className="text-center ysabeauBold text-lg mb-2 ">Quests</div>
              <div className="text-left max-h-[520px] overflow-y-auto">



              </div>
            </div>
          </div>


        </div >
      </div>
    </BTUIWindow >
  )
}
export default RealmHonor;