import { useEffect, useMemo, useRef, useState } from "react";
import type { CSSProperties } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import { GetShortString, WindowType } from "../../util";
import SellItemsTab from "../components/SellItemsTab";
import { useIconVersion } from "../hooks/useIconVersion";
import IconVersionPicker from "../components/IconVersionPicker";

import { ToastContainer, toast } from "react-toastify";
import "react-toastify/dist/ReactToastify.css";
import SoldItemsTab from "../components/SoldItemsTab";
import BTInput from "../components/BTInput";
import { httpPost } from "../../http/http";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import BTUIWindow from "../components/BTUIWindow";
import { getCurrentWebviewWindow } from "../../runtime";

import {
  Menu,
  InventoryItem,
  SearchFilter,
  DefaultSearchFilter,
  toServerSortBy,
} from "./types";
import { buildMenusFromItemTypes } from "./menuUtils";
import SaveFilterModal from "./SaveFilterModal";
import CategoryMenu from "./CategoryMenu";
import AdvancedFiltersPanel from "./AdvancedFiltersPanel";
import SearchResultsPanel from "./SearchResultsPanel";
import BottomActionBar from "./BottomActionBar";
import {
  normalizeSavedFilters,
  parseSavedFilters,
  sanitizeSearchFilter,
  toFiniteNumber,
  type SavedSearchFilter,
} from "./savedFilters";
import { BTSearchField, BTTextButton } from "../design-system";
import DAoCCheckbox from "../components/DAoCCheckbox";
import { useTooltipCompareItems } from "../hooks/useTooltipCompareItems";
import { computeUtility } from "../components/ItemTooltip";
import { sortByRenderedValue, textSortValue } from "./sortResults";

// Re-export InventoryItem for backwards compatibility
export { InventoryItem } from "./types";

const COMPARE_TOOLTIPS_KEY = "bt_auction_compare_tooltips";

function AuctionHouse() {
  const [menus, setMenus] = useState<Menu[]>([]);
  const { showPicker, setIconVersion } = useIconVersion();

  const [toggledType, setToggledType] = useState<string>("");
  const [results, setResults] = useState<null | Array<InventoryItem>>(null);
  const [isSearching, setIsSearching] = useState<boolean>(false);
  const [, setToggledMenu] = useState<string>("");

  // Server-side pagination state
  const [currentPage, setCurrentPage] = useState<number>(1);
  const [isLastPage, setIsLastPage] = useState<boolean>(false);
  const RESULTS_PER_PAGE = 100;

  // Search results cache (60 second expiry)
  const CACHE_EXPIRY_MS = 60 * 1000;
  const searchCacheRef = useRef<
    Map<string, { items: InventoryItem[]; timestamp: number }>
  >(new Map());

  const [selectedMenu, setSelectedMenu] = useState<Menu | undefined>(undefined);
  const [selectedItem, setSelectedItem] = useState<InventoryItem | null>(null);

  const [showAdvancedFilters, setShowAdvancedFilters] = useState<boolean>(true);
  const [searchFilter, setSearchFilter] =
    useState<SearchFilter>(DefaultSearchFilter);

  // Filter save/load state
  const [showSaveFilterModal, setShowSaveFilterModal] =
    useState<boolean>(false);
  const [filterName, setFilterName] = useState<string>("");
  const [savedFilters, setSavedFilters] = useState<SavedSearchFilter[]>([]);
  const [showLoadFilterMenu, setShowLoadFilterMenu] = useState<boolean>(false);

  // Tooltip comparison against equipped gear; on by default.
  const [compareTooltips, setCompareTooltipsState] = useState(
    () => localStorage.getItem(COMPARE_TOOLTIPS_KEY) !== "0",
  );
  const setCompareTooltips = (on: boolean) => {
    localStorage.setItem(COMPARE_TOOLTIPS_KEY, on ? "1" : "0");
    setCompareTooltipsState(on);
  };
  const getCompareItems = useTooltipCompareItems(compareTooltips);

  let { playerInfo } = usePlayerInfo();

  useEffect(() => {
    if (!playerInfo?.zoneName) return;

    const realmId = playerInfo.realm.toString();
    const builtMenus = buildMenusFromItemTypes(realmId);
    setMenus(builtMenus);
  }, [playerInfo]);

  // Load saved filters from localStorage
  useEffect(() => {
    const stored = localStorage.getItem("auctionFilters");
    const filters = parseSavedFilters(stored);
    setSavedFilters(filters);
    if (stored) {
      localStorage.setItem("auctionFilters", JSON.stringify(filters));
    }
  }, []);

  // Close load filter menu when clicking outside
  useEffect(() => {
    const handleClickOutside = () => {
      if (showLoadFilterMenu) {
        setShowLoadFilterMenu(false);
      }
    };

    if (showLoadFilterMenu) {
      document.addEventListener("click", handleClickOutside);
    }

    return () => {
      document.removeEventListener("click", handleClickOutside);
    };
  }, [showLoadFilterMenu]);

  const saveFilter = () => {
    if (!filterName.trim()) {
      error("Please enter a filter name");
      return;
    }

    const newFilter: SavedSearchFilter = {
      name: filterName.trim(),
      filter: sanitizeSearchFilter({
        ...searchFilter,
        btBonus1Value: toFiniteNumber(stat1Ref.current),
        btBonus1: toFiniteNumber(stat1TypeRef.current),
        btBonus2Value: toFiniteNumber(stat2Ref.current),
        btBonus2: toFiniteNumber(stat2TypeRef.current),
        btBonus3Value: toFiniteNumber(stat3Ref.current),
        btBonus3: toFiniteNumber(stat3TypeRef.current),
      }),
    };

    const updatedFilters = [
      ...normalizeSavedFilters(savedFilters).filter(
        (f) => f.name !== filterName.trim(),
      ),
      newFilter,
    ];
    setSavedFilters(updatedFilters);
    localStorage.setItem("auctionFilters", JSON.stringify(updatedFilters));

    setShowSaveFilterModal(false);
    setFilterName("");
    success(`Filter "${newFilter.name}" saved!`);
  };

  const loadFilter = (filterData: SavedSearchFilter) => {
    const normalizedFilter = sanitizeSearchFilter(filterData.filter);
    setSearchFilter(normalizedFilter);

    // Update stat refs
    if (stat1Ref.current)
      stat1Ref.current.value = String(normalizedFilter.btBonus1Value || "");
    stat1TypeRef.current.value = normalizedFilter.btBonus1 || 0;
    stat1TypeRef.current.text = "";
    if (stat2Ref.current)
      stat2Ref.current.value = String(normalizedFilter.btBonus2Value || "");
    stat2TypeRef.current.value = normalizedFilter.btBonus2 || 0;
    stat2TypeRef.current.text = "";
    if (stat3Ref.current)
      stat3Ref.current.value = String(normalizedFilter.btBonus3Value || "");
    stat3TypeRef.current.value = normalizedFilter.btBonus3 || 0;
    stat3TypeRef.current.text = "";

    setShowLoadFilterMenu(false);
    success(`Filter "${filterData.name}" loaded!`);

    // Trigger search after state updates
    setTimeout(() => {
      search();
    }, 100);
  };

  const deleteFilter = (filterNameToDelete: string) => {
    const updatedFilters = normalizeSavedFilters(savedFilters).filter(
      (f) => f.name !== filterNameToDelete,
    );
    setSavedFilters(updatedFilters);
    localStorage.setItem("auctionFilters", JSON.stringify(updatedFilters));
    success(`Filter "${filterNameToDelete}" deleted!`);
  };

  const search = async (page: number = 1, overrideFilter?: SearchFilter) => {
    console.log("[Auction] search", { searchFilter, page });
    setShowAdvancedFilters(false);

    const filterToUse = overrideFilter ?? searchFilter;

    // Build search params with current filter values
    const searchParams = {
      searchTerm: filterToUse.searchTerm,
      ...selectedMenu?.searchData,
      ...filterToUse,
      sortBy: toServerSortBy(filterToUse.sortBy),
      btBonus1Value: toFiniteNumber(stat1Ref.current),
      btBonus1: toFiniteNumber(stat1TypeRef.current),
      btBonus2Value: toFiniteNumber(stat2Ref.current),
      btBonus2: toFiniteNumber(stat2TypeRef.current),
      btBonus3Value: toFiniteNumber(stat3Ref.current),
      btBonus3: toFiniteNumber(stat3TypeRef.current),
      page,
    };

    // Generate cache key from search params
    const cacheKey = JSON.stringify(searchParams);

    // Check cache for valid results
    const cached = searchCacheRef.current.get(cacheKey);
    if (cached && Date.now() - cached.timestamp < CACHE_EXPIRY_MS) {
      setResults(cached.items);
      setCurrentPage(page);
      setIsLastPage(cached.items.length < RESULTS_PER_PAGE);
      return;
    }

    setIsSearching(true);

    // Only clear results when starting a new search (page 1)
    if (page === 1) {
      setResults([]);
    }

    console.log("[Auction] selectedMenu", selectedMenu);
    let response = await httpPost(`searchmarket`, searchParams);

    setIsSearching(false);
    console.log("[Auction] results", response);

    if (!response.items) {
      error(response.error);
      return;
    }

    // Store in cache
    searchCacheRef.current.set(cacheKey, {
      items: response.items,
      timestamp: Date.now(),
    });

    setResults(response.items);
    setCurrentPage(page);
    // If we get less than RESULTS_PER_PAGE results, we're on the last page
    setIsLastPage(response.items.length < RESULTS_PER_PAGE);
  };

  const handleSort = (column: string) => {
    const direction: "asc" | "desc" =
      searchFilter.sortBy === column && searchFilter.sortByDirection === "asc"
        ? "desc"
        : "asc";

    const updatedFilter: SearchFilter = {
      ...searchFilter,
      sortBy: column as SearchFilter["sortBy"],
      sortByDirection: direction,
      page: 1,
    };
    setSearchFilter(updatedFilter);
    search(1, updatedFilter);
  };

  // The table renders values the server does not order by — utility is derived
  // client-side, and price shows `sellPrice` — so the fetched page is re-sorted
  // here against exactly what each row shows.
  const sortedResults = useMemo(() => {
    if (!results) return results;

    const { sortBy, sortByDirection } = searchFilter;

    return sortByRenderedValue(
      results,
      (item) => {
        switch (sortBy) {
          case "name":
            return textSortValue(item.name);
          case "level":
            return item.level;
          case "utility":
            return computeUtility(item) || null;
          case "listed":
            return item.secondsSinceList > 0 ? item.secondsSinceList : null;
          case "price":
            return item.sellPrice ?? null;
          default:
            return null;
        }
      },
      sortByDirection,
    );
  }, [results, searchFilter.sortBy, searchFilter.sortByDirection]);

  const reset = () => {
    setResults(null);
    setSearchFilter(DefaultSearchFilter);
    setToggledType("");
    setToggledMenu("");
    setSelectedItem(null);
    setSelectedMenu(undefined);
    setCurrentPage(1);
    setIsLastPage(false);
  };

  const delveItem = async (item: InventoryItem) => {
    let response = await httpPost(`delveItem`, {
      objectId: item.objectId,
    });
    console.log("[Auction] resp", response);
  };

  const onContextMenu = async (e: React.MouseEvent, item: InventoryItem) => {
    console.log("[Auction] type", item);
    e.preventDefault();
    e.stopPropagation();

    await delveItem(item);
  };

  const buyItem = async () => {
    if (!selectedItem) return;
    const response = await httpPost(`market/buy`, {
      objectId: selectedItem.objectId,
      price: selectedItem.price,
    });
    if (response.error) {
      error(response.error);
    } else if (response.success) {
      success(
        `You bought ${selectedItem.name} for ${GetShortString(selectedItem.sellPrice || 0)}`,
      );
      // Remove purchased item from results immediately
      setResults(
        (prev) =>
          prev?.filter((item) => item.objectId !== selectedItem.objectId) ??
          null,
      );
      // Clear cache so next search fetches fresh data
      searchCacheRef.current.clear();
    }
    setSelectedItem(null);
  };

  const error = (msg: string) => {
    toast.error(msg, {
      position: "top-left",
      theme: "dark",
      autoClose: 3000,
      hideProgressBar: true,
    });
  };

  const success = (msg: string) => {
    toast.success(msg, {
      position: "top-left",
      theme: "dark",
      autoClose: 3000,
      hideProgressBar: true,
    });
  };

  const [toggledTab, setToggledTab] = useState<"browse" | "sell" | "sold">(
    "browse",
  );

  const [minPrice] = useState<{
    silver: number;
    gold: number;
    platinum: number;
  }>({
    silver: 0,
    gold: 0,
    platinum: 0,
  });

  const [maxPrice, setMaxPrice] = useState<{
    silver: number;
    gold: number;
    platinum: number;
  }>({
    silver: 0,
    gold: 0,
    platinum: 0,
  });

  useEffect(() => {
    setSearchFilter({
      ...searchFilter,
      minPrice:
        minPrice.platinum * 100000 +
        minPrice.gold * 10000 +
        minPrice.silver * 100,

      maxPrice:
        maxPrice.platinum * 100000 +
        maxPrice.gold * 10000 +
        maxPrice.silver * 100,
    });
  }, [minPrice, maxPrice]);

  // Local editable string state for level inputs so users can clear the field
  // while typing. We commit the numeric value to `searchFilter` on blur.
  const [minLevelInput, setMinLevelInput] = useState<string>(
    String(searchFilter.minLevel ?? ""),
  );
  const [maxLevelInput, setMaxLevelInput] = useState<string>(
    String(searchFilter.maxLevel ?? ""),
  );

  useEffect(() => {
    setMinLevelInput(String(searchFilter.minLevel ?? ""));
  }, [searchFilter.minLevel]);

  useEffect(() => {
    setMaxLevelInput(String(searchFilter.maxLevel ?? ""));
  }, [searchFilter.maxLevel]);

  const commitMinLevel = () => {
    const trimmed = minLevelInput.trim();
    const parsed = Number(trimmed);
    const final =
      trimmed === ""
        ? 0
        : Number.isFinite(parsed)
          ? Math.max(0, Math.min(90, Math.floor(parsed)))
          : 0;
    setMinLevelInput(String(final));
    setSearchFilter((prev) => ({ ...prev, minLevel: final }));
  };

  const commitMaxLevel = () => {
    const trimmed = maxLevelInput.trim();
    const parsed = Number(trimmed);
    const final =
      trimmed === ""
        ? 90
        : Number.isFinite(parsed)
          ? Math.max(0, Math.min(90, Math.floor(parsed)))
          : 90;
    setMaxLevelInput(String(final));
    setSearchFilter((prev) => ({ ...prev, maxLevel: final }));
  };

  const stat1Ref = useRef<HTMLInputElement>(null);
  const stat1TypeRef = useRef<{ value: number; text: string }>({
    value: 0,
    text: "",
  });
  const stat2Ref = useRef<HTMLInputElement>(null);
  const stat2TypeRef = useRef<{ value: number; text: string }>({
    value: 0,
    text: "",
  });
  const stat3Ref = useRef<HTMLInputElement>(null);
  const stat3TypeRef = useRef<{ value: number; text: string }>({
    value: 0,
    text: "",
  });

  const FRAME_BORDER = 9;
  const CONTENT = {
    Width: 943,
    Height: 596,
  };
  const SIZE = {
    Width: CONTENT.Width + FRAME_BORDER * 2,
    Height: CONTENT.Height + FRAME_BORDER * 2,
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.AuctionHouse}
      containerClassName=""
      showCornerIcons
    >
      {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
      <div
        className="nine-slice-frame"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": `${FRAME_BORDER}px`,
          } as CSSProperties
        }
      >
        <div
          className="relative select-none text-base text-white"
          style={{ width: CONTENT.Width, height: CONTENT.Height }}
        >
          <ToastContainer />

          {showSaveFilterModal && (
            <SaveFilterModal
              filterName={filterName}
              setFilterName={setFilterName}
              onSave={saveFilter}
              onClose={() => {
                setShowSaveFilterModal(false);
                setFilterName("");
              }}
            />
          )}

          {toggledTab === "browse" && (
            <div className="h-[620px]">
              <div
                data-tauri-drag-region
                className="ysabeauBold rounded-lg py-1 text-center text-lg outlineText"
              >
                Market Explorer
              </div>

              {/* Search Header */}
              <div className="text-left flex justify-start items-center p-2 px-2 gap-8 border-b border-neutral-700">
                <div>
                  <div className="mb-px text-neutral-200">Name</div>
                  <BTSearchField
                    containerClassName="w-[204px]"
                    placeholder="Search by name"
                    value={searchFilter.searchTerm}
                    onChange={(e) =>
                      setSearchFilter({
                        ...searchFilter,
                        searchTerm: e.target.value,
                      })
                    }
                    onSearch={() => search()}
                  />
                </div>
                <div>
                  <div className="mb-px text-neutral-200">Level Range</div>
                  <div className="flex justify-start items-start gap-2">
                    <BTInput
                      className="bt-field w-[52px] text-center"
                      type="number"
                      value={minLevelInput}
                      onChange={(e) => setMinLevelInput(e.target.value)}
                      onBlur={commitMinLevel}
                      onFocus={(e) => e.target.select()}
                      min={0}
                      max={90}
                    />
                    <div>-</div>
                    <BTInput
                      className="bt-field w-[52px] text-center"
                      type="number"
                      value={maxLevelInput}
                      onChange={(e) => setMaxLevelInput(e.target.value)}
                      onBlur={commitMaxLevel}
                      onFocus={(e) => e.target.select()}
                      min={0}
                      max={90}
                    />
                  </div>
                </div>

                <div>
                  <div className="mb-px text-neutral-200">Max Price</div>
                  <div className="flex justify-start items-center gap-px">
                    <BTInput
                      type="number"
                      min={0}
                      value={maxPrice.platinum}
                      max={999}
                      onChange={(e) => {
                        const v = isNaN(e.target.valueAsNumber)
                          ? 0
                          : e.target.valueAsNumber;
                        if (v > 99) return;
                        setMaxPrice({ ...maxPrice, platinum: v });
                      }}
                      onFocus={(e) => e.target.select()}
                      className="bt-field w-[52px] text-center"
                    />
                    <img
                      src="/client/platinum.webp"
                      className="w-[12px] h-[8px] mr-2"
                    />
                    <BTInput
                      type="number"
                      min={0}
                      value={maxPrice.gold}
                      max={999}
                      onChange={(e) => {
                        const v = isNaN(e.target.valueAsNumber)
                          ? 0
                          : e.target.valueAsNumber;
                        if (v > 999) return;
                        setMaxPrice({ ...maxPrice, gold: v });
                      }}
                      onFocus={(e) => e.target.select()}
                      className="bt-field w-[52px] text-center"
                    />
                    <img
                      src="/client/gold.webp"
                      className="w-[12px] h-[8px] mr-2"
                    />
                    <BTInput
                      type="number"
                      min={0}
                      value={maxPrice.silver}
                      max={99}
                      onChange={(e) => {
                        const v = isNaN(e.target.valueAsNumber)
                          ? 0
                          : e.target.valueAsNumber;
                        if (v > 99) return;
                        setMaxPrice({ ...maxPrice, silver: v });
                      }}
                      onFocus={(e) => e.target.select()}
                      className="bt-field w-[52px] text-center"
                    />
                    <img
                      src="/client/silver.webp"
                      className="w-[12px] h-[8px] mr-2"
                    />
                  </div>
                </div>
                <div className="ml-auto mt-8 flex items-center gap-3">
                  <DAoCCheckbox
                    checked={compareTooltips}
                    onToggled={setCompareTooltips}
                  >
                    <div className="text-sm whitespace-nowrap">
                      Compare Equipped
                    </div>
                  </DAoCCheckbox>
                  <BTTextButton onClick={() => search()} className="w-[150px]">
                    Search
                  </BTTextButton>
                </div>
              </div>

              {/* Main Content Area */}
              <div className="flex items-stretch py-0">
                <div className="w-[200px] text-sm px-2 pt-2 border-r border-neutral-700 flex flex-col">
                  <CategoryMenu
                    menus={menus}
                    toggledType={toggledType}
                    setToggledType={setToggledType}
                    setToggledMenu={setToggledMenu}
                    setSelectedMenu={setSelectedMenu}
                    heightClassName="h-[370px]"
                  />

                  <BTTextButton
                    className="mt-auto"
                    fullWidth
                    active={showAdvancedFilters}
                    onClick={() => setShowAdvancedFilters(!showAdvancedFilters)}
                  >
                    Advanced
                  </BTTextButton>
                </div>

                {showAdvancedFilters ? (
                  <AdvancedFiltersPanel
                    searchFilter={searchFilter}
                    setSearchFilter={setSearchFilter}
                    stat1Ref={stat1Ref}
                    stat1TypeRef={stat1TypeRef}
                    stat2Ref={stat2Ref}
                    stat2TypeRef={stat2TypeRef}
                    stat3Ref={stat3Ref}
                    stat3TypeRef={stat3TypeRef}
                    visible={true}
                    realm={playerInfo?.realm}
                    showClassFilter={true}
                  />
                ) : (
                  <SearchResultsPanel
                    results={sortedResults}
                    isSearching={isSearching}
                    selectedItem={selectedItem}
                    setSelectedItem={setSelectedItem}
                    playerLevel={playerInfo ? playerInfo.level : 12}
                    onContextMenu={onContextMenu}
                    currentPage={currentPage}
                    isLastPage={isLastPage}
                    onPageChange={(page) => search(page)}
                    sortBy={searchFilter.sortBy}
                    sortDirection={searchFilter.sortByDirection}
                    onSort={handleSort}
                    getCompareItems={getCompareItems}
                  />
                )}
              </div>

              <BottomActionBar
                onReset={reset}
                onSaveFilter={() => setShowSaveFilterModal(true)}
                onLoadFilter={loadFilter}
                onDeleteFilter={deleteFilter}
                onBuyItem={buyItem}
                onDelveItem={() => {
                  if (selectedItem) delveItem(selectedItem);
                }}
                savedFilters={savedFilters}
                showLoadFilterMenu={showLoadFilterMenu}
                setShowLoadFilterMenu={setShowLoadFilterMenu}
                selectedItemExists={selectedItem !== null}
                currentPage={currentPage}
                isLastPage={isLastPage}
                onPageChange={(page) => search(page)}
                results={results}
              />
            </div>
          )}

          {toggledTab === "sell" && <SellItemsTab error={error} />}
          {toggledTab === "sold" && <SoldItemsTab error={error} />}
        </div>
      </div>
    </BTUIWindow>
  );
}

export default AuctionHouse;
