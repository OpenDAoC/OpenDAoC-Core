 
import './../shared.css'
import './../components/tooltip.css';
import { WindowType } from '../../util'
import DAoCButton from '../components/DAoCButton';
 
import 'react-toastify/dist/ReactToastify.css';
import {  useNavigate } from 'react-router-dom';
import { openWindow } from '../../websockets/handlers/OpenWindowHandler';
import BTUIWindow from '../components/BTUIWindow';
import Craft from '.';
import { MessageType } from '../../websockets/MessageType';
import { usePlayerInventory } from '../../hooks/usePlayerInventory';




function CraftContainer() {



  const SIZE = {
    Width: 461,
    Height: 790
  }

  const navigate = useNavigate();

  const { inventoryItems, refetchInventory } = usePlayerInventory();
  const onWebsocketMessage = (message: any) => {
    if (message.payload.Type === MessageType.UpdateInventory) {
      console.log("Getting inventory!");
      refetchInventory();
      updatePlayerInfo();
    } else if (message.payload.Type == MessageType.ClientState) {
      //close the window when client state changes
      getCurrentWindow().close();
    }
  }

  
  return (
    <BTUIWindow width={SIZE.Width} height={SIZE.Height} containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`} type={WindowType.Craft} onWebsocketMessage={onWebsocketMessage}>
      <div className="ysabeau ">
        <div className={`text-sm relative pl-[11px] pr-[34px] bg_61p w-[461px] h-[756px] select-none  overflow-y-auto  text-white text-base flex flex-col justify-start items-start gap-4`}>

          <Craft/>
        </div >

        <div className='px-4 flex justify-start items-center'>

          <DAoCButton disabled={true} onClick={() => navigate("/btui/craft")} className='w-32 rounded-b-lg ysabeauBold'>Craft</DAoCButton>

          <DAoCButton onClick={() => navigate("/btui/salvage")} className='ml-4 w-32 rounded-b-lg ysabeauBold'>Salvage</DAoCButton>

          <DAoCButton onClick={() => { openWindow({ WindowName: "Enhance" }) }} className='ml-4 w-32 rounded-b-lg ysabeauBold'>Enhance</DAoCButton>
        </div>
      </div>
    </BTUIWindow>
  )
}
export default CraftContainer

