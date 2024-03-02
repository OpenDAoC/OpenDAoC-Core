import { useEffect } from 'react'
import './../shared.css'
import './../components/tooltip.css';

import 'react-toastify/dist/ReactToastify.css';

import { appWindow } from '@tauri-apps/api/window';

import { useClientStore } from '../../store/clientStore';

function Enhance() {


  const isWindowActive = useClientStore((state) => state.isWindowActive);

  useEffect(() => {
    try {
      if (window.__TAURI__) {
        if (!isWindowActive) {
          //appWindow.minimize();
          appWindow.setIgnoreCursorEvents(true);
        } else {
          appWindow.setIgnoreCursorEvents(false);
        }
      }
    }
    catch (e) {

    }
  }, [isWindowActive]);

  return (
    <div className={`${isWindowActive ? 'block' : 'pointer-events-none hidden'}`}>
      <main className={`relative w-[461px] h-[756px] pl-[11px] pr-[34px] select-none bg_61p  overflow-y-auto  text-white text-base flex justify-start items-start gap-4`}>
        <button data-tauri-drag-region className='absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move'></button>
        <button onClick={() => appWindow.close()} className='absolute right-[0px] top-0 w-[30px] h-[30px]'></button>
        <div className='w-full h-full  flex flex-col'>

        </div>
      </main >
    </div>
  )
}
export default Enhance

