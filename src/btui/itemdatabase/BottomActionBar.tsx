import { eObjectType, eInventorySlot, GetShortString } from "../../util";
import {
  DefaultSearchFilter,
  InventoryItem,
  SearchFilter,
} from "../auctionhouse/types";
import Tooltip from "rc-tooltip";
import { BTTextButton } from "../design-system";
import { inventorySlotToName } from "../templatebuilder/inventorySlotToName";

interface SavedFilter {
  name: string;
  filter: SearchFilter;
}

const BUILT_IN_FILTERS: SavedFilter[] = [
  {
    name: "High Utility",
    filter: {
      ...DefaultSearchFilter,
      minLevel: 45,
      maxLevel: 51,
      minQuality: 95,
      sortBy: "level",
      sortByDirection: "desc",
    },
  },
  {
    name: "Usable Only",
    filter: {
      ...DefaultSearchFilter,
      useableOnly: true,
    },
  },
  {
    name: "Unlocked Drops",
    filter: {
      ...DefaultSearchFilter,
      unlockedItems: true,
    },
  },
  {
    name: "Level 50 Gear",
    filter: {
      ...DefaultSearchFilter,
      minLevel: 50,
      maxLevel: 51,
      minQuality: 95,
      sortBy: "level",
      sortByDirection: "desc",
    },
  },
  {
    name: "Template Gear",
    filter: {
      ...DefaultSearchFilter,
      minLevel: 45,
      maxLevel: 51,
      minQuality: 95,
      sortBy: "level",
      sortByDirection: "desc",
    },
  },
];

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
  onSelect?: () => void;
  showSelectButton?: boolean;
  itemTypeToFind?: eInventorySlot | null;
  objectTypeToFind?: eObjectType | null;
  selectedItem?: InventoryItem | null;
  currentPage: number;
  isLastPage: boolean;
  onPageChange: (page: number) => void;
  results: InventoryItem[] | null;
}

function PageButton({
  children,
  disabled,
  label,
  onClick,
}: {
  children: string;
  disabled: boolean;
  label: string;
  onClick: () => void;
}) {
  return (
    <button
      onClick={onClick}
      disabled={disabled}
      aria-label={label}
      title={label}
      className={`flex h-[32px] min-w-[32px] items-center justify-center px-[6px] text-xl leading-none ${
        disabled
          ? "text-neutral-500 cursor-not-allowed"
          : "text-white hover:text-yellow-500"
      }`}
    >
      {children}
    </button>
  );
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

  const handFilter =
    filter.handFilter ?? (filter.useableInLeftHandOnly ? 1 : 0);
  if (handFilter === 1) {
    parts.push("Left Hand");
  } else if (handFilter === 2) {
    parts.push("Two-Handed");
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
  savedFilters,
  showLoadFilterMenu,
  setShowLoadFilterMenu,
  onSelect,
  showSelectButton,
  onBuyItem,
  itemTypeToFind,
  objectTypeToFind,
  selectedItem,
  currentPage,
  isLastPage,
  onPageChange,
  results,
}: BottomActionBarProps) {
  const goToPage = (page: number) => {
    if (page >= 1 && (page <= currentPage || !isLastPage)) {
      onPageChange(page);
    }
  };

  const selectItemButtonDisabled =
    selectedItem?.unlockMessage !== null ||
    (itemTypeToFind != null && itemTypeToFind !== selectedItem?.item_type) ||
    (objectTypeToFind != null &&
      objectTypeToFind !== selectedItem?.object_type);

  console.log("selectedInfo", {
    message: selectedItem?.unlockMessage,
    itemType: selectedItem?.item_type,
    objectType: selectedItem?.object_type,
  });
  console.log("selectedInfo looking for ", {
    itemType: itemTypeToFind,
    objectType: objectTypeToFind,
  });
  return (
    <div className="py-2 pr-2 text-center flex justify-between items-center border-t border-neutral-700">
      <div className="flex gap-2 items-center pl-2">
        <div className="relative">
          <BTTextButton
            active={showLoadFilterMenu}
            onClick={(e) => {
              e.stopPropagation();
              setShowLoadFilterMenu(!showLoadFilterMenu);
            }}
          >
            <span className="flex items-center gap-2">
              Filter Presets
              <svg
                className={`w-3 h-3 transition-transform ${showLoadFilterMenu ? "rotate-180" : ""}`}
                fill="none"
                stroke="currentColor"
                viewBox="0 0 24 24"
              >
                <path
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  strokeWidth={2}
                  d="M5 15l7-7 7 7"
                />
              </svg>
            </span>
          </BTTextButton>

          {showLoadFilterMenu && (
            <div
              className="absolute bottom-full left-0 mb-1 w-[280px] bg-[#1a1a1a] border border-neutral-600 rounded-md shadow-lg z-50 max-h-[350px] overflow-y-auto"
              onClick={(e) => e.stopPropagation()}
            >
              {/* Actions Section */}
              <div className="border-b border-neutral-600">
                <button
                  className="w-full text-left px-3 py-2.5 text-sm text-neutral-200 hover:bg-neutral-700 flex items-center gap-2"
                  onClick={() => {
                    onSaveFilter();
                    setShowLoadFilterMenu(false);
                  }}
                >
                  <svg
                    className="w-4 h-4 text-neutral-400"
                    fill="none"
                    stroke="currentColor"
                    viewBox="0 0 24 24"
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      strokeWidth={2}
                      d="M12 4v16m8-8H4"
                    />
                  </svg>
                  Save Current Filter...
                </button>
                <button
                  className="w-full text-left px-3 py-2.5 text-sm text-neutral-200 hover:bg-neutral-700 flex items-center gap-2"
                  onClick={() => {
                    onReset();
                    setShowLoadFilterMenu(false);
                  }}
                >
                  <svg
                    className="w-4 h-4 text-neutral-400"
                    fill="none"
                    stroke="currentColor"
                    viewBox="0 0 24 24"
                  >
                    <path
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      strokeWidth={2}
                      d="M4 4v5h.582m15.356 2A8.001 8.001 0 004.582 9m0 0H9m11 11v-5h-.581m0 0a8.003 8.003 0 01-15.357-2m15.357 2H15"
                    />
                  </svg>
                  Reset to Default
                </button>
              </div>

              <div>
                <div className="px-3 py-1.5 text-[13px] uppercase tracking-wider text-neutral-500 bg-neutral-800/50">
                  Quick Presets
                </div>
                {BUILT_IN_FILTERS.map((filter) => {
                  const description = getFilterDescription(filter.filter);
                  return (
                    <button
                      key={filter.name}
                      className="w-full text-left px-3 py-2 hover:bg-neutral-700 border-b border-neutral-700/50"
                      onClick={() => {
                        onLoadFilter(filter);
                        setShowLoadFilterMenu(false);
                      }}
                    >
                      <div className="text-sm font-medium text-neutral-200 hover:text-yellow-400">
                        {filter.name}
                      </div>
                      <div className="text-sm text-neutral-400 mt-0.5 leading-tight">
                        {description}
                      </div>
                    </button>
                  );
                })}
              </div>

              {/* Saved Filters Section */}
              {savedFilters.length > 0 ? (
                <div>
                  <div className="px-3 py-1.5 text-[13px] uppercase tracking-wider text-neutral-500 bg-neutral-800/50">
                    Saved Presets
                  </div>
                  {savedFilters.map((filter, idx) => {
                    const description = getFilterDescription(filter.filter);
                    return (
                      <div
                        key={idx}
                        className="flex justify-between items-center px-3 py-2 hover:bg-neutral-700 border-b border-neutral-700/50 last:border-b-0"
                      >
                        <button
                          className="flex-grow text-left text-sm text-neutral-200 hover:text-yellow-400 pr-2"
                          onClick={() => {
                            onLoadFilter(filter);
                            setShowLoadFilterMenu(false);
                          }}
                        >
                          <div className="font-medium">{filter.name}</div>
                          {description !== "Default settings" && (
                            <div className="text-sm text-neutral-400 mt-0.5 leading-tight">
                              {description}
                            </div>
                          )}
                        </button>
                        <button
                          className="ml-2 text-neutral-500 hover:text-red-400 text-sm p-1 rounded hover:bg-red-500/10 flex-shrink-0 transition-colors"
                          onClick={(e) => {
                            e.stopPropagation();
                            onDeleteFilter(filter.name);
                          }}
                          title="Delete preset"
                        >
                          <svg
                            className="w-3.5 h-3.5"
                            fill="none"
                            stroke="currentColor"
                            viewBox="0 0 24 24"
                          >
                            <path
                              strokeLinecap="round"
                              strokeLinejoin="round"
                              strokeWidth={2}
                              d="M19 7l-.867 12.142A2 2 0 0116.138 21H7.862a2 2 0 01-1.995-1.858L5 7m5 4v6m4-6v6m1-10V4a1 1 0 00-1-1h-4a1 1 0 00-1 1v3M4 7h16"
                            />
                          </svg>
                        </button>
                      </div>
                    );
                  })}
                </div>
              ) : (
                <div className="px-3 py-4 text-sm text-neutral-500 text-center italic">
                  No saved presets yet
                </div>
              )}
            </div>
          )}
        </div>
        {/* Pagination Controls */}
        {results && results.length > 0 && (
          <div className="flex justify-center items-center gap-2 py-2 ml-32">
            <PageButton
              label="First page"
              disabled={currentPage === 1}
              onClick={() => goToPage(1)}
            >
              ««
            </PageButton>
            <PageButton
              label="Previous page"
              disabled={currentPage === 1}
              onClick={() => goToPage(currentPage - 1)}
            >
              «
            </PageButton>

            <span className="text-[15px] text-neutral-300 px-2">
              Page {currentPage}
            </span>
            <span className="text-[15px] text-neutral-500">
              ({results.length} items)
            </span>

            <PageButton
              label="Next page"
              disabled={isLastPage}
              onClick={() => goToPage(currentPage + 1)}
            >
              »
            </PageButton>
          </div>
        )}
      </div>

      <Tooltip
        overlayClassName="pop-in pointer-events-none"
        destroyTooltipOnHide={true}
        placement="top"
        trigger={["hover"]}
        overlay={
          selectedItem &&
          selectItemButtonDisabled && (
            <div className="px-2 py-1 bg-black text-white">
              The item must be a{" "}
              {objectTypeToFind ? eObjectType[objectTypeToFind] : ""}{" "}
              {itemTypeToFind ? inventorySlotToName(itemTypeToFind) : ""}
            </div>
          )
        }
      >
        <div className="w-[150px]">
          {showSelectButton && (
            <BTTextButton
              onClick={() => (onSelect || onBuyItem)()}
              disabled={selectItemButtonDisabled}
              fullWidth
            >
              Select Item
            </BTTextButton>
          )}
        </div>
      </Tooltip>
    </div>
  );
}
