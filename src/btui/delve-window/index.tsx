import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import BTUIWindow from "../components/BTUIWindow";
import { useState, useMemo, useEffect } from "react";
import { MessageType } from "../../websockets/MessageType";
import {
    eDamageType,
    eInventorySlot,
    eObjectType,
    getItemImageUrl2,
    getPropertyLineText,
    WindowType,
} from "../../util";
import DAoCButton from "../components/DAoCButton";
import { ToastContainer } from "react-toastify";
import { useLocalStorage } from "@uidotdev/usehooks";
import testdata from "./testdata.json";
//import testdata from './testdata_Armor.json'
import { InventoryItem } from "../auctionhouse";
import DAoCGold from "../components/DAoCGold";
import { salvageItems } from "../api/inventory";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { useQuery } from "@tanstack/react-query";
import { httpPost } from "../../http/http";
import { usePlayerInfo } from "../../hooks/usePlayerInfo";
import { CONFIG } from "../../config";
import DelveEnhanceItem from "./DelveEnhanceItem";

export interface EnhancementData {
    qualityIncrease: number;
    levelIncrease: number;
    expReward: number;
    barsNeeded: number;
    barsId: string;
    enhancementMobsRequired: number;
}
function DelveWindow() {
    const [windowExtraData] = useLocalStorage("WindowExtraData", null);

    const [showEnhanceItem, setShowEnhanceItem] = useState(true);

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

    console.log("[Del Win] windowExtraData", JSON.stringify(windowExtraData));
    console.log("[Del Win] windowExtraData2", windowExtraData);
    if (!windowExtraData) {
        console.log("[Del Win] testdata", testdata);
        localStorage.setItem("WindowExtraData", JSON.stringify(testdata));
        // return <div>No window extra data</div>
    }

    const { inventoryItems } = usePlayerInventory();
    const { playerInfo } = usePlayerInfo();

    useEffect(() => {
        // this hook will get called every time myArr has changed
        // perform some action every time myArr is updated
        console.debug("Updated State", config);
    }, [config]);

    const { data: enhanceData } = useQuery<EnhancementData>({
        queryKey: ["enhancementData"],
        queryFn: async () => {
            const response = await httpPost(
                `http://${
                    config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
                }:5000/enhance/preview`,
                {
                    player: "",
                    itemId: item.objectId,
                },
            );
            console.log("[Del Win] enhance response", response);

            return {
                qualityIncrease: response.preview.qualityIncrease ?? 0,
                levelIncrease: response.preview.levelIncrease ?? 0,
                expReward: response.previews[0]?.expReward ?? 0,
                barsNeeded: response.preview.barsNeeded ?? 0,
                barsId: response.preview.barsId ?? "",
                enhancementMobsRequired: response.enhancementMobsRequired ?? 0,
            };
        },
        enabled: !!playerInfo,
        staleTime: 120000,
    });
    console.log("[Del Win] enhance player", playerInfo);
    console.log("[Del Win] enhancement data", enhanceData);

    const delveData: any = windowExtraData; // ? JSON.parse(windowExtraData) : {};

    const item: InventoryItem = delveData?.item;
    const SIZE = {
        Width: 446,
        Height: 550,
    };

    const onWebsocketMessage = (message: any) => {
        if (message.payload.Type === MessageType.UpdateInventory) {
            console.log("[Del Win] Getting inventory!");
        } else if (message.payload.Type == MessageType.ClientState) {
            //close the window when client state changes
            getCurrentWebviewWindow().destroy();
        }
    };

    const itemData = useMemo(() => {
        if (!item) return null;
        let newItemInfo = {
            typeName: "",
            isArmor: false,
            damageType: "",
            nameColor: "",
            hasStats: false,
        };

        if (item.object_type >= eObjectType.GenericArmor && item.object_type <= eObjectType.Scale) {
            newItemInfo.typeName = eObjectType[item.object_type];
            let slotName = eInventorySlot[item.item_type].replace("Armor", "");

            newItemInfo.typeName = `${newItemInfo.typeName} ${slotName}`;

            newItemInfo.isArmor = true;
        } else if (
            item.object_type >= eObjectType.GenericWeapon &&
            item.object_type <= eObjectType.MaulerStaff
        ) {
            let type = eObjectType[item.object_type];
            type = type.replace("Weapon", " Weapon");
            type = type.replace("HandToHand", " Hand-to-Hand");
            if (!type.includes("Weapon")) {
                //type += " Weapon";
            }
            if (item.item_type === eInventorySlot.TwoHandWeapon) {
                type = `Two Handed ${type}`;
            }
            newItemInfo.typeName = type;
            newItemInfo.isArmor = false;
            if (item.damage_type) {
                newItemInfo.damageType = eDamageType[item.damage_type];
            }
        }
        newItemInfo.hasStats =
            (item.bonus1 !== undefined && item.bonus1 > 0) ||
            (item.bonus2 !== undefined && item.bonus2 > 0) ||
            (item.bonus3 !== undefined && item.bonus3 > 0) ||
            (item.bonus4 !== undefined && item.bonus4 > 0) ||
            (item.bonus5 !== undefined && item.bonus5 > 0) ||
            (item.bonus6 !== undefined && item.bonus6 > 0) ||
            (item.bonus7 !== undefined && item.bonus7 > 0) ||
            (item.bonus8 !== undefined && item.bonus8 > 0) ||
            (item.bonus9 !== undefined && item.bonus9 > 0) ||
            (item.bonus10 !== undefined && item.bonus10 > 0);

        return newItemInfo;
    }, [item]);

    //We can only salvage/enhance if the item is found in the player's inventory
    const inventoryItem = inventoryItems?.find((a) => a.objectId === item.objectId);

    const salvage = () => {
        salvageItems([item.objectId]);
    };

    const onEnhance = () => {
        setShowEnhanceItem(true);
    };

    const renderContent = () => {
        if (showEnhanceItem) {
            return (
                <DelveEnhanceItem
                    enhanceData={enhanceData}
                    inventoryItem={inventoryItem}
                    onClickBack={() => setShowEnhanceItem(false)}
                    item={item}
                />
            );
        }
        return (
            <div className="flex justify-start items-start gap-2 w-full ysabeau h-full relative bg-red-500a h-[500px]">
                <div className=" rounded-md w-full h-full">
                    <div className=" w-full h-full rounded-b-md">
                        <div className="flex flex-col flex-start items-start w-full h-full leading-none pt-2   ">
                            <div className="w-full flex   justify-between items-center gap-2">
                                <div className="w-full text-left text-lgf ysabeauBold leading-none text-lg">
                                    {item.name}
                                </div>
                                <div className="w-32 ysabeauBold text-right">
                                    Level {item.level}
                                </div>
                            </div>

                            <div className={`${itemData?.nameColor}`}>{itemData?.typeName}</div>

                            {itemData?.hasStats && (
                                <>
                                    <div className="text-yellow-500f mt-4 ysabeauBold"></div>
                                    {Array(10)
                                        .fill(1)
                                        .map((_: number, i: number) => {
                                            /* if (!item[`bonus${[el - 1]}`]) {
                         return null;
                     }*/
                                            /*if (!item[`Bonus${i}Type`] || !item[`Bonus${i}Type`] || item[`Bonus${i}Type`] === 0) {
                        return null;
                    }*/
                                            return (
                                                <div key={i} className="text-xss     leading-none">
                                                    {getPropertyLineText(i, item)}
                                                </div>
                                            );
                                        })}
                                </>
                            )}

                            <div className="mt-4"></div>

                            <div>Quality: {item.quality}%</div>
                            <div>Condition: {item.conditionPercent}%</div>
                            <div className="flex flex-col justify-between items-start ">
                                {itemData?.isArmor && (
                                    <>
                                        <div>Factor: {item.dps_af}</div>
                                        <div>Absorb: {item.spd_abs}%</div>
                                    </>
                                )}
                            </div>

                            {item.craftedBy && (
                                <div className="text-xss text-yellow-300 mt-4">
                                    Crafted by {item.craftedBy} in {item.craftedIn}
                                </div>
                            )}
                            {item.enhancedBy && (
                                <div className="text-xss text-yellow-300 mt-4">
                                    Enhanced by {item.enhancedBy}
                                </div>
                            )}

                            <div className="w-full flex justify-start items-center mt-4">
                                {inventoryItem?.salvage && (
                                    <>
                                        <div className="text-xss  mt-4 text-white">
                                            <div
                                                className={` flex justify-start items-center rounded-md h-[48px]`}
                                            >
                                                <div
                                                    style={{
                                                        background: getItemImageUrl2(
                                                            item.salvage?.model || 1,
                                                            1.5,
                                                        ),
                                                    }}
                                                    className="relative mr-px rounded-lg cursor-pointer border border-transparent w-[48px] h-[48px]"
                                                ></div>

                                                <div className="text-left pl-1 leading-none pr-4 rounded-md bg-neutral-800 border border-black h-[48px] flex gap-4 justify-between items-center  w-[350px]">
                                                    <div className="leading-none text-sm">
                                                        <div className="ysabeauBold">
                                                            Salvage for
                                                        </div>
                                                        <div className="">
                                                            {item.salvage?.count}{" "}
                                                            {item.salvage?.name}
                                                        </div>
                                                    </div>
                                                    <DAoCButton
                                                        type="ingame"
                                                        onClick={() => {
                                                            salvage();
                                                        }}
                                                    >
                                                        SALVAGE
                                                    </DAoCButton>
                                                </div>
                                            </div>
                                        </div>
                                    </>
                                )}
                            </div>

                            {!item.enhancedBy && item.salvage && enhanceData && (
                                <div className="text-xss mt-4">
                                    <div
                                        className={` flex justify-start items-center rounded-md h-[48px]`}
                                    >
                                        <div
                                            style={{
                                                background: getItemImageUrl2(
                                                    item.salvage?.model || 1,
                                                    1.5,
                                                ),
                                            }}
                                            className="relative mr-px rounded-lg cursor-pointer border border-transparent w-[48px] h-[48px]"
                                        ></div>

                                        <div className="text-left pl-1 leading-none pr-4 rounded-md bg-neutral-800 border border-black h-[48px] flex gap-4 justify-between items-center  w-[350px]">
                                            <div className="leading-none text-sm">
                                                <div className="ysabeauBold ">Enhance cost</div>
                                                <div className="">
                                                    <div className="">
                                                        {enhanceData?.barsNeeded}{" "}
                                                        {item.salvage?.name}
                                                    </div>
                                                </div>
                                            </div>
                                            <div className="text-sm leading-none  ">
                                                <div className="ysabeauBold">
                                                    +{enhanceData?.levelIncrease} Levels
                                                </div>
                                                <div className="ysabeauBold">& more</div>
                                            </div>
                                            <DAoCButton type="ingame" onClick={onEnhance}>
                                                ENHANCE
                                            </DAoCButton>
                                        </div>
                                    </div>
                                </div>
                            )}
                            {/*
            <div className="flex justify-start items-center">
              <div className="sprite-E"></div> 
              <div className="sprite-N"></div> 
              <div className="sprite-H"></div> 
            </div>*/}

                            <div className="flex justify-start items-center gap-2 mt-4 ">
                                <div className="ysabeauBold">Sells for:</div>
                                <DAoCGold price={item.price ?? 0} includeText={false} />
                            </div>
                        </div>
                    </div>
                </div>
            </div>
        );
    };
    return (
        <BTUIWindow
            width={SIZE.Width}
            height={SIZE.Height}
            containerClassName={`bg_81p w-[${SIZE.Width}px] w-[446px] h-[550px] h-[${SIZE.Height}px]`}
            type={WindowType.Delve}
            onWebsocketMessage={onWebsocketMessage}
        >
            <div id="mainBTdUI" className="h-full">
                <ToastContainer position="top-right" autoClose={3000} />
                <div
                    className={`pl-[18px] pr-[20px]  h-full select-none pt-[10px] select-none overflow-y-auto text-white text-base flex flex-col justify-start items-start gap-4`}
                >
                    <button
                        data-tauri-drag-region
                        className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
                    ></button>
                    <button
                        onClick={() => getCurrentWebviewWindow().minimize()}
                        className="absolute right-[0px] top-0 w-[30px] h-[30px]"
                    ></button>

                    {renderContent()}
                </div>
            </div>
        </BTUIWindow>
    );
}
export default DelveWindow;
