import { useEffect, useState } from 'react'
import './../shared.css'
import './../components/tooltip.css';
import { GetShortString, getItemImageUrl2 } from '../../util'
import DAoCButton from '../components/DAoCButton';
import SellItemsTab, { formatTimeAgo } from '../components/SellItemsTab';

import { ToastContainer, toast } from 'react-toastify';
import 'react-toastify/dist/ReactToastify.css';
import SoldItemsTab from '../components/SoldItemsTab';
import DAoCCheckbox from '../components/DAoCCheckbox';
import { CONFIG } from '../../config';

enum eMarketSearchType {
  None = 'None',
  AllArmor = 'AllArmor',
  AllWeapons = 'AllWeapons',
  AllJewelry = 'AllJewelry',
  AllPotions = 'AllPotions',

  //armor
  Cloth = 'Cloth',
  Leather = 'Leather',
  Studded = 'Studded',
  Chain = 'Chain',


  //jewelry
  Bracers = 'Bracer',
  Cloaks = 'Cloak',
  Jewels = 'Jewel',
  Necklaces = 'Necklace',
  Rings = 'Ring',
  Waists = 'Waist',


  Swords = 'Swords',
  Axes = 'Axes',
  Hammers = 'Hammers',

  Scythes = 'Scythes',
  LargeWeapons = 'LargeWeapons',

  Staffs = 'Staffs',
}
class Menu {
  name!: string;
  value!: string;
  children?: Menu[];
}
export class InventoryItem {
  id_nb!: string;
  objectId!: string;
  name!: string;
  model!: number;
  price!: number;
  secondsSinceList!: number;
  count!: number;
  level!: number;
  isTradable!: boolean;
  object_type!: number;
  item_type!: number;
  hand!: number;
  dps_af!: number;
  spd_abs!: number;
  damage_type?: number;
  isTrash?: number;

  bonus1?: number;
  bonus2?: number;
  bonus3?: number;
  bonus4?: number;
  bonus5?: number;
  bonus6?: number;
  bonus7?: number;
  bonus8?: number;
  bonus9?: number;
  bonus10?: number;
  bonus1Type?: number;
  bonus2Type?: number;
  bonus3Type?: number;
  bonus4Type?: number;
  bonus5Type?: number;
  bonus6Type?: number;
  bonus7Type?: number;
  bonus8Type?: number;
  bonus9Type?: number;
  bonus10Type?: number;

  salvage?: {
    id_nb: string;
    name: string;
    model: number;
    count: number;
  }



}
class SearchFilter {
  minLevel!: number;
  maxLevel!: number;
  minQuality!: number;
  searchTerm?: string;
  searchType?: string;

  minPrice!: number;
  maxPrice!: number;

}
const DefaultSearchFilter: SearchFilter = {
  minLevel: 1,
  maxLevel: 51,
  minQuality: 90,
  searchTerm: "",
  searchType: "",
  minPrice: 0,
  maxPrice: 0,
};
function AuctionHouse() {

  //we need to change this to be dynamic based on the player's realm
  const menus: Menu[] = [
    {
      name: "Armor",
      value: eMarketSearchType.AllArmor.toString(),
      children: [
        {
          name: "Cloth",
          value: eMarketSearchType.Cloth.toString(),
        },
        {
          name: "Leather",
          value: eMarketSearchType.Leather.toString(),
        },
        {
          name: "Studded",
          value: eMarketSearchType.Studded.toString(),
        },
        {
          name: "Chain",
          value: eMarketSearchType.Chain.toString(),
        },
      ]
    },
    {
      name: "Weapons",
      value: eMarketSearchType.AllWeapons.toString(),
      children: [
        {
          name: "Swords",
          value: eMarketSearchType.Swords.toString(),
        },
        {
          name: "Axes",
          value: eMarketSearchType.Axes.toString(),
        },
        {
          name: "Hammers",
          value: eMarketSearchType.Hammers.toString(),
        },
      ]
    },
    {
      name: "Jewelry",
      value: eMarketSearchType.AllJewelry.toString(),
      children: [
        {
          name: "Bracers",
          value: eMarketSearchType.Bracers.toString(),
        },
        {
          name: "Cloaks",
          value: eMarketSearchType.Cloaks.toString(),
        },
        {
          name: "Jewels",
          value: eMarketSearchType.Jewels.toString(),
        },
        {
          name: "Rings",
          value: eMarketSearchType.Rings.toString(),
        },
        {
          name: "Necklaces",
          value: eMarketSearchType.Necklaces.toString(),
        },
      ]
    },
    {
      name: "Potions",
      value: eMarketSearchType.AllPotions.toString()
    },
  ];

  const [toggledType, setToggledType] = useState<string>("");
  const [results, setResults] = useState<null | Array<any>>(null);

  const [toggledMenu, setToggledMenu] = useState<string>("");

  const [authToken, setAuthToken] = useState<string>("");
  const [selectedItem, setSelectedItem] = useState<InventoryItem | null>(null);

  const [showAdvancedFilters, setShowAdvancedFilters] = useState<boolean>(false);
  const [searchFilter, setSearchFilter] = useState<SearchFilter>(DefaultSearchFilter);

  useEffect(() => {

    const searchParams = new URLSearchParams(location.search);
    setAuthToken(searchParams.get("btToken") || "");

  }, [location.search]);

  const search = async () => {
    console.log("search", {
      searchFilter,
    })
    setShowAdvancedFilters(false);
    let response = await fetch(`http://${CONFIG.SERVER_IP}:5000/searchmarket`, {
      method: "POST",
      body: JSON.stringify({
        searchTerm: searchFilter.searchTerm,
        searchType: toggledMenu
      }),
      headers: { "Content-type": "application/json; charset=UTF-8", "BT": authToken },
    });
    let respBody = await response.json();
    console.log("results", respBody);
    if (!respBody.items) {
      error(respBody.error);
    }
    setResults(respBody.items);
  }
  const reset = () => {
    setResults(null);
    setSearchFilter(DefaultSearchFilter);
    setToggledType("");
    setToggledMenu("");
    setSelectedItem(null);
  }

  const onContextMenu = async (e: any, item: any) => {
    console.log("type", item);
    e.preventDefault();

    let response = await fetch(`http://${CONFIG.SERVER_IP}:5000/delveItem`, {
      method: "POST",
      body: JSON.stringify({
        objectId: item.objectId
      }),
      headers: { "Content-type": "application/json; charset=UTF-8", "BT": authToken },
    });
    let respBody = await response.json();
    console.log("resp", respBody);

  }
  const buyItem = async () => {
    if (!selectedItem) return;
    const response = await fetch(`http://${CONFIG.SERVER_IP}:5000/buyItem`, {
      method: "POST",
      body: JSON.stringify({
        objectId: selectedItem.objectId,
        price: selectedItem.price
      }),
      headers: { "Content-type": "application/json; charset=UTF-8", "BT": authToken },
    });
    let respBody = await response.json();
    if (respBody.error) {
      error(respBody.error);
    } else {
      success(`You bought ${selectedItem.name} for ${GetShortString(selectedItem.price)}`);
    }
    await search();
    setSelectedItem(null);
  }
  const error = (msg: string) => {

    toast.error(msg, {
      "position": "top-left",
      theme: "dark",
      autoClose: 3000,
      hideProgressBar: true,
    });
  }
  const success = (msg: string) => {

    toast.success(msg, {
      "position": "top-left",
      theme: "dark",
      autoClose: 3000,
      hideProgressBar: true,
    });
  }

  const daocInputClasses = "daocInput focus:outline-none ";
  const daocSmallInputClasses = "daocInputSmall focus:outline-none  ";
  const [toggledTab, setToggledTab] = useState<"browse" | "sell" | "sold">("browse");
  const [minPrice, setMinPrice] = useState<{
    silver: number,
    gold: number,
    platinum: number
  }>({
    silver: 0,
    gold: 0,
    platinum: 0
  });
  const [maxPrice,] = useState<{
    silver: number,
    gold: number,
    platinum: number
  }>({
    silver: 0,
    gold: 0,
    platinum: 0
  });

  useEffect(() => {
    setSearchFilter({
      ...searchFilter,
      minPrice: minPrice.platinum * 100000 + minPrice.gold * 10000 + minPrice.silver * 1000,

      maxPrice: minPrice.platinum * 100000 + minPrice.gold * 10000 + minPrice.silver * 1000
    })

  }, [minPrice, maxPrice])
  return (
    <>
      <main className="w-[1000px] h-[620px]   text-base">
        f
        <ToastContainer />
        {toggledTab === "browse" && (
          <div className='h-[620px] bg-neutral-800 rounded-md border rounded-bl-none border-[#A57A4C] border-l-[#B6AFAA] border-r-[#B6AFAA] border-b-[#393939] border-t-[#B8875A]'>
            <div className='font-bold rounded-lg border border-black py-1 text-center outlineText'>
              Market Explorer
            </div>
            <div className='text-left flex justify-start items-center p-2 px-4 gap-8 border border-neutral-700'>
              <div>
                <div className='mb-px text-neutral-200'>Name</div>

                <input className={`px-2 ${daocInputClasses}`} value={searchFilter.searchTerm} onChange={(e) => setSearchFilter({ ...searchFilter, searchTerm: e.target.value })} />
              </div>
              <div>
                <div className='mb-px text-neutral-200'>Level Range</div>
                <div className='flex justify-start items-start gap-2'>
                  <input className={`px-2  ${daocSmallInputClasses}`} type="number" value={searchFilter.minLevel} onChange={(e) => setSearchFilter({ ...searchFilter, minLevel: e.target.valueAsNumber })} min={1} max={51} />
                  <div>-</div>
                  <input className={`px-2  ${daocSmallInputClasses}`} type="number" value={searchFilter.maxLevel} onChange={(e) => setSearchFilter({ ...searchFilter, maxLevel: e.target.valueAsNumber })} min={1} max={51} />
                </div>
              </div>

              <div>
                <div className='mb-px text-neutral-200'>Max Price</div>
                <div className='flex justify-start items-center gap-px'>
                  <input type='number' min={0} value={minPrice.platinum} max={999} onChange={(e) => { if (e.target.valueAsNumber > 99) return; setMinPrice({ ...minPrice, platinum: e.target.valueAsNumber }) }} className={`daocInputSmaller`} />
                  <img src="platinum.png" className='w-[12px] h-[8px] mr-2' />
                  <input type='number' min={0} value={minPrice.gold} max={999} onChange={(e) => { if (e.target.valueAsNumber > 999) return; setMinPrice({ ...minPrice, gold: e.target.valueAsNumber }) }} className={`daocInputSmaller`} />
                  <img src="gold.png" className='w-[12px] h-[8px] mr-2' />
                  <input type='number' min={0} value={minPrice.silver} max={99} onChange={(e) => { if (e.target.valueAsNumber > 99) return; setMinPrice({ ...minPrice, silver: e.target.valueAsNumber }) }} className='daocInputSmaller' />
                  <img src="silver.png" className='w-[12px] h-[8px] mr-2' />
                </div>
              </div>
              <div className='ml-auto'>
                <DAoCButton onClick={search} className='w-[150px]'>SEARCH</DAoCButton>
              </div>
            </div>
            <div className='flex  items-stretch p- py-0 mb-4'>
              <div className="w-[200px] text-sm px-2 pt-2 border-r border-neutral-700">
                <div className='h-[360px] overflow-y-auto overflow-x-hidden mb-4'>
                  {menus.map((menu) => (
                    <div>
                      {/*<button onClick={() => { setToggledMenu(menu.value); setToggledType(menu.value + ".") }} className={`${toggledType.includes(`${menu.value}.`) ? 'bg-[#212121] border border-l-[10px] border-yellow-600' : 'bg-[#212121] border-none '} mb-1 rounded-md w-full text-left py-2 px-2 hover:bg-neutral-700`}>{menu.name}</button>*/}
                      <button onClick={() => { setToggledMenu(menu.value); setToggledType(menu.value + ".") }} className={`toggleButton ${toggledType.includes(`${menu.value}.`) ? 'current' : ''} text-lg w-[170px] h-[36px] mb-1 rounded-md w-full text-left py-2 px-2`}>
                        <div className='text'>{menu.name}</div>
                      </button>
                      {toggledType.includes(`${menu.value}.`) && (
                        <div className={`pl-4 ${(menu.children?.length || 0) > 0 ? 'mb-2' : ''}`}>

                          {menu.children?.map((child) => (
                            <div>
                              <button onClick={() => { setToggledMenu(child.value); setToggledType(`${menu.value}.${child.value}`) }} className={`toggleButton ${toggledType.includes(`.${child.value}`) ? 'current' : ''} mb-1 w-[165px] h-[34px] text-left py-2 px-2 text-base`}><div className="text">{child.name}</div></button>
                              {toggledMenu === child.value && (
                                <div className='pl-4'>

                                  {/*subtype.subtypes.map((subsubtype) => (
                              <div>
                                <button className={`${toggledSubType === subsubtype ? 'bg-neutral-700 border border-neutral-600' : 'bg-neutral-800'} mb-1 rounded-md w-full text-left py-2 px-2 hover:bg-neutral-700`}>{subsubtype}</button>
                              </div>
                            ))*/}
                                </div>
                              )}
                            </div>
                          ))}
                        </div>
                      )}
                    </div>
                  ))}
                </div>

                <DAoCButton className={`w-full ${showAdvancedFilters ? 'current' : ''}`} onClick={() => setShowAdvancedFilters(!showAdvancedFilters)}>ADVANCED</DAoCButton>
              </div>
              {showAdvancedFilters ? (
                <div className=' flex-grow overflow-hidden h-[410px] p-4'>
                  <div className='flex justify-start items-center gap-px'>
                    <div className='font-bold mr-2  w-24 text-left'>Min Quality</div>
                    <input type='number' min={0} value={searchFilter.minQuality} onChange={(e) => setSearchFilter({ ...searchFilter, minQuality: e.target.valueAsNumber })} className={`daocInputSmaller px-2`} />

                  </div>
                  <DAoCCheckbox onToggled={() => { }}>
                    <div>Only Show Useable Items</div>
                  </DAoCCheckbox>
                  
                  <DAoCCheckbox onToggled={() => { }}>
                    <div>Visual Effects</div>
                  </DAoCCheckbox>

                  <DAoCCheckbox onToggled={() => { }}>
                    <div>Enhanced Items</div>
                  </DAoCCheckbox>
                </div>
              ) : (
                <div className=' flex-grow overflow-hidden h-[433px] rounded-md'>
                  <div className='rounded-t-lg text-left text-[#94EF7B]  px-2 flex justify-start items-center'>
                    <div className="w-[300px] mr-1 outlineText">Name</div>
                    <div className="w-[100px] outlineText">Level</div>
                    <div className="w-[150px] outlineText">Listed</div>
                    <div className="w-[100px] outlineText">Price</div>
                  </div>
                  <div className='overflow-y-auto h-96'>
                    {results === null && (
                      <div className='pt-32 text-lg font-bold outlineText'>No Results</div>
                    )}
                    {results?.length === 0 && (
                      <div className='pt-32 text-lg font-bold outlineText'>No Results</div>
                    )}
                    {results?.map((item: any) => (
                      <button className={`${selectedItem === item ? 'text-yellow-500' : ''} flex justify-start items-center px-2 text-left w-full bg-transparent`} onContextMenu={(e: any) => onContextMenu(e, item)} onClick={() => setSelectedItem(item)}>
                        <div style={{ background: getItemImageUrl2(item?.model, 1) }} className="mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]"></div>

                        <div className="w-[268px]">{item.name}</div>
                        <div className="w-[100px]">{item.level}</div>
                        <div className="w-[150px]">{formatTimeAgo(item.secondsSinceList)}</div>
                        <div className="w-[100px]">{GetShortString(item.price)}</div>
                      </button>
                    ))}
                  </div>
                </div>
              )}
            </div>
            <div className="py-2 bg-[#212121] rounded-md text-center flex justify-between items-center border-t border-neutral-700">
              <div className='w-[200px]'>
                <button className='w-[150px] btn px-8 text-xs' onClick={() => { reset() }}>Reset Filters</button>
              </div>
              {/*<button className='w-[150px] btn px-8 text-xs mr-4' disabled={selectedItem === null} onClick={() => { buyItem() }}>Buy Item</button>*/}
              <DAoCButton className='w-[150px] text-xs mr-4' disabled={selectedItem === null} onClick={() => { buyItem() }}>Buy Item</DAoCButton>
            </div>

          </div>
        )}



        {toggledTab === "sell" && (
          <SellItemsTab error={error} authToken={authToken} />
        )}
        {toggledTab === "sold" && (
          <SoldItemsTab error={error} authToken={authToken} />
        )}
        <div className="bg-transparent flex justify-start items-center px-1">

          {/*
          <DAoCButton onClick={() => setToggledTab('browse')} className={`rounded-t-none ${toggledTab === 'browse' ? 'daocbuttonSelected' : ''}`}>BROWSE</DAoCButton>
          <div className="ml-0">
            <DAoCButton onClick={() => setToggledTab('sell')} className={`rounded-t-none ${toggledTab === 'sell' ? 'daocbuttonSelected' : ''}`}>SELL</DAoCButton>
                </div>*/}

          <button onClick={() => setToggledTab('browse')} className={`charCreationButton  ${toggledTab === 'browse' ? 'current' : ''} w-[150px] h-[32px] px-8 rounded-b-2xl text-lg  ${toggledTab === 'browse' ? 'text-yellow-500' : ''} `}>
            <div className='text outlineText'>BROWSE</div>
          </button>
          <div className="ml-2">
            <button onClick={() => setToggledTab('sell')} className={`charCreationButton ${toggledTab === 'sell' ? 'current' : ''} w-[150px] h-[32px] px-8 rounded-b-2xl text-lg ${toggledTab === 'sell' ? 'text-yellow-500' : ''}`}>
              <div className='text outlineText'>SELL</div>
            </button>
          </div>
          <div className="ml-2">
            <button onClick={() => setToggledTab('sold')} className={`charCreationButton ${toggledTab === 'sold' ? 'current' : ''} w-[150px] h-[32px] px-8 rounded-b-2xl text-lg ${toggledTab === 'sell' ? 'text-yellow-500' : ''}`}>
              <div className='text outlineText'>SOLD</div>
            </button>
          </div>
        </div>
      </main >
    </>
  )
}

export default AuctionHouse

