import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import {
  GetShortString,
  NO_ZONE_ID,
  WindowType,
  eInventorySlot,
  eObjectType,
  isValidZoneId,
  normalizeRealm,
} from "../../util";
import SellItemsTab from "../components/SellItemsTab";

import { ToastContainer, toast } from "react-toastify";
import "react-toastify/dist/ReactToastify.css";
import SoldItemsTab from "../components/SoldItemsTab";
import BTInput from "../components/BTInput";
import { httpPost, isBTUIRuntime } from "../../http/http";
import { hideCurrentBTUIWindow } from "../runtime/windowControl";
import {
  emitItemDbHover,
  emitItemDbSelection,
} from "../templatebuilder/itemDbHandoff";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import BTUIWindow from "../components/BTUIWindow";
import { InventoryItem } from "../auctionhouse";
import AdvancedFiltersPanel from "../auctionhouse/AdvancedFiltersPanel";
import BottomActionBar from "./BottomActionBar";
import { readWindowExtraData, clearWindowExtraData } from "../windowExtraData";
import { readItemSearchPayload } from "../bestiary/bestiaryLinks";
import CategoryMenu from "../auctionhouse/CategoryMenu";
import { buildMenusFromItemTypes } from "../auctionhouse/menuUtils";
import SaveFilterModal from "../auctionhouse/SaveFilterModal";
import SearchResultsPanel from "../auctionhouse/SearchResultsPanel";
import {
  SearchFilter,
  DefaultSearchFilter,
  Menu,
  MenuSearchData,
  toServerSortBy,
} from "../auctionhouse/types";
import {
  getClassShieldSizes,
  getClassWeaponObjectTypes,
} from "../craftorder/classWeapons";
import {
  normalizeSavedFilters,
  parseSavedFilters,
  sanitizeSearchFilter,
  toFiniteNumber,
  type SavedSearchFilter,
} from "../auctionhouse/savedFilters";
import {
  sortByRenderedValue,
  textSortValue,
} from "../auctionhouse/sortResults";
import { computeUtility } from "../components/ItemTooltip";
import ItemDBSearchResultsPanel from "./ItemDBSearchResultsPanel";
import { BTSearchField, BTSelect, BTTextButton } from "../design-system";
import DAoCCheckbox from "../components/DAoCCheckbox";
import {
  getEquipCompareSlots,
  useTooltipCompareItems,
} from "../hooks/useTooltipCompareItems";
import zoneCatalog from "../../data/zone_data.json";
import TomesTab from "./TomesTab";
import { getAvailableZones, type ItemDbZone } from "./zoneAccess";

const COMPARE_TOOLTIPS_KEY = "bt_itemdb_compare_tooltips";

// Zone names excluded from the item database zone filter
const EXCLUDED_ZONE_NAMES = new Set([
  // Albion
  "Caerwent",
  "Old Sarum",
  "Rilan",
  "Dalton",
  "Brisworthy",
  "Aylesbury",
  "Chiltern",
  "Sherborne",
  "Stoneleigh",
  "Camelot",
  // Midgard
  "Erikstaad",
  "Arothi",
  "Carlingford",
  "Wyndham",
  "Frisia",
  "Kaupang",
  "Holmestrand",
  "Nittedal",
  "Stavgaard",
  "Jordheim",
  // Hibernia
  "Meath",
  "Dunshire",
  "Torrylin",
  "Kilcullen",
  "Saeranthal",
  "Aberillan",
  "Tullamore",
  "Moycullen",
  "Broughshane",
  "Tir na Nog",

  "Thidranki",
]);

// Frontier (RvR) zones drop items for every realm. When choosing which zone to
// display for an item, they're only used as a fallback — a realm-matching PvE
// zone is always preferred over a frontier one.
const FRONTIER_ZONE_NAMES_RAW = [
  // Albion
  "Hadrian's Wall",
  "Pennine Mountains",
  "Forest Sauvage",
  "Snowdonia",
  // Midgard
  "Odin's Gate",
  "Jamtland Mountains",
  "Yggdra Forest",
  "Uppland",
  // Hibernia
  "Emain Macha",
  "Breifine",
  "Cruachan Gorge",
  "Mount Collory",
];

// Depth-first search for a menu by name, including nested submenus
// (e.g. "Instrument" lives under the top-level "Weapons" menu).
function findMenuByName(menus: Menu[], name: string): Menu | undefined {
  for (const menu of menus) {
    if (menu.name === name) return menu;
    if (menu.children) {
      const found = findMenuByName(menu.children, name);
      if (found) return found;
    }
  }
  return undefined;
}

// A slot whose class wields a single weapon type (and, for shields, a single
// size) opens on that type's submenu instead of the whole Weapons category.
function findClassWeaponMenu(
  weaponsMenu: Menu,
  characterClass: number,
  slot: eInventorySlot,
): Menu {
  const objectTypes = getClassWeaponObjectTypes(characterClass, slot);
  if (objectTypes?.size !== 1) return weaponsMenu;
  const [objectType] = objectTypes;
  const typeMenu = weaponsMenu.children?.find(
    (child) => child.searchData?.objectType === objectType,
  );
  if (!typeMenu) return weaponsMenu;
  if (objectType !== eObjectType.Shield) return typeMenu;
  const shieldSizes = getClassShieldSizes(characterClass);
  if (shieldSizes?.size !== 1) return typeMenu;
  const [shieldSize] = shieldSizes;
  return (
    typeMenu.children?.find(
      (child) => child.searchData?.typeDamage === shieldSize,
    ) ?? typeMenu
  );
}

// CategoryMenu marks an expanded top-level menu with a trailing dot.
function getMenuToggleKey(menus: Menu[], menu: Menu): string {
  return menus.includes(menu) ? `${menu.key}.` : menu.key;
}

interface Props {
  onItemSelect?: (item: InventoryItem) => void;
  itemTypeToFind?: eInventorySlot | null;
  objectTypeToFind?: eObjectType | null;
  defaultMenuName?: string;
  templateRealm?: number;
  characterClass?: number;
}

type TemplateBuilderItemDbFilter = {
  openedFromTemplateBuilder?: boolean;
  itemTypeToFind: eInventorySlot | null;
  objectTypeToFind: eObjectType | null;
  defaultMenuName: string | undefined;
  templateRealm?: number;
  characterClass?: number;
};

function ItemDatabase({
  onItemSelect,
  itemTypeToFind,
  objectTypeToFind,
  defaultMenuName,
  templateRealm,
  characterClass,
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

  // Key of the last template-builder filter applied. Re-opening the search for
  // the same slot yields identical params, so we skip re-applying (which would
  // clear results without the menu-selection effect re-running a search).
  const lastAppliedFilterRef = useRef<string | null>(null);

  const [selectedMenu, setSelectedMenu] = useState<Menu | undefined>(undefined);
  const [selectedItem, setSelectedItem] = useState<InventoryItem | null>(null);

  const [showAdvancedFilters, setShowAdvancedFilters] = useState<boolean>(true);
  const [searchFilter, setSearchFilter] = useState<SearchFilter>(() => ({
    ...DefaultSearchFilter,
    characterClass: characterClass ?? 0,
  }));

  // Filter save/load state
  const [showSaveFilterModal, setShowSaveFilterModal] =
    useState<boolean>(false);
  const [filterName, setFilterName] = useState<string>("");
  const [savedFilters, setSavedFilters] = useState<SavedSearchFilter[]>([]);
  const [showLoadFilterMenu, setShowLoadFilterMenu] = useState<boolean>(false);

  const [zoneData, setZoneData] = useState<ItemDbZone[]>([]);
  const { playerInfo } = usePlayerInfo();

  // Tooltip comparison against equipped gear; on by default.
  const [compareTooltips, setCompareTooltipsState] = useState(
    () => localStorage.getItem(COMPARE_TOOLTIPS_KEY) !== "0",
  );
  const setCompareTooltips = (on: boolean) => {
    localStorage.setItem(COMPARE_TOOLTIPS_KEY, on ? "1" : "0");
    setCompareTooltipsState(on);
  };
  const getCompareItems = useTooltipCompareItems(compareTooltips);

  // When opened as a standalone window from Template Builder, listen for filter
  // instructions and emit selected items back.
  const isStandalone = !onItemSelect;
  const [openedByTemplateBuilder, setOpenedByTemplateBuilder] = useState(false);
  // Slot filter stored when window is opened from Template Builder (standalone mode)
  const [storedItemTypeToFind, setStoredItemTypeToFind] =
    useState<eInventorySlot | null>(null);
  const [storedObjectTypeToFind, setStoredObjectTypeToFind] =
    useState<eObjectType | null>(null);
  const [storedDefaultMenuName, setStoredDefaultMenuName] = useState<
    string | undefined
  >(undefined);
  const [storedTemplateRealm, setStoredTemplateRealm] = useState<number | null>(
    null,
  );

  // Effective filter values — props win for embedded use, stored state for standalone
  const effectiveItemTypeToFind = itemTypeToFind ?? storedItemTypeToFind;
  const effectiveObjectTypeToFind = objectTypeToFind ?? storedObjectTypeToFind;
  const effectiveDefaultMenuName = defaultMenuName ?? storedDefaultMenuName;
  const normalizeZoneName = (value: unknown): string => {
    if (typeof value !== "string") return "";
    return value
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, " ")
      .trim();
  };

  const resolvedTemplateRealm =
    (normalizeRealm(templateRealm) > 0
      ? normalizeRealm(templateRealm)
      : null) ??
    (normalizeRealm(storedTemplateRealm) > 0
      ? normalizeRealm(storedTemplateRealm)
      : null);
  const effectiveRealm = resolvedTemplateRealm ?? playerInfo?.realm ?? 0;

  const canonicalZoneRealmById = useMemo(() => {
    const map = new Map<number, number>();
    for (const zone of zoneCatalog as any[]) {
      const id = Number(zone?.ZoneID);
      if (!Number.isFinite(id)) continue;
      map.set(id, normalizeRealm(zone?.Realm));
    }
    return map;
  }, []);

  const canonicalZoneRealmByName = useMemo(() => {
    const map = new Map<string, number>();
    for (const zone of zoneCatalog as any[]) {
      const key = normalizeZoneName(zone?.ZoneName);
      if (!key) continue;
      const realm = normalizeRealm(zone?.Realm);
      const existing = map.get(key);
      // Prefer specific realm over neutral (0) when duplicates exist.
      if (existing === undefined || existing === 0) {
        map.set(key, realm);
      }
    }
    return map;
  }, []);

  const frontierZoneNames = useMemo(
    () => new Set(FRONTIER_ZONE_NAMES_RAW.map((n) => normalizeZoneName(n))),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [],
  );

  // Choose which mob drop's zone to display for an item row. Prefer the first
  // drop whose zone belongs to the active realm; frontier zones (valid for all
  // realms) are only used when no realm-matching zone drops the item. Items
  // already flagged to a realm skip the search entirely for efficiency.
  const getDisplayDrop = useCallback(
    (item: InventoryItem) => {
      const drops = item.mobsThatDrop;
      if (!drops || drops.length === 0) return undefined;
      if (!effectiveRealm || effectiveRealm <= 0) return drops[0];

      const itemRealm = normalizeRealm(
        (item as any).realm ?? (item as any).realmId ?? (item as any).Realm,
      );
      if (itemRealm > 0) return drops[0];

      let frontierMatch: (typeof drops)[number] | undefined;
      for (const drop of drops) {
        if (frontierZoneNames.has(normalizeZoneName(drop.zoneName))) {
          if (!frontierMatch) frontierMatch = drop;
          continue;
        }
        if (
          canonicalZoneRealmById.get(Number(drop.zoneID)) === effectiveRealm
        ) {
          return drop;
        }
      }
      return frontierMatch ?? drops[0];
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [effectiveRealm, canonicalZoneRealmById, frontierZoneNames],
  );

  // The results panel shows values the server does not order by — utility, and the
  // realm-preferred drop behind the Zone/Monster columns — so the fetched page is
  // re-sorted here against exactly what each row renders.
  const sortedResults = useMemo(() => {
    if (!results) return results;

    const { sortBy, sortByDirection } = searchFilter;
    if (
      sortBy !== "name" &&
      sortBy !== "utility" &&
      sortBy !== "zone" &&
      sortBy !== "monster"
    ) {
      return results;
    }

    return sortByRenderedValue(
      results,
      (item) => {
        if (sortBy === "name") {
          return textSortValue(
            item.level === -1 ? item.unlockMessage : item.name,
          );
        }
        if (item.level === -1) return null;
        if (sortBy === "utility") return computeUtility(item) || null;
        const drop = getDisplayDrop(item);
        return textSortValue(sortBy === "zone" ? drop?.zoneName : drop?.name);
      },
      sortByDirection,
    );
  }, [
    results,
    searchFilter.sortBy,
    searchFilter.sortByDirection,
    getDisplayDrop,
  ]);

  /**
   * If `value` looks like a tome-unlock string (e.g. "Required Tome of Llyn Barfog"),
   * returns the normalized canonical zone name found in it (e.g. "llyn barfog").
   * Returns undefined when the string is not a tome entry or no zone could be matched.
   */
  const extractTomeZoneName = (value: unknown): string | undefined => {
    if (typeof value !== "string") return undefined;
    const normalized = normalizeZoneName(value);
    if (
      !normalized.includes("tome of") &&
      !normalized.includes("tomes of") &&
      !normalized.includes("required tome") &&
      !normalized.includes("required tomes")
    ) {
      return undefined;
    }

    // Find the longest canonical zone name that appears verbatim in the normalized text.
    let bestName: string | undefined;
    for (const [knownName] of canonicalZoneRealmByName.entries()) {
      if (knownName.length >= 3 && normalized.includes(knownName)) {
        if (!bestName || knownName.length > bestName.length) {
          bestName = knownName;
        }
      }
    }
    return bestName;
  };

  const isTomeText = (value: unknown): boolean => {
    if (typeof value !== "string") return false;
    const normalized = normalizeZoneName(value);
    return (
      normalized.includes("tome of") ||
      normalized.includes("tomes of") ||
      normalized.includes("required tome") ||
      normalized.includes("required tomes")
    );
  };

  const canonicalRealmZones = useMemo<ItemDbZone[]>(() => {
    if (!effectiveRealm || effectiveRealm <= 0) return [];

    const zones: ItemDbZone[] = [];
    for (const zone of zoneCatalog as any[]) {
      const id = Number(zone?.ZoneID);
      const name = String(zone?.ZoneName ?? "");
      const zoneRealm = normalizeRealm(zone?.Realm);
      if (!Number.isFinite(id) || !name) continue;
      if (zoneRealm !== effectiveRealm && zoneRealm !== 0) continue;
      zones.push({
        id,
        name,
        realm: zoneRealm,
        unlocked: false,
      });
    }

    zones.sort((a, b) => a.name.localeCompare(b.name));
    return zones;
  }, [effectiveRealm]);

  const realmScopedZones = useMemo(() => {
    if (resolvedTemplateRealm) {
      const mergedById = new Map<number, ItemDbZone>();
      for (const zone of canonicalRealmZones) {
        mergedById.set(zone.id, zone);
      }

      for (const zone of getAvailableZones(zoneData, effectiveRealm)) {
        const normalizedRealm = normalizeRealm(zone.realm);

        const existing = mergedById.get(zone.id);
        if (existing) {
          mergedById.set(zone.id, {
            ...existing,
            unlocked: existing.unlocked || zone.unlocked,
          });
          continue;
        }

        mergedById.set(zone.id, {
          ...zone,
          realm: normalizedRealm,
        });
      }

      return Array.from(mergedById.values())
        .filter((z) => !EXCLUDED_ZONE_NAMES.has(z.name))
        .sort((a, b) => a.name.localeCompare(b.name));
    }

    if (!zoneData?.length) return [] as ItemDbZone[];
    return getAvailableZones(zoneData, effectiveRealm).filter(
      (z) => !EXCLUDED_ZONE_NAMES.has(z.name),
    );
  }, [zoneData, effectiveRealm, resolvedTemplateRealm, canonicalRealmZones]);

  useEffect(() => {
    if (menus.length === 0) return;
    if (effectiveItemTypeToFind) {
      let newMenu: Menu | null = null;
      for (let menu of menus) {
        if (
          menu.searchData?.objectType == effectiveObjectTypeToFind &&
          menu.searchData?.itemType == effectiveItemTypeToFind
        ) {
          newMenu = menu;
          break;
        }
        if (menu.children) {
          for (let subMenu of menu.children) {
            if (
              subMenu.searchData?.objectType == effectiveObjectTypeToFind &&
              subMenu.searchData?.itemType == effectiveItemTypeToFind
            ) {
              newMenu = subMenu;
              break;
            }

            if (subMenu.children) {
              for (let subSubMenu of subMenu.children) {
                if (
                  subSubMenu.searchData?.objectType ==
                    effectiveObjectTypeToFind &&
                  subSubMenu.searchData?.itemType == effectiveItemTypeToFind
                ) {
                  newMenu = subSubMenu;
                  break;
                }
              }
            }
          }
        }
      }
      if (newMenu) {
        setSelectedMenu(newMenu);
        setToggledType(newMenu.key);
        search(1, undefined, newMenu);
      } else if (effectiveDefaultMenuName) {
        // fallback: select a menu by name (e.g. "Weapons", or a submenu like
        // "Instrument"); search() keeps the results to the slot.
        let fallback = findMenuByName(menus, effectiveDefaultMenuName);
        const characterClassToFind =
          characterClass || searchFilter.characterClass || 0;
        if (fallback && fallback.name === "Weapons" && characterClassToFind) {
          fallback = findClassWeaponMenu(
            fallback,
            characterClassToFind,
            effectiveItemTypeToFind,
          );
        }
        if (fallback) {
          setSelectedMenu(fallback);
          setToggledType(getMenuToggleKey(menus, fallback));
          search(1, undefined, fallback);
        }
      }
    }
  }, [
    effectiveItemTypeToFind,
    effectiveObjectTypeToFind,
    effectiveDefaultMenuName,
    menus,
  ]);

  // Read the filter written by Rust into localStorage ('WindowExtraData') and apply it.
  // Called on cold start and warm-start event.
  const applyFilterFromStorage = (
    overrideFilter?: TemplateBuilderItemDbFilter | null,
  ) => {
    try {
      let filter = overrideFilter ?? null;
      if (!filter) {
        const stored = readWindowExtraData<TemplateBuilderItemDbFilter>();
        if (!stored) {
          // No new payload available; keep current template context until explicitly replaced.
          return;
        }
        filter = stored;
        clearWindowExtraData();
      }
      // The Bestiary window links a drop here by name: a plain name search.
      const itemSearch = readItemSearchPayload(filter);
      if (itemSearch) {
        setOpenedByTemplateBuilder(false);
        setStoredItemTypeToFind(null);
        setStoredObjectTypeToFind(null);
        setStoredDefaultMenuName(undefined);
        setStoredTemplateRealm(null);
        lastAppliedFilterRef.current = null;
        const named: SearchFilter = {
          ...DefaultSearchFilter,
          searchTerm: itemSearch,
        };
        setToggledTab("browse");
        setSelectedMenu(undefined);
        setToggledMenu("");
        setToggledType("");
        setSelectedItem(null);
        setSearchFilter(named);
        window.setTimeout(() => void searchRef.current?.(1, named), 50);
        return;
      }
      if (
        !filter?.openedFromTemplateBuilder ||
        filter?.itemTypeToFind == null
      ) {
        setOpenedByTemplateBuilder(false);
        setStoredItemTypeToFind(null);
        setStoredObjectTypeToFind(null);
        setStoredDefaultMenuName(undefined);
        setStoredTemplateRealm(null);
        lastAppliedFilterRef.current = null;
        return;
      }
      setOpenedByTemplateBuilder(true);
      const {
        itemTypeToFind: itf,
        objectTypeToFind: otf,
        defaultMenuName: dmn,
        templateRealm: tr,
        characterClass: cc,
      } = filter;
      // Re-opening the same slot carries identical params. The menu-selection
      // effect keys off the stored values, so it won't re-run — meaning a reset
      // here would just blank the results. Keep the existing search instead.
      const filterKey = JSON.stringify({ itf, otf, dmn, tr, cc });
      if (lastAppliedFilterRef.current === filterKey) {
        return;
      }
      lastAppliedFilterRef.current = filterKey;
      searchCacheRef.current.clear();
      setResults(null);
      setCurrentPage(1);
      setIsLastPage(false);
      setStoredItemTypeToFind(itf);
      setStoredObjectTypeToFind(otf);
      setStoredDefaultMenuName(dmn);
      const parsedTemplateRealm = normalizeRealm(tr);
      setStoredTemplateRealm(
        parsedTemplateRealm > 0 ? parsedTemplateRealm : null,
      );
      const parsedCharacterClass =
        typeof cc === "number" && Number.isFinite(cc) ? cc : 0;
      // Opening from the template builder must start from a clean slate — stale
      // advanced options left over from a previous search can silently filter out
      // every result for the new slot.
      setSearchFilter((prev) => ({
        ...prev,
        // Seed the "Search for Class" dropdown from the template's class so the
        // search is scoped to it, while remaining user-editable/resettable.
        characterClass: parsedCharacterClass,
        minQuality: DefaultSearchFilter.minQuality,
        // Template-builder searches target a specific class/slot, so only items
        // the character can actually use are relevant.
        useableOnly: false,
        handFilter: 0,
        useableInLeftHandOnly: false,
        btProcType: undefined,
        btChargeType: undefined,
        btBonus1: undefined,
        btBonus1Value: undefined,
        btBonus2: undefined,
        btBonus2Value: undefined,
        btBonus3: undefined,
        btBonus3Value: undefined,
        unlockedItems: false,
      }));
      // The stat selections live in DOM refs that search() reads directly, so they
      // must be cleared alongside the searchFilter state.
      if (stat1Ref.current) stat1Ref.current.value = "";
      if (stat1TypeRef.current) stat1TypeRef.current.value = 0;
      if (stat2Ref.current) stat2Ref.current.value = "";
      if (stat2TypeRef.current) stat2TypeRef.current.value = 0;
      if (stat3Ref.current) stat3Ref.current.value = "";
      if (stat3TypeRef.current) stat3TypeRef.current.value = 0;
    } catch {}
  };

  // Cold start: init script wrote filter to localStorage before React mounted.
  useEffect(() => {
    if (!isStandalone) return;
    applyFilterFromStorage();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isStandalone]);

  // Warm start: Rust calls win.eval() which writes to localStorage AND fires
  // btui-window-extra-data synchronously in this window — before force_show.
  useEffect(() => {
    if (!isStandalone) return;
    const handler = (event: Event) =>
      applyFilterFromStorage(
        (event as CustomEvent<TemplateBuilderItemDbFilter | undefined>)
          .detail ?? null,
      );
    window.addEventListener("btui-window-extra-data", handler);
    return () => window.removeEventListener("btui-window-extra-data", handler);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isStandalone]);

  const handleStandaloneItemSelect = async (item: InventoryItem) => {
    if (!isBTUIRuntime) return;
    emitItemDbSelection(item);
    emitItemDbHover(null);
    await hideCurrentBTUIWindow();
  };

  const handleItemHover = (item: InventoryItem | null) => {
    if (!openedByTemplateBuilder || !isBTUIRuntime) return;
    if (item) {
      // Only preview items that actually fit the opened slot
      if (
        effectiveItemTypeToFind != null &&
        item.item_type !== effectiveItemTypeToFind &&
        // Left/right bracers and rings share one search slot
        !getEquipCompareSlots(item).includes(effectiveItemTypeToFind)
      )
        return;
      if (
        effectiveObjectTypeToFind != null &&
        item.object_type !== effectiveObjectTypeToFind
      )
        return;
      emitItemDbHover(item);
    } else {
      emitItemDbHover(null);
    }
  };

  useEffect(() => {
    if (!effectiveRealm) return;
    const builtMenus = buildMenusFromItemTypes(effectiveRealm.toString());
    setMenus(builtMenus);
  }, [effectiveRealm]);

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

    // Update stat input elements and type refs without replacing the DOM element refs
    if (stat1Ref.current)
      stat1Ref.current.value = String(normalizedFilter.btBonus1Value || "");
    if (stat1TypeRef.current)
      stat1TypeRef.current.value = normalizedFilter.btBonus1 ?? 0;
    if (stat2Ref.current)
      stat2Ref.current.value = String(normalizedFilter.btBonus2Value || "");
    if (stat2TypeRef.current)
      stat2TypeRef.current.value = normalizedFilter.btBonus2 ?? 0;
    if (stat3Ref.current)
      stat3Ref.current.value = String(normalizedFilter.btBonus3Value || "");
    if (stat3TypeRef.current)
      stat3TypeRef.current.value = normalizedFilter.btBonus3 ?? 0;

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

  // A search opened for a template slot stays on that slot for every category
  // that doesn't name its own item type. Instruments are exempt: they carry
  // either the two-handed or the ranged item type.
  const getSlotScopedSearchData = (
    searchData: MenuSearchData | undefined,
  ): MenuSearchData | undefined => {
    if (
      !effectiveItemTypeToFind ||
      searchData?.itemType ||
      searchData?.objectType === eObjectType.Instrument
    ) {
      return searchData;
    }
    return { ...searchData, itemType: effectiveItemTypeToFind };
  };

  const searchRef = useRef<typeof search | undefined>(undefined);
  const search = async (
    page: number = 1,
    overrideFilter?: SearchFilter,
    overrideMenu?: Menu,
  ) => {
    setShowAdvancedFilters(false);

    // Build search params with current filter values
    const paramsToUse = overrideFilter || searchFilter;
    const hasValidZoneForRealm =
      !isValidZoneId(paramsToUse.zoneId) ||
      realmScopedZones.some((zone) => zone.id === paramsToUse.zoneId);

    const sanitizedFilter: SearchFilter = hasValidZoneForRealm
      ? paramsToUse
      : {
          ...paramsToUse,
          zoneId: undefined,
          zoneName: undefined,
        };

    const searchParams = {
      searchTerm: sanitizedFilter.searchTerm,
      ...getSlotScopedSearchData(
        overrideMenu?.searchData || selectedMenu?.searchData,
      ),
      ...sanitizedFilter,
      sortBy: toServerSortBy(sanitizedFilter.sortBy),
      ...(resolvedTemplateRealm ? { realm: resolvedTemplateRealm } : {}),
      btBonus1Value: toFiniteNumber(stat1Ref.current),
      btBonus1: toFiniteNumber(stat1TypeRef.current),
      btBonus2Value: toFiniteNumber(stat2Ref.current),
      btBonus2: toFiniteNumber(stat2TypeRef.current),
      btBonus3Value: toFiniteNumber(stat3Ref.current),
      btBonus3: toFiniteNumber(stat3TypeRef.current),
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

    const normalizedZoneData: ItemDbZone[] = Array.isArray(response.zoneData)
      ? response.zoneData.map((zone: any) => ({
          id: Number(zone.id),
          name: String(zone.name ?? ""),
          realm: normalizeRealm(zone.realm),
          unlocked: Boolean(zone.unlocked),
        }))
      : [];

    const scopedZonesForRealm = getAvailableZones(
      normalizedZoneData,
      effectiveRealm,
    );

    const allowedZoneIds = new Set(scopedZonesForRealm.map((zone) => zone.id));
    const unlockedZoneNames = new Set(
      normalizedZoneData
        .filter((zone) => zone.unlocked)
        .map((zone) => normalizeZoneName(zone.name)),
    );

    // Pre-compute the selected zone's normalized name for tome matching.
    const activeZoneNorm = sanitizedFilter.zoneId
      ? normalizeZoneName(
          (zoneCatalog as any[]).find(
            (z: any) => Number(z.ZoneID) === sanitizedFilter.zoneId,
          )?.ZoneName ?? "",
        )
      : null;

    // In template-driven mode, hard-gate results to the template realm.
    // When a zone filter is active, tomes are additionally constrained to that zone.
    const realmScopedItems = resolvedTemplateRealm
      ? (response.items as InventoryItem[]).filter((item) => {
          // ── Tome-gated items ─────────────────────────────────────────────────
          const tomeZoneName =
            extractTomeZoneName((item as any).unlockMessage) ??
            extractTomeZoneName((item as any).name);

          if (tomeZoneName !== undefined) {
            const tomeRealm = canonicalZoneRealmByName.get(tomeZoneName);

            // Account-wide tome unlocks also apply when browsing another realm.
            if (
              typeof tomeRealm === "number" &&
              tomeRealm !== 0 &&
              tomeRealm !== resolvedTemplateRealm &&
              !unlockedZoneNames.has(tomeZoneName)
            ) {
              return false;
            }

            // When a zone filter is active, the tome must belong to that zone.
            if (activeZoneNorm) {
              return tomeZoneName === activeZoneNorm;
            }

            return true;
          }

          // Tome text detected but zone couldn't be resolved → fail closed.
          if (
            isTomeText((item as any).unlockMessage) ||
            isTomeText((item as any).name)
          ) {
            return false;
          }

          // ── Regular items ────────────────────────────────────────────────────
          const itemRealm = normalizeRealm(
            (item as any).realm ?? (item as any).realmId ?? (item as any).Realm,
          );
          if (itemRealm > 0) {
            return itemRealm === resolvedTemplateRealm;
          }

          const drops = item.mobsThatDrop;
          if (!Array.isArray(drops) || drops.length === 0) {
            // No realm or drop data available — keep the item.
            return true;
          }

          return drops.some((mob) => {
            const zoneId = Number(mob.zoneID);
            if (allowedZoneIds.has(zoneId)) return true;
            const zoneRealm = canonicalZoneRealmById.get(zoneId);
            if (typeof zoneRealm === "number") {
              return zoneRealm === resolvedTemplateRealm || zoneRealm === 0;
            }
            return allowedZoneIds.has(zoneId);
          });
        })
      : (response.items as InventoryItem[]);

    // Store in cache
    searchCacheRef.current.set(cacheKey, {
      items: realmScopedItems,
      timestamp: Date.now(),
    });

    setResults(realmScopedItems);
    setZoneData(normalizedZoneData);
    setCurrentPage(page);
    // If we get less than 100 results, we're on the last page
    setIsLastPage(realmScopedItems.length < RESULTS_PER_PAGE);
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

  const [toggledTab, setToggledTab] = useState<
    "browse" | "tomes" | "sell" | "sold"
  >("browse");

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
      <div className="flex h-10 items-center justify-between border-b border-neutral-700 px-3">
        <div data-tauri-drag-region className="ysabeauBold text-lg outlineText">
          Item Database
        </div>
        <div
          role="tablist"
          aria-label="Item Database"
          className="flex h-full gap-5"
        >
          {(
            [
              ["browse", "Items"],
              ["tomes", "Tomes"],
            ] as const
          ).map(([value, label]) => (
            <button
              key={value}
              role="tab"
              aria-selected={toggledTab === value}
              type="button"
              onClick={() => setToggledTab(value)}
              className={`border-b-2 px-2 text-sm ${toggledTab === value ? "border-neutral-200 text-white" : "border-transparent text-neutral-400 hover:text-neutral-200"}`}
            >
              {label}
            </button>
          ))}
        </div>
      </div>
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
              <div className="flex justify-start items-center gap-2">
                <BTInput
                  className="bt-field w-[52px] text-center"
                  type="number"
                  value={minLevelInput}
                  onChange={(e) => setMinLevelInput(e.target.value)}
                  onFocus={(e) => e.target.select()}
                  onBlur={commitMinLevel}
                  min={0}
                  max={90}
                />
                <div>-</div>
                <BTInput
                  className="bt-field w-[52px] text-center"
                  type="number"
                  value={maxLevelInput}
                  onChange={(e) => setMaxLevelInput(e.target.value)}
                  onFocus={(e) => e.target.select()}
                  onBlur={commitMaxLevel}
                  min={0}
                  max={90}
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
                heightClassName="h-[280px]"
              />

              {realmScopedZones.length > 0 && (
                <div className="bt-border -mt-[10px] mb-2 px-2 py-1 bg-black/40">
                  <div className="text-sm text-neutral-400 mb-1">
                    Zone Filter
                  </div>
                  <BTSelect
                    ariaLabel="Zone Filter"
                    className="bt-field w-full"
                    value={searchFilter.zoneId ?? NO_ZONE_ID}
                    options={[
                      { value: NO_ZONE_ID, label: "All Zones" },
                      ...realmScopedZones.map((zone) => ({
                        value: zone.id,
                        label: (
                          <span
                            className={
                              zone.unlocked
                                ? "ysabeauBold text-neutral-200"
                                : "text-neutral-500"
                            }
                          >
                            {zone.name}
                          </span>
                        ),
                      })),
                    ]}
                    onChange={(zoneId) => {
                      const zone = realmScopedZones.find(
                        (z) => z.id === zoneId,
                      );
                      if (zone) {
                        handleZoneClick(zone.id, zone.name);
                        return;
                      }

                      const updatedFilter = {
                        ...searchFilter,
                        zoneId: undefined,
                        zoneName: undefined,
                      };
                      setSearchFilter(updatedFilter);
                      setTimeout(() => search(1, updatedFilter), 50);
                    }}
                  />
                  <DAoCCheckbox
                    containerClassName="mt-2"
                    checked={Boolean(searchFilter.unlockedItems)}
                    onToggled={(toggled) => {
                      const updatedFilter = {
                        ...searchFilter,
                        unlockedItems: toggled,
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

              <BTTextButton
                className="mt-auto"
                fullWidth
                active={showAdvancedFilters}
                onClick={() => setShowAdvancedFilters(!showAdvancedFilters)}
              >
                Advanced
              </BTTextButton>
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
              realm={effectiveRealm}
              showClassFilter={true}
            />
            <ItemDBSearchResultsPanel
              visible={!showAdvancedFilters}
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
              onZoneClick={handleZoneClick}
              onItemHover={handleItemHover}
              getCompareItems={getCompareItems}
              getDisplayDrop={getDisplayDrop}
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

      {toggledTab === "tomes" && <TomesTab />}
      {toggledTab === "sell" && <SellItemsTab error={error} />}
      {toggledTab === "sold" && <SoldItemsTab error={error} />}
    </div>
  );
}

export default ItemDatabase;
