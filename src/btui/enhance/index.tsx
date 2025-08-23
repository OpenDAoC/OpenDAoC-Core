import { useEffect, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";

//import { getCurrentWindow } from '@tauri-apps/api/window';

import icon_data from "../../data/icon_data.json";
import DAoCButton from "../components/DAoCButton";
import { Disclosure } from "@headlessui/react";
import { httpGet, httpPost } from "../../http/http";
import { getItemImageUrl2, renderSpellIcon, WindowType } from "../../util";
import { CONFIG } from "../../config";
import Tooltip from "rc-tooltip";
import EnhanceItemTooltip from "../components/EnhanceItemTooltip";
import EnhanceMaterialTooltip from "../components/EnhanceMaterialTooltip";
import BTUIWindow from "../components/BTUIWindow";
import ExperienceBar from "../components/ExperienceBar";
import { MessageType } from "../../websockets/MessageType";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";

export enum EnhancementError {
    None = 0,

    NoLongerYours = 1,
    TooPowerful = 2,
    NotTrained = 3,

    SalvageMaterialIssue = 4,
    DoesNotHaveMaterials = 5,
    AlreadyHasProc = 6,
    ProcSpellMissing = 7,
    AlreadyEnhanced = 8,
}
export class ItemToEnhance {
    hasBeenEnhanced!: boolean;
    enhancementError!: string;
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
    expPercentage!: number;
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
    const [item, setItem] = useState<ItemToEnhance | undefined>(undefined);

    const [player, setPlayer] = useState<string>("");

    // const [materials, setMaterials] = useState<Material[]>([]);
    const [enhanceGroups, setEnhanceGroups] = useState<ItemToEnhanceGroup[]>([]);

    const [toggledBars, setToggledBars] = useState<EnhancePreview | undefined>(undefined);
    const [enhancePreviews, setEnhancePreviews] = useState<EnhancePreview[]>([]);
    const [isComplete, setIsComplete] = useState<boolean>(false);
    const [crafterName, setCrafterName] = useState<string>("");

    const onWebsocketMessage = (message: any) => {
        console.log(`Workaround received new message`, message);
        if (message.payload.Type === MessageType.UpdateInventory) {
            console.log("[Enhance] Getting inventory!");
            onClickItem(player, item!);
        } else if (message.payload.Type == MessageType.ClientState) {
            //close the window when client state changes
            getCurrentWebviewWindow().close();
        }
    };

    useEffect(() => {
        getEnhanceGroups();
    }, []);

    const getEnhanceGroups = () => {
        httpGet(`http://${CONFIG.SERVER_IP}:5000/enhance/get-players`).then((response) => {
            setEnhanceGroups(response.players);
            setCrafterName(response.crafterName);
        });
    };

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
    };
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
    };

    const onClickItem = (player: string, item: ItemToEnhance) => {
        if (item?.enhancementError) return;

        httpPost(`http://${CONFIG.SERVER_IP}:5000/enhance/preview`, {
            player: player,
            itemId: item.objectId,
        }).then((response) => {
            console.log("[Enhance] response", response);
            setEnhancePreviews(response.previews);
            setToggledBars(response.previews[0]);
            setItem(item);
            setPlayer(player);
        });
    };
    const enhanceItem = () => {
        if (!item || item?.enhancementError || !toggledBars) return;
        httpPost(`http://${CONFIG.SERVER_IP}:5000/enhance/complete`, {
            player: "",
            itemId: item.objectId,
            barsId: toggledBars.barsId,
        }).then((response) => {
            console.log("[Enhance] response", response);
            getEnhanceGroups();
            setIsComplete(true);
        });
    };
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
                <div className="text-sm text-left flex justify-start items-center bg-neutral-900 p-2 border border-neutral-600 rounded-lg">
                    <div
                        style={{
                            background: renderSpellIcon(
                                icon_data.find((a) => a.spellId === spellId)?.iconLocation,
                                0.5,
                            ),
                        }}
                        className="mr-2 flex-none cursor-pointer border border-transparent w-[32px] h-[32px]"
                    ></div>
                    <div>
                        <div className="">{name}</div>
                        <div className="text-xs text-gray-300">{description}</div>
                    </div>
                </div>
            </div>
        );
    };
    const renderProcs = (preview?: EnhancePreview) => {
        if (!preview) return <></>;
        return (
            <div className="w-full overflow-y-scroll max-h-[300px]">
                {preview.procValues &&
                    Object.keys(preview.procValues).map((key) => {
                        return renderProc(preview, key);
                    })}
            </div>
        );
    };
    const renderItemGains = () => {
        switch (crafterName) {
            case "Spellcrafter":
                return (
                    <>
                        <div className="text-gray-300 text-base">
                            +{toggledBars?.statToAddValue} {toggledBars?.statToAdd}
                        </div>
                        <div className="text-gray-300 text-base ">
                            +{toggledBars?.points} {crafterName} points
                        </div>
                        {toggledBars && <ExperienceBar expPercentage={toggledBars.expPercentage} />}
                        <div className="text-red-500 text-base ">
                            -{toggledBars?.barsNeeded} {toggledBars?.name}
                        </div>
                    </>
                );
            //renderSpellIcon(icon_data.find(a => a.spellId === macro!.icon)?.iconLocation) }
            case "Alchemist":
                return (
                    <>
                        <div className="text-gray-300 text-base ">
                            +{toggledBars?.points} {crafterName} points
                        </div>
                        {toggledBars && <ExperienceBar expPercentage={toggledBars.expPercentage} />}
                        <div className="text-gray-300 text-base ">+1 proc</div>
                        {renderProcs(toggledBars)}

                        <div className="text-red-500 text-base ">
                            -{toggledBars?.barsNeeded} {toggledBars?.name}
                        </div>
                    </>
                );
        }
        return (
            <>
                <div className="text-gray-300 text-base">
                    +{toggledBars?.levelIncrease} item levels
                </div>
                <div className="text-gray-300 text-base">
                    +{toggledBars?.qualityIncrease}% quality
                </div>
                <div className="text-gray-300 text-base ">
                    +{toggledBars?.points} {crafterName} points
                </div>
                {toggledBars && <ExperienceBar expPercentage={toggledBars.expPercentage} />}
                <div className="text-red-500 text-base ">
                    -{toggledBars?.barsNeeded} {toggledBars?.name}
                </div>
            </>
        );
    };
    const SIZE = {
        Width: 687,
        Height: 756,
    };
    return (
        <BTUIWindow
            width={SIZE.Width}
            height={SIZE.Height}
            containerClassName={`bg_91p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
            type={WindowType.Enhance}
            onWebsocketMessage={onWebsocketMessage}
        >
            <div
                id="mainBTUI"
                className="relative  pl-[20px] pr-[44px] pt-14 rounded-lg select-none"
            >
                <div
                    data-tauri-drag-region
                    className=" h-[42px] cursor-move leading-[40px] absolute top-[0px] font-bold text-white text-lg left-0 w-full text-center"
                >
                    <button
                        data-tauri-drag-region
                        className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
                    ></button>
                    <div data-tauri-drag-region>Enhance Item</div>
                    <button
                        onClick={() => {
                            getCurrentWebviewWindow().close();
                        }}
                        className="absolute right-[0px] top-0 w-[30px] h-[30px]"
                    ></button>
                </div>

                <div className="flex justify-start items-stretch gap-4 max-h-[550px]">
                    <div
                        className="min-h-[645px] w-[400px] rounded-lg border border-neutral-700 flex flex-col justify-start items-center"
                        style={{
                            backgroundImage: "url('/client/card.jpg')",
                            backgroundSize: "cover",
                        }}
                    >
                        {!item && !isComplete && (
                            <div className="flex flex-col justify-start items-start w-full overflow-hidden  overflow-y-auto">
                                {enhanceGroups.map((group) => (
                                    <Disclosure defaultOpen={true}>
                                        {({ open }) => (
                                            <>
                                                <Disclosure.Button
                                                    className={`flex w-full justify-between rounded-lg rounded-t-none ${
                                                        open ? "bg-neutral-600" : "bg-neutral-800"
                                                    } px-4 py-2 text-left text-sm font-medium text-white hover:bg-neutral-700 focus:outline-none`}
                                                >
                                                    <span>{group.name}</span>

                                                    {!open ? (
                                                        <svg
                                                            xmlns="http://www.w3.org/2000/svg"
                                                            fill="none"
                                                            viewBox="0 0 24 24"
                                                            strokeWidth={1.5}
                                                            stroke="currentColor"
                                                            className="w-6 h-6"
                                                        >
                                                            <path
                                                                strokeLinecap="round"
                                                                strokeLinejoin="round"
                                                                d="m19.5 8.25-7.5 7.5-7.5-7.5"
                                                            />
                                                        </svg>
                                                    ) : (
                                                        <svg
                                                            xmlns="http://www.w3.org/2000/svg"
                                                            fill="none"
                                                            viewBox="0 0 24 24"
                                                            strokeWidth={1.5}
                                                            stroke="currentColor"
                                                            className="w-6 h-6"
                                                        >
                                                            <path
                                                                strokeLinecap="round"
                                                                strokeLinejoin="round"
                                                                d="m4.5 15.75 7.5-7.5 7.5 7.5"
                                                            />
                                                        </svg>
                                                    )}
                                                </Disclosure.Button>
                                                <Disclosure.Panel className="p-2 text-sm text-gray-500">
                                                    {group.items.map((item) => (
                                                        <Tooltip
                                                            overlayClassName="pop-in pointer-events-none"
                                                            destroyTooltipOnHide={true}
                                                            placement="top"
                                                            trigger={["hover"]}
                                                            overlay={
                                                                <EnhanceItemTooltip
                                                                    playerCrafterName={crafterName}
                                                                    item={item}
                                                                />
                                                            }
                                                        >
                                                            <div
                                                                onClick={() =>
                                                                    onClickItem(group.name, item)
                                                                }
                                                                className={`${
                                                                    !item?.enhancementError
                                                                        ? "text-white"
                                                                        : "text-white text-opacity-20"
                                                                } cursor-pointer flex justify-start items-center  mb-1`}
                                                            >
                                                                <div
                                                                    style={{
                                                                        background:
                                                                            getItemImageUrl2(
                                                                                item?.model,
                                                                                1,
                                                                            ),
                                                                    }}
                                                                    className="mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]"
                                                                ></div>
                                                                <div className="text-sm">
                                                                    {item.name}
                                                                </div>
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
                            <div className="h-full flex flex-col justify-center items-center text-white relative w-full">
                                <svg
                                    onClick={() => {
                                        setItem(undefined);
                                        setIsComplete(false);
                                    }}
                                    xmlns="http://www.w3.org/2000/svg"
                                    fill="none"
                                    viewBox="0 0 24 24"
                                    strokeWidth={3}
                                    stroke="currentColor"
                                    className="absolute hover:stroke-yellow-500 left-[10px] top-[10px] w-6 h-6 cursor-pointer"
                                >
                                    <path
                                        strokeLinecap="round"
                                        strokeLinejoin="round"
                                        d="M15.75 19.5 8.25 12l7.5-7.5"
                                    />
                                </svg>

                                {isComplete && (
                                    <div className="text-white text-2xl my-2 font-bold mb-4">
                                        Enhancement Complete
                                    </div>
                                )}
                                <div
                                    style={{ background: getItemImageUrl2(item?.model || 1, 2) }}
                                    className="mr-1 cursor-pointer border border-transparent w-[64px] h-[64px]"
                                ></div>
                                <div className="text-white text-xl mt-2 font-bold whitespace-nowrap">
                                    {item?.name}
                                </div>

                                {renderItemGains()}

                                {!isComplete && (
                                    <DAoCButton
                                        disabled={
                                            toggledBars &&
                                            toggledBars?.barsCount < toggledBars?.barsNeeded
                                        }
                                        onClick={() => {
                                            enhanceItem();
                                        }}
                                        className="py-4 px-4 py-2 rounded-lg my-8 mb-2 border border-black"
                                    >
                                        Enhance
                                    </DAoCButton>
                                )}
                            </div>
                        )}
                    </div>
                    <div>
                        <main className="w-[300px] flex flex-col justify-center items-center">
                            <div className="mt-0 w-full">
                                {enhancePreviews.length > 0 && (
                                    <div className="text-neutral-300 text-xs mt-0">
                                        <div className="text-xs text-neutral-300 mb-2 text-left font-bold">
                                            My Materials
                                        </div>
                                        {enhancePreviews.map((preview, index) => {
                                            return (
                                                <Tooltip
                                                    overlayClassName="pop-in pointer-events-none"
                                                    destroyTooltipOnHide={true}
                                                    placement="top"
                                                    trigger={["hover"]}
                                                    overlay={
                                                        <EnhanceMaterialTooltip preview={preview} />
                                                    }
                                                >
                                                    <button
                                                        key={index}
                                                        onClick={() => setToggledBars(preview)}
                                                        className={`${
                                                            toggledBars?.name === preview.name
                                                                ? "text-yellow-400 font-bold border border-neutral-400"
                                                                : ""
                                                        } ${getBarsClassName(
                                                            preview,
                                                        )}  w-full border border-neutral-700 shadow-lg p-2 flex justify-start items-center mb-2 rounded-md`}
                                                    >
                                                        <div
                                                            style={{
                                                                background: getItemImageUrl2(
                                                                    preview?.model,
                                                                    1,
                                                                ),
                                                            }}
                                                            className={`${
                                                                preview.barsCount <
                                                                preview.barsNeeded
                                                                    ? "opacity-20"
                                                                    : ""
                                                            } mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]`}
                                                        ></div>
                                                        <div
                                                            className={`ml-1 text-left text-white`}
                                                        >
                                                            <div
                                                                className={`font-bold ${
                                                                    preview.barsCount <
                                                                    preview.barsNeeded
                                                                        ? "opacity-20"
                                                                        : ""
                                                                }`}
                                                            >
                                                                {preview.barsCount}/
                                                                {preview.barsNeeded} {preview.name}
                                                            </div>
                                                            {(crafterName === "Weaponcrafter" ||
                                                                crafterName === "Armorcrafter") && (
                                                                <div
                                                                    className={`text-left text-xs ${getTierColor(
                                                                        preview,
                                                                    )}`}
                                                                >
                                                                    +{preview.levelIncrease} levels
                                                                    +{preview.qualityIncrease}%
                                                                    quality
                                                                </div>
                                                            )}
                                                            {crafterName === "Spellcrafter" && (
                                                                <div
                                                                    className={`text-left text-xs ${getTierColor(
                                                                        preview,
                                                                    )}`}
                                                                >
                                                                    +{preview.statToAddValue}{" "}
                                                                    {preview.statToAdd}
                                                                </div>
                                                            )}
                                                        </div>
                                                    </button>
                                                </Tooltip>
                                            );
                                        })}
                                    </div>
                                )}
                            </div>
                        </main>
                    </div>
                </div>
            </div>
        </BTUIWindow>
    );
}
export default Enhance;
