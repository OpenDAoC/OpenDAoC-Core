import { useEffect, useState, useCallback } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import { eCraftingSkill, getItemImageUrl2 } from "../../util";
import {
  BTContentWell,
  BTEmptyState,
  BTItemSlot,
  BTListRowButton,
  BTTextButton,
} from "../design-system";

import "react-toastify/dist/ReactToastify.css";

import { InventoryItem } from "../auctionhouse";
import { getSpellcraftableArmor } from "../api/inventory";
import { PlayerInfo } from "../api/player";
import { useCharacterChange } from "../hooks/useCharacterChange";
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
  const [spellcraftableArmor, setSpellcraftableArmor] = useState<
    SpellcraftableArmorItem[]
  >([]);
  const [selectedItems, setSelectedItems] = useState<
    Array<SpellcraftableArmorItem>
  >([]);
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

  const fetchSpellcraftableArmor = useCallback(async () => {
    try {
      setLoading(true);
      const response = await getSpellcraftableArmor();
      if (response.success) {
        setSpellcraftableArmor(response.items || []);
      }
    } catch (error) {
      console.error("Error fetching spellcraftable armor:", error);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void fetchSpellcraftableArmor();
  }, [fetchSpellcraftableArmor]);

  // Reload spellcraftable armor when character changes
  useCharacterChange(() => {
    void fetchSpellcraftableArmor();
  });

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

  const onSelectItem = (item: SpellcraftableArmorItem) => {
    if (selectedItemIds.includes(item.objectId)) {
      setSelectedItems([
        ...selectedItems.filter((a) => a.objectId !== item.objectId),
      ]);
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
      const idsToRemove = itemsWithSameName.map(
        (nameItem) => nameItem.objectId,
      );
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
  const convertToInventoryItem = (
    item: SpellcraftableArmorItem,
  ): InventoryItem => {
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
      <BTEmptyState className="h-full w-full">
        Loading spellcraftable armor...
      </BTEmptyState>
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
          className="relative flex h-[34px] shrink-0 items-center justify-between px-3"
        >
          <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
            <Tooltip
              overlayClassName="pop-in pointer-events-none"
              destroyTooltipOnHide={true}
              placement="top"
              trigger={["hover"]}
              overlay={
                <div className="bt-border bg-black/95 px-2 py-1 text-[13px] text-white">
                  Click to refresh your items
                </div>
              }
            >
              <div
                className="ysabeauBold pointer-events-auto cursor-pointer text-lg text-white outlineText"
                onClick={fetchSpellcraftableArmor}
              >
                Spellcrafting
              </div>
            </Tooltip>
          </div>
        </div>

        <div className="p-2 py-2">
          {spellcraftableArmor.length === 0 && (
            <BTEmptyState className="my-32">
              Your inventory does not contain any spellcraftable armor items
            </BTEmptyState>
          )}

          {spellcraftableArmor.length > 0 && (
            <>
              <BTContentWell className="max-h-[430px] w-[500px] overflow-y-auto">
                {slots.map((slot) => {
                  const item = spellcraftableArmor[slot];
                  if (!item) {
                    return (
                      <div
                        key={slot}
                        className="flex min-h-[34px] items-center px-3 py-2"
                      >
                        <BTItemSlot surface="flat" />
                      </div>
                    );
                  }
                  const isSelected = selectedItemIds.includes(item.objectId);
                  return (
                    <BTListRowButton
                      key={item.objectId}
                      surface="flat"
                      selected={isSelected}
                      onClick={() => handleSingleClick(item)}
                      onDoubleClick={() => onDoubleClickItem(item)}
                      style={{
                        filter: `brightness(${getBrightnessAmountForItem(
                          item,
                        )}%)`,
                      }}
                    >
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
                        <div className="flex w-full items-center gap-2 text-left">
                          <BTItemSlot
                            surface="flat"
                            background={getItemImageUrl2(item.model || 0, 1)}
                            className={`shrink-0 ${
                              isSelected ? "border-yellow-300" : ""
                            }`}
                          />
                          <div className="min-w-0 flex-1">
                            <div className="flex items-center justify-between">
                              <div className="ysabeauBold truncate text-sm text-white">
                                {item.name}
                                {item.isEquipped && (
                                  <span className="ml-2 text-[13px] text-green-400">
                                    (Equipped)
                                  </span>
                                )}
                              </div>
                              <div className="shrink-0 text-[13px] text-neutral-400">
                                {item.slot}
                              </div>
                            </div>
                            <div className="flex justify-between text-[13px] text-neutral-500">
                              <span>
                                {item.armorType} • Level {item.level} • Quality{" "}
                                {item.quality}%
                              </span>
                              <span>
                                {item.currentBonuses.length}/4 bonuses •{" "}
                                {item.maxImbuePoints} points
                              </span>
                            </div>
                          </div>
                        </div>
                      </Tooltip>
                    </BTListRowButton>
                  );
                })}
              </BTContentWell>

              {selectedItems.length > 0 && (
                <>
                  <div className="ysabeauBold mb-2 mt-4 text-left text-base text-btgold">
                    Selected items for spellcrafting:
                  </div>
                  <BTContentWell className="h-[100px] w-[500px] overflow-y-auto">
                    {selectedItems.map((item) => (
                      <div
                        key={item.objectId}
                        className="flex min-h-[27px] items-center gap-2 px-2 py-[3px]"
                      >
                        <BTItemSlot
                          surface="flat"
                          size={24}
                          background={getItemImageUrl2(item.model || 0, 1)}
                          className="shrink-0 border-yellow-300"
                        />
                        <div className="text-sm text-neutral-300">
                          {item.name} - {item.maxImbuePoints} imbue points
                          available
                        </div>
                      </div>
                    ))}
                  </BTContentWell>
                </>
              )}
            </>
          )}
        </div>

        <div className="mt-auto flex w-full items-center justify-end p-2">
          <BTTextButton
            className="w-32"
            disabled={selectedItemIds.length === 0}
            onClick={() => {
              console.log("Spellcraft selected items:", selectedItems);
              // TODO: Implement spellcrafting functionality
            }}
          >
            Spellcraft
          </BTTextButton>
        </div>
      </div>
    </div>
  );
}

export default SpellCrafting;
