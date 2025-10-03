import { useEffect, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";

import icon_data from "../../data/icon_data.json";
import DAoCButton from "../components/DAoCButton";
import { Disclosure, DisclosureButton, DisclosurePanel } from "@headlessui/react";
import { httpGet, httpPost } from "../../http/http";
import { eCraftingSkill, getItemImageUrl2, renderSpellIcon } from "../../util";
import { CONFIG } from "../../config";
import Tooltip from "rc-tooltip";
import EnhanceItemTooltip from "../components/EnhanceItemTooltip";
import ExperienceBar from "../components/ExperienceBar";
import { InventoryItem } from "../auctionhouse";
import { PlayerInfo } from "../api/player";
//import { useLocalStorage } from '@uidotdev/usehooks';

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
export class EnhancePreviewResponse {
    crafterName?: string;
    preview!: EnhancePreview;
    error?: string;
    skill?: number;
}
export class ItemToEnhance {
    primaryEnhancementPreview!: EnhancePreviewResponse;
    secondaryEnhancementPreview!: EnhancePreviewResponse;

    primaryEnhancement!: CompletedEnhancement;
    secondaryEnhancement!: CompletedEnhancement;

    name!: string;
    model!: number;
    crafterName!: string;
    itemCraftName!: string;
    id_nb!: string;
    objectId!: string;
    level!: number;
}
export function ItemToEnhanceError(item: ItemToEnhance) {
    if (!item) return undefined;
    if (item.primaryEnhancementPreview?.error) {
        return item.primaryEnhancementPreview.error;
    }
    if (item.secondaryEnhancementPreview?.error) {
        return item.secondaryEnhancementPreview.error;
    }

    if (item.primaryEnhancement) {
        return "This item is already enhanced.";
    }
    return undefined;
}
export class CompletedEnhancement {
    crafterName!: string;
    enhancedBy!: string;
    enhancementType!: number;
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
interface Props {
    chosenCraftSkill: eCraftingSkill;
    inventoryItems: InventoryItem[];
    refetchInventory: () => void;
    playerInfo?: PlayerInfo;
    updatePlayerInfo: () => void;
    setChosenCraftSkill: (skill: eCraftingSkill) => void;
}
function Enhance({}: Props) {
    //  const [item, setItem] = useState<ItemToEnhance | undefined>(undefined);

    const [chosenItem, setChosenItem] = useState<
        { player: string; item: ItemToEnhance } | undefined
    >(undefined);

    const [enhanceGroups, setEnhanceGroups] = useState<ItemToEnhanceGroup[]>([]);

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

    const [isComplete, setIsComplete] = useState<boolean>(false);

    const [error, setError] = useState<string>("");
    const [enhanceError, setEnhanceError] = useState<string>("");

    // Cooldown state for refresh button
    const [lastRefreshTime, setLastRefreshTime] = useState<number>(0);
    const [remainingCooldown, setRemainingCooldown] = useState<number>(0);
    const [isRefreshDisabled, setIsRefreshDisabled] = useState<boolean>(false);

    useEffect(() => {
        getEnhanceGroups();
    }, []);

    // Effect to handle countdown timer
    useEffect(() => {
        let intervalId: NodeJS.Timeout | null = null;

        if (isRefreshDisabled && remainingCooldown > 0) {
            intervalId = setInterval(() => {
                setRemainingCooldown((prev) => {
                    const newCooldown = Math.max(0, prev - 100);
                    if (newCooldown === 0) {
                        setIsRefreshDisabled(false);
                    }
                    return newCooldown;
                });
            }, 100); // Update every 100ms for smooth countdown
        }

        return () => {
            if (intervalId) {
                clearInterval(intervalId);
            }
        };
    }, [isRefreshDisabled, remainingCooldown]);

    const getEnhanceGroups = () => {
        const currentTime = Date.now();
        const timeSinceLastRefresh = currentTime - lastRefreshTime;
        const cooldownDuration = 5000; // 5 seconds in milliseconds

        // Check if cooldown is still active
        if (timeSinceLastRefresh < cooldownDuration) {
            return; // Don't proceed if still in cooldown
        }

        // Update last refresh time and set disabled state
        setLastRefreshTime(currentTime);
        setIsRefreshDisabled(true);
        setRemainingCooldown(cooldownDuration);

        httpGet(
            `http://${
                config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
            }:5000/enhance/get-players`,
        ).then((response) => {
            if (response.error) {
                setError(response.error);
                return;
            }
            setError("");
            setEnhanceGroups(response.players);
        });
    };

    const onClickItem = (player: string, item: ItemToEnhance) => {
        if (ItemToEnhanceError(item)) return;
        //if (item?.enhancementError) return;
        setChosenItem({ player: player, item: item });
    };
    const enhanceItem = () => {
        if (!chosenItem?.item) return;
        httpPost(
            `http://${
                config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
            }:5000/enhance/complete`,
            {
                player: chosenItem?.player,
                itemId: chosenItem?.item?.objectId,
                craftSkillValue: chosenItem?.item?.primaryEnhancementPreview?.skill,
            },
        ).then((response) => {
            console.log("[Enhance] response", response);
            getEnhanceGroups();
            if (response.error) {
                setEnhanceError(response.error);
                return;
            }
            setEnhanceError("");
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
            <div
                className="mt-1 px-4 w-full"
                key={`${preview.procValues[type] + Math.floor(Math.random() * 10000) + 1}`}
            >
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
        switch (chosenItem?.item?.secondaryEnhancementPreview?.crafterName) {
            case "Spellcrafter":
                return (
                    <>
                        <div className="text-gray-300 text-base">
                            +{chosenItem?.item?.secondaryEnhancementPreview?.preview.statToAddValue}{" "}
                            {chosenItem?.item?.secondaryEnhancementPreview?.preview.statToAdd}
                        </div>
                        <div className="text-gray-300 text-base ">
                            +{chosenItem?.item?.secondaryEnhancementPreview?.preview.points}{" "}
                            {chosenItem?.item?.secondaryEnhancementPreview?.crafterName} points
                        </div>
                        {chosenItem?.item?.secondaryEnhancementPreview?.preview?.expPercentage && (
                            <ExperienceBar
                                expPercentage={
                                    chosenItem?.item?.secondaryEnhancementPreview.preview
                                        .expPercentage
                                }
                            />
                        )}
                        <div className="text-red-500 text-base ">
                            -{chosenItem?.item?.secondaryEnhancementPreview?.preview.barsNeeded}{" "}
                            {chosenItem?.item?.secondaryEnhancementPreview?.preview.name}
                        </div>
                    </>
                );
            //renderSpellIcon(icon_data.find(a => a.spellId === macro!.icon)?.iconLocation) }
            case "Alchemist":
                return (
                    <>
                        <div className="text-gray-300 text-base ">
                            +{chosenItem?.item?.secondaryEnhancementPreview?.preview.points}{" "}
                            {chosenItem?.item?.secondaryEnhancementPreview?.crafterName} points
                        </div>
                        {chosenItem?.item?.secondaryEnhancementPreview && (
                            <ExperienceBar
                                expPercentage={
                                    chosenItem?.item?.secondaryEnhancementPreview?.preview
                                        .expPercentage
                                }
                            />
                        )}
                        <div className="text-gray-300 text-base ">+1 proc</div>
                        {renderProcs(chosenItem?.item?.secondaryEnhancementPreview?.preview)}

                        <div className="text-red-500 text-base ">
                            -{chosenItem?.item?.secondaryEnhancementPreview?.preview.barsNeeded}{" "}
                            {chosenItem?.item?.secondaryEnhancementPreview?.preview.name}
                        </div>
                    </>
                );
        }
        return (
            <>
                <div className="text-gray-300 text-base">
                    +
                    <span className="text-white">
                        {chosenItem?.item?.primaryEnhancementPreview?.preview?.levelIncrease}
                    </span>{" "}
                    item levels
                </div>
                <div className="text-gray-300 text-base">
                    +
                    <span className="text-white">
                        {chosenItem?.item?.primaryEnhancementPreview?.preview?.qualityIncrease}
                    </span>
                    % quality
                </div>
                <div className="text-gray-300 text-base ">
                    +{chosenItem?.item?.primaryEnhancementPreview?.preview?.points}{" "}
                    {chosenItem?.item?.primaryEnhancementPreview?.crafterName} points
                </div>
                {chosenItem?.item?.primaryEnhancementPreview?.preview?.expPercentage &&
                chosenItem?.item?.primaryEnhancementPreview?.preview?.expPercentage > 0 ? (
                    <ExperienceBar
                        expPercentage={
                            chosenItem?.item?.primaryEnhancementPreview.preview.expPercentage
                        }
                    />
                ) : (
                    <></>
                )}
                <div className="text-red-500 text-base ">
                    -{chosenItem?.item?.primaryEnhancementPreview?.preview?.barsNeeded}{" "}
                    {chosenItem?.item?.primaryEnhancementPreview?.preview?.name}
                </div>
            </>
        );
    };

    return (
        <div className="h gap-4 max-h-[550px] w-full px-0 pt-0">
            <div
                data-tauri-drag-region
                className=" overflow-hidden flex justify-between items-center rounded-t-md p-2 pr-0 sticky top-0"
            >
                <div className="text-lg ysabeauBold">Enhance</div>
                <button
                    onClick={() => {
                        getEnhanceGroups();
                    }}
                    disabled={isRefreshDisabled}
                    className={`flex justify-start items-center gap-1 rounded-md px-2 py-1 transition-colors ${
                        isRefreshDisabled
                            ? "bg-neutral-700 text-neutral-400 cursor-not-allowed"
                            : "bg-neutral-900 text-white hover:bg-neutral-800 cursor-pointer"
                    }`}
                >
                    <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={1.5}
                        stroke="currentColor"
                        className="size-4"
                    >
                        <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="M16.023 9.348h4.992v-.001M2.985 19.644v-4.992m0 0h4.992m-4.993 0 3.181 3.183a8.25 8.25 0 0 0 13.803-3.7M4.031 9.865a8.25 8.25 0 0 1 13.803-3.7l3.181 3.182m0-4.991v4.99"
                        />
                    </svg>
                    <span>
                        {isRefreshDisabled
                            ? `Refresh (${Math.ceil(remainingCooldown / 1000)}s)`
                            : "Refresh"}
                    </span>
                </button>
            </div>

            <div
                className="h-[670px] w-[415px] rounded-lg border border-neutral-700 flex flex-col justify-start items-center"
                style={{ backgroundImage: "url('/client/card.jpg')", backgroundSize: "cover" }}
            >
                {error && (
                    <div className="text-red-500 h-[670px] flex flex-row justify-center items-center px-8">
                        <div className="text-center text-lg">{error}</div>
                    </div>
                )}
                {!isComplete && !chosenItem && !error && (
                    <>
                        <div className="flex flex-col justify-start items-start w-full overflow-hidden  overflow-y-auto ">
                            {enhanceGroups.map((group, key) => (
                                <Disclosure as="div" defaultOpen={true} key={key}>
                                    {({ open }) => (
                                        <>
                                            <DisclosureButton
                                                key={key}
                                                className={`flex w-full justify-between rounded-lg rounded-t-none ${
                                                    open ? "bg-neutral-800" : "bg-neutral-800"
                                                } px-4 py-1 text-left text-sm font-medium text-white hover:bg-neutral-700 focus:outline-none`}
                                            >
                                                <span>{group.name}'s items</span>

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
                                            </DisclosureButton>
                                            <DisclosurePanel className="p-2 text-sm text-gray-500">
                                                {group.items.map((item, key) => (
                                                    <Tooltip
                                                        key={key}
                                                        overlayClassName="pop-in pointer-events-none"
                                                        destroyTooltipOnHide={true}
                                                        placement="top"
                                                        trigger={["hover"]}
                                                        overlay={
                                                            <EnhanceItemTooltip
                                                                playerCrafterName={
                                                                    item?.primaryEnhancementPreview
                                                                        ?.crafterName || ""
                                                                }
                                                                item={item}
                                                            />
                                                        }
                                                    >
                                                        <div
                                                            onClick={() =>
                                                                onClickItem(group.name, item)
                                                            }
                                                            className={`${
                                                                !ItemToEnhanceError(item)
                                                                    ? "text-white"
                                                                    : "text-white text-opacity-20"
                                                            } cursor-pointer flex justify-start items-center  mb-1`}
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
                                                            <div className="text-sm">
                                                                {item.name}
                                                            </div>
                                                        </div>
                                                    </Tooltip>
                                                ))}
                                            </DisclosurePanel>
                                        </>
                                    )}
                                </Disclosure>
                            ))}
                        </div>
                    </>
                )}
                {chosenItem && (
                    <div className="h-full flex flex-col justify-center items-center text-white relative w-full">
                        <svg
                            onClick={() => {
                                setChosenItem(undefined);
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
                            style={{
                                background: getItemImageUrl2(chosenItem?.item?.model || 1, 2),
                            }}
                            className="mr-1 cursor-pointer border border-transparent w-[64px] h-[64px]"
                        ></div>
                        <div className="text-white text-2xl mt-2 font-bold whitespace-nowrap">
                            {chosenItem?.item?.name}
                        </div>
                        <div className="text-xl text-gray-300  leading-none">
                            Your item will grow stronger by <br />
                            killing monsters or players
                        </div>
                        <div className="mt-2  text-xl text-gray-300 mb-4 leading-none mt-4  mb-4 ">
                            Upon completion, it will gain:
                        </div>

                        {renderItemGains()}

                        {!isComplete && (
                            <DAoCButton
                                onClick={() => {
                                    enhanceItem();
                                }}
                                className="py-4 px-4 py-2 rounded-lg my-8 mb-2 border border-black"
                            >
                                Enhance
                            </DAoCButton>
                        )}
                        {enhanceError && (
                            <div className="text-red-500 text-sm px-8">{enhanceError}</div>
                        )}
                    </div>
                )}
            </div>
            <div>
                <main className="w-[300px] flex flex-col justify-center items-center">
                    <div className="mt-0 w-full ">
                        {/*enhancePreviews?.length > 0 && (
              <div className="text-neutral-300 text-xs mt-0">
                <div className='text-xs text-neutral-300 mb-2 text-left font-bold'>My Materials</div>
                {enhancePreviews?.map((preview, index) => {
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
            )*/}
                    </div>
                </main>
            </div>
        </div>
    );
}
export default Enhance;
