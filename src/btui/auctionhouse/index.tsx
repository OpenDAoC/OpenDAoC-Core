import { useEffect, useRef, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import {
    GetShortString,
    WindowType,
    eInventorySlot,
    eObjectType,
    getItemImageUrl2,
    setWindowHasFocus,
} from "../../util";
import DAoCButton from "../components/DAoCButton";
import SellItemsTab, { formatTimeAgo } from "../components/SellItemsTab";

import { ToastContainer, toast } from "react-toastify";
import "react-toastify/dist/ReactToastify.css";
import SoldItemsTab from "../components/SoldItemsTab";
import BTInput from "../components/BTInput";
import DAoCCheckbox from "../components/DAoCCheckbox";
import { CONFIG } from "../../config";
import { httpPost } from "../../http/http";
import { usePlayerInfo } from "../../hooks/usePlayerInfo";
import itemtypes from "../../data/itemtypes.json";
import BTUIWindow from "../components/BTUIWindow";
import DAoCStatSelection from "../components/DAoCStatSelection";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";

class Menu {
    name!: string;
    value!: string;
    children?: Menu[];
    key!: string;
    searchData?: {
        name?: string;
        objectType?: number;
        itemType?: number;
    };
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
    conditionPercent!: number;
    quality!: number;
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
    };
    slot?: number;

    enhancedBy?: string;
    enchancementType?: number;
    craftedBy?: string;
    craftedIn?: string;

    enhancePointsNeeded?: number;
}
class SearchFilter {
    page!: number;
    sortBy!: "name" | "level" | "price" | "listed";
    sortByDirection!: "asc" | "desc";
    minLevel!: number;
    maxLevel!: number;
    minQuality!: number;
    searchTerm?: string;
    searchType?: string;

    minPrice!: number;
    maxPrice!: number;
    effects!: boolean;
    useableOnly!: boolean;

    stat1Value?: number;
    stat1Type?: number;

    stat2Value?: number;
    stat2Type?: number;

    stat3Value?: number;
    stat3Type?: number;
}
const DefaultSearchFilter: SearchFilter = {
    minLevel: 1,
    maxLevel: 51,
    minQuality: 90,
    searchTerm: "",
    searchType: "",
    minPrice: 0,
    maxPrice: 0,
    effects: false,
    useableOnly: false,
    sortBy: "level",
    sortByDirection: "asc",
    page: 1,
};

function AuctionHouse() {
    //we need to change this to be dynamic based on the player's realm

    const [menus, setMenus] = useState<Menu[]>([]);

    const [toggledType, setToggledType] = useState<string>("");
    const [results, setResults] = useState<null | Array<any>>(null);
    const [isSearching, setIsSearching] = useState<boolean>(false);
    const [, setToggledMenu] = useState<string>("");

    const [selectedMenu, setSelectedMenu] = useState<Menu | undefined>(undefined);
    const [selectedItem, setSelectedItem] = useState<InventoryItem | null>(null);

    const [showAdvancedFilters, setShowAdvancedFilters] = useState<boolean>(true);
    const [searchFilter, setSearchFilter] = useState<SearchFilter>(DefaultSearchFilter);

    const [config] = useState<{
        gamePath: string;
        lastPatchVersion?: string;
        devMode: boolean;
        keyBindings?: {
            craft: string;
            map: string;
            journal: string;
        };
    }>();

    let { playerInfo } = usePlayerInfo();
    useEffect(() => {
        let itemTypesA: any = itemtypes;
        /*
    const modelData = [{"objectType": 0, "model": 603},{"objectType": 2, "model": 14},{"objectType": 3, "model": 310},{"objectType": 4, "model": 643},{"objectType": 5, "model": 471},{"objectType": 6, "model": 6},{"objectType": 7, "model": 26},{"objectType": 8, "model": 19},{"objectType": 9, "model": 569},{"objectType": 10, "model": 226},{"objectType": 11, "model": 310},{"objectType": 12, "model": 320},{"objectType": 13, "model": 315},{"objectType": 14, "model": 328},{"objectType": 15, "model": 564},{"objectType": 16, "model": 334},{"objectType": 17, "model": 316},{"objectType": 18, "model": 471},{"objectType": 19, "model": 446},{"objectType": 20, "model": 14},{"objectType": 21, "model": 455},{"objectType": 22, "model": 576},{"objectType": 23, "model": 469},{"objectType": 24, "model": 857},{"objectType": 25, "model": 964},{"objectType": 26, "model": 932},{"objectType": 27, "model": 3476},{"objectType": 28, "model": 19},{"objectType": 31, "model": 139},{"objectType": 32, "model": 139},{"objectType": 33, "model": 62},{"objectType": 34, "model": 824},{"objectType": 35, "model": 834},{"objectType": 36, "model": 93},{"objectType": 37, "model": 423},{"objectType": 38, "model": 428},{"objectType": 40, "model": 499},{"objectType": 41, "model": 103},{"objectType": 42, "model": 59},{"objectType": 43, "model": 1634},{"objectType": 44, "model": 1636},{"objectType": 45, "model": 228},{"objectType": 46, "model": 2538},{"objectType": 47, "model": 605},{"objectType": 48, "model": 116},{"objectType": 49, "model": 1324},{"objectType": 50, "model": 2912},{"objectType": 51, "model": 1339},{"objectType": 52, "model": 522},{"objectType": 53, "model": 593},{"objectType": 54, "model": 1489},{"objectType": 55, "model": 1496},{"objectType": 56, "model": 522},{"objectType": 57, "model": 555},{"objectType": 58, "model": 61},{"objectType": 59, "model": 520},{"objectType": 60, "model": 520},{"objectType": 61, "model": 520},{"objectType": 62, "model": 520},{"objectType": 63, "model": 520},{"objectType": 64, "model": 520},{"objectType": 66, "model": 555},{"objectType": 67, "model": 61},{"objectType": 68, "model": 1490},{"objectType": 69, "model": 522},{"objectType": 70, "model": 522},{"objectType": 71, "model": 522},{"objectType": 83, "model": 2605}];

    let itemTypesA: any = itemtypes;
    console.log("[Auction] itemTypesA", itemTypesA);
    for (let key of Object.keys(itemtypes)) {

      const anyKey: any = key;
    //  let realmItemTypes = itemTypesA[anyKey];
      
      for (let realmItemType of realmItemTypes) {
        console.log(`[Auction] realmItemType ${realmItemType.name}`, realmItemType);
        for (let objectTypeDump of realmItemType.objectTypeDumps) {
          console.log(`[Auction] objectTypeDump `, objectTypeDump);
          const objectType = objectTypeDump.objectType;
          for (let itemType of objectTypeDump.itemTypes) {
            console.log(`[Auction] itemType ${itemType.itemType} ${itemType.name}`)
            let model = modelData.find((m) => m.objectType === objectType && m.itemType === itemType.itemType);
            if (model) {
              console.log("[Auction] Updated model");
              itemType.model = model.model;
            } else {
              console.log("[Auction] cant find");
            }
          }
          if (objectTypeDump.itemTypes.length === 0) {
            console.log("[Auction] no itemTypes", objectTypeDump);
            let model = modelData.find((m) => m.objectType === objectType);
            if (model) {
              console.log("[Auction] Updated model");
              objectTypeDump.model = model.model;
            }
          }
        }
      }
    }*/
        console.log("[Auction] itemTypesA", itemtypes);
        console.log("[Auction] itemTypesA", JSON.stringify(itemtypes));

        // useEffect(() => {
        //     // this hook will get called every time myArr has changed
        //     // perform some action every time myArr is updated
        //     console.debug("Updated State", config);
        // }, [config]);

        let menus: Menu[] = [];

        //console.log(`[Auction]: ${JSON.stringify(playerInfo)}`);
        // if no player lets set it to HIB!!!
        for (let parent of itemTypesA[playerInfo ? playerInfo.realm.toString() : 3]) {
            let menu = new Menu();
            menu.name = parent.name;
            menu.value = parent.name;
            menu.key = parent.name;
            menu.children = [];
            menu.searchData = { name: parent.name };
            menus.push(menu);
            if (parent.name === "Jewelry") {
                menu.children.push({
                    name: "Bracer",
                    value: "Bracer",
                    key: "Bracer",
                    searchData: {
                        objectType: eObjectType.Magical,
                        itemType: eInventorySlot.LeftBracer,
                    },
                });
                menu.children.push({
                    name: "Cloak",
                    value: "Cloak",
                    key: "Cloak",
                    searchData: { objectType: eObjectType.Magical, itemType: eInventorySlot.Cloak },
                });
                menu.children.push({
                    name: "Jewel",
                    value: "Jewel",
                    key: "Jewel",
                    searchData: {
                        objectType: eObjectType.Magical,
                        itemType: eInventorySlot.Jewellery,
                    },
                });
                menu.children.push({
                    name: "Ring",
                    value: "Ring",
                    key: "ring",
                    searchData: {
                        objectType: eObjectType.Magical,
                        itemType: eInventorySlot.LeftRing,
                    },
                });
                menu.children.push({
                    name: "Necklace",
                    value: "Necklace",
                    key: "Necklace",
                    searchData: { objectType: eObjectType.Magical, itemType: eInventorySlot.Neck },
                });
                menu.children.push({
                    name: "Waist",
                    value: "Waist",
                    key: "Waist",
                    searchData: { objectType: eObjectType.Magical, itemType: eInventorySlot.Waist },
                });
                continue;
            }
            for (let objectType of parent.objectTypeDumps) {
                let childMenu = new Menu();
                childMenu.name = objectType.name;
                childMenu.value = objectType.objectType;
                childMenu.children = [];
                childMenu.key = `${menu.key}.${objectType.name}`;
                childMenu.searchData = { objectType: objectType.objectType, itemType: 0 };
                menu.children.push(childMenu);

                if (objectType.itemTypes) {
                    console.log("[Auction] objectType.itemTypes", objectType.itemTypes);
                    for (let itemType of objectType.itemTypes) {
                        let itemTypeMenu = new Menu();
                        itemTypeMenu.name = itemType.name;
                        itemTypeMenu.value = itemType.itemType;
                        itemTypeMenu.key = `${menu.key}.${objectType.name}.${itemType.name}`;
                        itemTypeMenu.searchData = {
                            objectType: objectType.objectType,
                            itemType: itemType.itemType,
                        };

                        childMenu.children.push(itemTypeMenu);
                    }
                }
            }
        }
        menus.push({
            name: "Potions",
            value: "Potions",
            key: "Potions",
            searchData: { objectType: eObjectType.Magical },
        });

        for (let utility = 5; utility < 80; utility++) {
            let price = (utility * utility * utility * utility) / 3;
            console.log(`[Auction] Utility ${utility} being listed for ${GetShortString(price)}`);
        }
        console.log("[Auction] menus", menus);
        setMenus(menus);
    }, [playerInfo]);
    const search = async () => {
        console.log("[Auction] search", {
            searchFilter,
        });
        setShowAdvancedFilters(false);
        setResults([]);
        setIsSearching(true);
        console.log("[Auction] selectedMenu", selectedMenu);
        searchFilter.stat1Value = stat1Ref.current || 0;
        searchFilter.stat1Type = stat1TypeRef.current || 0;
        searchFilter.stat2Value = stat2Ref.current || 0;
        searchFilter.stat2Type = stat2TypeRef.current || 0;
        searchFilter.stat3Value = stat3Ref.current || 0;
        searchFilter.stat3Type = stat3TypeRef.current || 0;
        let response = await httpPost(
            `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/searchmarket`,
            {
                searchTerm: searchFilter.searchTerm,
                // searchType: toggledMenu,
                ...selectedMenu?.searchData,
                ...searchFilter,
            },
        );
        setIsSearching(false);
        console.log("[Auction] results", response);
        if (!response.items) {
            error(response.error);
        }
        setResults(response.items);
    };
    const reset = () => {
        setResults(null);
        setSearchFilter(DefaultSearchFilter);
        setToggledType("");
        setToggledMenu("");
        setSelectedItem(null);
        setSelectedMenu(undefined);
    };

    const onContextMenu = async (e: any, item: any) => {
        console.log("[Auction] type", item);
        e.preventDefault();

        let response = await httpPost(
            `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/delveItem`,
            {
                objectId: item.objectId,
            },
        );
        console.log("[Auction] resp", response);
    };
    const buyItem = async () => {
        if (!selectedItem) return;
        const response = await httpPost(
            `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/market/buy`,
            {
                objectId: selectedItem.objectId,
                price: selectedItem.price,
            },
        );
        if (response.error) {
            error(response.error);
        } else {
            success(`You bought ${selectedItem.name} for ${GetShortString(selectedItem.price)}`);
        }
        await search();
        setSelectedItem(null);
    };
    const error = (msg: string) => {
        toast.error(msg, {
            position: "top-left",
            theme: "dark",
            autoClose: 3000,
            hideProgressBar: true,
        });
    };
    const success = (msg: string) => {
        toast.success(msg, {
            position: "top-left",
            theme: "dark",
            autoClose: 3000,
            hideProgressBar: true,
        });
    };

    const daocInputClasses = "daocInput focus:outline-none ";
    const daocSmallInputClasses = "daocInputSmall focus:outline-none  ";
    const [toggledTab, setToggledTab] = useState<"browse" | "sell" | "sold">("browse");
    const [minPrice] = useState<{
        silver: number;
        gold: number;
        platinum: number;
    }>({
        silver: 0,
        gold: 0,
        platinum: 0,
    });
    const [maxPrice, setMaxPrice] = useState<{
        silver: number;
        gold: number;
        platinum: number;
    }>({
        silver: 0,
        gold: 0,
        platinum: 0,
    });

    /*
  const [advancedFilters, setAdvancedFilters] = useState<{
    effects: boolean,
    useableOnly: boolean
  }>({
    effects: false,
    useableOnly: false
  });*/
    useEffect(() => {
        setSearchFilter({
            ...searchFilter,
            minPrice: minPrice.platinum * 100000 + minPrice.gold * 10000 + minPrice.silver * 100,

            maxPrice: maxPrice.platinum * 100000 + maxPrice.gold * 10000 + maxPrice.silver * 100,
        });
    }, [minPrice, maxPrice]);
    const stat1Ref = useRef(null);
    const stat1TypeRef = useRef(null);

    const stat2Ref = useRef(null);
    const stat2TypeRef = useRef(null);

    const stat3Ref = useRef(null);
    const stat3TypeRef = useRef(null);

    const SIZE = {
        Width: 1000,
        Height: 620,
    };

    return (
        <BTUIWindow
            width={SIZE.Width}
            height={SIZE.Height}
            type={WindowType.AuctionHouse}
            containerClassName={`bg_152p  w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
        >
            <div id="mainBTUI">
                <div className=" pl-[10px] pr-[33px]  select-none   text-base text-white relative">
                    <button
                        data-tauri-drag-region
                        className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
                    ></button>
                    <button
                        onClick={() => getCurrentWebviewWindow().minimize()}
                        className="absolute right-[0px] top-0 w-[30px] h-[30px]"
                    ></button>
                    <ToastContainer />
                    {toggledTab === "browse" && (
                        <div className="h-[620px]  rounded-md  rounded-bl-none">
                            <div
                                data-tauri-drag-region
                                className="font-bold rounded-lg py-1 text-center outlineText"
                            >
                                Market Explorer
                            </div>
                            <div className="text-left flex justify-start items-center p-2 px-2 gap-8 border-b border-neutral-700">
                                <div>
                                    <div className="mb-px text-neutral-200">Name</div>

                                    <BTInput
                                        className={`px-2 ${daocInputClasses}`}
                                        value={searchFilter.searchTerm}
                                        onChange={(e) =>
                                            setSearchFilter({
                                                ...searchFilter,
                                                searchTerm: e.target.value,
                                            })
                                        }
                                    />
                                </div>
                                <div>
                                    <div className="mb-px text-neutral-200">Level Range</div>
                                    <div className="flex justify-start items-start gap-2">
                                        <input
                                            onFocus={() => setWindowHasFocus(true)}
                                            onBlur={() => setWindowHasFocus(false)}
                                            className={`px-2  ${daocSmallInputClasses}`}
                                            type="number"
                                            value={searchFilter.minLevel}
                                            onChange={(e) =>
                                                setSearchFilter({
                                                    ...searchFilter,
                                                    minLevel: e.target.valueAsNumber,
                                                })
                                            }
                                            min={1}
                                            max={51}
                                        />
                                        <div>-</div>
                                        <input
                                            onFocus={() => setWindowHasFocus(true)}
                                            onBlur={() => setWindowHasFocus(false)}
                                            className={`px-2  ${daocSmallInputClasses}`}
                                            type="number"
                                            value={searchFilter.maxLevel}
                                            onChange={(e) =>
                                                setSearchFilter({
                                                    ...searchFilter,
                                                    maxLevel: e.target.valueAsNumber,
                                                })
                                            }
                                            min={1}
                                            max={51}
                                        />
                                    </div>
                                </div>

                                <div>
                                    <div className="mb-px text-neutral-200">Max Price</div>
                                    <div className="flex justify-start items-center gap-px">
                                        <input
                                            onFocus={() => setWindowHasFocus(true)}
                                            onBlur={() => setWindowHasFocus(false)}
                                            type="number"
                                            min={0}
                                            value={maxPrice.platinum}
                                            max={999}
                                            onChange={(e) => {
                                                if (e.target.valueAsNumber > 99) return;
                                                setMaxPrice({
                                                    ...minPrice,
                                                    platinum: e.target.valueAsNumber,
                                                });
                                            }}
                                            className={`daocInputSmaller`}
                                        />
                                        <img
                                            src="/client/platinum.png"
                                            className="w-[12px] h-[8px] mr-2"
                                        />
                                        <input
                                            onFocus={() => setWindowHasFocus(true)}
                                            onBlur={() => setWindowHasFocus(false)}
                                            type="number"
                                            min={0}
                                            value={maxPrice.gold}
                                            max={999}
                                            onChange={(e) => {
                                                if (e.target.valueAsNumber > 999) return;
                                                setMaxPrice({
                                                    ...minPrice,
                                                    gold: e.target.valueAsNumber,
                                                });
                                            }}
                                            className={`daocInputSmaller`}
                                        />
                                        <img
                                            src="/client/gold.png"
                                            className="w-[12px] h-[8px] mr-2"
                                        />
                                        <input
                                            onFocus={() => setWindowHasFocus(true)}
                                            onBlur={() => setWindowHasFocus(false)}
                                            type="number"
                                            min={0}
                                            value={maxPrice.silver}
                                            max={99}
                                            onChange={(e) => {
                                                if (e.target.valueAsNumber > 99) return;
                                                setMaxPrice({
                                                    ...minPrice,
                                                    silver: e.target.valueAsNumber,
                                                });
                                            }}
                                            className="daocInputSmaller"
                                        />
                                        <img
                                            src="/client/silver.png"
                                            className="w-[12px] h-[8px] mr-2"
                                        />
                                    </div>
                                </div>
                                <div className="ml-auto mt-8">
                                    <DAoCButton onClick={search} className="w-[150px]">
                                        SEARCH
                                    </DAoCButton>
                                </div>
                            </div>
                            <div className="flex  items-stretch p- py-0 mb-4">
                                <div className="w-[200px] text-sm px-2 pt-2 border-r border-neutral-700">
                                    <div className="h-[360px] overflow-y-auto overflow-x-hidden mb-4">
                                        {menus.map((menu, key) => (
                                            <div key={key}>
                                                {/*<button onClick={() => { setToggledMenu(menu.value); setToggledType(menu.value + ".") }} className={`${toggledType.includes(`${menu.value}.`) ? 'bg-[#212121] border border-l-[10px] border-yellow-600' : 'bg-[#212121] border-none '} mb-1 rounded-md w-full text-left py-2 px-2 hover:bg-neutral-700`}>{menu.name}</button>*/}
                                                <button
                                                    onClick={() => {
                                                        if (toggledType.startsWith(menu.value)) {
                                                            setSelectedMenu(undefined);
                                                            setToggledType("");
                                                            return;
                                                        }
                                                        setSelectedMenu(menu);
                                                        setToggledMenu(menu.value);
                                                        setToggledType(menu.value + ".");
                                                    }}
                                                    className={`toggleButton ${
                                                        toggledType.includes(`${menu.value}.`)
                                                            ? "current"
                                                            : ""
                                                    } text-lg w-[170px] h-[36px] mb-1 rounded-md w-full text-left py-2 px-2`}
                                                >
                                                    <div className="text">{menu.name}</div>
                                                </button>
                                                {toggledType.includes(`${menu.value}.`) && (
                                                    <div
                                                        className={`pl-2 ${
                                                            (menu.children?.length || 0) > 0
                                                                ? "mb-2"
                                                                : ""
                                                        }`}
                                                    >
                                                        {menu.children?.map((child, key3) => (
                                                            <div key={key3}>
                                                                <button
                                                                    onClick={() => {
                                                                        if (
                                                                            toggledType.startsWith(
                                                                                `${menu.value}.${child.value}`,
                                                                            )
                                                                        ) {
                                                                            setSelectedMenu(menu);
                                                                            setToggledType(
                                                                                menu.value + ".",
                                                                            );
                                                                            return;
                                                                        }
                                                                        setSelectedMenu(child);
                                                                        setToggledMenu(
                                                                            `${menu.value}.${child.value}`,
                                                                        );
                                                                        setToggledType(
                                                                            `${menu.value}.${child.value}`,
                                                                        );
                                                                    }}
                                                                    className={`toggleButton ${
                                                                        toggledType.includes(
                                                                            `.${child.value}`,
                                                                        )
                                                                            ? "current"
                                                                            : ""
                                                                    } mb-1 w-[165px] h-[34px] text-left py-1 px-2`}
                                                                >
                                                                    <div className="text">
                                                                        {child.name}
                                                                    </div>
                                                                </button>
                                                                {toggledType.includes(
                                                                    "." + child.value,
                                                                ) && (
                                                                    <div className="pl-2">
                                                                        {child.children?.map(
                                                                            (child2, key2) => (
                                                                                <div key={key2}>
                                                                                    <button
                                                                                        onClick={() => {
                                                                                            setSelectedMenu(
                                                                                                child2,
                                                                                            );
                                                                                            setToggledMenu(
                                                                                                `${menu.value}.${child.value}.${child2.value}`,
                                                                                            );
                                                                                            setToggledType(
                                                                                                `${menu.value}.${child.value}.${child2.value}`,
                                                                                            );
                                                                                        }}
                                                                                        className={`toggleButton ${
                                                                                            toggledType.includes(
                                                                                                `.${child2.value}`,
                                                                                            )
                                                                                                ? "current"
                                                                                                : ""
                                                                                        } mb-1 w-[165px] h-[34px] text-left py-1 px-2`}
                                                                                    >
                                                                                        <div className="text">
                                                                                            {
                                                                                                child2.name
                                                                                            }
                                                                                        </div>
                                                                                    </button>
                                                                                </div>
                                                                            ),
                                                                        )}
                                                                    </div>
                                                                )}
                                                            </div>
                                                        ))}
                                                    </div>
                                                )}
                                            </div>
                                        ))}
                                    </div>

                                    <DAoCButton
                                        className={`w-full ${showAdvancedFilters ? "current" : ""}`}
                                        onClick={() => setShowAdvancedFilters(!showAdvancedFilters)}
                                    >
                                        ADVANCED
                                    </DAoCButton>
                                </div>
                                {showAdvancedFilters ? (
                                    <div className=" flex-grow overflow-hidden h-[433px] p-4">
                                        <div className="flex justify-start items-center gap-px">
                                            <div className="font-bold mr-2  w-24 text-left">
                                                Min Quality
                                            </div>
                                            <input
                                                onFocus={() => setWindowHasFocus(true)}
                                                onBlur={() => setWindowHasFocus(false)}
                                                type="number"
                                                min={0}
                                                value={searchFilter.minQuality}
                                                onChange={(e) =>
                                                    setSearchFilter({
                                                        ...searchFilter,
                                                        minQuality: e.target.valueAsNumber,
                                                    })
                                                }
                                                className={`daocInputSmaller px-2`}
                                            />
                                        </div>
                                        <DAoCCheckbox
                                            defaultValue={searchFilter.useableOnly}
                                            onToggled={() => {
                                                setSearchFilter({
                                                    ...searchFilter,
                                                    useableOnly: !searchFilter.useableOnly,
                                                });
                                            }}
                                        >
                                            <div>Only Show Useable Items</div>
                                        </DAoCCheckbox>

                                        <DAoCCheckbox
                                            defaultValue={searchFilter.effects}
                                            onToggled={() => {}}
                                        >
                                            <div>Visual Effects</div>
                                        </DAoCCheckbox>

                                        <DAoCCheckbox onToggled={() => {}}>
                                            <div>Enhanced Items</div>
                                        </DAoCCheckbox>

                                        <div className="font-bold mr-2 mt-4 w-24 text-left">
                                            Stats
                                        </div>
                                        <DAoCStatSelection
                                            ref={stat1Ref}
                                            refType={stat1TypeRef}
                                        ></DAoCStatSelection>
                                        <DAoCStatSelection
                                            ref={stat2Ref}
                                            refType={stat2TypeRef}
                                        ></DAoCStatSelection>
                                        <DAoCStatSelection
                                            ref={stat3Ref}
                                            refType={stat3TypeRef}
                                        ></DAoCStatSelection>
                                    </div>
                                ) : (
                                    <div className=" flex-grow overflow-hidden h-[433px] rounded-md">
                                        <div className="rounded-t-lg text-left text-[#94EF7B]  px-2 flex justify-start items-center">
                                            <div className="w-[300px] mr-1 outlineText">Name</div>
                                            <div className="w-[100px] outlineText">Level</div>
                                            <div className="w-[150px] outlineText">Listed</div>
                                            <div className="w-[100px] outlineText">Price</div>
                                        </div>
                                        <div className="overflow-y-auto h-96">
                                            {isSearching && (
                                                <div className="pt-32 text-lg font-bold outlineText">
                                                    Searching...
                                                </div>
                                            )}
                                            {results === null && !isSearching && (
                                                <div className="pt-32 text-lg font-bold outlineText">
                                                    No Results
                                                </div>
                                            )}
                                            {results?.length === 0 && !isSearching && (
                                                <div className="pt-32 text-lg font-bold outlineText">
                                                    No Results
                                                </div>
                                            )}
                                            {results?.map((item: any, key) => (
                                                <button
                                                    key={key}
                                                    className={`${
                                                        selectedItem === item
                                                            ? "text-yellow-500"
                                                            : ""
                                                    } flex justify-start items-center px-2 text-left w-full bg-transparent`}
                                                    onContextMenu={(e: any) =>
                                                        onContextMenu(e, item)
                                                    }
                                                    onClick={() => setSelectedItem(item)}
                                                >
                                                    <div
                                                        style={{
                                                            background: getItemImageUrl2(
                                                                item?.model,
                                                                1,
                                                            ),
                                                        }}
                                                        className="mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]"
                                                    ></div>

                                                    <div className="w-[268px]">
                                                        {item.count > 1
                                                            ? item.count + " " + item.name
                                                            : item.name}
                                                    </div>
                                                    <div className="w-[100px]">{item.level}</div>
                                                    <div className="w-[150px]">
                                                        {formatTimeAgo(item.secondsSinceList)}
                                                    </div>
                                                    <div className="w-[100px]">
                                                        {GetShortString(item.price)}
                                                    </div>
                                                </button>
                                            ))}
                                        </div>
                                    </div>
                                )}
                            </div>
                            <div className="py-2 bg-[#212121] rounded-md text-center flex justify-between items-center border-t border-neutral-700">
                                <div className="w-[200px]">
                                    <button
                                        className="w-[150px] btn px-8 text-xs"
                                        onClick={() => {
                                            reset();
                                        }}
                                    >
                                        Reset Filters
                                    </button>
                                </div>
                                {/*<button className='w-[150px] btn px-8 text-xs mr-4' disabled={selectedItem === null} onClick={() => { buyItem() }}>Buy Item</button>*/}
                                <DAoCButton
                                    className="w-[150px] text-xs mr-4"
                                    disabled={selectedItem === null}
                                    onClick={() => {
                                        buyItem();
                                    }}
                                >
                                    Buy Item
                                </DAoCButton>
                            </div>
                        </div>
                    )}

                    {toggledTab === "sell" && <SellItemsTab error={error} />}
                    {toggledTab === "sold" && <SoldItemsTab error={error} />}
                </div>
                <div className="bg-transparent flex justify-start items-center px-1">
                    {/*
          <DAoCButton onClick={() => setToggledTab('browse')} className={`rounded-t-none ${toggledTab === 'browse' ? 'daocbuttonSelected' : ''}`}>BROWSE</DAoCButton>
          <div className="ml-0">
            <DAoCButton onClick={() => setToggledTab('sell')} className={`rounded-t-none ${toggledTab === 'sell' ? 'daocbuttonSelected' : ''}`}>SELL</DAoCButton>
                </div>*/}

                    <button
                        onClick={() => setToggledTab("browse")}
                        className={`charCreationButton  ${
                            toggledTab === "browse" ? "current" : ""
                        } w-[150px] h-[32px] px-8 rounded-b-2xl text-lg  ${
                            toggledTab === "browse" ? "text-yellow-500" : ""
                        } `}
                    >
                        <div className="text outlineText">BROWSE</div>
                    </button>
                    <div className="ml-2">
                        <button
                            onClick={() => setToggledTab("sell")}
                            className={`charCreationButton ${
                                toggledTab === "sell" ? "current" : ""
                            } w-[150px] h-[32px] px-8 rounded-b-2xl text-lg ${
                                toggledTab === "sell" ? "text-yellow-500" : ""
                            }`}
                        >
                            <div className="text outlineText">SELL</div>
                        </button>
                    </div>
                    <div className="ml-2">
                        <button
                            onClick={() => setToggledTab("sold")}
                            className={`charCreationButton ${
                                toggledTab === "sold" ? "current" : ""
                            } w-[150px] h-[32px] px-8 rounded-b-2xl text-lg ${
                                toggledTab === "sell" ? "text-yellow-500" : ""
                            }`}
                        >
                            <div className="text outlineText">SOLD</div>
                        </button>
                    </div>
                </div>
            </div>
        </BTUIWindow>
    );
}

export default AuctionHouse;
