import Tooltip from "rc-tooltip";
import ItemCompareTooltip from "../components/ItemCompareTooltip";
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
  // Equipped item(s) the hovered item would replace, shown beside its tooltip.
  getCompareItems?: (item: InventoryItem) => InventoryItem[];
}

export default function SearchResultsPanel({
  results,
  isSearching,
  selectedItem,
  setSelectedItem,
  playerLevel,
  onContextMenu,
  getCompareItems,
}: SearchResultsPanelProps) {
  const { iconVersion } = useIconVersion();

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
            <Tooltip
              key={key}
              overlayClassName="pop-in pointer-events-none"
              destroyTooltipOnHide={true}
              placement="top"
              trigger={["hover"]}
              overlay={
                <ItemCompareTooltip
                  playerLevel={playerLevel}
                  showIcon={false}
                  item={item}
                  compareItems={getCompareItems?.(item)}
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
    </div>
  );
}
