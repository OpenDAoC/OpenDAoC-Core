import { useEffect, useState } from 'react'
import './../shared.css'
import './../components/tooltip.css';
import { getItemImageUrl2 } from '../../util'
import DAoCButton from '../components/DAoCButton';

import { toast } from 'react-toastify';
import 'react-toastify/dist/ReactToastify.css';

import craftDataStatic from '../../data/crafting/craft_weaponcraft.json';
import { InventoryItem } from '../auctionhouse';
import { getInventoryItems, salvageItems } from '../api/inventory';
import { getPlayerInfo } from '../api/player';
import ItemTooltip from '../components/ItemTooltip';
import Tooltip from 'rc-tooltip';
import { Link } from 'react-router-dom';
import { appWindow } from '@tauri-apps/api/window';
import { useClientStore } from '../../store/clientStore';
import { MessageType } from '../../websockets/MessageType';
import { useListen } from '../../hooks/useListen';


function Salvage() {

  const error = (msg: string) => {

    toast.error(msg, {
      "position": "top-left",
      theme: "dark",
      autoClose: 3000,
      hideProgressBar: true,
    });
  }
  const [inventoryItems, setInventoryItems] = useState<Array<InventoryItem>>([]);
  // const [, setTrashlootItems] = useState<Array<InventoryItem>>([]);
  const [selectedItems, setSelectedItems] = useState<Array<InventoryItem>>([]);
  const [selectedItemIds, setSelectedItemIds] = useState<Array<string>>([]);

  const [playerInfo, setPlayerInfo] = useState<any>(null);

  const [materialsToReceive, setMaterialsToReceive] = useState<Array<InventoryItem>>([]);


  const handleWebsocketMsg = (message: any) => {
    console.log("craft handleEvent", message);
    if (message.payload.Type === MessageType.UpdateInventory) {
      console.log("Getting inventory!");
      getInventory();
      updatePlayerInfo();
    } else if (message.payload.Type == MessageType.ClientState) {
      //close the window when client state changes
      appWindow.close();
    }
  };
  useListen('websocketmessage', handleWebsocketMsg);

  useEffect(() => {
    getInventory();
    updatePlayerInfo();
  }, []);

  const [slots, setSlots] = useState<number[]>([]);
  useEffect(() => {

    let ss = [];
    for (let i = 0; i <= 40; i++) {
      ss.push(i);
    }
    setSlots(ss);
  }, [craftDataStatic]);
  useEffect(() => {
    const nn = [...selectedItems.map(a => a.objectId)]
    console.log("Updatnig selecteditemids", nn);
    setSelectedItemIds(nn);


    const materials: InventoryItem[] = [];
    for (let item of selectedItems) {
      if (!item.salvage) continue;
      let existing = materials.find(a => a.id_nb === item.salvage?.id_nb);
      if (!existing) {
        existing = {
          objectId: "",
          price: 0,
          secondsSinceList: 0,
          level: 0,
          isTradable: false,
          count: item.salvage?.count,
          id_nb: item.salvage.id_nb,
          model: item.salvage?.model,
          name: item.salvage?.name,
          object_type: 0,
          item_type: 0,
          hand: 0,
          dps_af: 0,
          spd_abs: 0,

        }
        materials.push(existing);
      } else {
        existing.count += item.salvage?.count;
      }
    }
    setMaterialsToReceive(materials);

  }, [selectedItems]);

  async function getInventory() {
    const { items, error } = await await getInventoryItems();
    if (error) {
      setInventoryItems([]);
      error(error);
      return;
    }
    setSelectedItemIds(ids => ids.filter(a => items.find((b: InventoryItem) => b.objectId === a)));
    setSelectedItems(selectedItems => [...selectedItems.filter(a => items.find((b: InventoryItem) => b.objectId === a.objectId))]);
    setInventoryItems([...items].filter(a => a.salvage));
  }
  async function updatePlayerInfo() {
    const data = await await getPlayerInfo();
    if (data.error) {
      error(data.error);
      return;
    }
    setPlayerInfo(data);
  }

  const onSelectItem = (item: InventoryItem) => {
    if (selectedItemIds.includes(item.objectId)) {
      setSelectedItems([...selectedItems.filter(a => a.objectId !== item.objectId)]);
    } else {
      setSelectedItems([...selectedItems, item]);
    }
  }
  const getBrightnessAmountForItem = (item: InventoryItem) => {
    if (selectedItemIds.length === 0) return 100;
    if (selectedItemIds.includes(item.objectId)) return 130;
    return 40;
  }
  const onClickSalvage = () => {
    salvageItems(selectedItemIds);
  }
  const [isIngame, setIsIngame] = useState<boolean>(true);
  const handleClientStateUpdate = (wspayload: any) => {
    const { payload } = wspayload;
    setIsIngame(payload === 4);
  };
  useListen('clientstateupdate', handleClientStateUpdate);

  const isWindowActive = useClientStore((state) => state.isWindowActive);
  const onContextMenu = async (e: any) => {
    e.preventDefault();
  }
  return (
    <div className={`${isWindowActive && isIngame ? 'block' : 'pointer-events-none hidden'}`} onContextMenu={(e: any) => onContextMenu(e)}>
      <main className="text-xs relative w-[461px] h-[756px] pl-[11px] pr-[34px] select-none bg_61p  overflow-y-auto  text-white text-base flex justify-start items-start gap-4">
        <button data-tauri-drag-region className='absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move'></button>
        <button onClick={() => appWindow.close()} className='absolute right-[0px] top-0 w-[30px] h-[30px]'></button>
        <div className='h-full w-full flex flex-col'>
          <div data-tauri-drag-region className='flex justify-between items-center rounded-t-md p-2 pr-0 sticky top-0'>
            <div className='text-lg font-bold'>Salvage</div>
            <div className='flex justify-start items-center'>

              <div>{playerInfo?.craftSkill}</div>
              <div className="ml-2 bg-neutral-900 relative w-[100px] h-6 rounded-md">
                <div className='absolute inset-0 text-sm mt-px'>{playerInfo?.craftSkillValue}/1100</div>
                <div className="absolute inset-0 bg-yellow-500 h-6" style={{ width: '10%' }}></div>
              </div>
            </div>

          </div>
          <div className='p-4 py-2'>
            {inventoryItems.length === 0 && (<div className='text-center text-neutral-400 my-32'>Your inventory does not contain any salvageable items</div>)}

            {inventoryItems.length > 0 && (
              <>
                <div className='h-[460px] overflow-y-auto  w-[v500px] gap-0'>
                  {slots.map((slot,) => {
                    const item = inventoryItems[slot];
                    return (
                      <button className="flex justify-start items-center mt-1" onClick={() => onSelectItem(item)}>
                        {!item && (
                          <div className="w-[32px] h-[32px] bordser border-neutfral-500 rounded-full"></div>
                        )}
                        {item && (
                          <>
                            <Tooltip overlayClassName='pop-in pointer-events-none' destroyTooltipOnHide={true} placement="top" trigger={['hover']} overlay={<ItemTooltip playerLevel={playerInfo?.level || 1} showIcon={false} item={item} />}>
                              <div className="flex justify-start items-center" style={{ filter: `brightness(${getBrightnessAmountForItem(item)}%)` }}>
                                <button style={{ background: getItemImageUrl2(item?.model, 1) }} className={`${selectedItemIds.includes(item.objectId) ? 'bordder-2 bordedr-neutral-100' : ''} relative rounded-sm cursor-pointer   w-[32px] h-[32px]`}>

                                </button>
                                <div className='ml-1'>{item.count > 1 ? item.count + ' ' + item.name + 's' : item.name}</div>
                              </div>
                            </Tooltip>
                          </>
                        )}
                      </button>
                    )
                  })}
                </div>

                <div className="text-left mt-4 mb-2 text-yellow-500">You will gain:</div>
                <div className='w-f[500px] h-[150px] overflow-y-auto gap-0'>
                  {materialsToReceive.map((item,) => (
                    <div className='flex justify-start items-center'>
                      <div className='p-2 text-center w-12'>{item.count}</div>
                      <div style={{ background: getItemImageUrl2(item?.model, 1) }} className={`${selectedItemIds.includes(item.objectId) ? 'bordder-2 bordedr-neutral-100' : ''} relative rounded-lg cursor-pointer w-[32px] h-[32px]`}>
                        {selectedItemIds.includes(item.objectId) && (<div className='absolute border-4 border-yellow-300 inset-0 w-full h-full rounded-lg'></div>)}
                      </div>
                      <div className='pl-1'>{item.name}</div>
                    </div>
                  ))}
                </div>

              </>
            )}

          </div>
          <div className="mt-8 flex justify-end items-center  w-full p-2 pr-0 mt-auto">


            <DAoCButton disabled={selectedItemIds.length === 0} onClick={onClickSalvage} className='ml-4 w-32'>Salvage</DAoCButton>
          </div>

        </div>
      </main >

      <div className='px-4 flex justify-start items-center'>
        <Link to="/btui/craft">
          <DAoCButton onClick={() => { }} className='w-32 rounded-b-lg'>Craft</DAoCButton>
        </Link>
        <Link to="/btui/salvage">
          <DAoCButton disabled={true} onClick={() => { }} className='ml-4 w-32 rounded-b-lg'>Salvage</DAoCButton>
        </Link>
      </div>
    </div>
  )
}

export default Salvage

