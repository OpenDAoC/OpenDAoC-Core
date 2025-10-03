import { useEffect, useState } from "react";

import DAoCButton from "./DAoCButton";
import { InventoryItem } from "../auctionhouse";
import { GetShortString, getItemImageUrl2 } from "../../util";
import { CONFIG } from "../../config";
import { httpGet, httpPost } from "../../http/http";
import { formatTimeAgo } from "./SellItemsTab";

interface Props {
    error: (msg: string) => void;
}

export default function SoldItemsTab({ error }: Props) {
    const [soldItems, setSoldItems] = useState<Array<InventoryItem>>([]);

    useEffect(() => {
        getSoldItems();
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

    const getSoldItems = async () => {
        let response = await httpGet(
            `http://${
                config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
            }:5000/market/sold-items`,
        );
        setSoldItems(response.items.filter((a: any) => !a.isClaimed));
        if (!response.items) {
            error("Error getting inventory items");
        }
    };

    useEffect(() => {
        // this hook will get called every time myArr has changed
        // perform some action every time myArr is updated
        console.debug("Updated State", config);
    }, [config]);

    const claimAll = async () => {
        const response = await httpPost(
            `http://${
                config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
            }:5000/mail/claim-all`,
            {},
        );
        if (response.error) {
            error("Failed to open mail. " + response.error);
        }
        await getSoldItems();
    };

    return (
        <div className="h-[620px]">
            <div className="font-bold py-1 text-center outlineText">Market Explorer</div>
            <div className="text-left flex justify-start items-center p-2 px-4 gap-4 border border-neutral-700">
                <div>Sold Items</div>
            </div>
            <div className="flex  items-stretch py-0">
                <div className=" flex-grow  rounded-md">
                    <div className="overflow-y-auto h-[470px]">
                        {soldItems === null && (
                            <div className="pt-32 text-lg font-bold outlineText">
                                You have not sold any items yet!
                            </div>
                        )}
                        {soldItems?.length === 0 && (
                            <div className="pt-32 text-lg font-bold outlineText">
                                You have not sold any items yet!
                            </div>
                        )}
                        {soldItems?.map((mail: any) => (
                            <div>
                                <button
                                    className={`text-sm flex justify-start items-center px-4 text-left w-full bg-transparent`}
                                    onClick={() => {}}
                                >
                                    <div
                                        style={{ background: getItemImageUrl2(2121, 2) }}
                                        className="mr-1 cursor-pointer border border-transparent w-[64px] h-[64px]"
                                    ></div>

                                    <div className="w-[450px] ml-1">
                                        <div className="text-base text-[#94EF7B]">Item Sold</div>
                                        <div className="text-sm">{mail.text}</div>
                                    </div>
                                    <div className="w-[130px]">{formatTimeAgo(531)}</div>
                                    <div className="w-[100px]">{GetShortString(mail.money)}</div>
                                </button>
                            </div>
                        ))}
                    </div>
                </div>
            </div>

            <div className="mt-[24px] py-2 bg-[#212121] px-4 rounded-md text-center flex justify-end items-center border-t border-neutral-700">
                <DAoCButton
                    className="w-[150px] text-xs"
                    disabled={soldItems.length === 0}
                    onClick={() => {
                        claimAll();
                    }}
                >
                    Withdraw Money
                </DAoCButton>
            </div>
        </div>
    );
}
