import { useEffect, useState, useCallback } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useCharacterChange } from "../hooks/useCharacterChange";
import BTUIWindow from "../components/BTUIWindow";
import { WindowType, getItemImageUrl2 } from "../../util";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { InventoryItem } from "../auctionhouse";
import { getInventoryItems } from "../api/inventory";
import ItemTooltip from "../components/ItemTooltip";
import Tooltip from "rc-tooltip";
import DAoCButton from "../components/DAoCButton";

function PlayerDashboard() {
  const { playerInfo } = usePlayerInfo();
  const [inventoryItems, setInventoryItems] = useState<InventoryItem[]>([]);
  const [activeTab, setActiveTab] = useState<"craft" | "map" | "itemdb">(
    "craft",
  );

  const fetchInventory = useCallback(async () => {
    const { items } = await getInventoryItems();
    if (items) {
      setInventoryItems(items);
    }
  }, []);

  useEffect(() => {
    void fetchInventory();
  }, [fetchInventory]);

  // Reload inventory when character changes
  useCharacterChange(() => {
    void fetchInventory();
  });

  const handleTabClick = (tab: "craft" | "map" | "itemdb") => {
    setActiveTab(tab);
    // Navigate to the respective view
    const routes = {
      craft: "/btui/craft",
      map: "/btui/map",
      itemdb: "/btui/itemdatabase",
    };
    window.location.href = routes[tab];
  };

  if (!playerInfo) {
    return (
      <BTUIWindow
        width={1200}
        height={700}
        type={WindowType.AuctionHouse}
        containerClassName="bg_152p w-[1200px] h-[700px]"
      >
        <div className="flex items-center justify-center h-full text-white">
          Loading...
        </div>
      </BTUIWindow>
    );
  }

  const SIZE = {
    Width: 1200,
    Height: 700,
  };

  // Equipment slots configuration
  const equipmentSlots = [
    { name: "Head", x: 50, y: 20 },
    { name: "Neck", x: 50, y: 80 },
    { name: "Shoulders", x: 50, y: 140 },
    { name: "Chest", x: 50, y: 200 },
    { name: "Arms", x: 50, y: 260 },
    { name: "Hands", x: 50, y: 320 },
    { name: "Waist", x: 50, y: 380 },
    { name: "Legs", x: 50, y: 440 },
    { name: "Feet", x: 50, y: 500 },
    { name: "Main Hand", x: 950, y: 20 },
    { name: "Off Hand", x: 950, y: 80 },
    { name: "Ranged", x: 950, y: 140 },
    { name: "Ring 1", x: 950, y: 200 },
    { name: "Ring 2", x: 950, y: 260 },
    { name: "Cloak", x: 950, y: 320 },
  ];

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.AuctionHouse}
      containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
    >
      <div className="flex flex-col h-full text-white select-none">
        {/* Header */}
        <div className="relative">
          <button
            data-tauri-drag-region
            className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
          ></button>
          <button
            onClick={() => getCurrentWebviewWindow().hide()}
            className="absolute right-[0px] top-0 w-[30px] h-[30px]"
          ></button>
          <div
            data-tauri-drag-region
            className="font-bold text-xl py-3 text-center outlineText"
          >
            Character Panel
          </div>
        </div>

        {/* Main Content */}
        <div className="flex-1 flex overflow-hidden px-4">
          {/* Left Panel - Player Stats */}
          <div className="w-[320px] pr-4 border-r border-neutral-700">
            <div className="space-y-3 text-sm">
              {/* Character Level */}
              <div className="bg-gradient-to-r from-yellow-900/30 to-yellow-700/30 border border-yellow-600/50 rounded p-3">
                <div className="text-lg font-bold text-yellow-400 outlineText">
                  Level {playerInfo.level}
                </div>
              </div>

              {/* Craft Skill */}
              {playerInfo.craftSkill && (
                <div className="bg-neutral-800/50 border border-neutral-600 rounded p-3">
                  <div className="text-yellow-400 font-semibold mb-1">
                    Craft Skill
                  </div>
                  <div className="text-neutral-200">
                    {playerInfo.craftSkill}
                  </div>
                  <div className="text-xs text-neutral-400">
                    Level: {playerInfo.craftSkillValue}
                  </div>
                </div>
              )}

              {/* RvR Info */}
              {playerInfo.inRvr && (
                <div className="bg-red-900/30 border border-red-600/50 rounded p-3">
                  <div className="text-red-400 font-semibold mb-1">
                    RvR Status
                  </div>
                  <div className="text-neutral-200">In RvR Zone</div>
                  {playerInfo.frontierMonsterSlayingPoints !== undefined && (
                    <div className="text-xs text-neutral-400">
                      Slaying Points: {playerInfo.frontierMonsterSlayingPoints}
                    </div>
                  )}
                </div>
              )}

              {/* Exploration Progress */}
              {playerInfo.exploreZones &&
                Object.keys(playerInfo.exploreZones).length > 0 && (
                  <div className="bg-neutral-800/50 border border-neutral-600 rounded p-3">
                    <div className="text-yellow-400 font-semibold mb-2">
                      Exploration
                    </div>
                    <div className="space-y-1 max-h-[400px] overflow-y-auto custom-scrollbar">
                      {Object.entries(playerInfo.exploreZones).map(
                        ([zoneId, progress]) => (
                          <div key={zoneId} className="text-xs">
                            <div className="flex justify-between text-neutral-300">
                              <span>Zone {zoneId}</span>
                              <span>
                                {progress.current}/{progress.max}
                              </span>
                            </div>
                            <div className="w-full bg-neutral-700 h-1 rounded mt-1">
                              <div
                                className="bg-green-500 h-1 rounded"
                                style={{
                                  width: `${(progress.current / progress.max) * 100}%`,
                                }}
                              ></div>
                            </div>
                          </div>
                        ),
                      )}
                    </div>
                  </div>
                )}
            </div>
          </div>

          {/* Right Panel - Inventory */}
          <div className="flex-1 pl-6">
            <div className="mb-3">
              <div className="text-yellow-400 font-semibold text-lg mb-2 outlineText">
                Inventory
              </div>
              <div className="text-xs text-neutral-400">
                {inventoryItems.length} items
              </div>
            </div>

            {/* Inventory Grid */}
            <div className="grid grid-cols-4 gap-1 max-h-[550px] overflow-y-auto custom-scrollbar pr-2">
              {inventoryItems.map((item, index) => (
                <Tooltip
                  key={`${item.objectId}-${index}`}
                  overlayClassName="pop-in"
                  destroyTooltipOnHide={true}
                  placement="left"
                  trigger={["hover"]}
                  overlay={
                    <ItemTooltip item={item} playerLevel={playerInfo.level} />
                  }
                >
                  <div className="relative slot w-16 h-16 border border-neutral-600 rounded hover:border-yellow-500 transition-colors cursor-pointer">
                    <img
                      src={getItemImageUrl2(item.model, 2)}
                      alt={item.name}
                      className="w-full h-full object-contain p-1"
                    />
                    {item.count > 1 && (
                      <div className="absolute bottom-0 right-0 bg-black/70 text-white text-xs px-1 rounded">
                        {item.count}
                      </div>
                    )}
                  </div>
                </Tooltip>
              ))}
            </div>
          </div>
        </div>

        {/* Bottom Tabs */}
        <div className="border-t border-neutral-700 bg-neutral-900/50 flex justify-center items-center gap-4 py-3 px-4">
          <DAoCButton
            onClick={() => handleTabClick("craft")}
            className={`w-[180px] ${activeTab === "craft" ? "current" : ""}`}
          >
            CRAFT
          </DAoCButton>
          <DAoCButton
            onClick={() => handleTabClick("map")}
            className={`w-[180px] ${activeTab === "map" ? "current" : ""}`}
          >
            MAP
          </DAoCButton>
          <DAoCButton
            onClick={() => handleTabClick("itemdb")}
            className={`w-[180px] ${activeTab === "itemdb" ? "current" : ""}`}
          >
            ITEM DATABASE
          </DAoCButton>
        </div>
      </div>
    </BTUIWindow>
  );
}

export default PlayerDashboard;
