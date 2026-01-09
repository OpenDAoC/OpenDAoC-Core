import { useState } from "react";
import Tooltip from "rc-tooltip";
import "./../shared.css";
import "./../components/tooltip.css";
import ItemDatabase from "../itemdatabase/itemdatabase";
import { InventoryItem } from "../auctionhouse";
import { eInventorySlot, eObjectType, getItemImageUrl2 } from "../../util";
import { usePlayerInfo } from "../components/PlayerInfoProvider";

const EQUIPMENT_SLOTS = [
  eInventorySlot.HeadArmor,
  eInventorySlot.TorsoArmor,
  eInventorySlot.ArmsArmor,
  eInventorySlot.HandsArmor,
  eInventorySlot.LegsArmor,
  eInventorySlot.FeetArmor,
  eInventorySlot.Cloak,
  eInventorySlot.Neck,
  eInventorySlot.Jewellery,
  eInventorySlot.Waist,
  eInventorySlot.LeftBracer,
  eInventorySlot.RightBracer,
  eInventorySlot.LeftRing,
  eInventorySlot.RightRing,
  eInventorySlot.RightHandWeapon,
  eInventorySlot.LeftHandWeapon,
  eInventorySlot.TwoHandWeapon,
  eInventorySlot.DistanceWeapon,
];

export function inventorySlotToName(slot: eInventorySlot): string {
  switch (slot) {
    case eInventorySlot.HeadArmor:
      return "Helm";
    case eInventorySlot.TorsoArmor:
      return "Torso";
    case eInventorySlot.ArmsArmor:
      return "Arms";
    case eInventorySlot.HandsArmor:
      return "Hands";
    case eInventorySlot.LegsArmor:
      return "Legs";
    case eInventorySlot.FeetArmor:
      return "Boots";
    case eInventorySlot.Cloak:
      return "Cloak";
  }
  return eInventorySlot[slot];
}

const STATS = [
  { name: "Charisma", current: 0, max: 75 },
  { name: "Constitution", current: 0, max: 75 },
  { name: "Dexterity", current: 0, max: 75 },
  { name: "Empathy", current: 0, max: 75 },
  { name: "Hits", current: 0, max: 200 },
  { name: "Intelligence", current: 0, max: 75 },
  { name: "Piety", current: 0, max: 75 },
  { name: "Power", current: 0, max: 26 },
  { name: "Quickness", current: 0, max: 75 },
  { name: "Strength", current: 0, max: 75 },
];

const RESISTS = [
  { name: "Body", current: 0, max: 26 },
  { name: "Cold", current: 0, max: 26 },
  { name: "Crush", current: 0, max: 26 },
  { name: "Energy", current: 0, max: 26 },
  { name: "Heat", current: 0, max: 26 },
  { name: "Matter", current: 0, max: 26 },
  { name: "Slash", current: 0, max: 26 },
  { name: "Spirit", current: 0, max: 26 },
  { name: "Thrust", current: 0, max: 26 },
];

function TemplateBuilder() {
  const [hoveredStat, setHoveredStat] = useState<string | null>(null);
  const [showItemSearch, setShowItemSearch] = useState<boolean>(false);
  const [selectedSlot, setSelectedSlot] = useState<eInventorySlot | null>(null);
  const [items, setItems] = useState<Record<string, InventoryItem | null>>({});

  const handleOpenSearch = (slot: eInventorySlot) => {
    setSelectedSlot(slot);
    setShowItemSearch(true);
  };

  const handleItemSelect = (item: InventoryItem) => {
    if (selectedSlot) {
      setItems((prev) => ({
        ...prev,
        [selectedSlot]: item,
      }));
    }
    setShowItemSearch(false);
    setSelectedSlot(null);
  };
  let { playerInfo } = usePlayerInfo();

  return (
    <div className="w-full h-full text-white font-sans text-sm relative pt-8  p-4">
      {/* Item Database Modal */}
      {showItemSearch && (
        <div className="absolute items-start inset-0 z-50 bg-neutral-900 rounded-md   bg-opacity-10 flex justify-center p-4 m-4 mt-8">
          <div className="h-[670px] border border-neutral-700 rounded-lg shadow-xl w-full ah-full overflow-hidden flex flex-col relative">
            <button
              onClick={() => setShowItemSearch(false)}
              className="absolute top-2 right-2 text-neutral-400 hover:text-white z-10"
            >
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
                  d="M6 18 18 6M6 6l12 12"
                />
              </svg>
            </button>
            <ItemDatabase
              onItemSelect={handleItemSelect}
              itemTypeToFind={selectedSlot}
              objectTypeToFind={eObjectType.Chain}
            />
          </div>
        </div>
      )}

      <div className="text-left text-bold w-full text-xl mb-4">
        <strong>{playerInfo?.className}</strong> Template Builder
      </div>
      <div className="w-full h-full flex gap-4 text-white font-sans text-sm relative">
        {/* Left Column: Equipment */}
        <div className="w-[300px] flex flex-col gap-2 bghack rounded-md p-4 bg-neutral-900 border border-neutral-700">
          <div className="flex justify-between items-center mb-2">
            <h2 className="text-lg font-bold">Equipment</h2>
            <button
              className="text-xs text-neutral-400 hover:text-white"
              onClick={() => setItems({})}
            >
              None
            </button>
          </div>
          <div className="flex flex-col gap-2 overflow-y-auto pr-2">
            {EQUIPMENT_SLOTS.map((slot) => {
              const item = items[slot];
              return (
                <div
                  key={slot}
                  className="flex items-center gap-2 p-2 bg-neutral-800 rounded border border-neutral-700 hover:bg-neutral-700 transition-colors"
                >
                  <div className="w-[32px] h-[32px] flex items-center justify-center bg-neutral-900 rounded border border-neutral-600 text-neutral-500 text-xs overflow-hidden">
                    {item ? (
                      <div className="w-full h-full bg-green-900/40 text-green-500 font-bold flex items-center justify-center text-[10px]">
                        <div
                          style={{
                            background: getItemImageUrl2(item?.model, 1),
                          }}
                          className="mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]"
                        ></div>
                      </div>
                    ) : (
                      "?"
                    )}
                  </div>
                  <div
                    className={`flex-1 ${item ? "text-white" : "text-neutral-400"}`}
                  >
                    {item ? item.name : `Empty ${inventorySlotToName(slot)}`}
                  </div>
                  <div className="flex gap-2">
                    <button
                      className="p-1 hover:text-white text-neutral-400"
                      title="Search Item"
                      onClick={() => handleOpenSearch(slot)}
                    >
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={1.5}
                        stroke="currentColor"
                        className="w-4 h-4"
                      >
                        <path
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          d="m21 21-5.197-5.197m0 0A7.5 7.5 0 1 0 5.196 5.196a7.5 7.5 0 0 0 10.607 10.607Z"
                        />
                      </svg>
                    </button>
                    <button
                      className="p-1 hover:text-white text-neutral-400"
                      title="Craft Item"
                    >
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={1.5}
                        stroke="currentColor"
                        className="w-4 h-4"
                      >
                        <path
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          d="M11.42 15.17 17.25 21A2.652 2.652 0 0 0 21 17.25l-5.877-5.877M11.42 15.17l2.496-3.03c.317-.384.74-.626 1.208-.766M11.42 15.17l-4.655 5.653a2.548 2.548 0 1 1-3.586-3.586l6.837-5.63m5.108-.233c.55-.164 1.163-.188 1.743-.14a4.5 4.5 0 0 0 4.486-6.336l-3.276 3.277a3.004 3.004 0 0 1-2.25-2.25l3.276-3.276a4.5 4.5 0 0 0-6.336 4.486c.091 1.076-.071 2.264-.904 2.95l-.102.085m-1.745 1.437L5.909 7.5H4.5L2.25 3.75l1.5-1.5L7.5 4.5v1.409l4.26 4.26m-1.745 1.437 1.745-1.437m6.615 8.206L15.75 15.75M4.867 19.125h.008v.008h-.008v-.008Z"
                        />
                      </svg>
                    </button>
                  </div>
                </div>
              );
            })}
          </div>
        </div>

        {/* Right Area: Stats GRID */}
        <div className="flex-1 flex gap-4">
          {/* Stats Column */}
          <div className="flex-1 bg-neutral-900 border border-neutral-700 rounded-md p-4">
            <h2 className="text-lg font-bold mb-4 border-b border-neutral-700 pb-2">
              Stats
            </h2>
            <div className="flex flex-col gap-2">
              {STATS.map((stat) => (
                <div
                  key={stat.name}
                  className="flex justify-between items-center py-1 border-b border-neutral-800 last:border-0 hover:bg-neutral-800 px-2 rounded cursor-default"
                >
                  <span className="font-medium text-neutral-300">
                    {stat.name}
                  </span>
                  <div className="text-right">
                    <span
                      className={
                        stat.current > stat.max ? "text-red-500" : "text-white"
                      }
                    >
                      {stat.current}
                    </span>
                    <span className="text-neutral-500 mx-1">/</span>
                    <span className="text-neutral-500">{stat.max}</span>
                  </div>
                </div>
              ))}
            </div>
          </div>

          {/* Resists Column */}
          <div className="flex-1 bg-neutral-900 border border-neutral-700 rounded-md p-4">
            <h2 className="text-lg font-bold mb-4 border-b border-neutral-700 pb-2">
              Resists
            </h2>
            <div className="flex flex-col gap-2">
              {RESISTS.map((resist) => (
                <div
                  key={resist.name}
                  className="flex justify-between items-center py-1 border-b border-neutral-800 last:border-0 hover:bg-neutral-800 px-2 rounded cursor-default"
                >
                  <span className="font-medium text-neutral-300">
                    {resist.name}
                  </span>
                  <div className="text-right">
                    <span
                      className={
                        resist.current > resist.max
                          ? "text-red-500"
                          : "text-white"
                      }
                    >
                      {resist.current}%
                    </span>
                    <span className="text-neutral-500 mx-1">/</span>
                    <span className="text-neutral-500">{resist.max}%</span>
                  </div>
                </div>
              ))}
            </div>
          </div>

          {/* Skills Column */}
          <div className="flex-1 bg-neutral-900 border border-neutral-700 rounded-md p-4">
            <h2 className="text-lg font-bold mb-4 border-b border-neutral-700 pb-2">
              Skills
            </h2>
            <div className="text-neutral-500 italic text-sm">
              No skill bonuses from equipment.
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}

export default TemplateBuilder;
