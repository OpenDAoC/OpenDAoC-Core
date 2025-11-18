import { useEffect, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import { eCraftingSkill, getItemImageUrl2 } from "../../util";
import DAoCButton from "../components/DAoCButton";

import "react-toastify/dist/ReactToastify.css";

import { InventoryItem } from "../auctionhouse";
import { getSpellcraftableArmor } from "../api/inventory";
import { PlayerInfo } from "../api/player";
import ItemTooltip from "../components/ItemTooltip";
import Tooltip from "rc-tooltip";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";

interface SpellcraftableArmorItem {
    objectId: string;
    name: string;
    slot: string;
    level: number;
    quality: number;
    objectType: number;
    armorType: string;
    condition: number;
    maxCondition: number;
    isCrafted: boolean;
    isEquipped: boolean;
    model?: number; // Add model property for item images
    currentBonuses: Array<{
        type: number;
        value: number;
        name: string;
    }>;
    maxImbuePoints: number;
    canBeEnhanced: boolean;
}

interface Props {
    chosenCraftSkill: eCraftingSkill;
    inventoryItems: InventoryItem[];
    refetchInventory: () => void;
    playerInfo?: PlayerInfo;
    updatePlayerInfo: () => void;
    setChosenCraftSkill: (skill: eCraftingSkill) => void;
}

function SpellCrafting({ playerInfo }: Props) {
    const [spellcraftableArmor, setSpellcraftableArmor] = useState<SpellcraftableArmorItem[]>([]);
    const [selectedItems, setSelectedItems] = useState<Array<SpellcraftableArmorItem>>([]);
    const [selectedItemIds, setSelectedItemIds] = useState<Array<string>>([]);
    const [loading, setLoading] = useState(true);
    const [clickTimeout, setClickTimeout] = useState<NodeJS.Timeout | null>(null);

    const [slots, setSlots] = useState<number[]>([]);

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
        console.debug("SpellCrafting Updated State", config);
    }, [config]);

    useEffect(() => {
        fetchSpellcraftableArmor();
    }, []);

    useEffect(() => {
        let ss = [];
        for (let i = 0; i < spellcraftableArmor.length; i++) {
            ss.push(i);
        }
        setSlots(ss);
    }, [spellcraftableArmor]);

    useEffect(() => {
        const nn = [...selectedItems.map((a) => a.objectId)];
        setSelectedItemIds(nn);
    }, [selectedItems, spellcraftableArmor]);

    // Cleanup timeout on unmount
    useEffect(() => {
        return () => {
            if (clickTimeout) {
                clearTimeout(clickTimeout);
            }
        };
    }, [clickTimeout]);

    const fetchSpellcraftableArmor = async () => {
        try {
            setLoading(true);
            const response = await getSpellcraftableArmor();
            if (response.success) {
                setSpellcraftableArmor(response.items || []);
            }
        } catch (error) {
            console.error('Error fetching spellcraftable armor:', error);
        } finally {
            setLoading(false);
        }
    };

    const onSelectItem = (item: SpellcraftableArmorItem) => {
        if (selectedItemIds.includes(item.objectId)) {
            setSelectedItems([...selectedItems.filter((a) => a.objectId !== item.objectId)]);
        } else {
            setSelectedItems([...selectedItems, item]);
        }
    };

    const handleSingleClick = (item: SpellcraftableArmorItem) => {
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

    const onDoubleClickItem = (item: SpellcraftableArmorItem) => {
        // Clear the single click timeout since this is a double-click
        if (clickTimeout) {
            clearTimeout(clickTimeout);
            setClickTimeout(null);
        }

        // Find all items with the same name
        const itemsWithSameName = spellcraftableArmor.filter(
            (armorItem) => armorItem && armorItem.name === item.name,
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

    const getBrightnessAmountForItem = (item: SpellcraftableArmorItem) => {
        if (selectedItemIds.length === 0) return 100;
        if (selectedItemIds.includes(item.objectId)) return 130;
        return 40;
    };

    // Convert SpellcraftableArmorItem to InventoryItem for compatibility with ItemTooltip
    const convertToInventoryItem = (item: SpellcraftableArmorItem): InventoryItem => {
        const inventoryItem = new InventoryItem();
        inventoryItem.objectId = item.objectId;
        inventoryItem.name = item.name;
        inventoryItem.level = item.level;
        inventoryItem.quality = item.quality;
        inventoryItem.object_type = item.objectType;
        inventoryItem.model = item.model || 0;
        inventoryItem.conditionPercent = (item.condition / item.maxCondition) * 100;
        
        // Map bonuses from the current bonuses array to the inventory item format
        item.currentBonuses.forEach((bonus, index) => {
            if (index < 10) {
                const bonusNum = index + 1;
                (inventoryItem as any)[`bonus${bonusNum}`] = bonus.value;
                (inventoryItem as any)[`bonus${bonusNum}Type`] = bonus.type;
            }
        });

        return inventoryItem;
    };

    if (loading) {
        return (
            <div className="h-full w-full flex flex-col justify-center items-center">
                <div className="text-white text-center">
                    <div className="text-lg">Loading spellcraftable armor...</div>
                </div>
            </div>
        );
    }

    return (
        <div className="w-full">
            <button
                data-tauri-drag-region
                className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
            ></button>
            <button
                onClick={() => getCurrentWebviewWindow().hide()}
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
                            onClick={fetchSpellcraftableArmor}
                        >
                            Spellcrafting
                        </div>
                    </Tooltip>
                </div>

                <div className="p-2 py-2">
                    {spellcraftableArmor.length === 0 && (
                        <div className="text-center text-neutral-400 my-32">
                            Your inventory does not contain any spellcraftable armor items
                        </div>
                    )}

                    {spellcraftableArmor.length > 0 && (
                        <>
                            <div className="max-h-[430px] overflow-y-auto w-[500px] gap-0">
                                {slots.map((slot) => {
                                    const item = spellcraftableArmor[slot];
                                    return (
                                        <button
                                            key={item?.objectId || slot}
                                            className="flex justify-start items-center mt-1 w-full"
                                            onClick={() => handleSingleClick(item)}
                                            onDoubleClick={() => onDoubleClickItem(item)}
                                        >
                                            {!item && (
                                                <div className="w-[32px] h-[32px] border border-neutral-500 rounded-full"></div>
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
                                                                item={convertToInventoryItem(item)}
                                                            />
                                                        }
                                                    >
                                                        <div
                                                            className="flex justify-start items-center w-full text-left"
                                                            style={{
                                                                filter: `brightness(${getBrightnessAmountForItem(
                                                                    item,
                                                                )}%)`,
                                                            }}
                                                        >
                                                            <button
                                                                style={{
                                                                    background: getItemImageUrl2(
                                                                        item?.model || 0,
                                                                        1,
                                                                    ),
                                                                }}
                                                                className={`${
                                                                    selectedItemIds.includes(
                                                                        item.objectId,
                                                                    )
                                                                        ? "border-2 border-neutral-100"
                                                                        : ""
                                                                } relative rounded-sm cursor-pointer w-[32px] h-[32px]`}
                                                            >
                                                                {selectedItemIds.includes(item.objectId) && (
                                                                    <div className="absolute border-2 border-yellow-300 inset-0 w-full h-full rounded-sm"></div>
                                                                )}
                                                            </button>
                                                            <div className="ml-2 flex-1">
                                                                <div className="flex justify-between items-center">
                                                                    <div>
                                                                        {item.name}
                                                                        {item.isEquipped && (
                                                                            <span className="ml-2 text-green-400 text-sm">(Equipped)</span>
                                                                        )}
                                                                    </div>
                                                                    <div className="text-sm text-neutral-400">
                                                                        {item.slot}
                                                                    </div>
                                                                </div>
                                                                <div className="text-sm text-neutral-500 flex justify-between">
                                                                    <span>
                                                                        {item.armorType} • Level {item.level} • Quality {item.quality}%
                                                                    </span>
                                                                    <span>
                                                                        {item.currentBonuses.length}/4 bonuses • {item.maxImbuePoints} points
                                                                    </span>
                                                                </div>
                                                            </div>
                                                        </div>
                                                    </Tooltip>
                                                </>
                                            )}
                                        </button>
                                    );
                                })}
                            </div>

                            {selectedItems.length > 0 && (
                                <>
                                    <div className="text-left mt-4 mb-2 text-yellow-500">
                                        Selected items for spellcrafting:
                                    </div>
                                    <div className="w-[500px] h-[100px] overflow-y-auto gap-0">
                                        {selectedItems.map((item) => (
                                            <div key={item.objectId} className="flex justify-start items-center mb-1">
                                                <div
                                                    style={{ background: getItemImageUrl2(item?.model || 0, 1) }}
                                                    className="relative rounded-sm w-[24px] h-[24px]"
                                                >
                                                    <div className="absolute border-2 border-yellow-300 inset-0 w-full h-full rounded-sm"></div>
                                                </div>
                                                <div className="pl-2 text-sm">
                                                    {item.name} - {item.maxImbuePoints} imbue points available
                                                </div>
                                            </div>
                                        ))}
                                    </div>
                                </>
                            )}
                        </>
                    )}
                </div>
                
                <div className="mt-8 flex justify-end items-center w-full p-2 pr-0 mt-auto">
                    <DAoCButton
                        disabled={selectedItemIds.length === 0}
                        onClick={() => {
                            console.log("Spellcraft selected items:", selectedItems);
                            // TODO: Implement spellcrafting functionality
                        }}
                        className="ml-4 w-32"
                    >
                        Spellcraft
                    </DAoCButton>
                </div>
            </div>
        </div>
    );
}

export default SpellCrafting;
