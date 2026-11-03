import Tooltip from "rc-tooltip";
import OverlayItemTooltip from "../components/OverlayItemTooltip";
import { getItemImageUrl2, isValidZoneId } from "../../util";
import { InventoryItem } from "../auctionhouse/types";

type MobDrop = NonNullable<InventoryItem["mobsThatDrop"]>[number];
import ItemDetailsPanel from "./ItemDetailsPanel";
import { useIconVersion } from "../hooks/useIconVersion";
import { computeUtility } from "../components/ItemTooltip";

interface ItemDBSearchResultsPanelProps {
  visible: boolean;
  results: InventoryItem[] | null;
  isSearching: boolean;
  selectedItem: InventoryItem | null;
  setSelectedItem: (item: InventoryItem | null) => void;
  playerLevel: number;
  onContextMenu: (e: React.MouseEvent, item: InventoryItem) => void;
  currentPage: number;
  isLastPage: boolean;
  onPageChange: (page: number) => void;
  sortBy: string;
  sortDirection: "asc" | "desc";
  onSort: (column: string) => void;
  onZoneClick: (zoneId: number, zoneName: string) => void;
  onItemHover?: (item: InventoryItem | null) => void;
  // Equipped item(s) the hovered item would replace, shown beside its tooltip.
  getCompareItems?: (item: InventoryItem) => InventoryItem[];
  // Picks which mob drop's zone/monster to display, preferring the active realm.
  getDisplayDrop?: (item: InventoryItem) => MobDrop | undefined;
}

export default function ItemDBSearchResultsPanel({
  visible,
  results,
  isSearching,
  selectedItem,
  setSelectedItem,
  playerLevel,
  onContextMenu,
  sortBy,
  sortDirection,
  onSort,
  onZoneClick,
  onItemHover,
  getCompareItems,
  getDisplayDrop,
}: ItemDBSearchResultsPanelProps) {
  const { iconVersion } = useIconVersion();
  return (
    <div
      className={`flex-grow overflow-hidden h-[433px] rounded-md flex ${visible ? "block" : "hidden"}`}
    >
      {/* Results List */}
      <div className="flex-grow flex flex-col overflow-hidden">
        <div className="rounded-t-lg text-left text-[#94EF7B] px-2 flex justify-start items-center">
          <div
            onClick={() => onSort("name")}
            className="w-[270px] mr-1 outlineText cursor-pointer hover:text-white select-none"
          >
            Name {sortBy === "name" && (sortDirection === "asc" ? "▲" : "▼")}
          </div>
          <div
            onClick={() => onSort("utility")}
            className="w-[70px] outlineText cursor-pointer hover:text-white select-none"
          >
            Utility{" "}
            {sortBy === "utility" && (sortDirection === "asc" ? "▲" : "▼")}
          </div>
          <div
            onClick={() => onSort("zone")}
            className={`${selectedItem ? "w-[120px]" : "w-[160px]"} outlineText cursor-pointer hover:text-white select-none`}
          >
            Zone {sortBy === "zone" && (sortDirection === "asc" ? "▲" : "▼")}
          </div>
          {!selectedItem && (
            <div
              onClick={() => onSort("monster")}
              className="w-[160px] outlineText cursor-pointer hover:text-white select-none"
            >
              Source{" "}
              {sortBy === "monster" && (sortDirection === "asc" ? "▲" : "▼")}
            </div>
          )}
        </div>
        <div className="overflow-y-auto flex-grow">
          {isSearching && (
            <div className="pt-28 text-center outlineText">
              <div className="text-lg ysabeauBold text-[#94EF7B]">
                Searching...
              </div>
              <div className="mt-2 text-sm text-neutral-400">
                Checking the item records.
              </div>
            </div>
          )}
          {results === null && !isSearching && (
            <div className="pt-28 text-center outlineText">
              <div className="text-lg ysabeauBold text-[#94EF7B]">
                Choose filters and search
              </div>
              <div className="mt-2 text-sm text-neutral-400">
                Select an item type or enter a name to begin.
              </div>
            </div>
          )}
          {results?.length === 0 && !isSearching && (
            <div className="pt-28 text-center outlineText">
              <div className="text-lg ysabeauBold text-[#94EF7B]">
                No matching items
              </div>
              <div className="mt-2 text-sm text-neutral-400">
                Try widening the level, quality, zone, or stat filters.
              </div>
            </div>
          )}
          {!isSearching &&
            results?.map((item: InventoryItem, key) => {
              const displayDrop = getDisplayDrop
                ? getDisplayDrop(item)
                : item.mobsThatDrop?.[0];
              return (
                <button
                  key={key}
                  className={`${
                    selectedItem === item
                      ? "text-yellow-500"
                      : item.unlockMessage
                        ? "text-purple-500"
                        : "text-gray-200"
                  } flex justify-start items-center px-2 text-left w-full bg-transparent`}
                  onContextMenu={
                    item.unlockMessage
                      ? undefined
                      : (e) => onContextMenu(e, item)
                  }
                  onClick={() => setSelectedItem(item)}
                  onMouseEnter={() => onItemHover?.(item)}
                  onMouseLeave={() => onItemHover?.(null)}
                >
                  <OverlayItemTooltip
                    key={key}
                    placement="top"
                    playerLevel={playerLevel}
                    showIcon={false}
                    item={item}
                    compareItems={getCompareItems?.(item)}
                  >
                    <div
                      style={{
                        background: getItemImageUrl2(
                          item?.model,
                          1,
                          iconVersion,
                        ),
                      }}
                      className="mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]"
                    ></div>
                  </OverlayItemTooltip>
                  <div className="w-[238px] whitespace-nowrap overflow-hidden text-ellipsis">
                    {item.level === -1 ? (
                      <span className="text-purple-500">
                        <Tooltip
                          overlayClassName="pop-in pointer-events-none"
                          destroyTooltipOnHide={true}
                          placement="top"
                          trigger={["hover"]}
                          overlay={
                            <div className="bg-black py-1 px-2">
                              Tomes can be obtained from slaying monsters.
                            </div>
                          }
                        >
                          <span>[{item.unlockMessage}]</span>
                        </Tooltip>
                      </span>
                    ) : (
                      <>
                        {item.count > 1
                          ? item.count + " " + item.name
                          : item.name}
                      </>
                    )}
                  </div>

                  <div className="w-[70px]">
                    {item.level === -1
                      ? "-"
                      : Math.round(computeUtility(item) * 10) / 10}
                  </div>
                  <div
                    className={`${selectedItem ? "w-[120px]" : "w-[160px]"} whitespace-nowrap overflow-hidden text-ellipsis`}
                  >
                    {item.level === -1 ? (
                      "-"
                    ) : (
                      <span
                        className="hover:text-yellow-500 hover:underline cursor-pointer"
                        onClick={(e) => {
                          const zoneId = displayDrop?.zoneID;
                          const zoneName = displayDrop?.zoneName;
                          if (isValidZoneId(zoneId) && zoneName) {
                            e.stopPropagation();
                            onZoneClick(zoneId, zoneName);
                          }
                        }}
                      >
                        {displayDrop?.zoneName}
                      </span>
                    )}
                  </div>
                  {!selectedItem && (
                    <div className="w-[160px] whitespace-nowrap overflow-hidden text-ellipsis">
                      {item.level === -1
                        ? "-"
                        : displayDrop?.name ||
                          (item.questRewards?.length
                            ? `Quest: ${item.questRewards[0].questName}`
                            : "")}
                    </div>
                  )}
                </button>
              );
            })}
        </div>
      </div>

      {/* Item Details Panel */}
      {selectedItem && (
        <ItemDetailsPanel
          item={selectedItem}
          playerLevel={playerLevel}
          onClose={() => setSelectedItem(null)}
        />
      )}
    </div>
  );
}
