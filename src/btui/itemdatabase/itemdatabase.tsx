import { useEffect, useRef, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import {
  GetShortString,
  WindowType,
  eInventorySlot,
  eObjectType,
} from "../../util";
import DAoCButton from "../components/DAoCButton";
import SellItemsTab from "../components/SellItemsTab";

import { ToastContainer, toast } from "react-toastify";
import "react-toastify/dist/ReactToastify.css";
import SoldItemsTab from "../components/SoldItemsTab";
import BTInput from "../components/BTInput";
import { httpPost, isTauri } from "../../http/http";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import BTUIWindow from "../components/BTUIWindow";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { emit as tauriEmit, listen } from "@tauri-apps/api/event";
import { InventoryItem } from "../auctionhouse";
import AdvancedFiltersPanel from "../auctionhouse/AdvancedFiltersPanel";
import BottomActionBar from "./BottomActionBar";
import CategoryMenu from "../auctionhouse/CategoryMenu";
import { buildMenusFromItemTypes } from "../auctionhouse/menuUtils";
import SaveFilterModal from "../auctionhouse/SaveFilterModal";
import SearchResultsPanel from "../auctionhouse/SearchResultsPanel";
import { SearchFilter, DefaultSearchFilter, Menu } from "../auctionhouse/types";
import ItemDBSearchResultsPanel from "./ItemDBSearchResultsPanel";
import DAoCCheckbox from "../components/DAoCCheckbox";

interface Props {
  onItemSelect?: (item: InventoryItem) => void;
  itemTypeToFind?: eInventorySlot | null;
  objectTypeToFind?: eObjectType | null;
  defaultMenuName?: string;
}

function ItemDatabase({
  onItemSelect,
  itemTypeToFind,
  objectTypeToFind,
  defaultMenuName,
}: Props) {
  const [menus, setMenus] = useState<Menu[]>([]);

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
  const [savedFilters, setSavedFilters] = useState<
    Array<{ name: string; filter: SearchFilter }>
  >([]);
  const [showLoadFilterMenu, setShowLoadFilterMenu] = useState<boolean>(false);

  const [zoneData, setZoneData] = useState<
    { id: number; name: string; realm: number; unlocked: boolean }[]
  >([]);

  useEffect(() => {
    if (menus.length === 0) return;
    console.log("bababa itemTypeToFind", itemTypeToFind);
    console.log("bababa objectTypeToFind", objectTypeToFind);
    console.log("bababa menus", menus);
    if (itemTypeToFind) {
      let newMenu: Menu | null = null;
      for (let menu of menus) {
        if (
          menu.searchData?.objectType == objectTypeToFind &&
          menu.searchData?.itemType == itemTypeToFind
        ) {
          newMenu = menu;
          break;
        }
        if (menu.children) {
          for (let subMenu of menu.children) {
            if (
              subMenu.searchData?.objectType == objectTypeToFind &&
              subMenu.searchData?.itemType == itemTypeToFind
            ) {
              newMenu = subMenu;
              break;
            }

            if (subMenu.children) {
              for (let subSubMenu of subMenu.children) {
                if (
                  subSubMenu.searchData?.objectType == objectTypeToFind &&
                  subSubMenu.searchData?.itemType == itemTypeToFind
                ) {
                  newMenu = subSubMenu;
                  break;
                }
              }
            }
          }
        }
      }
      console.log("bababa newMenu", newMenu);
      if (newMenu) {
        setSelectedMenu(newMenu);
        setToggledType(newMenu.key);
        search(1, undefined, newMenu);
      } else if (defaultMenuName) {
        // fallback: select top-level menu by name (e.g. "Weapons") and inject itemTypeToFind
        const fallback = menus.find((m) => m.name === defaultMenuName);
        if (fallback) {
          const overrideSearchData = itemTypeToFind
            ? { ...fallback.searchData, itemType: itemTypeToFind }
            : fallback.searchData;
          const overrideMenu = { ...fallback, searchData: overrideSearchData };
          setSelectedMenu(fallback);
          setToggledType(fallback.key);
          search(1, undefined, overrideMenu);
        }
      }
    }
  }, [itemTypeToFind, objectTypeToFind, menus]);

  // When opened as a standalone window from Template Builder, listen for filter
  // instructions and emit selected items back.
  const isStandalone = !onItemSelect;
  const [openedByTemplateBuilder, setOpenedByTemplateBuilder] = useState(false);
  // Slot filter stored when window is opened from Template Builder (standalone mode)
  const [storedItemTypeToFind, setStoredItemTypeToFind] =
    useState<eInventorySlot | null>(null);
  const [storedObjectTypeToFind, setStoredObjectTypeToFind] =
    useState<eObjectType | null>(null);

  // Effective filter values — props win for embedded use, stored state for standalone
  const effectiveItemTypeToFind = itemTypeToFind ?? storedItemTypeToFind;
  const effectiveObjectTypeToFind = objectTypeToFind ?? storedObjectTypeToFind;

  // Always-current ref so the warm-start handler always has fresh menus.
  const menusRef = useRef<Menu[]>([]);
  menusRef.current = menus;
  // Always-current ref to search so applyFilterFromStorage can call it even
  // though it is defined before search in the component body.
  const searchRef = useRef<any>(null);

  // Read the filter written by Rust into localStorage ('WindowExtraData') and apply it.
  // Called both on cold start (menus just loaded) and warm start (event fired).
  const applyFilterFromStorage = (currentMenus: Menu[]) => {
    try {
      const stored = localStorage.getItem("WindowExtraData");
      if (!stored) {
        setOpenedByTemplateBuilder(false);
        return;
      }
      const filter = JSON.parse(stored) as {
        itemTypeToFind: eInventorySlot | null;
        objectTypeToFind: eObjectType | null;
        defaultMenuName: string | undefined;
      };
      if (!filter?.itemTypeToFind) {
        setOpenedByTemplateBuilder(false);
        return;
      }
      setOpenedByTemplateBuilder(true);
      const {
        itemTypeToFind: itf,
        objectTypeToFind: otf,
        defaultMenuName: dmn,
      } = filter;
      setStoredItemTypeToFind(itf);
      setStoredObjectTypeToFind(otf);
      let found: Menu | null = null;
      for (const menu of currentMenus) {
        if (
          menu.searchData?.objectType == otf &&
          menu.searchData?.itemType == itf
        ) {
          found = menu;
          break;
        }
        for (const sub of menu.children ?? []) {
          if (
            sub.searchData?.objectType == otf &&
            sub.searchData?.itemType == itf
          ) {
            found = sub;
            break;
          }
          for (const subsub of sub.children ?? []) {
            if (
              subsub.searchData?.objectType == otf &&
              subsub.searchData?.itemType == itf
            ) {
              found = subsub;
              break;
            }
          }
          if (found) break;
        }
        if (found) break;
      }
      if (found) {
        setSelectedMenu(found);
        setToggledType(found.key);
        searchRef.current?.(1, undefined, found);
      } else if (dmn) {
        const fallback = currentMenus.find((m) => m.name === dmn);
        if (fallback) {
          const overrideMenu = {
            ...fallback,
            searchData: { ...fallback.searchData, itemType: itf },
          };
          setSelectedMenu(fallback);
          setToggledType(fallback.key);
          searchRef.current?.(1, undefined, overrideMenu);
        }
      }
    } catch {}
  };

  // Cold start: init script wrote filter to localStorage before React mounted.
  // Apply it as soon as menus are available.
  useEffect(() => {
    if (!isStandalone || !menus.length) return;
    applyFilterFromStorage(menus);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isStandalone, menus]);

  // Warm start: Rust calls win.eval() which writes to localStorage AND fires
  // btui-window-extra-data synchronously in this window — before force_show.
  // Menus are already loaded for a warm window so we can apply immediately.
  useEffect(() => {
    if (!isStandalone) return;
    const handler = () => applyFilterFromStorage(menusRef.current);
    window.addEventListener("btui-window-extra-data", handler);
    return () => window.removeEventListener("btui-window-extra-data", handler);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isStandalone]);

  const handleStandaloneItemSelect = async (item: InventoryItem) => {
    if (isTauri) {
      await tauriEmit("tb-item-selected", item);
      getCurrentWebviewWindow().hide();
    }
  };

  const handleItemHover = (item: InventoryItem | null) => {
    if (!openedByTemplateBuilder || !isTauri) return;
    if (item) {
      // Only preview items that actually fit the opened slot
      if (
        effectiveItemTypeToFind != null &&
        item.item_type !== effectiveItemTypeToFind
      )
        return;
      if (
        effectiveObjectTypeToFind != null &&
        item.object_type !== effectiveObjectTypeToFind
      )
        return;
      tauriEmit("tb-item-hovered", item);
    } else {
      tauriEmit("tb-item-hover-end", {});
    }
  };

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
    if (stored) {
      try {
        setSavedFilters(JSON.parse(stored));
      } catch (e) {
        console.error("[Auction] Failed to load saved filters", e);
      }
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

    const newFilter = {
      name: filterName.trim(),
      filter: {
        ...searchFilter,
        btBonus1Value: stat1Ref.current?.valueAsNumber || 0,
        btBonus1: stat1TypeRef.current?.value || 0,
        btBonus2Value: stat2Ref.current?.valueAsNumber || 0,
        btBonus2: stat2TypeRef.current?.value || 0,
        btBonus3Value: stat3Ref.current?.valueAsNumber || 0,
        btBonus3: stat3TypeRef.current?.value || 0,
      },
    };

    const updatedFilters = [
      ...savedFilters.filter((f) => f.name !== filterName.trim()),
      newFilter,
    ];
    console.log("newfilter", newFilter);
    setSavedFilters(updatedFilters);
    localStorage.setItem("auctionFilters", JSON.stringify(updatedFilters));

    setShowSaveFilterModal(false);
    setFilterName("");
    success(`Filter "${newFilter.name}" saved!`);
  };

  const loadFilter = (filterData: { name: string; filter: SearchFilter }) => {
    setSearchFilter(filterData.filter);

    // Update stat input elements and type refs without replacing the DOM element refs
    if (stat1Ref.current)
      stat1Ref.current.value = String(filterData.filter.btBonus1Value || "");
    if (stat1TypeRef.current)
      stat1TypeRef.current.value = filterData.filter.btBonus1 ?? 0;
    if (stat2Ref.current)
      stat2Ref.current.value = String(filterData.filter.btBonus2Value || "");
    if (stat2TypeRef.current)
      stat2TypeRef.current.value = filterData.filter.btBonus2 ?? 0;
    if (stat3Ref.current)
      stat3Ref.current.value = String(filterData.filter.btBonus3Value || "");
    if (stat3TypeRef.current)
      stat3TypeRef.current.value = filterData.filter.btBonus3 ?? 0;

    setShowLoadFilterMenu(false);
    success(`Filter "${filterData.name}" loaded!`);

    // Trigger search after state updates
    setTimeout(() => {
      search();
    }, 100);
  };

  const deleteFilter = (filterNameToDelete: string) => {
    const updatedFilters = savedFilters.filter(
      (f) => f.name !== filterNameToDelete,
    );
    setSavedFilters(updatedFilters);
    localStorage.setItem("auctionFilters", JSON.stringify(updatedFilters));
    success(`Filter "${filterNameToDelete}" deleted!`);
  };

  const search = async (
    page: number = 1,
    overrideFilter?: SearchFilter,
    overrideMenu?: Menu,
  ) => {
    console.log("bababa  [ItemDB] search", {
      searchFilter,
      page,
      selectedMenu,
    });
    setShowAdvancedFilters(false);

    // Build search params with current filter values
    const paramsToUse = overrideFilter || searchFilter;

    const searchParams = {
      searchTerm: paramsToUse.searchTerm,
      ...(overrideMenu?.searchData || selectedMenu?.searchData),
      ...paramsToUse,
      btBonus1Value: stat1Ref.current?.valueAsNumber || 0,
      btBonus1: stat1TypeRef.current?.value || 0,
      btBonus2Value: stat2Ref.current?.valueAsNumber || 0,
      btBonus2: stat2TypeRef.current?.value || 0,
      btBonus3Value: stat3Ref.current?.valueAsNumber || 0,
      btBonus3: stat3TypeRef.current?.value || 0,
      page,
    };

    console.log("searchParams", searchParams);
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
  searchRef.current = search;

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

    if (item.unlockMessage) return;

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

  useEffect(() => {
    if (!playerInfo) return;
    console.log("Instant search");
    // search();
  }, [playerInfo]);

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
    setSearchFilter((prev) => ({
      ...prev,
      minPrice:
        minPrice.platinum * 100000 +
        minPrice.gold * 10000 +
        minPrice.silver * 100,
      maxPrice:
        maxPrice.platinum * 100000 +
        maxPrice.gold * 10000 +
        maxPrice.silver * 100,
    }));
  }, [minPrice, maxPrice]);

  const stat1Ref = useRef<HTMLInputElement>(null);
  const stat1TypeRef = useRef<{
    value: number;
    text: string;
  }>({
    value: 0,
    text: "",
  });
  const stat2Ref = useRef<HTMLInputElement>(null);
  const stat2TypeRef = useRef<{
    value: number;
    text: string;
  }>({
    value: 0,
    text: "",
  });
  const stat3Ref = useRef<HTMLInputElement>(null);
  const stat3TypeRef = useRef<{
    value: number;
    text: string;
  }>({
    value: 0,
    text: "",
  });

  const SIZE = {
    Width: 950,
    Height: 620,
  };

  return (
    <div>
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
        <div className="h-[620px] rounded-md rounded-bl-none">
          <div
            data-tauri-drag-region
            className="font-bold rounded-lg py-1 text-center outlineText"
          >
            Item Database
          </div>

          {/* Search Header */}
          <div className="text-left flex justify-start items-center p-2 px-2 gap-8 border-b border-neutral-700">
            <div>
              <div className="mb-px text-neutral-200">Name</div>
              <BTInput
                className={`px-2 ${daocInputClasses}`}
                value={searchFilter.searchTerm}
                onChange={(e) =>
                  setSearchFilter({
                    ...searchFilter,
                    searchTerm: e.target.value,
                  })
                }
              />
            </div>
            <div>
              <div className="mb-px text-neutral-200">Level Range</div>
              <div className="flex justify-start items-start gap-2">
                <BTInput
                  className={`px-2 ${daocSmallInputClasses}`}
                  type="number"
                  value={searchFilter.minLevel}
                  onChange={(e) =>
                    setSearchFilter({
                      ...searchFilter,
                      minLevel: isNaN(e.target.valueAsNumber)
                        ? 1
                        : e.target.valueAsNumber,
                    })
                  }
                  min={1}
                  max={51}
                />
                <div>-</div>
                <BTInput
                  className={`px-2 ${daocSmallInputClasses}`}
                  type="number"
                  value={searchFilter.maxLevel}
                  onChange={(e) =>
                    setSearchFilter({
                      ...searchFilter,
                      maxLevel: isNaN(e.target.valueAsNumber)
                        ? 51
                        : e.target.valueAsNumber,
                    })
                  }
                  min={1}
                  max={51}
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
                    if (e.target.valueAsNumber > 99) return;
                    setMaxPrice({
                      ...maxPrice,
                      platinum: isNaN(e.target.valueAsNumber)
                        ? 0
                        : e.target.valueAsNumber,
                    });
                  }}
                  className={`daocInputSmaller`}
                />
                <img
                  src="/client/platinum.png"
                  className="w-[12px] h-[8px] mr-2"
                />
                <BTInput
                  type="number"
                  min={0}
                  value={maxPrice.gold}
                  max={999}
                  onChange={(e) => {
                    if (e.target.valueAsNumber > 999) return;
                    setMaxPrice({
                      ...maxPrice,
                      gold: isNaN(e.target.valueAsNumber)
                        ? 0
                        : e.target.valueAsNumber,
                    });
                  }}
                  className={`daocInputSmaller`}
                />
                <img src="/client/gold.png" className="w-[12px] h-[8px] mr-2" />
                <BTInput
                  type="number"
                  min={0}
                  value={maxPrice.silver}
                  max={99}
                  onChange={(e) => {
                    if (e.target.valueAsNumber > 99) return;
                    setMaxPrice({
                      ...maxPrice,
                      silver: isNaN(e.target.valueAsNumber)
                        ? 0
                        : e.target.valueAsNumber,
                    });
                  }}
                  className="daocInputSmaller"
                />
                <img
                  src="/client/silver.png"
                  className="w-[12px] h-[8px] mr-2"
                />
              </div>
            </div>
            <div className="ml-auto mt-8">
              <DAoCButton onClick={search} className="w-[150px]">
                SEARCH
              </DAoCButton>
            </div>
          </div>

          {/* Main Content Area */}
          <div className="flex items-stretch py-0 mb-4">
            <div className="w-[200px] text-sm px-2 pt-2 border-r border-neutral-700">
              <CategoryMenu
                menus={menus}
                toggledType={toggledType}
                setToggledType={setToggledType}
                setToggledMenu={setToggledMenu}
                setSelectedMenu={setSelectedMenu}
              />

              {zoneData.length > 0 && (
                <div className="mb-2 px-2 py-1 bg-black/40 rounded border border-neutral-600">
                  <div className="text-xs text-neutral-400 mb-1">
                    Zone Filter
                  </div>
                  <select
                    value={searchFilter.zoneId || ""}
                    onChange={(e) => {
                      const zoneId = e.target.value
                        ? parseInt(e.target.value)
                        : undefined;
                      if (zoneId) {
                        const zone = zoneData.find((z) => z.id === zoneId);
                        if (zone) {
                          handleZoneClick(zone.id, zone.name);
                        }
                      } else {
                        const updatedFilter = {
                          ...searchFilter,
                          zoneId: undefined,
                          zoneName: undefined,
                        };
                        setSearchFilter(updatedFilter);
                        setTimeout(() => search(1, updatedFilter), 50);
                      }
                    }}
                    className="w-full bg-neutral-800 border border-neutral-600 rounded px-2 py-1 text-sm text-neutral-200 focus:outline-none focus:border-yellow-500"
                  >
                    <option
                      value=""
                      className="bg-neutral-800 text-neutral-200"
                    >
                      All Zones
                    </option>
                    {zoneData
                      .filter(
                        (a) => a.realm === playerInfo?.realm || a.realm === 0,
                      )
                      .map((zone) => (
                        <option
                          key={zone.id}
                          value={zone.id}
                          className={`bg-neutral-800 ${zone.unlocked ? "text-neutral-200 font-semibold" : "text-neutral-500"}`}
                        >
                          {zone.name}
                        </option>
                      ))}
                  </select>
                  <DAoCCheckbox
                    containerClassName="mt-2"
                    defaultValue={searchFilter.unlockedItems}
                    onToggled={() => {
                      const updatedFilter = {
                        ...searchFilter,
                        unlockedItems: !searchFilter.unlockedItems,
                      };
                      setSearchFilter(updatedFilter);
                      setTimeout(() => {
                        search(1, updatedFilter);
                      }, 50);
                    }}
                  >
                    <div className="text-sm">Only Unlocked Items</div>
                  </DAoCCheckbox>
                </div>
              )}

              <DAoCButton
                className={`w-full ${showAdvancedFilters ? "current" : ""}`}
                onClick={() => setShowAdvancedFilters(!showAdvancedFilters)}
              >
                ADVANCED
              </DAoCButton>
            </div>

            <AdvancedFiltersPanel
              visible={showAdvancedFilters}
              searchFilter={searchFilter}
              setSearchFilter={setSearchFilter}
              stat1Ref={stat1Ref}
              stat1TypeRef={stat1TypeRef}
              stat2Ref={stat2Ref}
              stat2TypeRef={stat2TypeRef}
              stat3Ref={stat3Ref}
              stat3TypeRef={stat3TypeRef}
            />
            <ItemDBSearchResultsPanel
              visible={!showAdvancedFilters}
              results={results}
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
              onZoneClick={handleZoneClick}
              onItemHover={handleItemHover}
            />
          </div>

          <BottomActionBar
            onReset={reset}
            onSaveFilter={() => setShowSaveFilterModal(true)}
            onLoadFilter={loadFilter}
            onDeleteFilter={deleteFilter}
            onBuyItem={buyItem}
            savedFilters={savedFilters}
            showLoadFilterMenu={showLoadFilterMenu}
            showSelectButton={!isStandalone || openedByTemplateBuilder}
            setShowLoadFilterMenu={setShowLoadFilterMenu}
            selectedItemExists={selectedItem !== null}
            selectedItem={selectedItem}
            onSelect={
              selectedItem
                ? onItemSelect
                  ? () => onItemSelect(selectedItem)
                  : isStandalone && openedByTemplateBuilder
                    ? () => handleStandaloneItemSelect(selectedItem)
                    : undefined
                : undefined
            }
            itemTypeToFind={effectiveItemTypeToFind}
            objectTypeToFind={effectiveObjectTypeToFind}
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
  );
}

export default ItemDatabase;
