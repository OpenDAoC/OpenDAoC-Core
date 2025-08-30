import { useEffect, useState } from "react";
import { GetShortString, setWindowHasFocus } from "../../util";
import { getItemImageUrl2 } from "../../util";
import DAoCButton from "./DAoCButton";
import { InventoryItem } from "../auctionhouse";
import { CONFIG } from "../../config";
import { httpGet, httpPost } from "../../http/http";

interface Props {
    error: (msg: string) => void;
}

export default function SellItemsTab({ error }: Props) {
    const [listingPrice, setListingPrice] = useState<{
        silver: number;
        gold: number;
        platinum: number;
    }>({
        silver: 0,
        gold: 0,
        platinum: 0,
    });

    const [inventoryItems, setInventoryItems] = useState<Array<InventoryItem>>([]);
    const [itemsForSale, setItemsForSale] = useState<Array<InventoryItem>>([]);

    useEffect(() => {
        getBackpackItems();
        getItemsForSale();
    }, []);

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

    const [itemToSell, setItemToSell] = useState<InventoryItem | null>(null);
    const [selectedItemForSale, setSelectedItemForSale] = useState<InventoryItem | null>(null);
    const getBackpackItems = async () => {
        let response = await httpGet(
            `http://${
                config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
            }:5000/backpackItems`,
        );
        console.log("backpackItems", response);
        setInventoryItems(response.items);
        if (!response.items) {
            error("Error getting inventory items");
        }
    };

    useEffect(() => {
        // this hook will get called every time myArr has changed
        // perform some action every time myArr is updated
        console.debug("Updated State", config);
    }, [config]);
    const getItemsForSale = async () => {
        let response = await httpGet(
            `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/itemsForSale`,
        );
        console.log("results", response);
        setItemsForSale(response.items);
        if (!response.items) {
            error("Error getting inventory items");
        }
    };
    const listItem = async () => {
        if (!itemToSell) return;
        const price =
            listingPrice.silver * 100 +
            listingPrice.gold * 10000 +
            listingPrice.platinum * 10000000;
        console.log("price", price);
        console.log("listingPrice", listingPrice);
        const response = await httpPost(
            `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/market/list`,
            {
                objectId: itemToSell.objectId,
                price: price,
            },
        );
        if (response.error) {
            error("Failed to list item: " + response.error);
        }
        await getItemsForSale();
        await getBackpackItems();
        setItemToSell(null);
    };
    const unlistItem = async () => {
        if (!selectedItemForSale) return;
        const response = await httpPost(
            `http://${
                config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
            }:5000/market/unlist`,
            {
                objectId: selectedItemForSale.objectId,
            },
        );
        if (response.error) {
            error("Failed to unlist item: " + response.error);
        }
        await getItemsForSale();
        await getBackpackItems();
        setSelectedItemForSale(null);
    };
    return (
        <div className="h-[620px]">
            <div
                data-tauri-drag-region
                className="font-bold rounded-lg py-1 text-center outlineText"
            >
                Market Explorer
            </div>
            <div className="text-left flex justify-start items-center p-2 px-2 gap-4 border border-neutral-700">
                <div>Sell Items</div>
            </div>
            <div className="flex  items-stretch py-0">
                <div className="flex flex-col w-[200px] bg-neutral-800 text-sm px-2 pt-2 border-r border-neutral-700">
                    <div className="mb-2 font-bold outlineText">My Inventory</div>

                    <div className="h-[280px] overflow-y-scroll">
                        {inventoryItems?.map((item) => (
                            <button
                                onClick={() => {
                                    if (!item.isTradable) return;
                                    setItemToSell(item);
                                }}
                                className={`${
                                    !item.isTradable ? "opacity-10" : ""
                                } focus:outline-none hover:border-none flex justify-start items-center gap-1 text-sm bg-transparent p-0 text-xs ${
                                    itemToSell === item ? "text-yellow-500" : ""
                                }`}
                            >
                                <div
                                    style={{ background: getItemImageUrl2(item?.model, 0.5) }}
                                    className="mr-px cursor-pointer border border-transparent w-[16px] h-[16px]"
                                ></div>
                                <div>
                                    {item.count > 1 ? item.count + " " + item.name : item.name}
                                </div>
                            </button>
                        ))}
                    </div>

                    <div className="mt-4 text-left flex-initial">Listing Item</div>
                    {!itemToSell && (
                        <div className="flex justify-start items-center">
                            <div className="mr-1 cursor-pointer border border-neutral-700 rounded-lg w-[32px] h-[32px]"></div>
                            <div className="text-xs text-neutral-500">Select an item to sell</div>
                        </div>
                    )}
                    {itemToSell && (
                        <div className="flex justify-start items-center text-xs">
                            <div
                                style={{ background: getItemImageUrl2(itemToSell?.model, 1) }}
                                className="mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]"
                            ></div>
                            <div>
                                {itemToSell.count > 1
                                    ? itemToSell.count + " " + itemToSell.name
                                    : itemToSell.name}
                            </div>
                        </div>
                    )}
                    <div
                        className={`w-full mt-4 self-end ${
                            itemToSell === null ? "opacity-20" : ""
                        }`}
                    >
                        <div className="flex justify-start items-center gap-px">
                            <input
                                onFocus={() => setWindowHasFocus(true)}
                                onBlur={() => setWindowHasFocus(false)}
                                type="number"
                                min={0}
                                value={listingPrice.platinum}
                                onChange={(e) =>
                                    setListingPrice({
                                        ...listingPrice,
                                        platinum: e.target.valueAsNumber,
                                    })
                                }
                                className="w-10 bg-neutral-900 border focus:outline-none border-neutral-700 py-1 px-2  rounded-lg bg-transparent"
                            />
                            <img src="/client/platinum.png" className="w-[12px] h-[8px] mr-2" />
                            <input
                                onFocus={() => setWindowHasFocus(true)}
                                onBlur={() => setWindowHasFocus(false)}
                                type="number"
                                min={0}
                                value={listingPrice.gold}
                                onChange={(e) =>
                                    setListingPrice({
                                        ...listingPrice,
                                        gold: e.target.valueAsNumber,
                                    })
                                }
                                className="w-10 bg-neutral-900 border focus:outline-none border-neutral-700 py-1 px-2  rounded-lg bg-transparent"
                            />
                            <img src="/client/gold.png" className="w-[12px] h-[8px] mr-2" />
                            <input
                                onFocus={() => setWindowHasFocus(true)}
                                onBlur={() => setWindowHasFocus(false)}
                                type="number"
                                min={0}
                                value={listingPrice.silver}
                                onChange={(e) =>
                                    setListingPrice({
                                        ...listingPrice,
                                        silver: e.target.valueAsNumber,
                                    })
                                }
                                className="w-10 bg-neutral-900 border focus:outline-none border-neutral-700 py-1 px-2  rounded-lg bg-transparent"
                            />
                            <img src="/client/silver.png" className="w-[12px] h-[8px] mr-2" />
                        </div>
                        <DAoCButton
                            className="my-2 w-full"
                            disabled={itemToSell === null}
                            onClick={() => {
                                listItem();
                            }}
                        >
                            List for Sale
                        </DAoCButton>
                    </div>
                </div>
                <div className=" flex-grow  rounded-md">
                    <div className="rounded-t-lg text-left text-[#94EF7B]  px-2 flex justify-start items-center">
                        <div className="w-[300px] mr-1 outlineText">Name</div>
                        <div className="w-[100px] outlineText">Level</div>
                        <div className="w-[130px] outlineText">Listed</div>
                        <div className="w-[100px outlineText]">Price</div>
                    </div>
                    <div className="overflow-y-auto h-[470px]">
                        {itemsForSale === null && (
                            <div className="pt-32 text-lg font-bold outlineText">
                                List an item for Sale
                            </div>
                        )}
                        {itemsForSale?.length === 0 && (
                            <div className="pt-32 text-lg font-bold outlineText">
                                List an item for Sale
                            </div>
                        )}
                        {itemsForSale?.map((item: InventoryItem) => (
                            <div
                                className={`${
                                    selectedItemForSale === item ? "text-yellow-500" : ""
                                }`}
                            >
                                <button
                                    className={`flex justify-start items-center px-2 text-left w-full bg-transparent`}
                                    onClick={() => setSelectedItemForSale(item)}
                                >
                                    <div
                                        style={{ background: getItemImageUrl2(item?.model, 1) }}
                                        className="mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]"
                                    ></div>

                                    <div className="w-[268px]">
                                        {item.count > 1 ? item.count + " " + item.name : item.name}
                                    </div>
                                    <div className="w-[100px]">{item.level}</div>
                                    <div className="w-[130px]">
                                        {formatTimeAgo(item.secondsSinceList)}
                                    </div>
                                    <div className="w-[100px]">{GetShortString(item.price)}</div>
                                </button>
                            </div>
                        ))}
                    </div>
                </div>
            </div>
            <div className="py-2 bg-[#212121] px-4 rounded-md text-center flex justify-end items-center border-t border-neutral-700">
                <DAoCButton
                    className="w-[150px] text-xs"
                    disabled={selectedItemForSale === null}
                    onClick={() => {
                        unlistItem();
                    }}
                >
                    Cancel Listing
                </DAoCButton>
            </div>
        </div>
    );
}
export function formatTimeAgo(seconds: number) {
    if (seconds < 0) {
        return "Invalid time";
    }
    if (seconds === 0) {
        return "1s ago";
    }

    const days = Math.floor(seconds / (24 * 60 * 60));
    const hours = Math.floor((seconds % (24 * 60 * 60)) / (60 * 60));
    const minutes = Math.floor((seconds % (60 * 60)) / 60);
    const remainingSeconds = seconds % 60;

    let formattedTime = "";

    if (days > 0) {
        formattedTime += `${days}d `;
    }
    if (hours > 0) {
        formattedTime += `${hours}h `;
    }
    if (minutes > 0 && days <= 0) {
        formattedTime += `${minutes}m `;
    }
    if (remainingSeconds > 0) {
        if (hours === 0) {
            formattedTime += `${remainingSeconds}s `;
        }
    }

    return formattedTime.trim() + " ago";
}
