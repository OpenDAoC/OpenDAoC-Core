import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";
import { getItemImageUrl2 } from "../../util";
import DAoCButton from "../components/DAoCButton";
import { InventoryItem } from "../auctionhouse";
import { httpPost } from "../../http/http";
import { CONFIG } from "../../config";
import { EnhancementData } from ".";
import ExperienceBar from "../components/ExperienceBar";
import { useEffect, useState } from "react";

interface Props {
    onClickBack: () => void;
    item: InventoryItem;
    inventoryItem?: InventoryItem; //the actual item in backpack that gets updated w/ state
    enhanceData?: EnhancementData;
}
function DelveEnhanceItem({ onClickBack, item, enhanceData, inventoryItem }: Props) {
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

    useEffect(() => {
        // this hook will get called every time myArr has changed
        // perform some action every time myArr is updated
        console.debug("Updated State", config);
    }, [config]);

    const onClickEnhance = () => {
        httpPost(
            `http://${
                config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
            }:5000/enhance/complete`,
            {
                player: "",
                itemId: item.objectId,
                barsId: enhanceData?.barsId ?? "",
            },
        ).then((response) => {
            console.log("[Del Win] response", response);
        });
    };
    return (
        <div className="w-full h-full text-left pt-4">
            <button onClick={onClickBack}>
                <svg
                    xmlns="http://www.w3.org/2000/svg"
                    fill="none"
                    viewBox="0 0 24 24"
                    strokeWidth={1.5}
                    stroke="currentColor"
                    className="size-8"
                >
                    <path
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        d="M15.75 19.5 8.25 12l7.5-7.5"
                    />
                </svg>
            </button>
            <div className="px-8">
                <div className="flex justify-start items-center">
                    <div>
                        Enhancing <span className="ysabeauBold text-lg">{item?.name}</span>
                    </div>
                </div>

                <div className="mt-4 ysabeauBold text-lg ">
                    Rewards after {enhanceData?.enhancementMobsRequired} yellow monsters slain:
                </div>
                <div>
                    +{enhanceData?.qualityIncrease}% Quality to{" "}
                    <span className="ysabeauBold">{item.name}</span>
                </div>
                <div>
                    +{enhanceData?.levelIncrease} Levels to{" "}
                    <span className="ysabeauBold">{item.name}</span>
                </div>
                <div>+4 Weaponcrafting Pointss</div>
                {enhanceData?.expReward && enhanceData.expReward > 0 ? (
                    <div className="  w-[250px]   flex justify-start gap-1 items-start">
                        <div className="ysabeauBold">+</div>
                        <div className="mt-[10px]">
                            <ExperienceBar expPercentage={enhanceData.expReward || 0} />
                        </div>
                        <div className="ysabeauBoldf">Experience</div>
                    </div>
                ) : null}
                <div className="mt-4 ysabeauBold text-lg ">Cost:</div>
                <div className={` flex justify-start items-center rounded-md h-[48px] gap-2`}>
                    <div
                        style={{ background: getItemImageUrl2(item.salvage?.model || 1, 1.5) }}
                        className="relative mr-px rounded-lg cursor-pointer border border-transparent w-[48px] h-[48px]"
                    ></div>

                    <div className="">
                        {item.salvage?.count} {item.salvage?.name}
                    </div>
                </div>

                {inventoryItem?.enhancedBy ? (
                    <div className="mt-4 ysabeauBold text-lg text-center ">
                        Enhancement Complete
                    </div>
                ) : (
                    <div className="flex justify-center items-center gap-2 w-full mt-8">
                        <DAoCButton type="ingame" onClick={onClickBack}>
                            CANCEL
                        </DAoCButton>
                        <DAoCButton type="ingame" onClick={onClickEnhance}>
                            ENHANCE
                        </DAoCButton>
                    </div>
                )}
            </div>
        </div>
    );
}
export default DelveEnhanceItem;
