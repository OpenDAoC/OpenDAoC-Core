import Tooltip from "rc-tooltip";
import ItemTooltip from "../components/ItemTooltip";
import { formatTimeAgo } from "../components/SellItemsTab";
import { GetShortString, getItemImageUrl2 } from "../../util";
import { InventoryItem } from "./types";
import { useIconVersion } from "../hooks/useIconVersion";

interface SearchResultsPanelProps {
  results: InventoryItem[] | null;
  isSearching: boolean;
  selectedItem: InventoryItem | null;
  setSelectedItem: (item: InventoryItem | null) => void;
  playerLevel: number;
  onContextMenu: (e: React.MouseEvent, item: InventoryItem) => void;
  currentPage: number;
  isLastPage: boolean;
  onPageChange: (page: number) => void;
}

export default function SearchResultsPanel({
  results,
  isSearching,
  selectedItem,
  setSelectedItem,
  playerLevel,
  onContextMenu,
  currentPage,
  isLastPage,
  onPageChange,
}: SearchResultsPanelProps) {
  const { iconVersion } = useIconVersion();
  const goToPage = (page: number) => {
    if (page >= 1 && (page <= currentPage || !isLastPage)) {
      onPageChange(page);
    }
  };

  return (
    <div className="flex-grow overflow-hidden h-[433px] rounded-md flex flex-col">
      <div className="rounded-t-lg text-left text-[#94EF7B] px-2 flex justify-start items-center">
        <div className="w-[300px] mr-1 outlineText">Name</div>
        <div className="w-[100px] outlineText">Level</div>
        <div className="w-[150px] outlineText">Listed</div>
        <div className="w-[100px] outlineText">Price</div>
      </div>
      <div className="overflow-y-auto flex-grow">
        {isSearching && (
          <div className="pt-32 text-lg font-bold outlineText">
            Searching...
          </div>
        )}
        {results === null && !isSearching && (
          <div className="pt-32 text-lg font-bold outlineText">No Results</div>
        )}
        {results?.length === 0 && !isSearching && (
          <div className="pt-32 text-lg font-bold outlineText">No Results</div>
        )}
        {results?.map((item: InventoryItem, key) => (
          <button
            key={key}
            className={`${
              selectedItem === item ? "text-yellow-500" : ""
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
                  background: getItemImageUrl2(item?.model, 1, iconVersion),
                }}
                className="mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]"
              ></div>
            </Tooltip>
            <div className="w-[268px]">
              {item.count > 1 ? item.count + " " + item.name : item.name}
            </div>

            <div className="w-[100px]">{item.level}</div>
            <div className="w-[150px]">
              {item.secondsSinceList > 0
                ? formatTimeAgo(item.secondsSinceList)
                : "Old"}
            </div>
            <div className="w-[100px]">
              {GetShortString(item.sellPrice || 0)}
            </div>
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
  );
}
