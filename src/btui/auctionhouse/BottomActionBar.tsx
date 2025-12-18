import DAoCButton from "../components/DAoCButton";
import { SearchFilter, DefaultSearchFilter } from "./types";
import { GetShortString } from "../../util";

interface SavedFilter {
  name: string;
  filter: SearchFilter;
}

interface BottomActionBarProps {
  onReset: () => void;
  onSaveFilter: () => void;
  onLoadFilter: (filter: SavedFilter) => void;
  onDeleteFilter: (filterName: string) => void;
  onBuyItem: () => void;
  savedFilters: SavedFilter[];
  showLoadFilterMenu: boolean;
  setShowLoadFilterMenu: (show: boolean) => void;
  selectedItemExists: boolean;
}

function getFilterDescription(filter: SearchFilter): string {
  const parts: string[] = [];

  if (
    filter.minLevel !== DefaultSearchFilter.minLevel ||
    filter.maxLevel !== DefaultSearchFilter.maxLevel
  ) {
    parts.push(`Lvl ${filter.minLevel}-${filter.maxLevel}`);
  }

  if (filter.minQuality !== DefaultSearchFilter.minQuality) {
    parts.push(`Q${filter.minQuality}+`);
  }

  if (filter.maxPrice && filter.maxPrice > 0) {
    parts.push(`Max ${GetShortString(filter.maxPrice)}`);
  }

  if (filter.searchTerm && filter.searchTerm.trim()) {
    parts.push(
      `"${filter.searchTerm.substring(0, 15)}${filter.searchTerm.length > 15 ? "..." : ""}"`,
    );
  }

  if (filter.useableOnly) {
    parts.push("Useable");
  }

  const statCount = [filter.btBonus1, filter.btBonus2, filter.btBonus3].filter(
    (s) => s && s > 0,
  ).length;
  if (statCount > 0) {
    parts.push(`${statCount} stat${statCount > 1 ? "s" : ""}`);
  }

  return parts.length > 0 ? parts.join(" • ") : "Default settings";
}

export default function BottomActionBar({
  onReset,
  onSaveFilter,
  onLoadFilter,
  onDeleteFilter,
  onBuyItem,
  savedFilters,
  showLoadFilterMenu,
  setShowLoadFilterMenu,
  selectedItemExists,
}: BottomActionBarProps) {
  return (
    <div className="py-2 bg-[#212121] rounded-md text-center flex justify-between items-center border-t border-neutral-700">
      <div className="flex gap-2 items-center pl-2">
        <button
          className="charCreationButton w-[140px] h-[32px] px-4 text-xs"
          onClick={onReset}
        >
          <div className="text outlineText">Reset Filters</div>
        </button>

        <button
          className="charCreationButton w-[140px] h-[32px] px-4 text-xs"
          onClick={onSaveFilter}
        >
          <div className="text outlineText">Save Filter</div>
        </button>

        <div className="relative">
          <button
            className="charCreationButton w-[140px] h-[32px] px-4 text-xs"
            onClick={(e) => {
              e.stopPropagation();
              setShowLoadFilterMenu(!showLoadFilterMenu);
            }}
            disabled={savedFilters.length === 0}
          >
            <div className="text outlineText">Load Filter</div>
          </button>

          {showLoadFilterMenu && savedFilters.length > 0 && (
            <div
              className="absolute bottom-full left-0 mb-1 w-[280px] bg-[#1a1a1a] border border-neutral-600 rounded-md shadow-lg z-50 max-h-[300px] overflow-y-auto"
              onClick={(e) => e.stopPropagation()}
            >
              {savedFilters.map((filter, idx) => {
                const description = getFilterDescription(filter.filter);
                return (
                  <div
                    key={idx}
                    className="flex justify-between items-center px-3 py-2 hover:bg-neutral-700 border-b border-neutral-700 last:border-b-0"
                  >
                    <button
                      className="flex-grow text-left text-sm text-neutral-200 hover:text-yellow-500 pr-2"
                      onClick={() => onLoadFilter(filter)}
                    >
                      <div className="font-semibold">{filter.name}</div>
                      {description !== "Default settings" && (
                        <div className="text-xs text-neutral-400 mt-0.5 leading-tight">
                          {description}
                        </div>
                      )}
                    </button>
                    <button
                      className="ml-2 text-red-500 hover:text-red-400 text-xs px-2 flex-shrink-0"
                      onClick={(e) => {
                        e.stopPropagation();
                        onDeleteFilter(filter.name);
                      }}
                    >
                      ✕
                    </button>
                  </div>
                );
              })}
            </div>
          )}
        </div>
      </div>
      <DAoCButton
        className="w-[150px] text-xs mr-4"
        disabled={!selectedItemExists}
        onClick={onBuyItem}
      >
        Buy Item
      </DAoCButton>
    </div>
  );
}
