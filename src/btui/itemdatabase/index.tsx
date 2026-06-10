import { useEffect, useRef, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import { GetShortString, WindowType } from "../../util";
import DAoCButton from "../components/DAoCButton";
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
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { InventoryItem } from "../auctionhouse";
import AdvancedFiltersPanel from "../auctionhouse/AdvancedFiltersPanel";
import BottomActionBar from "./BottomActionBar";
import CategoryMenu from "../auctionhouse/CategoryMenu";
import { buildMenusFromItemTypes } from "../auctionhouse/menuUtils";
import SaveFilterModal from "../auctionhouse/SaveFilterModal";
import SearchResultsPanel from "../auctionhouse/SearchResultsPanel";
import { SearchFilter, DefaultSearchFilter, Menu } from "../auctionhouse/types";
import {
  normalizeSavedFilters,
  parseSavedFilters,
  sanitizeSearchFilter,
  toFiniteNumber,
  type SavedSearchFilter,
} from "../auctionhouse/savedFilters";
import ItemDBSearchResultsPanel from "./ItemDBSearchResultsPanel";
import ItemDatabase from "./itemdatabase";

function ItemDatabaseWindow() {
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

  const [zoneData, setZoneData] = useState<
    { id: number; name: string; realm: number; unlocked: boolean }[]
  >([]);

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
    console.log("newfilter", newFilter);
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
    if (stat1Ref.current && typeof stat1Ref.current === "object")
      (stat1Ref.current as HTMLInputElement).value = String(
        normalizedFilter.btBonus1Value || "",
      );
    else (stat1Ref as any).current = normalizedFilter.btBonus1Value || null;
    if (stat1TypeRef.current && typeof stat1TypeRef.current === "object")
      (stat1TypeRef.current as { value: number }).value =
        normalizedFilter.btBonus1 || 0;
    else (stat1TypeRef as any).current = normalizedFilter.btBonus1 || null;
    if (stat2Ref.current && typeof stat2Ref.current === "object")
      (stat2Ref.current as HTMLInputElement).value = String(
        normalizedFilter.btBonus2Value || "",
      );
    else (stat2Ref as any).current = normalizedFilter.btBonus2Value || null;
    if (stat2TypeRef.current && typeof stat2TypeRef.current === "object")
      (stat2TypeRef.current as { value: number }).value =
        normalizedFilter.btBonus2 || 0;
    else (stat2TypeRef as any).current = normalizedFilter.btBonus2 || null;
    if (stat3Ref.current && typeof stat3Ref.current === "object")
      (stat3Ref.current as HTMLInputElement).value = String(
        normalizedFilter.btBonus3Value || "",
      );
    else (stat3Ref as any).current = normalizedFilter.btBonus3Value || null;
    if (stat3TypeRef.current && typeof stat3TypeRef.current === "object")
      (stat3TypeRef.current as { value: number }).value =
        normalizedFilter.btBonus3 || 0;
    else (stat3TypeRef as any).current = normalizedFilter.btBonus3 || null;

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
    console.log("[ItemDB] search", { searchFilter, page });
    setShowAdvancedFilters(false);

    // Build search params with current filter values
    const paramsToUse = overrideFilter || searchFilter;
    const searchParams = {
      searchTerm: paramsToUse.searchTerm,
      ...selectedMenu?.searchData,
      ...paramsToUse,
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

    let response = await httpPost(`db/items/search`, searchParams);

    setIsSearching(false);
    console.log("[ItemDB] results", response);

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
    setZoneData(response.zoneData);
    setCurrentPage(page);
    // If we get less than 100 results, we're on the last page
    setIsLastPage(response.items.length < RESULTS_PER_PAGE);
  };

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

  const onContextMenu = async (e: React.MouseEvent, item: InventoryItem) => {
    console.log("[Auction] type", item);
    e.preventDefault();

    let response = await httpPost(`delveItem`, {
      objectId: item.objectId,
    });
    console.log("[Auction] resp", response);
  };

  const buyItem = async () => {
    if (!selectedItem) return;
    const response = await httpPost(`market/buy`, {
      objectId: selectedItem.objectId,
      price: selectedItem.price,
    });
    if (response.error) {
      error(response.error);
    } else {
      success(
        `You bought ${selectedItem.name} for ${GetShortString(selectedItem.price)}`,
      );
    }
    await search();
    setSelectedItem(null);
  };

  const handleSort = (column: string) => {
    let direction: "asc" | "desc" = "asc";
    if (
      searchFilter.sortBy === column &&
      searchFilter.sortByDirection === "asc"
    ) {
      direction = "desc";
    }

    const updatedFilter: SearchFilter = {
      ...searchFilter,
      sortBy: column as any,
      sortByDirection: direction,
      page: 1,
    };
    setSearchFilter(updatedFilter);

    setTimeout(() => {
      search(1, updatedFilter);
    }, 50);
  };

  const handleZoneClick = (zoneId: number, zoneName: string) => {
    const updatedFilter: SearchFilter = {
      ...searchFilter,
      zoneId: zoneId,
      zoneName: zoneName,
      searchTerm: "",
      page: 1,
    };
    setSearchFilter(updatedFilter);
    setTimeout(() => {
      search(1, updatedFilter);
    }, 50);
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

  const daocInputClasses = "daocInput focus:outline-none ";
  const daocSmallInputClasses = "daocInputSmall focus:outline-none ";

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

  const stat1Ref = useRef<number>(null);
  const stat1TypeRef = useRef<number>(null);
  const stat2Ref = useRef<number>(null);
  const stat2TypeRef = useRef<number>(null);
  const stat3Ref = useRef<number>(null);
  const stat3TypeRef = useRef<number>(null);

  const SIZE = {
    Width: 950,
    Height: 620,
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.ItemDatabase}
      showDefaultCloseButton={false}
      containerClassName={`bg_152p  w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      style={{ width: SIZE.Width, height: SIZE.Height }}
    >
      {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
      <div id="mainBTUI">
        <div className="pl-[10px] pr-[10px] select-none text-base text-white relative">
          <button
            data-tauri-drag-region
            className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
          ></button>
          <button
            onClick={() => getCurrentWebviewWindow().hide()}
            className="absolute right-[0px] top-0 w-[30px] h-[30px]"
          ></button>
          <ToastContainer />

          <ItemDatabase />
        </div>

        {/*<div className="bg-transparent flex justify-start items-center px-1">
          <button
            onClick={() => setToggledTab("browse")}
            className={`charCreationButton ${
              toggledTab === "browse" ? "current" : ""
            } w-[150px] h-[32px] px-8 rounded-b-2xl text-lg ${
              toggledTab === "browse" ? "text-yellow-500" : ""
            }`}
          >
            <div className="text outlineText">BROWSE</div>
          </button>
        </div>*/}
      </div>
    </BTUIWindow>
  );
}

export default ItemDatabaseWindow;
