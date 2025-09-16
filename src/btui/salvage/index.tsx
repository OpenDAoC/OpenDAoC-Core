import { useEffect, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import { eCraftingSkill, getItemImageUrl2 } from "../../util";
import DAoCButton from "../components/DAoCButton";

import "react-toastify/dist/ReactToastify.css";

import craftDataStatic from "../../data/crafting/craft_weaponcraft.json";
import { InventoryItem } from "../auctionhouse";
import { salvageItems } from "../api/inventory";
import { PlayerInfo } from "../api/player";
import ItemTooltip from "../components/ItemTooltip";
import Tooltip from "rc-tooltip";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";

interface Props {
    chosenCraftSkill: eCraftingSkill;
    inventoryItems: InventoryItem[];
    refetchInventory: () => void;
    playerInfo?: PlayerInfo;
    updatePlayerInfo: () => void;
    setChosenCraftSkill: (skill: eCraftingSkill) => void;
}
function Salvage({ inventoryItems, playerInfo, refetchInventory }: Props) {
    const [selectedItems, setSelectedItems] = useState<Array<InventoryItem>>([]);
    const [selectedItemIds, setSelectedItemIds] = useState<Array<string>>([]);
    const [materialsToReceive, setMaterialsToReceive] = useState<Array<InventoryItem>>([]);
    const [clickTimeout, setClickTimeout] = useState<NodeJS.Timeout | null>(null);

    const [slots, setSlots] = useState<number[]>([]);
    useEffect(() => {
        let ss = [];
        for (let i = 0; i <= 40; i++) {
            ss.push(i);
        }
        setSlots(ss);
    }, [craftDataStatic]);
    useEffect(() => {
        const nn = [...selectedItems.map((a) => a.objectId)];
        console.log("[Salvage] Updatnig selecteditemids", nn);
        setSelectedItemIds(nn);

        const materials: InventoryItem[] = [];
        for (let item of selectedItems) {
            if (!item.salvage) continue;
            let existing = materials.find((a) => a.id_nb === item.salvage?.id_nb);
            if (!existing) {
                existing = {
                    objectId: "",
                    price: 0,
                    secondsSinceList: 0,
                    level: 0,
                    isTradable: false,
                    count: item.salvage?.count,
                    id_nb: item.salvage.id_nb,
                    model: item.salvage?.model,
                    name: item.salvage?.name,
                    object_type: 0,
                    item_type: 0,
                    hand: 0,
                    dps_af: 0,
                    spd_abs: 0,
                    conditionPercent: 0,
                    quality: 0,
                };
                materials.push(existing);
            } else {
                existing.count += item.salvage?.count;
            }
        }
        setMaterialsToReceive(materials);
    }, [selectedItems, inventoryItems]);

    // Cleanup timeout on unmount
    useEffect(() => {
        return () => {
            if (clickTimeout) {
                clearTimeout(clickTimeout);
            }
        };
    }, [clickTimeout]);

    const onSelectItem = (item: InventoryItem) => {
        if (selectedItemIds.includes(item.objectId)) {
            setSelectedItems([...selectedItems.filter((a) => a.objectId !== item.objectId)]);
        } else {
            setSelectedItems([...selectedItems, item]);
        }
    };

    const handleSingleClick = (item: InventoryItem) => {
        // Clear any existing timeout
        if (clickTimeout) {
            clearTimeout(clickTimeout);
        }

        // Set a new timeout for single click action
        const timeout = setTimeout(() => {
            onSelectItem(item);
            setClickTimeout(null);
        }, 250); // 250ms delay to allow for double-click detection

        setClickTimeout(timeout);
    };

    const onDoubleClickItem = (item: InventoryItem) => {
        // Clear the single click timeout since this is a double-click
        if (clickTimeout) {
            clearTimeout(clickTimeout);
            setClickTimeout(null);
        }

        // Find all items with the same name
        const itemsWithSameName = salvageableItems.filter(
            (salvageItem) => salvageItem && salvageItem.name === item.name,
        );

        // Check if all items with this name are already selected
        const allItemsWithNameSelected = itemsWithSameName.every((nameItem) =>
            selectedItemIds.includes(nameItem.objectId),
        );

        if (allItemsWithNameSelected) {
            // If all items with this name are selected, deselect them all
            const idsToRemove = itemsWithSameName.map((nameItem) => nameItem.objectId);
            setSelectedItems(
                selectedItems.filter(
                    (selectedItem) => !idsToRemove.includes(selectedItem.objectId),
                ),
            );
        } else {
            // Select all items with this name that aren't already selected
            const itemsToAdd = itemsWithSameName.filter(
                (nameItem) => !selectedItemIds.includes(nameItem.objectId),
            );
            setSelectedItems([...selectedItems, ...itemsToAdd]);
        }
    };
    const getBrightnessAmountForItem = (item: InventoryItem) => {
        if (selectedItemIds.length === 0) return 100;
        if (selectedItemIds.includes(item.objectId)) return 130;
        return 40;
    };
    const onClickSalvage = () => {
        salvageItems(selectedItemIds);
    };

    const salvageableItems = inventoryItems?.filter((a) => a.salvage);

    console.log("[Salvage] salvageableItems", salvageableItems);
    if (!salvageableItems) return <div></div>;
    return (
        <div className="w-full">
            <button
                data-tauri-drag-region
                className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
            ></button>
            <button
                onClick={() => getCurrentWebviewWindow().minimize()}
                className="absolute right-[0px] top-0 w-[30px] h-[30px]"
            ></button>
            <div className="h-full w-full flex flex-col">
                <div
                    data-tauri-drag-region
                    className=" overflow-hidden flex justify-between items-center rounded-t-md p-2 pr-0 sticky top-0"
                >
                    <Tooltip
                        overlayClassName="pop-in pointer-events-none"
                        destroyTooltipOnHide={true}
                        placement="top"
                        trigger={["hover"]}
                        overlay={
                            <div className="px-2 py-1 bg-black text-white">
                                Click to refresh your items
                            </div>
                        }
                    >
                        <div
                            className="text-lg font-bold ysabeauBold"
                            onClick={() => refetchInventory()}
                        >
                            Salvage
                        </div>
                    </Tooltip>
                    <div className="flex justify-start items-center">
                        <div>{playerInfo?.craftSkill}</div>
                        <div className="ml-2 bg-neutral-900 relative w-[100px] h-6 rounded-md overflow-hidden">
                            <div className="absolute inset-0 text-sm mt-px">
                                {playerInfo?.craftSkillValue}/1100
                            </div>
                            <div
                                className="absolute inset-0 redbar h-6"
                                style={{
                                    width: ((playerInfo?.craftSkillValue ?? 0) / 1100) * 100 + "%",
                                }}
                            ></div>
                        </div>
                    </div>
                </div>
                <div className="p-2 py-2">
                    {salvageableItems.length === 0 && (
                        <div className="text-center text-neutral-400 my-32">
                            Your inventory does not contain any salvageable items
                        </div>
                    )}

                    {salvageableItems.length > 0 && (
                        <>
                            <div className="max-h-[430px] overflow-y-auto  w-[v500px] gap-0">
                                {slots.map((slot) => {
                                    const item = salvageableItems[slot];
                                    return (
                                        <button
                                            className="flex justify-start items-center mt-1"
                                            onClick={() => handleSingleClick(item)}
                                            onDoubleClick={() => onDoubleClickItem(item)}
                                        >
                                            {!item && (
                                                <div className="w-[32px] h-[32px] bordser border-neutfral-500 rounded-full"></div>
                                            )}
                                            {item && (
                                                <>
                                                    <Tooltip
                                                        overlayClassName="pop-in pointer-events-none"
                                                        destroyTooltipOnHide={true}
                                                        placement="top"
                                                        trigger={["hover"]}
                                                        overlay={
                                                            <ItemTooltip
                                                                playerLevel={playerInfo?.level || 1}
                                                                showIcon={false}
                                                                item={item}
                                                            />
                                                        }
                                                    >
                                                        <div
                                                            className="flex justify-start items-center"
                                                            style={{
                                                                filter: `brightness(${getBrightnessAmountForItem(
                                                                    item,
                                                                )}%)`,
                                                            }}
                                                        >
                                                            <button
                                                                style={{
                                                                    background: getItemImageUrl2(
                                                                        item?.model,
                                                                        1,
                                                                    ),
                                                                }}
                                                                className={`${
                                                                    selectedItemIds.includes(
                                                                        item.objectId,
                                                                    )
                                                                        ? "bordder-2 bordedr-neutral-100"
                                                                        : ""
                                                                } relative rounded-sm cursor-pointer   w-[32px] h-[32px]`}
                                                            ></button>
                                                            <div className="ml-1">
                                                                {item.count > 1
                                                                    ? item.count +
                                                                      " " +
                                                                      item.name +
                                                                      "s"
                                                                    : item.name}
                                                            </div>
                                                        </div>
                                                    </Tooltip>
                                                </>
                                            )}
                                        </button>
                                    );
                                })}
                            </div>

                            <div className="text-left mt-4 mb-2 text-yellow-500">
                                You will gain:
                            </div>
                            <div className="w-f[500px] h-[150px] overflow-y-auto gap-0">
                                {materialsToReceive.map((item) => (
                                    <div className="flex justify-start items-center">
                                        <div className="p-2 text-center w-12">{item.count}</div>
                                        <div
                                            style={{ background: getItemImageUrl2(item?.model, 1) }}
                                            className={`${
                                                selectedItemIds.includes(item.objectId)
                                                    ? "bordder-2 bordedr-neutral-100"
                                                    : ""
                                            } relative rounded-lg cursor-pointer w-[32px] h-[32px]`}
                                        >
                                            {selectedItemIds.includes(item.objectId) && (
                                                <div className="absolute border-4 border-yellow-300 inset-0 w-full h-full rounded-lg"></div>
                                            )}
                                        </div>
                                        <div className="pl-1">{item.name}</div>
                                    </div>
                                ))}
                            </div>
                        </>
                    )}
                </div>
                <div className="mt-8 flex justify-end items-center  w-full p-2 pr-0 mt-auto">
                    <DAoCButton
                        disabled={selectedItemIds.length === 0}
                        onClick={onClickSalvage}
                        className="ml-4 w-32"
                    >
                        Salvage
                    </DAoCButton>
                </div>
            </div>
        </div>
    );
}

export default Salvage;
