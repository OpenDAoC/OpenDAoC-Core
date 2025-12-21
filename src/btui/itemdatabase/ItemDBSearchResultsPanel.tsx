import Tooltip from "rc-tooltip";
import ItemTooltip from "../components/ItemTooltip";
import { getItemImageUrl2 } from "../../util";
import { InventoryItem } from "../auctionhouse/types";
import ItemDetailsPanel from "./ItemDetailsPanel";

interface ItemDBSearchResultsPanelProps {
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
}

export default function ItemDBSearchResultsPanel({
  results,
  isSearching,
  selectedItem,
  setSelectedItem,
  playerLevel,
  onContextMenu,
  currentPage,
  isLastPage,
  onPageChange,
  sortBy,
  sortDirection,
  onSort,
  onZoneClick,
}: ItemDBSearchResultsPanelProps) {
  const goToPage = (page: number) => {
    if (page >= 1 && (page <= currentPage || !isLastPage)) {
      onPageChange(page);
    }
  };

  return (
    <div className="flex-grow overflow-hidden h-[433px] rounded-md flex">
      {/* Results List */}
      <div
        className={`${selectedItem ? "flex-grow" : "flex-grow"} flex flex-col overflow-hidden`}
      >
        <div className="rounded-t-lg text-left text-[#94EF7B] px-2 flex justify-start items-center">
          <div
            onClick={() => onSort("name")}
            className={`${selectedItem ? "w-[200px]" : "w-[270px]"} mr-1 outlineText cursor-pointer hover:text-white select-none`}
          >
            Name {sortBy === "name" && (sortDirection === "asc" ? "▲" : "▼")}
          </div>
          <div
            onClick={() => onSort("level")}
            className="w-[70px] outlineText cursor-pointer hover:text-white select-none"
          >
            Utility{" "}
            {sortBy === "level" && (sortDirection === "asc" ? "▲" : "▼")}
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
              Monster{" "}
              {sortBy === "monster" && (sortDirection === "asc" ? "▲" : "▼")}
            </div>
          )}
        </div>
        <div className="overflow-y-auto flex-grow">
          {isSearching && (
            <div className="pt-32 text-lg font-bold outlineText">
              Searching...
            </div>
          )}
          {results === null && !isSearching && (
            <div className="pt-32 text-lg font-bold outlineText">
              No Results
            </div>
          )}
          {results?.length === 0 && !isSearching && (
            <div className="pt-32 text-lg font-bold outlineText">
              No Results
            </div>
          )}
          {results?.map((item: InventoryItem, key) => (
            <button
              key={key}
              className={`${
                selectedItem === item
                  ? "text-yellow-500"
                  : item.unlockMessage
                    ? "text-purple-500"
                    : ""
              } flex justify-start items-center px-2 text-left w-full bg-transparent`}
              onContextMenu={(e) => onContextMenu(e, item)}
              onClick={() => setSelectedItem(item)}
            >
              <Tooltip
                key={key}
                overlayClassName="pop-in pointer-events-none"
                destroyTooltipOnHide={true}
                placement="top"
                trigger={["hover"]}
                overlay={
                  <ItemTooltip
                    playerLevel={playerLevel}
                    showIcon={false}
                    item={item}
                  />
                }
              >
                <div
                  style={{
                    background: getItemImageUrl2(item?.model, 1),
                  }}
                  className="mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]"
                ></div>
              </Tooltip>
              <div
                className={`${selectedItem ? "w-[168px]" : "w-[238px]"} whitespace-nowrap overflow-hidden text-ellipsis`}
              >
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
                    {item.count > 1 ? item.count + " " + item.name : item.name}
                  </>
                )}
              </div>

              <div className="w-[70px]">
                {item.level === -1
                  ? "-"
                  : Math.round((item.utility ?? 0) * 10) / 10}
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
                      console.log("zoneId");
                      const zoneId = item.mobsThatDrop?.[0]?.zoneID;
                      const zoneName = item.mobsThatDrop?.[0]?.zoneName;
                      console.log("mobThatDrop", {
                        zoneId,
                        zoneName,
                      });
                      if (zoneId && zoneName) {
                        e.stopPropagation();
                        onZoneClick(zoneId, zoneName);
                      }
                    }}
                  >
                    {item.mobsThatDrop?.[0]?.zoneName}
                  </span>
                )}
              </div>
              {!selectedItem && (
                <div className="w-[160px] whitespace-nowrap overflow-hidden text-ellipsis">
                  {item.level === -1 ? "-" : item.mobsThatDrop?.[0]?.name}
                </div>
              )}
            </button>
          ))}
        </div>

        {/* Pagination Controls */}
        {results && results.length > 0 && (
          <div className="flex justify-center items-center gap-2 py-2 border-t border-neutral-700">
            <button
              onClick={() => goToPage(1)}
              disabled={currentPage === 1}
              className={`px-2 py-1 text-sm ${
                currentPage === 1
                  ? "text-neutral-500 cursor-not-allowed"
                  : "text-white hover:text-yellow-500"
              }`}
            >
              ««
            </button>
            <button
              onClick={() => goToPage(currentPage - 1)}
              disabled={currentPage === 1}
              className={`px-2 py-1 text-sm ${
                currentPage === 1
                  ? "text-neutral-500 cursor-not-allowed"
                  : "text-white hover:text-yellow-500"
              }`}
            >
              «
            </button>

            <span className="text-sm text-neutral-300 px-2">
              Page {currentPage}
            </span>
            <span className="text-sm text-neutral-500">
              ({results.length} items)
            </span>

            <button
              onClick={() => goToPage(currentPage + 1)}
              disabled={isLastPage}
              className={`px-2 py-1 text-sm ${
                isLastPage
                  ? "text-neutral-500 cursor-not-allowed"
                  : "text-white hover:text-yellow-500"
              }`}
            >
              »
            </button>
          </div>
        )}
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
