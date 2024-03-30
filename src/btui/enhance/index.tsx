import { useEffect, useState } from 'react'
import './../shared.css'
import './../components/tooltip.css';

import 'react-toastify/dist/ReactToastify.css';

import { appWindow } from '@tauri-apps/api/window';

import icon_data from "../../data/icon_data.json";
import { useClientStore } from '../../store/clientStore';
import DAoCButton from '../components/DAoCButton';
import { useListen } from '../../hooks/useListen';
import DAoCButton_Selected from '../components/DAoCButton_Selected';
import { Disclosure } from '@headlessui/react';
import { httpGet, httpPost } from '../../http/http';
import { getItemImageUrl2, renderSpellIcon } from '../../util';
import { CONFIG } from '../../config';
import Tooltip from 'rc-tooltip';
import EnhanceItemTooltip from '../components/EnhanceItemTooltip';
import EnhanceMaterialTooltip from '../components/EnhanceMaterialTooltip';
const barsimg = "data:image/bmp;base64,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";

const barsa = [
  {
    name: "arcanium metal bars",
    count: 20,
    color: "red-600",
    tier: 10,
  },
  {
    name: "netherium metal bars",
    count: 20,
    color: "red-300",
    tier: 9,
  },
  {
    name: "asterite metal bars",
    count: 20,
    color: "orange-800",
    tier: 8,
  },
  {
    name: "adamantium metal bars",
    count: 20,
    color: "orange-400",
    tier: 7,
  },
  {
    name: "mithril metal bars",
    count: 20,
    color: "yellow-800",
    tier: 6,
  },
  {
    name: "tier5 metal bars",
    count: 20,
    color: "yellow-800",
    tier: 5,
  },
  {
    name: "tier4 metal bars",
    count: 20,
    color: "yellow-800",
    tier: 4,
  },
  {
    name: "tier3 metal bars",
    count: 20,
    color: "yellow-800",
    tier: 3,
  },
  {
    name: "tier2 metal bars",
    count: 20,
    color: "yellow-800",
    tier: 2,
  },
  {
    name: "tier1 metal bars",
    count: 20,
    color: "yellow-800",
    tier: 1,
  }
]
export enum EnhancementError {
  None = 0,


  NoLongerYours = 1,
  TooPowerful = 2,
  NotTrained = 3,


  SalvageMaterialIssue = 4,
  DoesNotHaveMaterials = 5,
  AlreadyHasProc = 6,
  ProcSpellMissing = 7,
  AlreadyEnhanced = 8
}
export class ItemToEnhance {
  hasBeenEnhanced!: boolean;
  enhancementError!: EnhancementError;
  name!: string;
  model!: number;
  crafterName!: string;
  itemCraftName!: string;
  id_nb!: string;
  objectId!: string;
  level!: number;
}
class ItemToEnhanceGroup {
  name!: string;
  items!: ItemToEnhance[];
}
export class EnhancePreview {
  expReward!: number;
  name!: string;
  model!: number;
  qualityIncrease!: number;
  levelIncrease!: number;
  barsCount!: number;
  barsNeeded!: number;
  tier!: number;
  points!: number;
  barsId!: string;
  statToAdd?: string;
  statToAddValue?: number;
  procValues?: any;
}
function Enhance() {


  const isWindowActive = useClientStore((state) => state.isWindowActive);
  const [item, setItem] = useState<ItemToEnhance | undefined>(undefined);

  const [isIngame, setIsIngame] = useState<boolean>(true);

  const [craftSkill, setCraftSkill] = useState<number>(800);
  const craftSkillTier = Math.floor(craftSkill / 100) + 1;

  const [previewData, setPreviewData] = useState<{
    craftPts: number,
    levels: number,
    quality: number,
  }>({
    craftPts: 0,
    levels: 0,
    quality: 0
  });
  const [debugData, setDebugData] = useState<any>({});
  const data = {
    craftSkill, craftSkillTier
  }

  // const [materials, setMaterials] = useState<Material[]>([]);
  const [enhanceGroups, setEnhanceGroups] = useState<ItemToEnhanceGroup[]>([]);

  const [toggledBars, setToggledBars] = useState<EnhancePreview | undefined>(undefined);
  const [enhancePreviews, setEnhancePreviews] = useState<EnhancePreview[]>([]);
  const [isComplete, setIsComplete] = useState<boolean>(false);
  const [crafterName, setCrafterName] = useState<string>("");
  useEffect(() => {
    getEnhanceGroups();
  }, []);
  const getEnhanceGroups = () => {

    httpGet(`http://${CONFIG.SERVER_IP}:5000/enhance/get-players`).then((response) => {
      setEnhanceGroups(response.players);
      setCrafterName(response.crafterName);
    });
  }


  const handleClientStateUpdate = (wspayload: any) => {
    const { payload } = wspayload;
    setIsIngame(payload === 4);
  };
  useListen('clientstateupdate', handleClientStateUpdate);
  useEffect(() => {
    if (!toggledBars) return;
    if (!item) return;
    //const combinedTier = Math.floor((craftSkillTier + toggledBars.tier) / 2);
    const combinedTier = Math.floor((craftSkillTier * 0.3 + toggledBars.tier * 0.7) / 1);
    const itemCraftSkill = item.level * 20;
    const itemTier = Math.floor(itemCraftSkill / 100);

    const effectiveTierDifference = (combinedTier - itemTier) * 1;
    let points = Math.min(10, (10 + effectiveTierDifference));
    if (itemTier < craftSkillTier - 1) {
      points = 0;
    }
    const qualLevelBuff = Math.min(1, Math.max(0, Math.min(5, (5 + effectiveTierDifference))));
    setPreviewData({
      quality: qualLevelBuff,
      levels: qualLevelBuff,
      craftPts: points
    })
    setDebugData({
      craftSkillTier: craftSkillTier,
      barsTier: toggledBars.tier,
      combinedTier,
      itemTier,
      effectiveTierDifference
    })

  }, [toggledBars, craftSkill]);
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
  const getTierColor = (bar: any) => {
    if (!item) return "";
    const itemTier = Math.max(0, item.level / 5);
    const difference = bar.tier - itemTier;
    if (difference >= 4) {
      return "text-purple-600";
    }
    if (difference >= 3) {
      return "text-red-600";
    }
    if (difference >= 2) {
      return "text-orange-600";
    }
    if (difference >= 1) {
      return "text-yellow-600";
    }
    if (difference >= -1) {
      return "text-blue-600";
    }
    if (difference >= -3) {
      return "text-green-600";
    }
    return "text-gray-600";
  }
  /*
  bg-gray-600
  bg-red-600
  bg-yellow-600
  bg-blue-600
  bg-purple-600
  bg-green-600
  bg-orange-600
  */
  const getBarsClassName = (bar: any) => {
    const tierColor = getTierColor(bar).replace("text", "bg");


    return tierColor + " bg-opacity-10 hover:bg-opacity-20";
  }
  const onContextMenu = async (e: any) => {
    //e.preventDefault();
  }
  /*
  const enhanceGroups = [
    {
      name: "My Items",
    },
    {
      name: "Zyfrig's Items",
    }
  ]*/
  const onClickItem = (player: string, item: ItemToEnhance) => {

    if (item.enhancementError !== EnhancementError.None) return;

    httpPost(`http://${CONFIG.SERVER_IP}:5000/enhance/preview`, {
      player: player,
      itemId: item.objectId
    }).then((response) => {
      console.log("response", response);
      setEnhancePreviews(response.previews);
      setToggledBars(response.previews[0]);
      setItem(item);
    });
  }
  const enhanceItem = () => {
    if (!item || item.enhancementError !== EnhancementError.None || !toggledBars) return;
    httpPost(`http://${CONFIG.SERVER_IP}:5000/enhance/complete`, {
      player: "",
      itemId: item.objectId,
      barsId: toggledBars.barsId
    }).then((response) => {
      console.log("response", response);
      getEnhanceGroups();
      setIsComplete(true);
    });
  }
  const renderProc = (preview: EnhancePreview, type: string) => {
    let name = "name " + type;
    let description = "description";
    let spellId = 0;
    switch (type) {
      case "Heal":
        name = "Heal";
        description = `Heals the target for ${preview.procValues[type]} points`;
        spellId = 1335;
        break;
      case "DoT":
        name = "Damage over Time";
        description = `Inflicts ${preview.procValues[type]} damage every 4.0 seconds for 20.0 seconds`;
        spellId = 3410;
        break;
      case "Lifedrain":
        name = "Lifedrain";
        description = `Drains ${preview.procValues[type]} health from the enemy, returning 50% to yourself`;
        spellId = 10073;
        break;
      case "Melee Health Buffer":
        name = "Ablative";
        description = `Adds a shield to yourself which will temporarily absorb ${preview.procValues[type]} damage`;
        spellId = 1198;
        break;
      case "Cold DD":
        name = "Cold DD";
        description = `Damages the target for ${preview.procValues[type]} damage`;
        spellId = 152;
        break;
      case "Heat DD":
        name = "Heat DD";
        description = `Damages the target for ${preview.procValues[type]} damage`;
        spellId = 302;
        break;
      case "Spirit DD":
        name = "Spirit DD";
        description = `Damages the target for ${preview.procValues[type]} damage`;
        spellId = 472;
        break;
      case "Energy DD":
        name = "Energy DD";
        description = `Damages the target for ${preview.procValues[type]} damage`;
        spellId = 151;
        break;
    }
    return (
      <div className="mt-1 px-4 w-full">
        <div className='text-sm text-left flex justify-start items-center bg-neutral-900 p-2 border border-neutral-600 rounded-lg'>
          <div style={{ background: renderSpellIcon(icon_data.find(a => a.spellId === spellId)?.iconLocation, 0.5) }} className="mr-2 flex-none cursor-pointer border border-transparent w-[32px] h-[32px]"></div>
          <div>
            <div className=''>{name}</div>
            <div className='text-xs text-gray-300'>{description}</div>
          </div>
        </div>
      </div>
    )
  }
  const renderProcs = (preview?: EnhancePreview) => {
    if (!preview) return (<></>);
    return (
      <div className="w-full overflow-y-scroll max-h-[300px]">
        {preview.procValues && Object.keys(preview.procValues).map((key, index) => {
          return renderProc(preview, key);
        })}
      </div>
    )

  }
  const renderItemGains = () => {
    switch (crafterName) {
      case "Spellcrafter":
        return (
          <>
            <div className='text-gray-300 text-base'>+{toggledBars?.statToAddValue} {toggledBars?.statToAdd}</div>
            <div className='text-gray-300 text-base '>+{toggledBars?.points} {crafterName} points</div>
            <div className='text-gray-300 text-base '>+{toggledBars?.expReward} experience</div>
            <div className='text-red-500 text-base '>-{toggledBars?.barsNeeded} {toggledBars?.name}</div>
          </>
        )
      //renderSpellIcon(icon_data.find(a => a.spellId === macro!.icon)?.iconLocation) }
      case "Alchemist":
        return (
          <>
            <div className='text-gray-300 text-base '>+{toggledBars?.points} {crafterName} points</div>
            <div className='text-gray-300 text-base '>+{toggledBars?.expReward} experience</div>
            <div className='text-gray-300 text-base '>+1 proc</div>
            {renderProcs(toggledBars)}

            <div className='text-red-500 text-base '>-{toggledBars?.barsNeeded} {toggledBars?.name}</div>

          </>
        )
    }
    return (
      <>
        <div className='text-gray-300 text-base'>+{toggledBars?.levelIncrease} item levels</div>
        <div className='text-gray-300 text-base'>+{toggledBars?.qualityIncrease}% quality</div>
        <div className='text-gray-300 text-base '>+{toggledBars?.points} {crafterName} points</div>
        <div className='text-gray-300 text-base '>+{toggledBars?.expReward} experience</div>
        <div className='text-red-500 text-base '>-{toggledBars?.barsNeeded} {toggledBars?.name}</div>
      </>
    )
  }
  return (
    <div className={`${isWindowActive && isIngame  ? 'block' : 'pointer-events-none hidden'}`} onContextMenu={(e: any) => onContextMenu(e)}>
      <div className='relative bg_91p w-[687px] h-[756px] pl-[20px] pr-[44px] pt-14 rounded-lg select-none'>

        <div data-tauri-drag-region className=' h-[42px] cursor-move leading-[40px] absolute top-[0px] font-bold text-white text-lg left-0 w-full text-center'>
          <button data-tauri-drag-region className='absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move'></button>
          <div data-tauri-drag-region>Enhance Item</div>
          <button onClick={() => { appWindow.close() }} className='absolute right-[0px] top-0 w-[30px] h-[30px]'></button>
        </div>


        <div className="flex justify-start items-stretch gap-4 max-h-[550px]">
          <div className='min-h-[645px] w-[400px] rounded-lg border border-neutral-700 flex flex-col justify-start items-center' style={{ backgroundImage: "url('/client/card.jpg')", backgroundSize: "cover" }}>

            {(!item && !isComplete) && (
              <div className="flex flex-col justify-start items-start w-full overflow-hidden  overflow-y-auto">
                {enhanceGroups.map((group, index) => (
                  <Disclosure defaultOpen={true}>
                    {({ open }) => (
                      <>
                        <Disclosure.Button className={`flex w-full justify-between rounded-lg rounded-t-none ${open ? 'bg-neutral-600' : 'bg-neutral-800'} px-4 py-2 text-left text-sm font-medium text-white hover:bg-neutral-700 focus:outline-none`}>
                          <span>{group.name}</span>

                          {!open ?
                            (<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="w-6 h-6">
                              <path strokeLinecap="round" strokeLinejoin="round" d="m19.5 8.25-7.5 7.5-7.5-7.5" />
                            </svg>) : <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="w-6 h-6">
                              <path strokeLinecap="round" strokeLinejoin="round" d="m4.5 15.75 7.5-7.5 7.5 7.5" />
                            </svg>
                          }


                        </Disclosure.Button>
                        <Disclosure.Panel className="p-2 text-sm text-gray-500">
                          {group.items.map((item, index) => (
                            <Tooltip overlayClassName='pop-in pointer-events-none' destroyTooltipOnHide={true} placement="top" trigger={['hover']} overlay={<EnhanceItemTooltip playerCrafterName={crafterName} item={item} />}>
                              <div onClick={() => onClickItem(group.name, item)} className={`${item.enhancementError === EnhancementError.None ? 'text-white' : 'text-white text-opacity-20'} cursor-pointer flex justify-start items-center  mb-1`}>
                                <div style={{ background: getItemImageUrl2(item?.model, 1) }} className="mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]"></div>
                                <div className="text-sm">{item.name}</div>
                              </div>
                            </Tooltip>
                          ))}
                        </Disclosure.Panel>
                      </>
                    )}
                  </Disclosure>
                ))}

              </div>
            )}
            {item && (
              <div className='h-full flex flex-col justify-center items-center text-white'>

                {isComplete && (<div className='text-white text-2xl my-2 font-bold mb-4'>Enhancement Complete</div>)}
                <div style={{ background: getItemImageUrl2(item?.model || 1, 2) }} className="mr-1 cursor-pointer border border-transparent w-[64px] h-[64px]"></div>
                <div className='text-white text-xl mt-2 font-bold whitespace-nowrap'>{item?.name}</div>
                <div onClick={() => { setItem(undefined); setIsComplete(false) }} className=" text-sm px-4 mb-4 text-white hover:text-orange-500 cursor-pointer">{isComplete ? 'Enhance another item' : 'Choose different item'}</div>
                {renderItemGains()}

                {!isComplete && (<DAoCButton disabled={toggledBars && (toggledBars?.barsCount < toggledBars?.barsNeeded)} onClick={() => { enhanceItem() }} className="py-4 px-4 py-2 rounded-lg my-8 mb-2 border border-black">Enhance</DAoCButton>)}


              </div>
            )}

          </div>
          <div>

            <main className="w-[300px] flex flex-col justify-center items-center">

              <div className='mt-0 w-full'>

                {enhancePreviews.length > 0 && (
                  <div className="text-neutral-300 text-xs mt-0">
                    <div className='text-xs text-neutral-300 mb-2 text-left font-bold'>My Materials</div>
                    {enhancePreviews.map((preview, index) => {
                      return (
                        <Tooltip overlayClassName='pop-in pointer-events-none' destroyTooltipOnHide={true} placement="top" trigger={['hover']} overlay={<EnhanceMaterialTooltip preview={preview} />}>
                          <button key={index} onClick={() => setToggledBars(preview)} className={`${toggledBars?.name === preview.name ? 'text-yellow-400 font-bold border border-neutral-400' : ''} ${getBarsClassName(preview)}  w-full border border-neutral-700 shadow-lg p-2 flex justify-start items-center mb-2 rounded-md`}>
                            <div style={{ background: getItemImageUrl2(preview?.model, 1) }} className={`${preview.barsCount < preview.barsNeeded ? 'opacity-20' : ''} mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]`}></div>
                            <div className={`ml-1 text-left text-white`}>
                              <div className={`font-bold ${preview.barsCount < preview.barsNeeded ? 'opacity-20' : ''}`}>{preview.barsCount}/{preview.barsNeeded} {preview.name}</div>
                              {(crafterName === "Weaponcrafter" || crafterName === "Armorcrafter") && (<div className={`text-left text-xs ${getTierColor(preview)}`}>+{preview.levelIncrease} levels +{preview.qualityIncrease}% quality</div>)}
                              {(crafterName === "Spellcrafter") && (<div className={`text-left text-xs ${getTierColor(preview)}`}>+{preview.statToAddValue} {preview.statToAdd}</div>)}

                            </div>
                          </button>
                        </Tooltip>
                      )
                    })}

                  </div>
                )}
              </div>


            </main >
          </div>
        </div>
      </div >
    </div>
  )
}
export default Enhance

