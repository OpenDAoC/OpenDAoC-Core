import { Fragment, useEffect, useState } from 'react'
import './../shared.css'
import './../components/tooltip.css';
import { getItemImageUrl2 } from '../../util'
import DAoCButton from '../components/DAoCButton';

import { toast } from 'react-toastify';
import 'react-toastify/dist/ReactToastify.css';
import { listen } from '@tauri-apps/api/event';
import weaponcraftStatic from '../../data/crafting/craft_weaponcraft.json';
import acStatic from '../../data/crafting/craft_armorcraft.json';
import scStatic from '../../data/crafting/craft_spellcraft.json';
import alcStatic from '../../data/crafting/craft_alchemy.json';
import tailoringStatic from '../../data/crafting/craft_tailoring.json';
import fletchStatic from '../../data/crafting/craft_fletching.json';
import metalworkingStatic from '../../data/crafting/craft_metalworking.json';
import leathercraftingStatic from '../../data/crafting/craft_leathercrafting.json';
import woodworkStatic from '../../data/crafting/craft_woodworking.json';
import clothworkingStatic from '../../data/crafting/craft_clothworking.json';
import { useInterval } from '../../hooks/useInterval';
import { buyIngredients, craftItem, getInventoryItems } from '../api/inventory';
import { getCurrent } from "@tauri-apps/api/window";
import { changeCraftSkill, getPlayerInfo } from '../api/player';
import { Link } from 'react-router-dom';
import { useClientStore } from '../../store/clientStore';
import { MessageType } from '../../websockets/MessageType';
import { usePlayerInventory } from '../../hooks/usePlayerInventory';
import ItemTooltip from '../components/ItemTooltip';
import Tooltip from 'rc-tooltip';
import { Menu, Transition } from '@headlessui/react'
import { openWindow } from '../../websockets/handlers/OpenWindowHandler';
import BTUIWindow from '../components/BTUIWindow';
import { isInExecutable } from '../../http/http';


type CraftSkillType = "Armorcrafting" | "Weaponcrafting" | "Spellcrafting" | "Alchemy" | "Tailoring" | "Fletching" | "Metalworking" | "Leathercrafting" | "Clothworking" | "Herbcraft" | "Woodworking";
class CraftSkill {
  name!: CraftSkillType;
}
weaponcraftStatic.sort((a, b) => {
  return a.skill - b.skill;
})
acStatic.sort((a, b) => {
  return a.skill - b.skill;
})
tailoringStatic.sort((a, b) => {
  return a.skill - b.skill;
})
alcStatic.sort((a, b) => {
  return a.skill - b.skill;
})
scStatic.sort((a, b) => {
  return a.skill - b.skill;
})
fletchStatic.sort((a, b) => {
  return a.skill - b.skill;
})

metalworkingStatic.sort((a, b) => {
  return a.skill - b.skill;
})
clothworkingStatic.sort((a, b) => {
  return a.skill - b.skill;
})
woodworkStatic.sort((a, b) => {
  return a.skill - b.skill;
})
let craftSkills: CraftSkill[] = [
  {
    name: "Alchemy",
  },
  {
    name: "Armorcrafting",
  },
  {
    name: "Weaponcrafting"
  },
  {
    name: "Spellcrafting"
  },
  {
    name: "Tailoring"
  },
  {
    name: "Metalworking"
  },
  {
    name: "Leathercrafting"
  },
  {
    name: "Clothworking"
  },
  {
    name: "Woodworking"
  },
  {
    name: "Fletching"
  }
];
craftSkills.sort((a, b) => { return a.name.localeCompare(b.name) })
/*
async function customizeTauriWindow() {
  await invoke('customize_window');
}*/


function Craft() {
  const error = (msg: string) => {

    toast.error(msg, {
      "position": "top-left",
      theme: "dark",
      autoClose: 3000,
      hideProgressBar: true,
    });
  }


  const [craftData,] = useState<any>([]);
  const [craftCategories, setCraftCategories] = useState<any>([]);
  const [parentCraftCategories, setParentCraftCategories] = useState<any>([]);
  const [selectedItem, setSelectedItem] = useState<any>(craftData[0]);
  const [countToCraft, setCountToCraft] = useState<number>(1);

  const [percentage, setPercentage] = useState<number>(0);

  const [craftingItem, setCraftingItem] = useState<any>(null);
  const [isBuyButtonDisabled, setIsBuyButtonDisabled] = useState<boolean>(true);
  // const [inventoryItems, setInventoryItems] = useState<Array<InventoryItem>>([]);
  const [buyError, setBuyError] = useState<string>("");
  const [playerInfo, setPlayerInfo] = useState<any>(null);
  const [openedCategories, setOpenedCategories] = useState<string[]>([]);

  const isWindowActive = useClientStore((state) => state.isWindowActive);
  const chosenCraftSkill = useClientStore((state) => state.chosenCraftSkill);
  const setChosenCraftSkill = useClientStore((state) => state.setChosenCraftSkill);

  const [searchItemsToShow, setSearchItemsToShow] = useState<any[]>([]);

  const messages = useClientStore((state) => state.messages);
  const setMessages = useClientStore((state) => state.setMessages);

  // const [chosenCraftSkill, setChosenCraftSkill] = useState<CraftSkillType | undefined>(undefined);
   
  useEffect(() => {
    try {
      if (isInExecutable()) {
        if (!isWindowActive) {
          //getCurrent().minimize()
          //getCurrent().setIgnoreCursorEvents(true);
        } else {
          //getCurrent().setIgnoreCursorEvents(false);
        }
      }
    }
    catch (e) {

    }
  }, [isWindowActive]);

  /*
    const handleWebsocketMsg = (message: any) => {
      console.log("handleWebsocketMsg: " + numb);
      console.log("handleWebsocketMsg: " + numb);
      console.log("handleWebsocketMsg: " + numb);
      console.log("handleWebsocketMsg: " + numb);
      console.log("handleWebsocketMsg: " + numb);
      console.log("handleWebsocketMsg: " + numb);
  
      if (message.payload.Type === MessageType.UpdateInventory) {
        console.log("Getting inventory!");
        refetchInventory();
        updatePlayerInfo();
      } else if (message.payload.Type == MessageType.ClientState) {
        //close the window when client state changes
        getCurrent().close();
      }
    };
    useListen('websocketmessage', handleWebsocketMsg);*/

  useEffect(() => {

    if (messages.length === 0) return;
    const newMessage = messages[messages.length - 1];
    if (newMessage.payload.Type === MessageType.UpdateInventory) {
      console.log("Getting inventory!");
      refetchInventory();
      updatePlayerInfo();
    } else if (newMessage.payload.Type == MessageType.ClientState) {
      //close the window when client state changes
      getCurrent().close();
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

  const { inventoryItems, refetchInventory } = usePlayerInventory();

  const [numb, setNumber] = useState<string>("defaultnumb?? how.");
  useEffect(() => {
    console.log("Craft grabbing initial info");
    console.log("Craft grabbing initial info");
    console.log("Craft grabbing initial info");
    console.log("Craft grabbing initial info");
    console.log("Craft grabbing initial info");
    console.log("Craft grabbing initial info");
    setNumber(Math.random().toString().substring(2, 7));
    updatePlayerInfo();

    //customizeTauriWindow();
  }, []);

  const updatePlayerInfo = async () => {
    const data = await getPlayerInfo();
    if (data.error) {
      error(data.error);
      return;
    }
    setPlayerInfo(data);
    if (!chosenCraftSkill || chosenCraftSkill === "BasicCrafting") {
      setChosenCraftSkill(data.craftSkill);
    }
  }
  useEffect(() => {

    if (!playerInfo) return;
    if (!inventoryItems) return;

    console.log("updatnig craftdata");

    let craftData: any[] = [];
    switch (chosenCraftSkill) {
      case "Weaponcrafting":
        craftData = weaponcraftStatic;
        break;
      case "Armorcrafting":
        craftData = acStatic;
        break;
      case "Clothworking":
        craftData = clothworkingStatic;
        break;
      case "Spellcrafting":
        craftData = scStatic;
        break;
      case "Alchemy":
        craftData = alcStatic;
        break;
      case "Tailoring":
        craftData = tailoringStatic;
        break;
      case "Fletching":
        craftData = fletchStatic;
        break;
      case "Metalworking":
        craftData = metalworkingStatic;
        break;
      case "Woodworking":
        craftData = woodworkStatic;
        break;
      case "Leathercrafting":
        craftData = leathercraftingStatic;
        break;
      default:
        console.error(`Unknown craft skill ${chosenCraftSkill}`)
        break;
    }

    const cd = craftData.filter(a => a.realm === playerInfo?.realm && a.skill <= playerInfo?.craftSkillValue + 100);
    for (let craftItem of cd) {
      for (let ingredient of craftItem.ingredients) {
        const required = ingredient.count * countToCraft;
        const validItems = inventoryItems.filter(a => a.id_nb.toLowerCase() === ingredient.id_nb.toLowerCase());
        let count = 0;
        for (let valid of validItems) {
          count += valid.count;
        }
        if (selectedItem?.id_nb === craftItem.id_nb) {
          console.log(`${ingredient.id_nb}: ${count}/${required}`);
        }
        const ingr: any = ingredient;
        ingr.hasEnough = count >= required;
        ingr.toBuy = required - count;
        ingr.current = count;
      }

    }
    if (!selectedItem) {
      setSelectedItem(cd[0]);
    }

    console.log("cdcd", cd);
    let categories: CraftCategory[] = [{
      "items": cd,
      name: "All"
    }]
    const playerCraftSkill = getCraftSkill();
    for (let craftItem of cd) {
      let split = craftItem.name.split(' ');
      let categoryName = "";
      if (split.length >= 3) {
        categoryName = split[split.length - 2] + " " + split[split.length - 1]
      } else if (split.length >= 2) {
        categoryName = split[split.length - 1]
      } else {
        categoryName = craftItem.name;
      }
      if (!categoryName.endsWith("s")) {
        //categoryName += "s";
      }
      let category = categories.find(a => a.name.toLowerCase() === categoryName.toLowerCase());
      if (!category) {
        category = {
          name: categoryName,
          items: []
        }
        categories.push(category);
      }
      if (playerCraftSkill + 100 >= craftItem.skill) {
        category.items.push(craftItem);
      }
    }

    let localParentCategories = [];
    for (let category of categories) {
      let parentCategoryName = category.name.includes(" ") ? category.name.split(' ')[0] : 'parent';
      let existingParent: any = localParentCategories.find(b => b.name === parentCategoryName);
      if (!existingParent) {
        existingParent = {
          name: parentCategoryName,
          children: [],
          lowestSkill: 1000
        }
        localParentCategories.push(existingParent);
      }
      existingParent.children.push(category);
      for (let item of category.items) {
        existingParent.lowestSkill = Math.min(existingParent.lowestSkill, item.skill);
      }
      console.log("existingPArent", existingParent);
    }
    console.log("localParentCategories", localParentCategories);
    localParentCategories.sort((a, b) => {
      return a.lowestSkill - b.lowestSkill;
    })
    setParentCraftCategories(localParentCategories);
    /*
    categories.sort((a: CraftCategory, b: CraftCategory) => {
      return a.name.localeCompare(b.name);
    })*/
    categories.sort((a: CraftCategory, b: CraftCategory) => {
      let aLowest = 0;
      for (let item of a.items) {
        aLowest = Math.min(aLowest, item.skill);
      }
      let bLowest = 0;
      for (let item of b.items) {
        bLowest = Math.min(bLowest, item.skill);
      }
      return aLowest - bLowest;
    })
    setCraftCategories(categories);
    //setCraftData(cd);

    if (openedCategories.length === 0) {
      //setOpenedCategories(["All"]);
    }



  }, [countToCraft, inventoryItems, playerInfo, chosenCraftSkill]);


  useEffect(() => {

    let buyButtonDisabled = true;
    if (!selectedItem) {
      return;
    }
    for (let ingredient of selectedItem.ingredients) {
      if (!ingredient.hasEnough) {
        buyButtonDisabled = false;
      }
    }

    setIsBuyButtonDisabled(buyButtonDisabled);

  }, [selectedItem, craftCategories]);

  useInterval(() => {
    setPercentage(a => {
      if (a >= 100) {
        return 0;
      }
      return a + 1;
    })
  }, craftingItem ? 33 : null);

  const getIngredientClassName = (ingredient: any) => {/*
    console.log("ingredient", ingredient);
    console.log("invitems", inventoryItems);

    const ingredientCountRequired = ingredient.count * countToCraft;
    const validItems = inventoryItems.filter(a => a.id_nb === ingredient.id_nb);
    let count = 0;
    for (let valid of validItems) {
      count += valid.count;
    }*/
    if (!ingredient.hasEnough) {
      return "text-neutral-500";
    }
    return "text-white";

  }

  const onBuyIngredients = async () => {
    console.log("onBuyIngredients")
    const { error } = await buyIngredients(selectedItem.ingredients);
    if (error) {
      console.log("error", error);
      refetchInventory();
      // error(error);
      setBuyError(error);
      return;
    }
    setBuyError("");
    refetchInventory();
  }
  const onClickCraft = async () => {
    if (craftingItem) {
      setCraftingItem(null);
      setPercentage(0)
    } else {
      await craftItem(selectedItem.id, countToCraft)
      getInventoryItems();
    }
  }
  const getCraftItemClassName = (item: any) => {

    if (selectedItem === item) {
      return "text-cyan-300";
    }
    const delta = item.skill - getCraftSkill();
    if (delta <= -50) {
      return "daoc-gray";
    };
    if (delta <= -31) {
      return "daoc-green";
    };
    if (delta <= -11) {
      return "daoc-blue";
    };
    if (delta <= 0) {
      return "daoc-yellow";
    };
    if (delta <= 19) {
      return "daoc-orange";
    };
    if (delta <= 49) {
      return "daoc-red";
    };
    return "daoc-purple";

    return item.skill >= (getCraftSkill() + 15) ? 'text-red-900' : 'text-white';
  }
  const onClickCategory = (category: CraftCategory) => {
    //setOpenedCategories([...openedCategories, category.name])
    if (openedCategories.includes(category.name)) {
      setOpenedCategories(a => a.filter(b => b !== category.name))
    } else {
      setOpenedCategories([...openedCategories, category.name])
    }
  }
  const getCraftSkill = () => {
    if (!chosenCraftSkill) return "";
    //
    switch (chosenCraftSkill) {
      case "Armorcrafting":
        return playerInfo?.craftSkills["ArmorCrafting"];
      case "Weaponcrafting":
        return playerInfo?.craftSkills["WeaponCrafting"];
      case "Metalworking":
        return playerInfo?.craftSkills["MetalWorking"];
      case "Leathercrafting":
        return playerInfo?.craftSkills["LeatherCrafting"];
      case "Spellcrafting":
        return playerInfo?.craftSkills["SpellCrafting"];
      case "Woodworking":
        return playerInfo?.craftSkills["WoodWorking"];
    }
    return playerInfo?.craftSkills[chosenCraftSkill];
  }

  const onChangeCraftSkill = async (skill: eCraftingSkill) => {
    const { error } = await changeCraftSkill(skill);
    if (error) {
      console.log("error", error);
      return;
    }
    console.log("Updatnig playerinfo!! changed skill");
    updatePlayerInfo();

  }
  const onSearchChange = (e: any) => {
    console.log("onSearchChange search", e);
    const search = e.target.value.toLowerCase();
    console.log("onSearchChange we la search for '" + search + "'");
    if (!search) {
      console.log("onSearchChange nothin");
      setSearchItemsToShow([]);
      return;
    }

    const toShow = [];
    for (let parent of parentCraftCategories) { 
      for (let category of parent.children) {
        if (category.name === "All" || category.name === "all") continue;

        console.log("onSearchChange category", category);
        toShow.push(...category.items.filter((item: any) => item.name.toLowerCase().includes(search)));

      }
    }
    toShow.sort((a, b) => a.skill - b.skill);
    console.log("onSearchChange toShow", toShow);
    setSearchItemsToShow(toShow);
  }
  return (
    <BTUIWindow width={461}>
      <div id="mainBTUI" className="ysabeau">
        <div className={`text-sm relative w-[461px] h-[756px] pl-[11px] pr-[34px] select-none bg_61p  overflow-y-auto  text-white text-base flex flex-col justify-start items-start gap-4`}>
          <button data-tauri-drag-region className='absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move'></button>
          <button onClick={() => getCurrent().close()} className='absolute right-[0px] top-0 w-[30px] h-[30px]'></button>

          {chosenCraftSkill == 'BasicCrafting' && (

            <div className='w-full h-full  flex flex-col'>
              <div>
                <div data-tauri-drag-region className='flex justify-between items-center rounded-t-md p-2 pr-0 sticky top-0'>
                  <div className='text-lg font-bold ysabeauBold'>Craft</div>
                  <div className='flex justify-start items-center'>


                    <Menu as="div" className="relative inline-block text-left">
                      <div>
                        <Menu.Button className="inline-flex w-full justify-center items-center rounded-md text-white focus:outline-none focus-visible:ring-2 focus-visible:ring-white/75">
                          <div>{chosenCraftSkill}</div>
                          <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="ml-1 w-4 h-4">
                            <path strokeLinecap="round" strokeLinejoin="round" d="m19.5 8.25-7.5 7.5-7.5-7.5" />
                          </svg>

                        </Menu.Button>
                      </div>
                      <Transition
                        as={Fragment}
                        enter="transition ease-out duration-100"
                        enterFrom="transform opacity-0 scale-95"
                        enterTo="transform opacity-100 scale-100"
                        leave="transition ease-in duration-75"
                        leaveFrom="transform opacity-100 scale-100"
                        leaveTo="transform opacity-0 scale-95"
                      >
                        <Menu.Items className="absolute left-0 mt-2 w-32 origin-top-left divide-y divide-gray-100 rounded-md bg-neutral-800 border border-2 border-neutral-600 shadow-lg ring-1 ring-black/5 focus:outline-none">
                          <div className="px-1 py-1 text-white ">
                            {craftSkills.map((skill: any) => (
                              <Menu.Item key={skill.name}>
                                {({ }) => (
                                  <button className="w-full mb-2 text-xs text-left hover:text-yellow-500" onClick={() => setChosenCraftSkill(skill.name)}>{skill.name}</button>
                                )}
                              </Menu.Item>
                            ))}

                          </div>
                        </Menu.Items>
                      </Transition>
                    </Menu>

                    <div className="ml-2 bg-neutral-900 relative w-[100px] h-6 rounded-md">
                      <div className='absolute inset-0 text-sm leading-none alignMiddle'>{getCraftSkill()}/1100</div>
                      <div className="absolute inset-0 bg-yellow-500 h-6" style={{ width: (getCraftSkill() / 1100) * 100 + '%' }}></div>
                    </div>
                  </div>

                </div>

                <div className="p-4 mt-2">
                  <div className="text-xl font-bold text-left w-full mb-2">Select a Tradeskill</div>
                  <button onClick={() => onChangeCraftSkill(eCraftingSkill.Alchemy)} className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 ">
                    <img src="/client/alchemy.jpg" className="w-10 h-10" />
                    <div>Alchemy</div>
                  </button>
                  <button onClick={() => onChangeCraftSkill(eCraftingSkill.ArmorCrafting)} className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 ">
                    <img src="/client/armorcraft.jpg" className="w-10 h-10" />
                    <div>Armorcraft</div>
                  </button>
                  <button onClick={() => onChangeCraftSkill(eCraftingSkill.Fletching)} className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 ">
                    <img src="/client/fletching.jpg" className="w-10 h-10" />
                    <div>Fletching</div>
                  </button>
                  <button onClick={() => onChangeCraftSkill(eCraftingSkill.SpellCrafting)} className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 ">
                    <img src="/client/spellcrafting.jpg" className="w-10 h-10" />
                    <div>Spellcrafting</div>
                  </button>
                  <button onClick={() => onChangeCraftSkill(eCraftingSkill.Tailoring)} className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 ">
                    <img src="/client/tailoring.jpg" className="w-10 h-10" />
                    <div>Tailoring</div>
                  </button>
                  <button onClick={() => onChangeCraftSkill(eCraftingSkill.WeaponCrafting)} className="bg-neutral-800 hover:bg-neutral-900 p-2 rounded-lg flex justify-start items-center gap-2 w-full mb-2 ">
                    <img src="/client/weaponcraft.jpg" className="w-10 h-10" />
                    <div>Weaponcraft</div>
                  </button>
                </div>
              </div>
            </div>
          )}
          {chosenCraftSkill !== 'BasicCrafting' && (
            <div className='w-full h-full  flex flex-col'>
              <div>
                <div data-tauri-drag-region className='flex justify-between items-center rounded-t-md p-2 pr-0 sticky top-0'>
                  <div className='text-lg font-bold ysabeauBold'>Craft</div>
                  <div className='flex justify-start items-center'>


                    <Menu as="div" className="relative inline-block text-left">
                      <div>
                        <Menu.Button className="inline-flex w-full justify-center items-center rounded-md text-white focus:outline-none focus-visible:ring-2 focus-visible:ring-white/75">
                          <div>{chosenCraftSkill}</div>
                          <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="ml-1 w-4 h-4">
                            <path strokeLinecap="round" strokeLinejoin="round" d="m19.5 8.25-7.5 7.5-7.5-7.5" />
                          </svg>

                        </Menu.Button>
                      </div>
                      <Transition
                        as={Fragment}
                        enter="transition ease-out duration-100"
                        enterFrom="transform opacity-0 scale-95"
                        enterTo="transform opacity-100 scale-100"
                        leave="transition ease-in duration-75"
                        leaveFrom="transform opacity-100 scale-100"
                        leaveTo="transform opacity-0 scale-95"
                      >
                        <Menu.Items className="absolute left-0 mt-2 w-32 origin-top-left divide-y divide-gray-100 rounded-md bg-neutral-800 border border-2 border-neutral-600 shadow-lg ring-1 ring-black/5 focus:outline-none">
                          <div className="px-1 py-1 text-white ">
                            {craftSkills.map((skill: any) => (
                              <Menu.Item key={skill.name}>
                                {({ }) => (
                                  <button className="w-full mb-2 text-xs text-left hover:text-yellow-500" onClick={() => {setChosenCraftSkill(skill.name); setSearchItemsToShow([])} }>{skill.name}</button>
                                )}
                              </Menu.Item>
                            ))}

                          </div>
                        </Menu.Items>
                      </Transition>
                    </Menu>

                    <div className="ml-2 bg-neutral-900 relative w-[100px] h-6 rounded-md">
                      <div className='absolute inset-0 text-sm leading-none alignMiddle' style={{ zIndex: 100 }}>{getCraftSkill()}/1100</div>
                      <div className="absolute inset-0 bg-yellow-500 h-6" style={{ width: (getCraftSkill() / 1100) * 100 + '%' }}></div>
                    </div>
                  </div>

                </div>
                <div className='h-[370px] w-full overflow-y-auto text-left'>
                  <input className="px-2 mx-2 my-1 w-[370px] bg-neutral-800 focus:outline-none" placeholder="Search for an item" onChange={(e) => onSearchChange(e)} />
                  {searchItemsToShow.length > 0 && searchItemsToShow.map((item: any) => (
                    <button key={'searchitem' + item.id_nb} onClick={() => setSelectedItem(item)} className={`${getCraftItemClassName(item)} px-4 w-full text-xs flex justify-start items-center`}>
                      <Tooltip overlayClassName='pop-in pointer-events-none' destroyTooltipOnHide={true} placement="top" trigger={['hover']} overlay={<ItemTooltip playerLevel={playerInfo?.level || 1} showIcon={false} item={item.item} />}>
                        <div style={{ background: getItemImageUrl2(item?.model, 1) }} className="mr-1 rounded-lg cursor-pointer border border-transparent w-[32px] h-[32px]"></div>

                      </Tooltip>
                      <div>{item.name}</div>
                      <div className='ml-auto'>{item.skill}</div>
                    </button>
                  ))}
                  {searchItemsToShow.length === 0 && parentCraftCategories.map((parent: any) => (
                    parent.children.map((category: any) => (
                      <div className='px-2'>
                        <button className='flex justify-start items-center' onClick={() => onClickCategory(category)}>
                          <div className={`w-[12px] h-[12px] rounded-full flex-none ${openedCategories.includes(category.name) ? 'bg-neutral-300' : 'border border-neutral-300'}`}></div>
                          <button className='text-left font-bold w-full px-1'>{category.name}</button>
                        </button>
                        {openedCategories.includes(category.name) && category.items.map((item: any) => (

                          <button key={item.id_nb} onClick={() => setSelectedItem(item)} className={`${getCraftItemClassName(item)} px-4 w-full text-xs flex justify-start items-center`}>
                            <Tooltip overlayClassName='pop-in pointer-events-none' destroyTooltipOnHide={true} placement="top" trigger={['hover']} overlay={<ItemTooltip playerLevel={playerInfo?.level || 1} showIcon={false} item={item.item} />}>
                              <div style={{ background: getItemImageUrl2(item?.model, 1) }} className="mr-1 rounded-lg cursor-pointer border border-transparent w-[32px] h-[32px]"></div>

                            </Tooltip>
                            <div>{item.name.replace(" " + category.name, "")}</div>
                            <div className='ml-auto'>{item.skill}</div>
                          </button>
                        ))}
                      </div>
                    ))
                  ))}
                </div>
                <div className='border-t border-neutral-800 text-white min-h-[60px] w-full p-2 py-2'>

                  {selectedItem && (
                    <div>
                      <div className='text-left mb-2 text-sm'>Crafting:</div>
                      <div className='flex justify-start items-center text-white'>
                        <div className='text-sm p-2 text-center w-12'>{countToCraft}</div>
                        <Tooltip overlayClassName='pop-in pointer-events-none' destroyTooltipOnHide={true} placement="top" trigger={['hover']} overlay={<ItemTooltip playerLevel={playerInfo?.level || 1} showIcon={false} item={selectedItem.item} />}>
                          <div style={{ background: getItemImageUrl2(selectedItem?.model, 1.5) }} className="mr-px rounded-lg cursor-pointer border border-transparent w-[48px] h-[48px]"></div>
                        </Tooltip>
                        <div className='relative text-base w-[210px] whitespace-nowrap'>
                          <div className={`relative bg-neutfral-800 h-8 z-0 w-full rounded-md`}>
                            <div className="absolute inset-0 bg-blue-500 bg-opacity-50 h-full rounded-md" style={{ width: (percentage) + '%' }}></div>

                          </div>
                          <div className="absolute inset-0 pl-2 z-10 text-left">{selectedItem.name}</div>

                        </div>
                      </div>
                      <div className='text-left my-2 text-sm'>Ingredients:</div>
                      <div className='flex flex-col gap-2 h-[165px] overflow-y-auto'>
                        {selectedItem.ingredients.map((ingredient: any, index: number) => (
                          <div className={`${getIngredientClassName(ingredient)} flex justify-start items-center  rounded-md ${index % 2 === 0 ? 'bg-neutral-800' : 'bg-neutral-900'}`}>
                            <div className={`${ingredient.current < 100 ? 'text-base' : 'text-xs'} p-2 text-center w-[50px]`}>{ingredient.current}/{ingredient.count * countToCraft}</div>
                            <div style={{ background: getItemImageUrl2(ingredient?.model, 1) }} className="mr-px rounded-lg cursor-pointer border border-transparent w-[32px] h-[32px]"></div>
                            <div className='pl-1 text-xs'>{ingredient.name}</div>
                          </div>
                        ))}
                      </div>


                    </div>
                  )}
                </div>
              </div>
              <div className="mt-auto flex justify-end items-center  w-full py-2 h-[45px] relative">

                {buyError && (
                  <div onClick={() => setBuyError("")} className='absolute w-[300px] left-[80px] top-[-55px] text-sm rounded-md bg-neutral-800 border border-neutral-600 px-4 py-2'>
                    <div className='text-red-500'>{buyError}</div>
                  </div>
                )}
                <div className=" flex justify-start items-center">
                  <button className='' onClick={() => setCountToCraft(a => Math.max(1, a - 1))}>
                    <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="w-6 h-6">
                      <path strokeLinecap="round" strokeLinejoin="round" d="M15.75 19.5 8.25 12l7.5-7.5" />
                    </svg>

                  </button>
                  <input onChange={(e) => setCountToCraft(e.target.valueAsNumber)} value={countToCraft} type="number" min={1} max={999} className='w-[40px] text-center bg-neutral-600 border border-black active:outline-none outline-none' />
                  <button onClick={() => setCountToCraft(a => Math.min(999, a + 1))}>
                    <svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" strokeWidth={1.5} stroke="currentColor" className="w-6 h-6">
                      <path strokeLinecap="round" strokeLinejoin="round" d="m8.25 4.5 7.5 7.5-7.5 7.5" />
                    </svg>

                  </button>
                </div>
                <button disabled={isBuyButtonDisabled} onClick={onBuyIngredients} className='ml-4 px-4 py-1 baseButton text-xs'>Buy Ingredients</button>
                <DAoCButton disabled={!isBuyButtonDisabled} onClick={onClickCraft} className='ml-4 w-32'>{craftingItem ? 'Cancel' : 'Craft'}</DAoCButton>
              </div>


            </div>
          )}
        </div >

        <div className='px-4 flex justify-start items-center'>
          <Link to="/btui/craft">
            <DAoCButton disabled={true} onClick={() => { }} className='w-32 rounded-b-lg ysabeauBold'>Craft</DAoCButton>
          </Link>
          <Link to="/btui/salvage">
            <DAoCButton onClick={() => { }} className='ml-4 w-32 rounded-b-lg ysabeauBold'>Salvage</DAoCButton>
          </Link>
          <DAoCButton onClick={() => { openWindow({ WindowName: "Enhance" }) }} className='ml-4 w-32 rounded-b-lg ysabeauBold'>Enhance</DAoCButton>
        </div>
      </div>
    </BTUIWindow>
  )
}
class CraftCategory {
  name: string;
  items: Array<any>;
  constructor(name: string) {
    this.name = name;
    this.items = [];
  }
}
export enum eCraftingSkill {
  NoCrafting = 0,
  WeaponCrafting = 1,
  ArmorCrafting = 2,
  SiegeCrafting = 3,
  Alchemy = 4,
  MetalWorking = 6,
  LeatherCrafting = 7,
  ClothWorking = 8,
  GemCutting = 9,
  HerbalCrafting = 10,
  Tailoring = 11,
  Fletching = 12,
  SpellCrafting = 13,
  WoodWorking = 14,
  BasicCrafting = 15,
  _Last = 15,
}
export default Craft

