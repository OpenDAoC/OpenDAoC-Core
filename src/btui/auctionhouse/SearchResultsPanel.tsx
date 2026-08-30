import OverlayItemTooltip from "../components/OverlayItemTooltip";
import { formatTimeAgo } from "../components/SellItemsTab";
import { GetShortString, getItemImageUrl2 } from "../../util";
import { InventoryItem } from "./types";
import { useIconVersion } from "../hooks/useIconVersion";
import { computeUtility } from "../components/ItemTooltip";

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
  sortBy: string;
  sortDirection: "asc" | "desc";
  onSort: (column: string) => void;
  // Equipped item(s) the hovered item would replace, shown beside its tooltip.
  getCompareItems?: (item: InventoryItem) => InventoryItem[];
}

function SortableHeader({
  column,
  label,
  className,
  sortBy,
  sortDirection,
  onSort,
}: {
  column: string;
  label: string;
  className: string;
  sortBy: string;
  sortDirection: "asc" | "desc";
  onSort: (column: string) => void;
}) {
  return (
    <div
      onClick={() => onSort(column)}
      className={`${className} outlineText cursor-pointer hover:text-white select-none`}
    >
      {label} {sortBy === column && (sortDirection === "asc" ? "▲" : "▼")}
    </div>
  );
}

export default function SearchResultsPanel({
  results,
  isSearching,
  selectedItem,
  setSelectedItem,
  playerLevel,
  onContextMenu,
  sortBy,
  sortDirection,
  onSort,
  getCompareItems,
}: SearchResultsPanelProps) {
  const { iconVersion } = useIconVersion();

  return (
    <div className="flex-grow overflow-hidden h-[433px] rounded-md flex flex-col">
      <div className="rounded-t-lg text-left text-[#94EF7B] px-2 flex justify-start items-center">
        <SortableHeader
          column="name"
          label="Name"
          className="w-[300px] mr-1"
          sortBy={sortBy}
          sortDirection={sortDirection}
          onSort={onSort}
        />
        <SortableHeader
          column="level"
          label="Level"
          className="w-[70px]"
          sortBy={sortBy}
          sortDirection={sortDirection}
          onSort={onSort}
        />
        <SortableHeader
          column="utility"
          label="Utility"
          className="w-[80px]"
          sortBy={sortBy}
          sortDirection={sortDirection}
          onSort={onSort}
        />
        <SortableHeader
          column="listed"
          label="Listed"
          className="w-[130px]"
          sortBy={sortBy}
          sortDirection={sortDirection}
          onSort={onSort}
        />
        <SortableHeader
          column="price"
          label="Price"
          className="w-[100px]"
          sortBy={sortBy}
          sortDirection={sortDirection}
          onSort={onSort}
        />
      </div>
      <div className="overflow-y-auto flex-grow">
        {isSearching && (
          <div className="pt-32 text-lg ysabeauBold outlineText">
            Searching...
          </div>
        )}
        {results === null && !isSearching && (
          <div className="pt-32 text-lg ysabeauBold outlineText">
            No Results
          </div>
        )}
        {results?.length === 0 && !isSearching && (
          <div className="pt-32 text-lg ysabeauBold outlineText">
            No Results
          </div>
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
                  background: getItemImageUrl2(item?.model, 1, iconVersion),
                }}
                className="mr-1 cursor-pointer border border-transparent w-[32px] h-[32px]"
              ></div>
            </OverlayItemTooltip>
            <div className="w-[268px]">
              {item.count > 1 ? item.count + " " + item.name : item.name}
            </div>

            <div className="w-[70px]">{item.level}</div>
            <div className="w-[80px]">
              {Math.round(computeUtility(item) * 10) / 10}
            </div>
            <div className="w-[130px]">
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
    </div>
  );
}
