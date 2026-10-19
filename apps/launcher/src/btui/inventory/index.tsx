import {
  useEffect,
  useMemo,
  useRef,
  useState,
  useCallback,
  type CSSProperties,
} from "react";
import { createPortal } from "react-dom";
import { ToastContainer } from "react-toastify";
import OverlayItemTooltip from "../components/OverlayItemTooltip";
import BTUIWindow from "../components/BTUIWindow";
import DAoCButton from "../components/DAoCButton";
import { BTTextButton, BTTooltip } from "../design-system";
import { InventoryItem } from "../auctionhouse";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { useVaultInventory } from "../../hooks/useVaultInventory";
import { VAULT_TABS, EMPTY_VAULT_SELECTION, type VaultTab } from "./vaults";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useCharacterChange } from "../hooks/useCharacterChange";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import {
  WindowType,
  eActiveWeaponSlot,
  eInventorySlot,
  getItemImageUrl2,
  isTwoHandedItem,
} from "../../util";
import { emitInventoryItemsDelved } from "../templatebuilder/inventoryImport";
import { useEquippedGear } from "../hooks/useEquippedGear";
import { useActiveWeaponSlot } from "../hooks/useActiveWeaponSlot";
import { getClassWeaponSlots } from "../craftorder/classWeapons";
import { getEquipCompareSlots } from "../hooks/useTooltipCompareItems";
import { useIconVersion } from "../hooks/useIconVersion";
import IconVersionPicker from "../components/IconVersionPicker";
import {
  addConsignmentMerchantItem,
  cancelSalvage,
  delveItemFromInventory,
  destroyItem,
  dropItem,
  equipItem,
  moveConsignmentMerchantItem,
  moveItemFromInventory,
  removeConsignmentMerchantItem,
  repairItem,
  salvageItems,
  selfCraftItem,
  sellItems,
  setConsignmentMerchantPrice,
  sortInventory,
  startTrade,
  switchWeaponSlot,
  toggleItemLock,
  useItem,
  withdrawConsignmentMerchantMoney,
} from "../api/inventory";
import DAoCGold from "../components/DAoCGold";
import InventoryItemList from "./InventoryItemList";
import { DRAG_THRESHOLD, ItemDragGhost, getSlotAtPoint } from "./itemDrag";
import { useInventoryLayout } from "../hooks/useInventoryLayout";
import { useWindowSettings } from "../hooks/useWindowSettings";
import { DEFAULT_INVENTORY_SETTINGS } from "./inventorySettings";
import type { InventoryShowActions } from "../../models/config";
import { INVENTORY_LAYOUTS, INVENTORY_LAYOUT_ORDER } from "./layouts";
import "react-toastify/dist/ReactToastify.css";
import "../shared.css";
import "../components/tooltip.css";

interface SellRewardState {
  id: number;
  amount: number;
  active: boolean;
}

interface SellErrorState {
  id: number;
  message: string;
}

// One storage area an item can live in, for the cross-container search. `order`
// keeps sources in a stable sequence so same-named items line up predictably.
interface SearchSource {
  key: string;
  label: string;
  title: string;
  order: number;
}

// A search row: all items of one name from one source, combined into a single
// entry with a summed quantity.
interface SearchResultRow {
  key: string;
  name: string;
  model: number;
  item: InventoryItem;
  totalCount: number;
  source: SearchSource;
}

type SortKey =
  | "orderReceived"
  | "objectType"
  | "price"
  | "level"
  | "name"
  | "bagSlot";

// Backpack slots run from 40 (first slot) to 79 (last slot), grouped into
// 5 bags of 8 items each.
const FIRST_BACKPACK_SLOT = 40;
const LAST_BACKPACK_SLOT = 79;
const BAG_SIZE = 8;
const BAG_COUNT = 5;

const BAG_ICON_TITLE = `Single click to go to this bag.\nDouble click to select items in this bag.`;
const BAG_ICON_TITLE_NO_SCROLL = `Double click to select items in this bag.`;
const HAND_ICON_TITLE = `Single click to view this group of items.\nDouble click to select this group of items.`;
const HAND_ICON_TITLE_NO_SCROLL = `Double click to select this group of items.`;

// Total horizontal border of the nine-slice frame (21px each side, matching the
// --nine-slice-border set on the frame). The frame is box-sizing: border-box, so
// its content area is this much narrower than the window width.
const FRAME_BORDER = 21;
const FRAME_BORDER_TOTAL = FRAME_BORDER * 2;

// Vaults the player targets in-game (the house vault and consignment merchant)
// rather than ones backed by a fixed, always-available slot range.
const isTargetedVaultType = (type: string) =>
  type === "house" || type === "consignment";

// Extra frame height taken by the equipped-weapons row. It replaces the plain
// icon-button row above the Items/Enc line rather than stacking on top of it,
// so only the difference between the two counts.
const WEAPONS_TAB_HEIGHT = 32;

// Flow height the selected-item action row claims at the window's bottom
// (mt-[12px] + the 26px buttons + the mb-[-20px] it gives back). Dropped from
// the window when the actions live only in the context menu.
const ACTIONS_ROW_HEIGHT = 18;

// With the action row gone, the money/trade row is the last thing in the
// window, so the frame's bottom border is all that sits under it. This much of
// that slack is taken back too, leaving a ~5px gap below the trade button. The
// row keeps its full size and gives the space back through a negative bottom
// margin, so the item list is unaffected. Keep in step with the mb-[-16px] on
// that row and the vault column's matching mb-[-14px].
const ACTIONS_BOTTOM_TRIM = 16;

const MENU_ITEM_CLASS =
  "w-full text-left px-3 py-1 text-sm rounded hover:bg-neutral-800 hover:text-yellow-400 disabled:opacity-40";

// The two-column form has to fit inside the Compact layout's 316px window, so
// its rows are tighter than the single-column menu's and truncate rather than
// wrap.
const GRID_MENU_ITEM_CLASS =
  "w-full truncate text-left px-2 py-0.5 text-[13px] rounded hover:bg-neutral-800 hover:text-yellow-400 disabled:opacity-40";

const SHOW_ACTIONS_OPTIONS: { label: string; value: InventoryShowActions }[] = [
  { label: "Button Bar", value: "buttonBar" },
  { label: "Context Menu", value: "contextMenu" },
  { label: "Both", value: "both" },
];

// The four weapon slots shown in the tab, with the grayscale placeholder icon
// used while a slot is empty (matching the template builder's weapon row).
const WEAPON_TAB_SLOTS: { slot: eInventorySlot; placeholderModel: number }[] = [
  { slot: eInventorySlot.RightHandWeapon, placeholderModel: 1 },
  { slot: eInventorySlot.LeftHandWeapon, placeholderModel: 1 },
  { slot: eInventorySlot.TwoHandWeapon, placeholderModel: 1 },
  { slot: eInventorySlot.DistanceWeapon, placeholderModel: 471 },
];

// Abbreviated slot names; the full ones don't fit the narrow weapon cells.
const WEAPON_SLOT_LABELS: Record<number, string> = {
  [eInventorySlot.RightHandWeapon]: "R HAND",
  [eInventorySlot.LeftHandWeapon]: "L HAND",
  [eInventorySlot.TwoHandWeapon]: "2 HAND",
  [eInventorySlot.DistanceWeapon]: "RANGED",
};

// Which weapon set each cell belongs to. Both hands share the standard set, so
// they highlight together and either one switches to it.
const WEAPON_SET_BY_SLOT: Record<number, eActiveWeaponSlot> = {
  [eInventorySlot.RightHandWeapon]: eActiveWeaponSlot.Standard,
  [eInventorySlot.LeftHandWeapon]: eActiveWeaponSlot.Standard,
  [eInventorySlot.TwoHandWeapon]: eActiveWeaponSlot.TwoHanded,
  [eInventorySlot.DistanceWeapon]: eActiveWeaponSlot.Distance,
};

type SortDirection = "asc" | "desc";

interface ContextMenuState {
  x: number;
  y: number;
  item: InventoryItem;
}

interface BagClip {
  // Fraction (0..1) of the bag's selected image to clip off the top / bottom.
  // { top: 0, bottom: 0 } is fully selected; top + bottom >= 1 is unselected.
  top: number;
  bottom: number;
}

type CurrencyKey = "platinum" | "gold" | "silver" | "copper";

const CURRENCY_VALUES: Record<CurrencyKey, number> = {
  platinum: 10_000_000,
  gold: 10_000,
  silver: 100,
  copper: 1,
};

const CURRENCIES: { key: CurrencyKey; label: string; img: string }[] = [
  { key: "platinum", label: "Platinum", img: "/client/platinum.webp" },
  { key: "gold", label: "Gold", img: "/client/gold.webp" },
  { key: "silver", label: "Silver", img: "/client/silver.webp" },
  { key: "copper", label: "Copper", img: "/client/copper.webp" },
];

type TradeMoney = Record<CurrencyKey, number>;

const EMPTY_TRADE_MONEY: TradeMoney = {
  platinum: 0,
  gold: 0,
  silver: 0,
  copper: 0,
};

// Per-currency caps for a consignment-merchant listing price.
const PRICE_CAPS: Record<CurrencyKey, number> = {
  platinum: 200,
  gold: 999,
  silver: 99,
  copper: 99,
};

// A pending price entry: the price selector is shown and its accept button runs
// onAccept with the entered price (in copper).
interface PriceSelectorState {
  title: string;
  onAccept: (price: number) => void;
}

function breakdownMoney(price: number): TradeMoney {
  const platinum = Math.floor(price / CURRENCY_VALUES.platinum);
  price %= CURRENCY_VALUES.platinum;
  const gold = Math.floor(price / CURRENCY_VALUES.gold);
  price %= CURRENCY_VALUES.gold;
  const silver = Math.floor(price / CURRENCY_VALUES.silver);
  price %= CURRENCY_VALUES.silver;
  return { platinum, gold, silver, copper: price };
}

// Shared comparator for the non-slot sorts, applied to both the inventory and
// the vault list so they always follow the same sort choice. "bagSlot" and
// "orderReceived" are handled separately (slot grid / original order).
function compareInventoryItems(
  a: InventoryItem,
  b: InventoryItem,
  sortBy: SortKey,
  sortDirection: SortDirection,
): number {
  const direction = sortDirection === "asc" ? 1 : -1;

  if (sortBy === "objectType") {
    return ((a.object_type || 0) - (b.object_type || 0)) * direction;
  }

  if (sortBy === "price") {
    return ((a.price || 0) - (b.price || 0)) * direction;
  }

  if (sortBy === "name") {
    return (a.name || "").localeCompare(b.name || "") * direction;
  }

  return ((a.level || 0) - (b.level || 0)) * direction;
}

function InventoryWindow() {
  const { layoutMode, setLayoutMode } = useInventoryLayout();
  const layout = INVENTORY_LAYOUTS[layoutMode];

  const { playerInfo, setPlayerInfo } = usePlayerInfo();
  const { iconVersion, showPicker, setIconVersion } = useIconVersion();
  const { inventoryItems, refetchInventory } = usePlayerInventory();
  const [selectedIds, setSelectedIds] = useState<string[]>([]);
  // Slot currently hovered while dragging an item, shared by both lists so the
  // target cell highlights whether it lives in the inventory or the vault.
  const [dropTargetSlot, setDropTargetSlot] = useState<number | null>(null);
  // Container currently hovered while dragging in a non-bag sort, where drops
  // resolve to a whole side (inventory / vault) instead of a specific slot.
  const [dropTargetContainer, setDropTargetContainer] = useState<string | null>(
    null,
  );
  // Weapon-row slot currently hovered while dragging an inventory item.
  const [dropTargetEquipSlot, setDropTargetEquipSlot] = useState<number | null>(
    null,
  );
  // An equipped item being dragged out of the weapon row to unequip it.
  const [unequipDrag, setUnequipDrag] = useState<{
    item: InventoryItem;
    x: number;
    y: number;
  } | null>(null);
  const unequipDraggedRef = useRef(false);
  const [vaultMode, setVaultMode] = useState(false);
  const [inventorySettings, updateInventorySettings] = useWindowSettings(
    "inventorySettings",
    DEFAULT_INVENTORY_SETTINGS,
  );
  const { showWeaponsTab } = inventorySettings;
  const setShowWeaponsTab = (on: boolean) =>
    updateInventorySettings({ showWeaponsTab: on });
  // Tooltip comparison against equipped gear; on by default.
  const { compareTooltips } = inventorySettings;
  const setCompareTooltips = (on: boolean) =>
    updateInventorySettings({ compareTooltips: on });
  const { showActions } = inventorySettings;
  const setShowActions = (value: InventoryShowActions) =>
    updateInventorySettings({ showActions: value });
  const showActionBar = showActions !== "contextMenu";
  const showActionsInMenu = showActions !== "buttonBar";
  const { gear, refetchGear } = useEquippedGear(
    showWeaponsTab || compareTooltips,
  );
  const activeWeaponSlot = useActiveWeaponSlot();
  const getTooltipCompareItems = useCallback(
    (item: InventoryItem) =>
      getEquipCompareSlots(item).flatMap((slot) => {
        const equipped = gear[slot];
        return equipped && equipped.objectId !== item.objectId
          ? [equipped]
          : [];
      }),
    [gear],
  );
  // The hands this class can actually fill, from the server's class weapon
  // table — a Cleric has no Distance slot, a Bonedancer no hands at all. A
  // class the table doesn't cover reads as "no data" and keeps every slot. An
  // occupied slot is always shown, so gear the table doesn't expect can still
  // be taken off.
  const playerClassId = playerInfo?.classId ?? 0;
  const classWeaponSlots = useMemo(
    () => getClassWeaponSlots(playerClassId),
    [playerClassId],
  );
  const weaponTabSlots = useMemo(
    () =>
      WEAPON_TAB_SLOTS.filter(
        ({ slot }) =>
          !classWeaponSlots || classWeaponSlots.has(slot) || gear[slot],
      ),
    [classWeaponSlots, gear],
  );

  // The cells that count as drawn: the active set's own slots, plus the
  // off-hand when the two-handed set doesn't actually hold a two-handed weapon.
  // Anything one-handed sitting in that slot leaves the off-hand in play — a
  // dual wielder's main hand pairs with its off-hand weapon, and a shield user
  // can put a one-hander there to fight with a shield. An empty slot is no
  // two-hander either, so it reads the same way.
  //
  // Only slots holding something survive: the highlight marks the weapons that
  // are drawn, so a hand with nothing in it is never one of them, and a
  // character carrying no weapons at all highlights nothing.
  const activeWeaponTabSlots = useMemo(() => {
    if (activeWeaponSlot == null) {
      return new Set<eInventorySlot>();
    }
    const slots = WEAPON_TAB_SLOTS.filter(
      ({ slot }) => WEAPON_SET_BY_SLOT[slot] === activeWeaponSlot,
    ).map(({ slot }) => slot);
    if (
      activeWeaponSlot === eActiveWeaponSlot.TwoHanded &&
      !isTwoHandedItem(gear[eInventorySlot.TwoHandWeapon]?.hand)
    ) {
      slots.push(eInventorySlot.LeftHandWeapon);
    }
    return new Set(slots.filter((slot) => gear[slot]));
  }, [activeWeaponSlot, gear]);

  const [activeVaultTab, setActiveVaultTab] = useState<VaultTab>("P");
  // Each vault keeps its own selection, independent of the player inventory.
  const [vaultSelectedIdsByTab, setVaultSelectedIdsByTab] = useState<
    Record<VaultTab, string[]>
  >(() => ({ ...EMPTY_VAULT_SELECTION }));

  const activeVaultConfig = VAULT_TABS.find(
    (tab) => tab.key === activeVaultTab,
  )!;
  // Only fetch the active vault, and only while the vault view is open.
  const {
    vaultItems,
    isVaultLoading,
    activeSlotRange,
    vaultError,
    itemsByType,
    allHouseVaults,
    allConsignmentMerchants,
    consignmentMoney,
    loadSearchVaults,
    searchVaultsLoading,
    refetchActiveVault,
    resetVaults,
  } = useVaultInventory(vaultMode ? activeVaultConfig.type : null);
  const [sortBy, setSortBy] = useState<SortKey>("bagSlot");
  const [sortDirection, setSortDirection] = useState<SortDirection>("asc");
  const [isSalvaging, setIsSalvaging] = useState(false);
  const [isCancellingSalvage, setIsCancellingSalvage] = useState(false);
  const [isCondensingItems, setIsCondensingItems] = useState(false);
  const [isSellingItems, setIsSellingItems] = useState(false);
  const [isEquipping, setIsEquipping] = useState(false);
  const [isSwitchingWeaponSlot, setIsSwitchingWeaponSlot] = useState(false);
  const [isUsingItem, setIsUsingItem] = useState(false);
  const [isRepairingItem, setIsRepairingItem] = useState(false);
  const [isSelfCraftingItem, setIsSelfCraftingItem] = useState(false);
  const [isDelvingItem, setIsDelvingItem] = useState(false);
  const [isDroppingItem, setIsDroppingItem] = useState(false);
  const [isDestroyingItem, setIsDestroyingItem] = useState(false);
  const [isMovingItems, setIsMovingItems] = useState(false);
  const [isTogglingLock, setIsTogglingLock] = useState(false);
  const [salvagingIds, setSalvagingIds] = useState<string[]>([]);
  const [contextMenu, setContextMenu] = useState<ContextMenuState | null>(null);
  const [actionsMenuOpen, setActionsMenuOpen] = useState(false);
  const [sortSubmenuOpen, setSortSubmenuOpen] = useState(false);
  const [layoutSubmenuOpen, setLayoutSubmenuOpen] = useState(false);
  const [sellReward, setSellReward] = useState<SellRewardState | null>(null);
  const [sellError, setSellError] = useState<SellErrorState | null>(null);
  const [showMoneyPopup, setShowMoneyPopup] = useState(false);
  const [tradeMoney, setTradeMoney] = useState<TradeMoney>(EMPTY_TRADE_MONEY);
  const [priceSelector, setPriceSelector] = useState<PriceSelectorState | null>(
    null,
  );
  const [priceMoney, setPriceMoney] = useState<TradeMoney>(EMPTY_TRADE_MONEY);
  // Consignment-merchant money withdrawal popup and its per-currency amounts.
  const [showWithdrawPopup, setShowWithdrawPopup] = useState(false);
  const [withdrawMoney, setWithdrawMoney] =
    useState<TradeMoney>(EMPTY_TRADE_MONEY);
  const [isWithdrawing, setIsWithdrawing] = useState(false);
  const [searchOpen, setSearchOpen] = useState(false);
  const [searchQuery, setSearchQuery] = useState("");
  // Debounced copy of the query so filtering doesn't run on every keystroke.
  const [debouncedQuery, setDebouncedQuery] = useState("");
  const searchBodyRef = useRef<HTMLDivElement | null>(null);
  // How many result rows fit in one column's visible height, so results can
  // fill column 1 top-to-bottom before spilling into column 2.
  const [searchRowsPerColumn, setSearchRowsPerColumn] = useState<number | null>(
    null,
  );

  useEffect(() => {
    const timeout = window.setTimeout(() => {
      setDebouncedQuery(searchQuery);
    }, 250);
    return () => window.clearTimeout(timeout);
  }, [searchQuery]);

  const openSearch = () => {
    setSearchQuery("");
    setDebouncedQuery("");
    setSearchOpen(true);
    // Pull the fixed-range vaults into the cache so search can read them; house
    // vaults are already fetched once on mount.
    loadSearchVaults();
  };

  // Search result columns track the layout's column count, doubled when the
  // vault view has expanded the window to twice its width.
  const searchColumns = layout.columns * (vaultMode ? 2 : 1);

  // Clear vault state when the character changes; usePlayerInventory reloads
  // the backpack itself.
  useCharacterChange(() => {
    resetVaults();
    setVaultSelectedIdsByTab({ ...EMPTY_VAULT_SELECTION });
  });

  // Lightweight live update for gold and encumbrance only. The server pushes a
  // small PlayerMoneyWeight payload instead of a full PlayerInfo; merge the
  // three values into the existing player info so other fields are preserved.
  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload.payload;
    if (message?.Type !== MessageType.PlayerMoneyWeight) {
      return;
    }

    const data = message.Data;
    const [money, weight, maxCarryingCapacity] = Array.isArray(data)
      ? data
      : [data.money, data.inventoryWeight, data.maxCarryingCapacity];

    setPlayerInfo((previous) =>
      previous
        ? {
            ...previous,
            playerMoney: money,
            inventoryWeight: weight,
            inventoryWeightMax: maxCarryingCapacity,
          }
        : previous,
    );
  });

  const selectedItems = useMemo(
    () => inventoryItems.filter((item) => selectedIds.includes(item.objectId)),
    [inventoryItems, selectedIds],
  );

  // Locked items are excluded from every destructive/transfer action before the
  // request is built, so a mixed selection still acts on the rest.
  const unlockedSelectedItems = useMemo(
    () => selectedItems.filter((item) => !item.isLocked),
    [selectedItems],
  );

  const unlockedSelectedIds = useMemo(
    () => unlockedSelectedItems.map((item) => item.objectId),
    [unlockedSelectedItems],
  );

  const salvageableSelectedIds = useMemo(
    () =>
      unlockedSelectedItems
        .filter((item) => item.salvage)
        .map((item) => item.objectId),
    [unlockedSelectedItems],
  );

  const salvagePreviewItems = useMemo(() => {
    const preview = new Map<
      string,
      { id_nb: string; name: string; model: number; count: number }
    >();

    for (const item of unlockedSelectedItems) {
      if (!item.salvage) {
        continue;
      }

      const key = item.salvage.id_nb;
      const existing = preview.get(key);
      if (!existing) {
        preview.set(key, {
          id_nb: item.salvage.id_nb,
          name: item.salvage.name,
          model: item.salvage.model,
          count: item.salvage.count,
        });
      } else {
        existing.count += item.salvage.count;
      }
    }

    return [...preview.values()].sort((a, b) => a.name.localeCompare(b.name));
  }, [unlockedSelectedItems]);

  const totalSellGold = useMemo(
    () =>
      unlockedSelectedItems.reduce((sum, item) => sum + (item.price || 0), 0),
    [unlockedSelectedItems],
  );

  const contextMenuPosition = useMemo(() => {
    if (!contextMenu) {
      return null;
    }

    const viewportWidth = window.innerWidth;
    const viewportHeight = window.innerHeight;
    const menuWidth = showActionsInMenu ? 302 : 280;
    const menuHeight = 280;

    return {
      left: Math.max(
        8,
        Math.min(contextMenu.x + 2, viewportWidth - menuWidth - 8),
      ),
      top: Math.max(
        8,
        Math.min(contextMenu.y + 2, viewportHeight - menuHeight - 8),
      ),
    };
  }, [contextMenu, showActionsInMenu]);

  const sortedItems = useMemo(() => {
    const next = [...inventoryItems];

    if (sortBy === "orderReceived") {
      return next;
    }

    if (sortBy === "bagSlot") {
      const bySlot = new Map<number, InventoryItem>();
      for (const item of inventoryItems) {
        if (
          item.slot != null &&
          item.slot >= FIRST_BACKPACK_SLOT &&
          item.slot <= LAST_BACKPACK_SLOT
        ) {
          bySlot.set(item.slot, item);
        }
      }

      const slots: InventoryItem[] = [];
      for (let slot = FIRST_BACKPACK_SLOT; slot <= LAST_BACKPACK_SLOT; slot++) {
        const item = bySlot.get(slot);
        slots.push(
          item ??
            ({
              objectId: `empty-slot-${slot}`,
              slot,
              isEmptySlot: true,
            } as InventoryItem),
        );
      }

      return slots;
    }

    next.sort((a, b) => compareInventoryItems(a, b, sortBy, sortDirection));

    return next;
  }, [inventoryItems, sortBy, sortDirection]);

  const bagMode = sortBy === "bagSlot";
  const isScrollable = layout.scrolls;
  // With the vault open in a non-bag sort there are no per-slot targets, so
  // drags between the inventory and vault resolve to a whole container and land
  // in its next free slot. Bag mode keeps its precise slot-level placement.
  const containerDropMode = vaultMode && !bagMode;
  // Future cross-container search view; when on, vault items keep their [V]
  // badge so mixed results stay distinguishable. Off for the normal vault view.
  const searchMode = false;

  const vaultSelectedIds = vaultSelectedIdsByTab[activeVaultTab];

  const sortedVaultItems = useMemo(() => {
    const range = activeSlotRange;
    if (!range) {
      return [];
    }

    const inRange = vaultItems.filter(
      (item) =>
        item.slot != null &&
        item.slot >= range.first &&
        item.slot <= range.last,
    );

    if (!bagMode) {
      if (sortBy === "orderReceived") {
        return inRange;
      }
      // Consignment listings sort by their listing price, not the item's base
      // value, so the sort matches the price shown for each row.
      if (sortBy === "price" && activeVaultConfig.type === "consignment") {
        const direction = sortDirection === "asc" ? 1 : -1;
        return [...inRange].sort(
          (a, b) => ((a.sellPrice || 0) - (b.sellPrice || 0)) * direction,
        );
      }
      return [...inRange].sort((a, b) =>
        compareInventoryItems(a, b, sortBy, sortDirection),
      );
    }

    const bySlot = new Map<number, InventoryItem>();
    for (const item of inRange) {
      if (item.slot != null) {
        bySlot.set(item.slot, item);
      }
    }

    const slots: InventoryItem[] = [];
    for (let slot = range.first; slot <= range.last; slot++) {
      const item = bySlot.get(slot);
      slots.push(
        item ??
          ({
            objectId: `vault-empty-slot-${slot}`,
            slot,
            isEmptySlot: true,
          } as InventoryItem),
      );
    }
    return slots;
  }, [
    vaultItems,
    activeSlotRange,
    bagMode,
    sortBy,
    sortDirection,
    activeVaultConfig.type,
  ]);

  const vaultSelectedItems = useMemo(
    () => vaultItems.filter((item) => vaultSelectedIds.includes(item.objectId)),
    [vaultItems, vaultSelectedIds],
  );

  // Empty destination slots in each group, used both to place moved items and
  // to know whether a bulk move fits.
  const emptyVaultSlots = useMemo(() => {
    const range = activeSlotRange;
    if (!range) {
      return [];
    }
    const occupied = new Set(
      vaultItems
        .filter(
          (item) =>
            item.slot != null &&
            item.slot >= range.first &&
            item.slot <= range.last,
        )
        .map((item) => item.slot),
    );
    const slots: number[] = [];
    for (let slot = range.first; slot <= range.last; slot++) {
      if (!occupied.has(slot)) {
        slots.push(slot);
      }
    }
    return slots;
  }, [vaultItems, activeSlotRange]);

  const emptyBackpackSlots = useMemo(() => {
    const occupied = new Set(
      inventoryItems
        .filter(
          (item) =>
            item.slot != null &&
            item.slot >= FIRST_BACKPACK_SLOT &&
            item.slot <= LAST_BACKPACK_SLOT,
        )
        .map((item) => item.slot),
    );
    const slots: number[] = [];
    for (let slot = FIRST_BACKPACK_SLOT; slot <= LAST_BACKPACK_SLOT; slot++) {
      if (!occupied.has(slot)) {
        slots.push(slot);
      }
    }
    return slots;
  }, [inventoryItems]);

  const searchResults = useMemo<SearchResultRow[]>(() => {
    const query = debouncedQuery.trim().toLowerCase();
    if (!query) {
      return [];
    }

    // Tag every item with the storage area it lives in.
    const tagged: { item: InventoryItem; source: SearchSource }[] = [];

    // No badge for the backpack — an absent badge implies the backpack.
    const backpackSource: SearchSource = {
      key: "backpack",
      label: "",
      title: "Backpack",
      order: 0,
    };
    for (const item of inventoryItems) {
      if (
        !item.isEmptySlot &&
        item.slot != null &&
        item.slot >= FIRST_BACKPACK_SLOT &&
        item.slot <= LAST_BACKPACK_SLOT
      ) {
        tagged.push({ item, source: backpackSource });
      }
    }

    const fixedVaults = [
      { type: "personal", label: "P", title: "Personal Vault", order: 1 },
      { type: "account1", label: "A1", title: "Account Vault 1", order: 2 },
      { type: "account2", label: "A2", title: "Account Vault 2", order: 3 },
    ];
    for (const vault of fixedVaults) {
      const items = itemsByType[vault.type];
      if (!items) {
        continue;
      }
      const source: SearchSource = {
        key: vault.type,
        label: vault.label,
        title: vault.title,
        order: vault.order,
      };
      for (const item of items) {
        if (!item.isEmptySlot) {
          tagged.push({ item, source });
        }
      }
    }

    if (allHouseVaults) {
      // Each house vault is its own badge, numbered by its (1-based) vault
      // index: H1, H2 … for personal-house vaults and G1, G2 … for guild-house
      // vaults, so items in different vaults stay distinct.
      for (const vault of allHouseVaults as any[]) {
        const houseNumber = vault?.houseNumber;
        const vaultIndex = vault?.vaultIndex;
        if (houseNumber == null || vaultIndex == null) {
          continue;
        }
        const isGuild = vault?.source === "guild";
        const number = vaultIndex + 1;
        const source: SearchSource = {
          key: `house-${houseNumber}-${vaultIndex}`,
          label: `${isGuild ? "G" : "H"}${number}`,
          title: `${isGuild ? "Guild" : "House"} Vault ${number} (house ${houseNumber})`,
          order: 4 + (isGuild ? 100 : 0) + vaultIndex,
        };
        for (const item of (vault?.items ?? []) as InventoryItem[]) {
          if (item && !item.isEmptySlot) {
            tagged.push({ item, source });
          }
        }
      }
    }

    if (allConsignmentMerchants) {
      // One consignment merchant per house: CM1, CM2 … for personal houses and
      // GCM1, GCM2 … for guild houses.
      let personalCount = 0;
      let guildCount = 0;
      for (const merchant of allConsignmentMerchants as any[]) {
        const houseNumber = merchant?.houseNumber;
        if (houseNumber == null) {
          continue;
        }
        const isGuild = merchant?.source === "guild";
        const number = isGuild ? ++guildCount : ++personalCount;
        const source: SearchSource = {
          key: `cm-${houseNumber}`,
          label: `${isGuild ? "GCM" : "CM"}${number}`,
          title: `${isGuild ? "Guild " : ""}Consignment Merchant (house ${houseNumber})`,
          order: 300 + (isGuild ? 100 : 0) + number,
        };
        for (const item of (merchant?.items ?? []) as InventoryItem[]) {
          if (item && !item.isEmptySlot) {
            tagged.push({ item, source });
          }
        }
      }
    }

    // Filter by name, then combine same-name/same-source items into one row.
    const groups = new Map<string, SearchResultRow>();
    for (const { item, source } of tagged) {
      const name = item.name ?? "";
      if (!name.toLowerCase().includes(query)) {
        continue;
      }
      const key = `${name}||${source.key}`;
      const existing = groups.get(key);
      const count = item.count || 1;
      if (existing) {
        existing.totalCount += count;
      } else {
        groups.set(key, {
          key,
          name,
          model: item.model,
          item,
          totalCount: count,
          source,
        });
      }
    }

    // Same name adjacent across sources; within a name, sources in order.
    return [...groups.values()].sort((a, b) => {
      const byName = a.name.localeCompare(b.name);
      return byName !== 0 ? byName : a.source.order - b.source.order;
    });
  }, [
    debouncedQuery,
    inventoryItems,
    itemsByType,
    allHouseVaults,
    allConsignmentMerchants,
  ]);

  // Split the flat results into column groups, filling each column to the
  // measured capacity before starting the next so column 1 fills before column
  // 2. Once every column is full the columns grow evenly and the list scrolls.
  const searchColumnGroups = useMemo(() => {
    const total = searchResults.length;
    if (total === 0) {
      return [] as SearchResultRow[][];
    }
    const capacity = searchRowsPerColumn ?? total;
    const columnsNeeded = Math.ceil(total / capacity);
    const perColumn =
      columnsNeeded <= searchColumns
        ? capacity
        : Math.ceil(total / searchColumns);
    const groups: SearchResultRow[][] = [];
    for (let i = 0; i < total; i += perColumn) {
      groups.push(searchResults.slice(i, i + perColumn));
    }
    return groups;
  }, [searchResults, searchRowsPerColumn, searchColumns]);

  // Measure how many result rows fit in a column's visible height.
  useEffect(() => {
    if (!searchOpen) {
      return;
    }
    const body = searchBodyRef.current;
    if (!body) {
      return;
    }
    const measure = () => {
      const rows = body.querySelectorAll<HTMLElement>("[data-search-row]");
      if (rows.length === 0) {
        return;
      }
      const firstRect = rows[0].getBoundingClientRect();
      // Distance between consecutive row tops includes the inter-row gap; using
      // the bare row height would overcount the rows that actually fit.
      const rowPitch =
        rows.length > 1
          ? rows[1].getBoundingClientRect().top - firstRect.top
          : firstRect.height;
      // clientHeight includes the container's padding, which isn't usable space.
      const style = getComputedStyle(body);
      const paddingY =
        parseFloat(style.paddingTop) + parseFloat(style.paddingBottom);
      const available = body.clientHeight - paddingY;
      if (rowPitch > 0 && available > 0) {
        setSearchRowsPerColumn(Math.max(1, Math.floor(available / rowPitch)));
      }
    };
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(body);
    return () => observer.disconnect();
  }, [searchOpen, searchColumns, searchResults.length]);

  // Total slots this vault holds and how many are currently in use.
  const vaultCapacity = activeSlotRange
    ? activeSlotRange.last - activeSlotRange.first + 1
    : 0;
  const vaultUsedCount = vaultCapacity - emptyVaultSlots.length;

  // House vaults and consignment merchants are shared storage, so locked items
  // never travel there; the private vaults accept them normally.
  const isSharedVaultActive = isTargetedVaultType(activeVaultConfig.type);
  const movableSelectedItems = isSharedVaultActive
    ? unlockedSelectedItems
    : selectedItems;

  const canMoveToVault =
    activeSlotRange != null &&
    movableSelectedItems.length > 0 &&
    movableSelectedItems.length <= emptyVaultSlots.length;

  const canMoveToInventory =
    vaultSelectedItems.length > 0 &&
    vaultSelectedItems.length <= emptyBackpackSlots.length;

  const isConsignmentActive = activeVaultConfig.type === "consignment";

  // Open the listing-price selector; its accept button runs `onAccept` with the
  // entered price in copper.
  const openPriceSelector = (
    title: string,
    onAccept: (price: number) => void,
  ) => {
    setPriceMoney(EMPTY_TRADE_MONEY);
    setPriceSelector({ title, onAccept });
  };

  const setPriceCurrency = (key: CurrencyKey, value: number) => {
    const clamped = Math.max(0, Math.min(value || 0, PRICE_CAPS[key]));
    setPriceMoney((previous) => ({ ...previous, [key]: clamped }));
  };

  const priceTotal = CURRENCIES.reduce(
    (sum, currency) =>
      sum + priceMoney[currency.key] * CURRENCY_VALUES[currency.key],
    0,
  );

  const toggleVaultMode = () => {
    setVaultMode((on) => !on);
  };

  const onToggleVaultItem = (item: InventoryItem) => {
    setVaultSelectedIdsByTab((previous) => {
      const current = previous[activeVaultTab];
      const next = current.includes(item.objectId)
        ? current.filter((id) => id !== item.objectId)
        : [...current, item.objectId];
      return { ...previous, [activeVaultTab]: next };
    });
  };

  const onClearVaultSelection = () => {
    setVaultSelectedIdsByTab((previous) => ({
      ...previous,
      [activeVaultTab]: [],
    }));
  };

  const onMoveSelectedToVault = async () => {
    if (!canMoveToVault || isMovingItems) {
      return;
    }
    // For the consignment merchant, listing needs a price: prompt once and give
    // every selected item the same price as it moves into a free CM slot.
    if (isConsignmentActive) {
      const targets = movableSelectedItems.map((item, index) => ({
        objectId: item.objectId,
        slot: emptyVaultSlots[index],
      }));
      openPriceSelector(`List ${targets.length} item(s)`, async (price) => {
        setIsMovingItems(true);
        try {
          for (const target of targets) {
            await addConsignmentMerchantItem(
              target.objectId,
              target.slot,
              price,
            );
          }
          setSelectedIds([]);
        } finally {
          setIsMovingItems(false);
        }
      });
      return;
    }
    setIsMovingItems(true);
    try {
      await moveItemFromInventory(
        movableSelectedItems.map((item, index) => ({
          objectId: item.objectId,
          slot: emptyVaultSlots[index],
          count: item.count,
        })),
      );
      setSelectedIds([]);
    } finally {
      setIsMovingItems(false);
    }
  };

  const onMoveSelectedToInventory = async () => {
    if (!canMoveToInventory || isMovingItems) {
      return;
    }
    setIsMovingItems(true);
    try {
      if (isConsignmentActive) {
        // Take each selected listing back to a specific free backpack slot.
        for (const [index, item] of vaultSelectedItems.entries()) {
          await removeConsignmentMerchantItem(
            item.objectId,
            emptyBackpackSlots[index],
          );
        }
      } else {
        await moveItemFromInventory(
          vaultSelectedItems.map((item, index) => ({
            objectId: item.objectId,
            slot: emptyBackpackSlots[index],
          })),
        );
      }
      onClearVaultSelection();
    } finally {
      setIsMovingItems(false);
    }
  };

  const onSetPrice = () => {
    if (vaultSelectedItems.length === 0 || isMovingItems) {
      return;
    }
    const objectIds = vaultSelectedItems.map((item) => item.objectId);
    openPriceSelector(
      `Set price on ${objectIds.length} item(s)`,
      async (price) => {
        setIsMovingItems(true);
        try {
          await setConsignmentMerchantPrice(objectIds, price);
          onClearVaultSelection();
        } finally {
          setIsMovingItems(false);
        }
      },
    );
  };

  // The maximal breakdown of everything the merchant holds, used by the "All"
  // button to fill each field at once.
  const withdrawMax = useMemo(
    () => breakdownMoney(consignmentMoney),
    [consignmentMoney],
  );

  const withdrawTotal = CURRENCIES.reduce(
    (sum, currency) =>
      sum + withdrawMoney[currency.key] * CURRENCY_VALUES[currency.key],
    0,
  );

  // The most of `key` that can still be withdrawn given what the other fields
  // already claim, bounded by the merchant's total. Coin types are fungible, so
  // there is no fixed per-currency cap — 1 platinum can be withdrawn as up to
  // 1000 gold — only the shared total the merchant holds constrains each field.
  const withdrawCurrencyMax = useCallback(
    (key: CurrencyKey) => {
      const otherTotal = CURRENCIES.reduce(
        (sum, currency) =>
          currency.key === key
            ? sum
            : sum + withdrawMoney[currency.key] * CURRENCY_VALUES[currency.key],
        0,
      );
      const remaining = Math.max(0, consignmentMoney - otherTotal);
      return Math.floor(remaining / CURRENCY_VALUES[key]);
    },
    [withdrawMoney, consignmentMoney],
  );

  const setWithdrawCurrency = (key: CurrencyKey, value: number) => {
    const clamped = Math.max(0, Math.min(value || 0, withdrawCurrencyMax(key)));
    setWithdrawMoney((previous) => ({ ...previous, [key]: clamped }));
  };

  const openWithdraw = () => {
    setWithdrawMoney(EMPTY_TRADE_MONEY);
    setShowWithdrawPopup(true);
  };

  const onWithdraw = async () => {
    if (withdrawTotal <= 0 || isWithdrawing) {
      return;
    }
    setIsWithdrawing(true);
    try {
      await withdrawConsignmentMerchantMoney(withdrawTotal);
      setShowWithdrawPopup(false);
      await refetchActiveVault();
    } finally {
      setIsWithdrawing(false);
    }
  };

  const frameWidth = vaultMode ? layout.windowWidth * 2 : layout.windowWidth;
  const windowHeight =
    layout.windowHeight +
    (showWeaponsTab ? WEAPONS_TAB_HEIGHT : 0) -
    (showActionBar ? 0 : ACTIONS_ROW_HEIGHT + ACTIONS_BOTTOM_TRIM);
  const invColumnWidth = layout.windowWidth - FRAME_BORDER_TOTAL;
  const vaultColumnWidth = layout.windowWidth;

  const scrollRef = useRef<HTMLDivElement | null>(null);
  // Per-bag clip fractions (0..1) for how much of the selected-bag image to
  // hide from the top/bottom, so a bag that is only partially scrolled into
  // view shows a partially "selected" icon that matches the visible items.
  const [bagClips, setBagClips] = useState<BagClip[]>([]);
  const visibleBagsRafRef = useRef<number | null>(null);

  const getBagMetrics = useCallback(() => {
    const container = scrollRef.current;
    if (!container) {
      return null;
    }
    const first = container.querySelector<HTMLElement>('[data-item-index="0"]');
    if (!first) {
      return null;
    }
    const second = container.querySelector<HTMLElement>(
      '[data-item-index="1"]',
    );
    const containerTop = container.getBoundingClientRect().top;
    // Actual offset of the first item from the scroll content top, accounting
    // for the container's padding so bag math isn't skewed by it.
    const firstOffset =
      first.getBoundingClientRect().top - containerTop + container.scrollTop;
    const rowHeight = second
      ? second.getBoundingClientRect().top - first.getBoundingClientRect().top
      : first.getBoundingClientRect().height;
    return {
      rowHeight,
      firstOffset,
      bagHeight: rowHeight * BAG_SIZE,
      scrollTop: container.scrollTop,
      clientHeight: container.clientHeight,
    };
  }, []);

  // While an item is being dragged, hovering a bag icon for a short delay
  // scrolls that bag into view so items can be dropped into bags that aren't
  // currently visible in compact layouts.
  const [isDraggingItem, setIsDraggingItem] = useState(false);
  const bagHoverTimerRef = useRef<number | null>(null);

  const clearBagHoverTimer = () => {
    if (bagHoverTimerRef.current != null) {
      window.clearTimeout(bagHoverTimerRef.current);
      bagHoverTimerRef.current = null;
    }
  };

  const scrollToBag = useCallback((bagIndex: number) => {
    const container = scrollRef.current;
    if (!container) {
      return;
    }
    const target = container.querySelector<HTMLElement>(
      `[data-item-index="${bagIndex * BAG_SIZE}"]`,
    );
    if (!target) {
      return;
    }
    const delta =
      target.getBoundingClientRect().top -
      container.getBoundingClientRect().top;
    container.scrollTo({
      top: container.scrollTop + delta,
      behavior: "smooth",
    });
  }, []);

  const updateVisibleBags = useCallback(() => {
    if (visibleBagsRafRef.current !== null) {
      return;
    }
    visibleBagsRafRef.current = requestAnimationFrame(() => {
      visibleBagsRafRef.current = null;
      if (!bagMode || !isScrollable) {
        setBagClips((previous) => (previous.length ? [] : previous));
        return;
      }
      const metrics = getBagMetrics();
      if (!metrics || metrics.rowHeight <= 0 || metrics.bagHeight <= 0) {
        return;
      }
      const viewTop = metrics.scrollTop;
      const viewBottom = metrics.scrollTop + metrics.clientHeight;
      // For each bag, measure how much of its pixel range is inside the viewport
      // and turn the clipped-off portions into top/bottom fractions. A bag fully
      // in view is fully selected; one scrolled halfway out shows a half icon.
      const clips: BagClip[] = [];
      for (let bag = 0; bag < BAG_COUNT; bag++) {
        const bagTop = metrics.firstOffset + bag * metrics.bagHeight;
        const bagBottom = bagTop + metrics.bagHeight;
        const visibleTop = Math.max(bagTop, viewTop);
        const visibleBottom = Math.min(bagBottom, viewBottom);
        const visibleFraction =
          Math.max(0, visibleBottom - visibleTop) / metrics.bagHeight;
        // Ignore a sub-pixel sliver so an edge bag doesn't flash a thin fill.
        if (visibleFraction <= 0.06) {
          clips.push({ top: 1, bottom: 0 });
          continue;
        }
        clips.push({
          top: (visibleTop - bagTop) / metrics.bagHeight,
          bottom: (bagBottom - visibleBottom) / metrics.bagHeight,
        });
      }
      setBagClips((previous) => {
        if (
          previous.length === clips.length &&
          previous.every(
            (clip, index) =>
              Math.abs(clip.top - clips[index].top) < 0.001 &&
              Math.abs(clip.bottom - clips[index].bottom) < 0.001,
          )
        ) {
          return previous;
        }
        return clips;
      });
    });
  }, [bagMode, isScrollable, getBagMetrics]);

  useEffect(
    () => () => {
      if (visibleBagsRafRef.current !== null) {
        cancelAnimationFrame(visibleBagsRafRef.current);
      }
    },
    [],
  );

  const toggleBagSelection = (bagIndex: number) => {
    const start = bagIndex * BAG_SIZE;
    const ids = sortedItems
      .slice(start, start + BAG_SIZE)
      .filter((item) => !item.isEmptySlot)
      .map((item) => item.objectId);
    if (ids.length === 0) {
      return;
    }
    const allSelected = ids.every((id) => selectedIds.includes(id));
    if (allSelected) {
      setSelectedIds((previous) => previous.filter((id) => !ids.includes(id)));
    } else {
      setSelectedIds((previous) => [...new Set([...previous, ...ids])]);
    }
  };

  const handleBagClick = (bagIndex: number) => {
    scrollToBag(bagIndex);
  };

  const handleBagDoubleClick = (bagIndex: number) => {
    toggleBagSelection(bagIndex);
  };

  const handleBagDragEnter = (bagIndex: number) => {
    if (!isDraggingItem) {
      return;
    }
    clearBagHoverTimer();
    bagHoverTimerRef.current = window.setTimeout(() => {
      scrollToBag(bagIndex);
    }, 250);
  };

  const handleBagDragLeave = () => {
    clearBagHoverTimer();
  };

  useEffect(() => clearBagHoverTimer, []);

  // Recompute which bags are in view after layout, sort or inventory changes.
  useEffect(() => {
    const frame = requestAnimationFrame(() => updateVisibleBags());
    return () => cancelAnimationFrame(frame);
  }, [updateVisibleBags, layoutMode, sortBy, inventoryItems]);

  // In bag mode, wheeling the scrollable layouts snaps one full bag at a time.
  useEffect(() => {
    const container = scrollRef.current;
    if (!container || !bagMode || !isScrollable) {
      return;
    }
    const onWheel = (event: WheelEvent) => {
      event.preventDefault();
      const metrics = getBagMetrics();
      if (!metrics || metrics.bagHeight <= 0) {
        return;
      }
      const direction = event.deltaY > 0 ? 1 : -1;
      const wheelSteps = Math.max(
        1,
        Math.min(8, Math.round(Math.abs(event.deltaY) / 120)),
      );
      const currentBag = Math.round(metrics.scrollTop / metrics.bagHeight);
      const target = Math.max(
        0,
        Math.min(BAG_COUNT - 1, currentBag + direction * wheelSteps),
      );
      scrollToBag(target);
    };
    container.addEventListener("wheel", onWheel, { passive: false });
    return () => container.removeEventListener("wheel", onWheel);
  }, [bagMode, isScrollable, getBagMetrics, scrollToBag]);

  const tradeMoneyTotal = useMemo(
    () =>
      CURRENCIES.reduce(
        (sum, currency) =>
          sum + tradeMoney[currency.key] * CURRENCY_VALUES[currency.key],
        0,
      ),
    [tradeMoney],
  );

  // The most of `key` that can still be traded given what the other fields
  // already claim, bounded by the player's total money. Coin types are
  // fungible, so there is no fixed per-currency cap — 1 platinum can be traded
  // as up to 1000 gold — only the shared total the player holds constrains each
  // field.
  const tradeCurrencyMax = useCallback(
    (key: CurrencyKey) => {
      const otherTotal = CURRENCIES.reduce(
        (sum, currency) =>
          currency.key === key
            ? sum
            : sum + tradeMoney[currency.key] * CURRENCY_VALUES[currency.key],
        0,
      );
      const remaining = Math.max(
        0,
        (playerInfo?.playerMoney || 0) - otherTotal,
      );
      return Math.floor(remaining / CURRENCY_VALUES[key]);
    },
    [tradeMoney, playerInfo?.playerMoney],
  );

  const setTradeCurrency = (key: CurrencyKey, value: number) => {
    const clamped = Math.max(0, Math.min(value || 0, tradeCurrencyMax(key)));
    setTradeMoney((previous) => ({ ...previous, [key]: clamped }));
  };

  const closeMenus = () => {
    setContextMenu(null);
    setActionsMenuOpen(false);
    setSortSubmenuOpen(false);
    setLayoutSubmenuOpen(false);
    setShowMoneyPopup(false);
  };

  useEffect(() => {
    const onWindowClick = () => {
      closeMenus();
    };
    window.addEventListener("click", onWindowClick);
    window.addEventListener("scroll", onWindowClick);
    window.addEventListener("resize", onWindowClick);
    return () => {
      window.removeEventListener("click", onWindowClick);
      window.removeEventListener("scroll", onWindowClick);
      window.removeEventListener("resize", onWindowClick);
    };
  }, []);

  useEffect(() => {
    if (salvagingIds.length === 0) {
      return;
    }

    const existingIds = new Set(inventoryItems.map((item) => item.objectId));
    setSalvagingIds((previous) =>
      previous.filter((objectId) => existingIds.has(objectId)),
    );
  }, [inventoryItems, salvagingIds.length]);

  useEffect(() => {
    if (salvagingIds.length === 0) {
      return;
    }

    const timeout = window.setTimeout(() => {
      setSalvagingIds([]);
    }, 20000);

    return () => {
      window.clearTimeout(timeout);
    };
  }, [salvagingIds]);

  useEffect(() => {
    if (!sellReward) {
      return;
    }

    const rewardId = sellReward.id;

    const activateTimeout = window.setTimeout(() => {
      setSellReward((previous) =>
        previous && previous.id === rewardId && !previous.active
          ? { ...previous, active: true }
          : previous,
      );
    }, 30);

    const clearTimeoutId = window.setTimeout(() => {
      setSellReward((previous) =>
        previous && previous.id === rewardId ? null : previous,
      );
    }, 3000);

    return () => {
      window.clearTimeout(activateTimeout);
      window.clearTimeout(clearTimeoutId);
    };
  }, [sellReward?.id]);

  useEffect(() => {
    if (!sellError) {
      return;
    }

    const clearTimeoutId = window.setTimeout(() => {
      setSellError((previous) =>
        previous && previous.id === sellError.id ? null : previous,
      );
    }, 3000);

    return () => {
      window.clearTimeout(clearTimeoutId);
    };
  }, [sellError]);

  const onToggleItem = (item: InventoryItem) => {
    setSelectedIds((previous) => {
      if (previous.includes(item.objectId)) {
        return previous.filter((id) => id !== item.objectId);
      }
      return [...previous, item.objectId];
    });
  };

  const onSelectAll = () => {
    setSelectedIds(sortedItems.map((item) => item.objectId));
  };

  const onSelectAllHammers = () => {
    setSelectedIds(
      sortedItems
        .filter((item) => item.name.toLowerCase().includes("hammer"))
        .map((item) => item.objectId),
    );
  };

  const onSelectByName = (name: string) => {
    const idsByName = sortedItems
      .filter((item) => item.name === name)
      .map((item) => item.objectId);
    setSelectedIds((previous) => [...new Set([...previous, ...idsByName])]);
  };

  const onClearSelection = () => {
    setSelectedIds([]);
  };

  const onBulkSalvage = async () => {
    if (salvageableSelectedIds.length === 0 || isSalvaging) {
      return;
    }

    setIsSalvaging(true);
    setSalvagingIds(salvageableSelectedIds);
    try {
      const result = await salvageItems(salvageableSelectedIds);
      if (Array.isArray(result?.objectIds)) {
        setSalvagingIds(result.objectIds);
      }
      setSelectedIds([]);
    } finally {
      setIsSalvaging(false);
    }
  };

  // The server salvages the batch over time, so while items are still queued the
  // salvage button turns into a cancel button that stops the rest.
  const onCancelSalvage = async () => {
    if (isCancellingSalvage) {
      return;
    }

    setIsCancellingSalvage(true);
    try {
      await cancelSalvage();
      setSalvagingIds([]);
    } finally {
      setIsCancellingSalvage(false);
    }
  };

  const onCondenseItems = async () => {
    if (isCondensingItems) {
      return;
    }

    setIsCondensingItems(true);
    try {
      await sortInventory();
      setSelectedIds([]);
    } finally {
      setIsCondensingItems(false);
    }
  };

  // Flip the lock on every selected item; the server toggles each one, so a
  // mixed selection ends up inverted rather than uniformly locked.
  const onToggleLock = async () => {
    if (selectedIds.length === 0 || isTogglingLock) {
      return;
    }

    // Items that just became locked are dropped from the selection, since most
    // follow-up actions can't apply to them. Ones that became unlocked stay
    // selected so they can be acted on right away.
    const nowLockedIds = new Set(unlockedSelectedIds);

    setIsTogglingLock(true);
    try {
      await toggleItemLock(selectedIds);
      setSelectedIds((previous) =>
        previous.filter((id) => !nowLockedIds.has(id)),
      );
    } finally {
      setIsTogglingLock(false);
    }
  };

  const onSellSelectedItems = async () => {
    if (unlockedSelectedIds.length === 0 || isSellingItems) {
      return false;
    }

    setIsSellingItems(true);
    try {
      const response = await sellItems(unlockedSelectedIds);
      if (!response?.success) {
        const errorMessage = response?.error || "Failed to sell items.";
        setSellError({
          id: Date.now(),
          message: errorMessage,
        });
        return false;
      }

      setSellError(null);
      setSelectedIds([]);
      const soldCount = response.soldCount || 0;
      const totalReceivedValue = Number(response.totalReceived || 0);
      const totalReceived = response.totalReceivedString || "0 copper";
      if (totalReceivedValue > 0) {
        setSellReward({
          id: Date.now(),
          amount: totalReceivedValue,
          active: false,
        });
      }
      return true;
    } finally {
      setIsSellingItems(false);
    }
  };

  const onEquipItem = async (
    item: InventoryItem,
    slot?: number,
    count?: number,
  ) => {
    if (isEquipping) {
      return;
    }

    setIsEquipping(true);
    try {
      // A drop onto a specific weapon slot is a move to that exact slot — the
      // server validates the destination, so a left-hand-capable weapon can
      // land in either hand and a poison lands on the equipped weapon. The
      // equip endpoint instead resolves the item's natural slot itself, so
      // it's only used when no slot was chosen (double-click / shift-right-
      // click).
      if (slot != null) {
        await moveItemFromInventory([{ objectId: item.objectId, slot, count }]);
      } else {
        await equipItem(item.objectId);
      }
      setSelectedIds([]);
      if (showWeaponsTab || compareTooltips) {
        await refetchGear();
      }
    } finally {
      setIsEquipping(false);
    }
  };

  // There is no unequip endpoint: moving an equipped item into a free backpack
  // slot is what takes it off, so this reuses the same move the equip drop does.
  const onUnequipItem = async (item: InventoryItem, targetSlot?: number) => {
    const slot = targetSlot ?? emptyBackpackSlots[0];
    if (slot == null) {
      return;
    }
    await onEquipItem(item, slot);
  };

  // Double-clicking a weapon cell draws that set. The highlight follows the
  // server's ActiveWeaponSlotUpdated event, which this switch raises like any
  // other, so nothing here has to apply the response.
  const onSwitchWeaponSlot = async (slot: eInventorySlot) => {
    const weaponSet = WEAPON_SET_BY_SLOT[slot];
    if (weaponSet == null || isSwitchingWeaponSlot) {
      return;
    }

    setIsSwitchingWeaponSlot(true);
    try {
      await switchWeaponSlot(weaponSet);
    } finally {
      setIsSwitchingWeaponSlot(false);
    }
  };

  // Dragging an equipped item out of the weapon row drops it into an empty
  // backpack slot. Only the Bag Slot sort renders those empty slots, so the
  // gesture is limited to it.
  const handleUnequipMouseDown = (
    event: React.MouseEvent,
    item: InventoryItem,
  ) => {
    if (!bagMode || event.button !== 0 || event.shiftKey) {
      return;
    }

    const startX = event.clientX;
    const startY = event.clientY;
    unequipDraggedRef.current = false;

    const dropSlotAtPoint = (x: number, y: number) => {
      const slot = getSlotAtPoint(x, y);
      return slot != null && emptyBackpackSlots.includes(slot) ? slot : null;
    };

    const onMove = (moveEvent: globalThis.MouseEvent) => {
      const dx = moveEvent.clientX - startX;
      const dy = moveEvent.clientY - startY;
      if (!unequipDraggedRef.current && Math.hypot(dx, dy) < DRAG_THRESHOLD) {
        return;
      }
      if (!unequipDraggedRef.current) {
        setIsDraggingItem(true);
      }
      unequipDraggedRef.current = true;
      setUnequipDrag({ item, x: moveEvent.clientX, y: moveEvent.clientY });
      setDropTargetSlot(dropSlotAtPoint(moveEvent.clientX, moveEvent.clientY));
    };

    const onUp = (upEvent: globalThis.MouseEvent) => {
      window.removeEventListener("mousemove", onMove);
      window.removeEventListener("mouseup", onUp);
      if (!unequipDraggedRef.current) {
        return;
      }
      setUnequipDrag(null);
      setIsDraggingItem(false);
      clearBagHoverTimer();
      setDropTargetSlot(null);
      const slot = dropSlotAtPoint(upEvent.clientX, upEvent.clientY);
      if (slot != null) {
        void onUnequipItem(item, slot);
      }
    };

    window.addEventListener("mousemove", onMove);
    window.addEventListener("mouseup", onUp);
  };

  const onUseItem = async (item: InventoryItem) => {
    if (isUsingItem) {
      return;
    }

    setIsUsingItem(true);
    try {
      await useItem(item.objectId);
      setSelectedIds([]);
    } finally {
      setIsUsingItem(false);
    }
  };

  const onRepairItem = async (item: InventoryItem) => {
    if (isRepairingItem) {
      return;
    }

    setIsRepairingItem(true);
    try {
      await repairItem(item.objectId);
      setSelectedIds([]);
    } finally {
      setIsRepairingItem(false);
    }
  };

  const onSelfCraftItem = async (item: InventoryItem) => {
    if (isSelfCraftingItem) {
      return;
    }

    setIsSelfCraftingItem(true);
    try {
      await selfCraftItem(item.objectId);
      setSelectedIds([]);
    } finally {
      setIsSelfCraftingItem(false);
    }
  };

  const onDelveItem = async (item: InventoryItem) => {
    if (isDelvingItem) {
      return;
    }

    // Offer the whole selection to the Template Builder — it only acts on this
    // while the user has its import toggle switched on.
    emitInventoryItemsDelved(selectedItems.length > 0 ? selectedItems : [item]);

    setIsDelvingItem(true);
    try {
      await delveItemFromInventory(item.objectId);
    } finally {
      setIsDelvingItem(false);
    }
  };

  const onDropItem = async () => {
    if (unlockedSelectedIds.length === 0 || isDroppingItem) {
      return;
    }

    setIsDroppingItem(true);
    try {
      await dropItem(unlockedSelectedIds);
      setSelectedIds([]);
    } finally {
      setIsDroppingItem(false);
    }
  };

  const onDestroyItem = async () => {
    if (unlockedSelectedIds.length === 0 || isDestroyingItem) {
      return;
    }

    setIsDestroyingItem(true);
    try {
      await destroyItem(unlockedSelectedIds);
      setSelectedIds([]);
    } finally {
      setIsDestroyingItem(false);
    }
  };

  // Which container ("inventory" / active "vault") a slot number belongs to.
  const containerOfSlot = (slot?: number | null): string | null => {
    if (slot == null) {
      return null;
    }
    if (slot >= FIRST_BACKPACK_SLOT && slot <= LAST_BACKPACK_SLOT) {
      return "inventory";
    }
    const range = activeSlotRange;
    if (range && slot >= range.first && slot <= range.last) {
      return "vault";
    }
    return null;
  };

  const onMoveItem = async (
    item: InventoryItem,
    targetSlot: number | null,
    count?: number,
    dropContainer?: string | null,
  ) => {
    // A locked item can't be dragged into shared storage either.
    if (item.isLocked && isSharedVaultActive) {
      const destination =
        dropContainer ??
        (targetSlot != null ? containerOfSlot(targetSlot) : null);
      if (destination === "vault") {
        return;
      }
    }

    // The consignment merchant uses its own listing endpoints whenever the move
    // touches the CM side; inventory-only reorders fall through to the generic
    // path below.
    if (isConsignmentActive) {
      const source = containerOfSlot(item.slot);
      let dest: string | null = null;
      let destSlot: number | null = null;
      if (dropContainer) {
        dest = dropContainer;
      } else if (targetSlot != null) {
        dest = containerOfSlot(targetSlot);
        destSlot = targetSlot;
      }

      if (source === "vault" || dest === "vault") {
        if (source === "inventory" && dest === "vault") {
          const slot = destSlot ?? emptyVaultSlots[0];
          if (slot == null) {
            return;
          }
          openPriceSelector(`List "${item.name}"`, (price) => {
            void addConsignmentMerchantItem(item.objectId, slot, price);
          });
          return;
        }
        if (source === "vault" && dest === "inventory") {
          void removeConsignmentMerchantItem(
            item.objectId,
            destSlot ?? undefined,
          );
          return;
        }
        if (source === "vault" && dest === "vault") {
          if (destSlot != null && destSlot !== item.slot) {
            void moveConsignmentMerchantItem(item.objectId, destSlot);
          }
          return;
        }
        return;
      }
    }

    // Bag-slot mode drops onto an exact slot under the cursor. Slot numbers are
    // globally unique, so this already works within a container and across the
    // inventory/vault boundary.
    if (!dropContainer) {
      if (targetSlot == null || targetSlot === item.slot) {
        return;
      }
      await moveItemFromInventory([
        { objectId: item.objectId, slot: targetSlot, count },
      ]);
      return;
    }

    // Container drop (non-bag sort with the vault open): the destination shows
    // no per-slot targets, so place the item in the next free slot of that side
    // and hand the server a concrete slot — it needs no notion of the sort.
    if (dropContainer === containerOfSlot(item.slot)) {
      return;
    }
    const freeSlots =
      dropContainer === "vault" ? emptyVaultSlots : emptyBackpackSlots;
    const slot = freeSlots[0];
    if (slot == null) {
      return;
    }
    await moveItemFromInventory([{ objectId: item.objectId, slot, count }]);
  };

  const onRowContextMenu = (event: React.MouseEvent, item: InventoryItem) => {
    event.preventDefault();
    event.stopPropagation();
    if (event.shiftKey) {
      closeMenus();
      void onEquipItem(item);
      return;
    }
    if (!selectedIds.includes(item.objectId)) {
      setSelectedIds((previous) => [...new Set([...previous, item.objectId])]);
    }
    setActionsMenuOpen(false);
    setSortSubmenuOpen(false);
    setLayoutSubmenuOpen(false);
    setContextMenu({
      x: event.clientX,
      y: event.clientY,
      item,
    });
  };

  const renderSalvagePreview = () => (
    <>
      <div className="px-3 py-1 text-xs text-neutral-300">Salvage gains</div>
      {salvagePreviewItems.length === 0 && (
        <div className="px-3 py-1 text-xs text-neutral-500">
          No salvage materials.
        </div>
      )}
      {salvagePreviewItems.length > 0 && (
        <div className="max-h-[120px] overflow-y-auto px-1 pb-1">
          {salvagePreviewItems.map((material) => (
            <div
              key={material.id_nb}
              className="flex items-center gap-2 px-2 py-1 text-xs text-neutral-100 rounded hover:bg-neutral-900"
            >
              <div
                className="w-[16px] h-[16px] rounded"
                style={{
                  background: getItemImageUrl2(
                    material.model,
                    0.5,
                    iconVersion,
                  ),
                }}
              ></div>
              <div className="min-w-0 flex-1 truncate text-left">
                {material.name}
              </div>
              <div className="text-neutral-300">x{material.count}</div>
            </div>
          ))}
        </div>
      )}
    </>
  );

  const renderCompactInventoryAction = (itemClass = MENU_ITEM_CLASS) => (
    <button
      className={`${itemClass} text-neutral-100`}
      disabled={isCondensingItems}
      onClick={async () => {
        await onCondenseItems();
        closeMenus();
      }}
    >
      Compact Inventory
    </button>
  );

  // While the server is working through a salvage batch the entry cancels the
  // rest instead, mirroring the action row's swap.
  const renderSalvageAction = (itemClass = MENU_ITEM_CLASS) =>
    salvagingIds.length > 0 ? (
      <button
        className={`${itemClass} text-neutral-100`}
        disabled={isCancellingSalvage}
        onClick={async () => {
          await onCancelSalvage();
          closeMenus();
        }}
      >
        Cancel salvage
      </button>
    ) : (
      <button
        className={`${itemClass} text-neutral-100`}
        disabled={salvageableSelectedIds.length === 0 || isSalvaging}
        onClick={async () => {
          await onBulkSalvage();
          closeMenus();
        }}
      >
        Salvage selected ({salvageableSelectedIds.length})
      </button>
    );

  const renderSelectionActions = (includePreview: boolean) => (
    <>
      {includePreview && (
        <>
          {renderSalvagePreview()}
          <div className="my-1 border-t border-neutral-700"></div>
        </>
      )}

      {renderSalvageAction()}

      <div className="my-1 border-t border-neutral-700"></div>
      <button
        className={`w-full text-left px-3 py-1 text-sm rounded disabled:opacity-40 flex justify-between items-center ${
          sellError
            ? "bg-red-950/70 text-red-200"
            : "text-neutral-100 hover:bg-neutral-800 hover:text-yellow-400"
        }`}
        disabled={
          unlockedSelectedIds.length === 0 || isSellingItems || !!sellError
        }
        onClick={async () => {
          const soldSuccessfully = await onSellSelectedItems();
          if (soldSuccessfully) {
            closeMenus();
          }
        }}
      >
        {sellError ? (
          <div className="w-full truncate text-left text-red-500 text-xs font-semibold">
            {sellError.message}
          </div>
        ) : (
          <>
            <div>
              {isSellingItems
                ? "Selling items..."
                : `Sell selected (${unlockedSelectedIds.length})`}
            </div>
            <DAoCGold price={totalSellGold} />
          </>
        )}
      </button>
    </>
  );

  // Everything the bottom action row offers, laid out in two columns for the
  // context menu. Single-item actions run against the row that was right-
  // clicked; the rest act on the whole selection.
  const renderFullActions = (primaryItem: InventoryItem) => {
    const canCraftOrRepair =
      primaryItem.object_type >= 2 && primaryItem.object_type <= 45;

    const runOn = async (action: () => Promise<void>) => {
      await action();
      closeMenus();
    };

    return (
      // Content-sized columns so nothing but the 4px gap sits between them, and
      // minmax(0, …) so a long row truncates instead of pushing the menu wider
      // than the Compact layout's window.
      <div className="grid grid-cols-[minmax(0,max-content)_minmax(0,max-content)] gap-x-1">
        <div className="flex flex-col">
          <button
            className={`${GRID_MENU_ITEM_CLASS} text-neutral-100`}
            disabled={isDelvingItem}
            onClick={() => void runOn(() => onDelveItem(primaryItem))}
          >
            Delve
          </button>
          <button
            className={`${GRID_MENU_ITEM_CLASS} text-neutral-100`}
            disabled={isUsingItem || !primaryItem.chargeType}
            onClick={() => void runOn(() => onUseItem(primaryItem))}
          >
            Use
          </button>
          <button
            className={`${GRID_MENU_ITEM_CLASS} text-neutral-100`}
            disabled={isRepairingItem || !canCraftOrRepair}
            onClick={() => void runOn(() => onRepairItem(primaryItem))}
          >
            Repair
          </button>
          <button
            className={`${GRID_MENU_ITEM_CLASS} text-neutral-100`}
            disabled={isSelfCraftingItem || !canCraftOrRepair}
            onClick={() => void runOn(() => onSelfCraftItem(primaryItem))}
          >
            Self Craft
          </button>
          {renderCompactInventoryAction(GRID_MENU_ITEM_CLASS)}
          <button
            className={`${GRID_MENU_ITEM_CLASS} text-neutral-100`}
            disabled={selectedIds.length === 0 || isTogglingLock}
            title="Locked items can't be sold, dropped, destroyed, traded, salvaged or moved into shared storage."
            onClick={() => void runOn(onToggleLock)}
          >
            <span className="block">Lock/Unlock</span>
            <span className="block pl-3">selected ({selectedIds.length})</span>
          </button>
        </div>

        <div className="flex min-w-0 flex-col">
          <button
            className={`${GRID_MENU_ITEM_CLASS} text-neutral-100`}
            disabled={unlockedSelectedIds.length === 0 || isDroppingItem}
            onClick={() => void runOn(onDropItem)}
          >
            Drop selected ({unlockedSelectedIds.length})
          </button>
          <button
            className={`${GRID_MENU_ITEM_CLASS} text-red-400`}
            disabled={unlockedSelectedIds.length === 0 || isDestroyingItem}
            onClick={() => void runOn(onDestroyItem)}
          >
            Destroy ({unlockedSelectedIds.length})
          </button>
          <button
            className={`${GRID_MENU_ITEM_CLASS} ${
              sellError ? "bg-red-950/70 text-red-200" : "text-neutral-100"
            }`}
            disabled={
              unlockedSelectedIds.length === 0 || isSellingItems || !!sellError
            }
            onClick={async () => {
              const soldSuccessfully = await onSellSelectedItems();
              if (soldSuccessfully) {
                closeMenus();
              }
            }}
          >
            {sellError ? (
              <span className="block truncate text-xs font-semibold text-red-500">
                {sellError.message}
              </span>
            ) : isSellingItems ? (
              "Selling items..."
            ) : (
              `Sell selected (${unlockedSelectedIds.length})`
            )}
          </button>
          {/* Indented to line up with the Lock/Unlock entry's second line:
              the button's own px-2 plus the same pl-3 step. */}
          <div className="pb-1 pl-5 pr-2">
            <DAoCGold price={totalSellGold} small />
          </div>
          {renderSalvageAction(GRID_MENU_ITEM_CLASS)}
          {renderSalvagePreview()}
        </div>
      </div>
    );
  };

  // Search and Vault sit in the top-left corner of the controls row when the
  // weapon slots are shown and inline with the other two when they aren't, so
  // both arrangements share the same buttons.
  const searchButton = (
    <BTTooltip tooltip="Search all inventory and vaults">
      <button
        aria-label="Search all inventory and vaults"
        className="settings-icon-button"
        onClick={openSearch}
      >
        <img
          src="/client/magnifying_glass.webp"
          alt="Search"
          className="h-[16px] w-auto"
        />
      </button>
    </BTTooltip>
  );

  const vaultButton = (
    <BTTooltip tooltip="Toggle Vault view">
      <button
        className={`settings-icon-button text-sm font-semibold ${
          vaultMode ? "text-yellow-400" : "text-neutral-300"
        }`}
        onClick={toggleVaultMode}
      >
        V
      </button>
    </BTTooltip>
  );

  return (
    <>
      {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
      <BTUIWindow
        width={frameWidth}
        height={windowHeight}
        parentSizes={frameWidth * 10000 + windowHeight}
        type={WindowType.Inventory}
        containerClassName=""
        showCornerIcons
      >
        <div className="ysabeau w-full">
          <div
            className="text-sm relative nine-slice-frame select-none text-white flex flex-row"
            style={
              {
                width: frameWidth,
                height: windowHeight,
                "--nine-slice-border": `${FRAME_BORDER}px`,
              } as CSSProperties
            }
          >
            <div
              className="relative flex min-h-0 flex-col"
              style={{ width: invColumnWidth }}
            >
              {/* Controls row, pulled up into the frame's top border so it sits
                  nearly flush with the window top. Without the weapon slots
                  it's the four icon buttons on their own, centered; with them,
                  the buttons flank the slots in stacked pairs. The two states
                  differ in flow height (-16 + 28 vs -16 + 60) by exactly
                  WEAPONS_TAB_HEIGHT. */}
              <div className="relative z-40 -mt-4 flex items-center justify-center gap-[2px]">
                {showWeaponsTab && (
                  <div className="flex h-[60px] flex-col justify-between">
                    {searchButton}
                    {vaultButton}
                  </div>
                )}
                {showWeaponsTab && (
                  <div className="flex h-[60px] select-none">
                    {weaponTabSlots.map(({ slot, placeholderModel }) => {
                      const item = gear[slot] ?? null;
                      const isEquipTarget = dropTargetEquipSlot === slot;
                      const isUnequipSource =
                        item != null &&
                        unequipDrag?.item.objectId === item.objectId;
                      const isActiveSet = activeWeaponTabSlots.has(slot);
                      const cell = (
                        <div
                          data-equip-slot={slot}
                          onMouseDown={(event) => {
                            if (item) {
                              handleUnequipMouseDown(event, item);
                            }
                          }}
                          onDoubleClick={() => {
                            if (unequipDraggedRef.current) {
                              return;
                            }
                            void onSwitchWeaponSlot(slot);
                          }}
                          onContextMenu={(event) => {
                            if (!item || !event.shiftKey) {
                              return;
                            }
                            event.preventDefault();
                            event.stopPropagation();
                            void onUnequipItem(item);
                          }}
                          className={`group flex h-full flex-col items-center justify-start overflow-hidden border bg-neutral-950/80 pt-1 transition-all hover:bg-neutral-800/60 ${
                            isEquipTarget
                              ? "border-yellow-400/70 ring-1 ring-yellow-400/60"
                              : isActiveSet
                                ? "border-yellow-500/80 shadow-[inset_0_0_10px_rgba(234,179,8,0.18)]"
                                : "border-neutral-700/50 hover:border-[rgb(112,88,55)]"
                          } ${item && bagMode ? "cursor-grab" : ""} ${
                            isUnequipSource ? "opacity-40" : ""
                          }`}
                        >
                          <div className="relative flex h-9 w-9 flex-shrink-0 items-center justify-center overflow-hidden">
                            <div
                              className={`h-9 w-9${item ? "" : " opacity-25 grayscale group-hover:opacity-40 transition-opacity"}`}
                              style={{
                                background: getItemImageUrl2(
                                  item ? item.model : placeholderModel,
                                  1.125,
                                  iconVersion,
                                ),
                                backgroundRepeat: "no-repeat",
                              }}
                            />
                          </div>
                          <div
                            className={`w-full truncate px-0.5 text-center text-[11px] leading-none transition-colors group-hover:text-white ${
                              isActiveSet
                                ? "text-yellow-300"
                                : "text-neutral-300"
                            }`}
                          >
                            {WEAPON_SLOT_LABELS[slot]}
                          </div>
                        </div>
                      );
                      return (
                        <div key={slot} className="h-full w-[52px] shrink-0">
                          {item ? (
                            <OverlayItemTooltip
                              item={item}
                              playerLevel={playerInfo?.level || 1}
                              placement="bottom"
                              showIcon={false}
                            >
                              {cell}
                            </OverlayItemTooltip>
                          ) : (
                            cell
                          )}
                        </div>
                      );
                    })}
                  </div>
                )}
                {/* Column-reverse so the DOM keeps Layout before Settings while
                    the stacked form shows Settings on top. */}
                <div
                  className={
                    showWeaponsTab
                      ? "flex h-[60px] flex-col-reverse justify-between"
                      : "flex h-[28px] items-center gap-2.5"
                  }
                >
                  {!showWeaponsTab && searchButton}
                  {!showWeaponsTab && vaultButton}
                  <BTTooltip tooltip="Toggle Layout">
                    <button
                      aria-label="Toggle Layout"
                      className="settings-icon-button"
                      onClick={() => {
                        const currentIndex =
                          INVENTORY_LAYOUT_ORDER.indexOf(layoutMode);
                        const nextMode =
                          INVENTORY_LAYOUT_ORDER[
                            (currentIndex + 1) % INVENTORY_LAYOUT_ORDER.length
                          ];
                        setLayoutMode(nextMode);
                      }}
                    >
                      <img
                        src="/client/ui/toggle_layout.webp"
                        alt="Toggle Layout"
                        className="h-[16px] w-auto"
                      />
                    </button>
                  </BTTooltip>
                  {/* Not a positioning context, so the menu below anchors to
                      the controls row and stays inside the window wherever the
                      button itself lands. */}
                  <div onClick={(event) => event.stopPropagation()}>
                    <BTTooltip tooltip="Actions and Settings">
                      <button
                        aria-label="Actions and Settings"
                        className="settings-icon-button"
                        onClick={() => {
                          setActionsMenuOpen((open) => !open);
                          setSortSubmenuOpen(false);
                          setLayoutSubmenuOpen(false);
                        }}
                      >
                        <svg
                          xmlns="http://www.w3.org/2000/svg"
                          fill="none"
                          viewBox="0 0 24 24"
                          strokeWidth={1.5}
                          stroke="currentColor"
                          className="size-3.5 text-[#9c9590]"
                        >
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="M9.594 3.94c.09-.542.56-.94 1.11-.94h2.593c.55 0 1.02.398 1.11.94l.213 1.281c.063.374.313.686.652.855.08.04.159.083.237.127.325.183.72.2 1.04.006l1.102-.661a1.125 1.125 0 0 1 1.45.262l1.296 2.244c.25.433.162.982-.21 1.316l-.966.87c-.28.252-.395.638-.335 1.01a6.806 6.806 0 0 1 0 1.5c-.06.372.055.758.335 1.01l.966.87c.372.334.46.883.21 1.316l-1.296 2.244a1.125 1.125 0 0 1-1.45.262l-1.102-.661c-.32-.194-.715-.177-1.04.006a6.5 6.5 0 0 1-.237.127c-.339.169-.589.481-.652.855l-.213 1.281c-.09.542-.56.94-1.11.94h-2.594c-.55 0-1.019-.398-1.11-.94l-.213-1.281c-.063-.374-.313-.686-.652-.855a6.5 6.5 0 0 1-.237-.127c-.325-.183-.72-.2-1.04-.006l-1.102.661a1.125 1.125 0 0 1-1.45-.262l-1.296-2.244a1.125 1.125 0 0 1 .21-1.316l.966-.87c.28-.252.395-.638.335-1.01a6.806 6.806 0 0 1 0-1.5c.06-.372-.055-.758-.335-1.01l-.966-.87a1.125 1.125 0 0 1-.21-1.316L4.9 5.81a1.125 1.125 0 0 1 1.45-.262l1.102.661c.32.194.715.177 1.04-.006.078-.044.157-.087.237-.127.339-.169.589-.481.652-.855l.213-1.281Z"
                          />
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z"
                          />
                        </svg>
                      </button>
                    </BTTooltip>

                    {actionsMenuOpen && (
                      <div className="absolute right-0 top-[30px] z-[9999] min-w-[280px] rounded-md border border-neutral-700 bg-neutral-950/95 shadow-[0_8px_20px_rgba(0,0,0,0.45)] p-1 text-left text-neutral-100">
                        <div className="relative">
                          <button
                            className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 hover:text-yellow-400 rounded flex justify-between items-center"
                            onClick={() => {
                              setSortSubmenuOpen((open) => !open);
                              setLayoutSubmenuOpen(false);
                            }}
                          >
                            <span>Sort By</span>
                            <span>{sortSubmenuOpen ? "-" : ">"}</span>
                          </button>

                          {sortSubmenuOpen && (
                            <div className="ml-2 mt-1 rounded border border-neutral-700 bg-neutral-950/95 p-1 text-neutral-100">
                              {(
                                [
                                  {
                                    label: "Bag Slot",
                                    key: "bagSlot",
                                    direction: "asc",
                                  },
                                  {
                                    label: "Order Received",
                                    key: "orderReceived",
                                    direction: "asc",
                                  },
                                  {
                                    label: "Object Type",
                                    key: "objectType",
                                    direction: "asc",
                                  },
                                  {
                                    label: "A - Z",
                                    key: "name",
                                    direction: "asc",
                                  },
                                  {
                                    label: "Z - A",
                                    key: "name",
                                    direction: "desc",
                                  },
                                  {
                                    label: "Price ASC",
                                    key: "price",
                                    direction: "asc",
                                  },
                                  {
                                    label: "Price DESC",
                                    key: "price",
                                    direction: "desc",
                                  },
                                ] as {
                                  label: string;
                                  key: SortKey;
                                  direction: SortDirection;
                                }[]
                              ).map((option) => {
                                const isActive =
                                  sortBy === option.key &&
                                  (option.key === "orderReceived" ||
                                    option.key === "objectType" ||
                                    option.key === "bagSlot" ||
                                    sortDirection === option.direction);
                                return (
                                  <button
                                    key={option.label}
                                    className={`w-full text-left px-3 py-1 text-sm rounded hover:bg-neutral-800 hover:text-yellow-400 flex justify-between items-center ${
                                      isActive
                                        ? "text-yellow-400"
                                        : "text-neutral-100"
                                    }`}
                                    onClick={() => {
                                      setSortBy(option.key);
                                      setSortDirection(option.direction);
                                      closeMenus();
                                    }}
                                  >
                                    <span>{option.label}</span>
                                    {isActive && <span>✓</span>}
                                  </button>
                                );
                              })}
                            </div>
                          )}
                        </div>

                        <div className="relative">
                          <button
                            className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 hover:text-yellow-400 rounded flex justify-between items-center"
                            onClick={() => {
                              setLayoutSubmenuOpen((open) => !open);
                              setSortSubmenuOpen(false);
                            }}
                          >
                            <span>Layout</span>
                            <span>{layoutSubmenuOpen ? "-" : ">"}</span>
                          </button>

                          {layoutSubmenuOpen && (
                            <div className="ml-2 mt-1 rounded border border-neutral-700 bg-neutral-950/95 p-1 text-neutral-100">
                              {INVENTORY_LAYOUT_ORDER.map((mode) => (
                                <button
                                  key={mode}
                                  className={`w-full text-left px-3 py-1 text-sm rounded hover:bg-neutral-800 hover:text-yellow-400 flex justify-between items-center ${
                                    layoutMode === mode
                                      ? "text-yellow-400"
                                      : "text-neutral-100"
                                  }`}
                                  onClick={() => {
                                    setLayoutMode(mode);
                                    closeMenus();
                                  }}
                                >
                                  <span>{INVENTORY_LAYOUTS[mode].label}</span>
                                  {layoutMode === mode && <span>✓</span>}
                                </button>
                              ))}
                            </div>
                          )}
                        </div>

                        <button
                          className={`w-full text-left px-3 py-1 text-sm rounded hover:bg-neutral-800 hover:text-yellow-400 flex justify-between items-center ${
                            showWeaponsTab
                              ? "text-yellow-400"
                              : "text-neutral-100"
                          }`}
                          onClick={() => {
                            setShowWeaponsTab(!showWeaponsTab);
                            closeMenus();
                          }}
                        >
                          <span>Show Weapons</span>
                          {showWeaponsTab && <span>✓</span>}
                        </button>

                        <button
                          className={`w-full text-left px-3 py-1 text-sm rounded hover:bg-neutral-800 hover:text-yellow-400 flex justify-between items-center ${
                            compareTooltips
                              ? "text-yellow-400"
                              : "text-neutral-100"
                          }`}
                          onClick={() => {
                            setCompareTooltips(!compareTooltips);
                            closeMenus();
                          }}
                        >
                          <span>Compare Equipped</span>
                          {compareTooltips && <span>✓</span>}
                        </button>

                        <div className="border-t border-neutral-700 my-1" />
                        <div className="px-3 py-1 text-xs text-neutral-400">
                          Show Actions
                        </div>
                        {SHOW_ACTIONS_OPTIONS.map((option) => (
                          <button
                            key={option.value}
                            className={`w-full text-left px-3 py-1 text-sm rounded hover:bg-neutral-800 hover:text-yellow-400 flex justify-between items-center ${
                              showActions === option.value
                                ? "text-yellow-400"
                                : "text-neutral-100"
                            }`}
                            onClick={() => {
                              setShowActions(option.value);
                              closeMenus();
                            }}
                          >
                            <span>{option.label}</span>
                            {showActions === option.value && <span>✓</span>}
                          </button>
                        ))}
                        <div className="border-t border-neutral-700 my-1" />

                        <button
                          className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 hover:text-yellow-400 rounded"
                          onClick={() => {
                            onSelectAll();
                            closeMenus();
                          }}
                        >
                          Select all
                        </button>

                        <button
                          className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 hover:text-yellow-400 rounded"
                          onClick={() => {
                            onClearSelection();
                            closeMenus();
                          }}
                        >
                          Clear
                        </button>

                        {renderCompactInventoryAction()}

                        <div className="border-t border-neutral-700 my-1" />

                        {renderSelectionActions(true)}
                      </div>
                    )}
                  </div>
                </div>
              </div>

              {/* Below the controls row's z-40 so the settings menu drops over
                  these labels rather than under them. */}
              <div className="relative z-10 mt-1 flex h-[16px] items-center justify-center gap-4 text-sm leading-none">
                <div
                  className={
                    inventoryItems.length === 40
                      ? "text-orange-400"
                      : "text-neutral-300"
                  }
                >
                  Items: {inventoryItems.length} / 40
                </div>
                <div
                  className={
                    (playerInfo?.inventoryWeight ?? 0) >
                    (playerInfo?.inventoryWeightMax ?? 0)
                      ? "text-orange-400"
                      : "text-neutral-300"
                  }
                >
                  Enc: {playerInfo?.inventoryWeight ?? 0} /{" "}
                  {playerInfo?.inventoryWeightMax ?? 0}
                </div>
              </div>

              {sellReward && (
                <div
                  key={sellReward.id}
                  className="pointer-events-none absolute right-[42px] top-[42px] z-40"
                >
                  <div
                    className={`rounded-md border border-yellow-400/70 bg-[linear-gradient(180deg,rgba(74,48,6,0.96),rgba(29,18,2,0.94))] px-3 py-2 text-yellow-100 shadow-[0_8px_24px_rgba(0,0,0,0.45)] transition-all duration-[3000ms] ease-out ${
                      sellReward.active
                        ? "-translate-y-12 opacity-0 scale-110"
                        : "translate-y-0 opacity-100 scale-100"
                    }`}
                  >
                    <div className="ysabeauBold text-[11px] uppercase text-yellow-300/85">
                      Items Sold
                    </div>
                    <div className="mt-1 flex items-center gap-2 text-[18px] font-bold text-yellow-50 drop-shadow-[0_1px_1px_rgba(0,0,0,0.75)]">
                      <span>+</span>
                      <DAoCGold price={sellReward.amount} />
                    </div>
                  </div>
                </div>
              )}

              <div
                data-drop-container="inventory"
                className={`relative z-0 min-h-0 flex-1 self-start -translate-x-[9px] rounded border ${
                  dropTargetContainer === "inventory"
                    ? "border-yellow-400/70 ring-1 ring-yellow-400/60"
                    : "border-neutral-700/60"
                }`}
                style={
                  layout.listWidth != null
                    ? { width: layout.listWidth }
                    : undefined
                }
              >
                <div
                  ref={scrollRef}
                  onScroll={updateVisibleBags}
                  className="h-full overflow-y-auto scroll-p-1 p-1"
                  // Reserve the scrollbar gutter so the list keeps the same width
                  // whether or not the bar is showing. Bag Slot fills every slot
                  // (and scrolls) while shorter sorts don't, which otherwise made
                  // the list resize as the bar appeared/disappeared.
                  style={
                    isScrollable ? { scrollbarGutter: "stable" } : undefined
                  }
                >
                  <InventoryItemList
                    items={sortedItems}
                    selectedIds={selectedIds}
                    disabledIds={salvagingIds}
                    iconVersion={iconVersion}
                    playerLevel={playerInfo?.level || 1}
                    sortBy={sortBy}
                    columns={layout.columns}
                    showVaultTag={searchMode}
                    dragEnabled={bagMode || vaultMode || showWeaponsTab}
                    moveDropsEnabled={bagMode || vaultMode}
                    dropContainerId="inventory"
                    containerDropMode={containerDropMode}
                    onMoveItem={onMoveItem}
                    onEquipToSlot={
                      showWeaponsTab
                        ? (item, slot, count) =>
                            void onEquipItem(item, slot, count)
                        : undefined
                    }
                    onDragOverEquipSlotChange={setDropTargetEquipSlot}
                    onDragActiveChange={(active) => {
                      setIsDraggingItem(active);
                      if (!active) {
                        clearBagHoverTimer();
                        setDropTargetContainer(null);
                        setDropTargetEquipSlot(null);
                      }
                    }}
                    dropTargetSlot={dropTargetSlot}
                    onDragOverSlotChange={setDropTargetSlot}
                    onDragOverContainerChange={setDropTargetContainer}
                    rowSpacingClassName="py-0"
                    rowPaddingClassName="pl-0.5 pr-2"
                    onToggleItem={onToggleItem}
                    onItemDoubleClick={(item) => void onEquipItem(item)}
                    onBackgroundClick={onClearSelection}
                    onRowContextMenu={onRowContextMenu}
                    getItemStatus={(item) =>
                      salvagingIds.includes(item.objectId)
                        ? "Salvaging"
                        : undefined
                    }
                    getTooltipCompareItems={
                      compareTooltips ? getTooltipCompareItems : undefined
                    }
                  />
                </div>
              </div>

              {/* The right inset on this row and the action row below keeps
                  both clear of the bag icons at the window's right edge. */}
              {/* Without the action row below it this is the window's last row,
                  so it moves in off the right edge and gives back
                  ACTIONS_BOTTOM_TRIM of flow height — the window closes up by
                  the same amount and the item list keeps its size. */}
              <div
                className={`relative z-39 mx-[-12px] mt-auto flex translate-y-[0px] items-center justify-end gap-2 pt-1 ${
                  showActionBar ? "pr-[2px]" : "pr-[32px] mb-[-16px]"
                }`}
              >
                <div className="absolute inset-y-0 left-1 flex items-center gap-0.5 text-sm text-neutral-300">
                  {selectedIds.length > 0 && (
                    <span className="whitespace-nowrap">
                      S:{" "}
                      <span className="inline-block min-w-[1.2em] text-left">
                        {selectedIds.length}
                      </span>
                    </span>
                  )}
                  {selectedIds.length > 0 && (
                    <BTTooltip tooltip="Unselect all items">
                      <button
                        aria-label="Unselect all items"
                        className="settings-icon-button"
                        onClick={onClearSelection}
                      >
                        <svg
                          xmlns="http://www.w3.org/2000/svg"
                          fill="none"
                          viewBox="0 0 24 24"
                          strokeWidth={1.5}
                          stroke="currentColor"
                          className="size-5 text-[#9c9590]"
                        >
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            d="M6 18 18 6M6 6l12 12"
                          />
                        </svg>
                      </button>
                    </BTTooltip>
                  )}
                </div>
                <div
                  className="relative translate-x-[20px] shrink-0"
                  onClick={(event) => event.stopPropagation()}
                >
                  <BTTooltip tooltip="Select money to trade">
                    <button
                      className="cursor-pointer rounded px-1 hover:bg-neutral-800"
                      onClick={() => setShowMoneyPopup((open) => !open)}
                    >
                      <DAoCGold price={playerInfo?.playerMoney || 0} />
                    </button>
                  </BTTooltip>
                </div>

                {showMoneyPopup && (
                  <div
                    className="absolute bottom-[30px] left-1/2 z-50 flex -translate-x-1/2 items-stretch gap-2 rounded-md border border-neutral-700 bg-neutral-950/95 p-2 shadow-[0_8px_20px_rgba(0,0,0,0.45)]"
                    onClick={(event) => event.stopPropagation()}
                  >
                    <div className="flex flex-col gap-1">
                      {CURRENCIES.map((currency) => (
                        <div
                          key={currency.key}
                          className="flex items-center gap-2"
                        >
                          <div className="flex w-[90px] items-center gap-1 text-sm text-neutral-200">
                            <img
                              src={currency.img}
                              className="w-[16px] h-[11px]"
                            />
                            <span>{currency.label}</span>
                          </div>
                          <input
                            type="number"
                            min={0}
                            max={tradeCurrencyMax(currency.key)}
                            value={tradeMoney[currency.key]}
                            onFocus={(event) => event.target.select()}
                            onChange={(event) =>
                              setTradeCurrency(
                                currency.key,
                                parseInt(event.target.value, 10),
                              )
                            }
                            className="w-[52px] rounded border border-neutral-700 bg-neutral-900 px-1 py-0.5 text-right text-sm text-neutral-100 outline-none"
                          />
                        </div>
                      ))}
                    </div>

                    <div className="flex flex-col gap-1 border-l border-neutral-700 pl-2">
                      <div className="text-[10px] text-neutral-400">Total</div>
                      <div className="mb-1">
                        <DAoCGold price={tradeMoneyTotal} small />
                      </div>
                      <BTTextButton
                        className="mt-[15px] w-[90px]"
                        height={24}
                        onClick={() => setTradeMoney(EMPTY_TRADE_MONEY)}
                      >
                        Reset
                      </BTTextButton>
                      <BTTextButton
                        className="w-[90px]"
                        height={24}
                        tooltip="Start trade with selected items and money. You can pay rent with this inside your house."
                        onClick={() => {
                          void startTrade(tradeMoneyTotal, unlockedSelectedIds);
                          closeMenus();
                        }}
                      >
                        Trade
                      </BTTextButton>
                    </div>
                  </div>
                )}
                <BTTooltip tooltip="Start trade with selected items, or give to a NPC">
                  <button
                    aria-label="Start trade with selected items, or give to a NPC"
                    className="shrink-0 translate-x-[5px] rounded p-1 hover:bg-neutral-800"
                    onClick={() => {
                      void startTrade(0, unlockedSelectedIds);
                    }}
                  >
                    <img
                      src="/client/ui/bag_trade_arrows.webp"
                      alt="Trade"
                      className="h-[24px] w-auto"
                    />
                  </button>
                </BTTooltip>
              </div>

              {/* The negative bottom margin is what lets the window be 20px
                  shorter without costing the item list any height: the row
                  keeps its full size and position but only claims 20px less
                  flow space, and flex-1 hands that back to the list. Keep it in
                  step with the layouts' windowHeight and with the vault
                  column's matching spacer. */}
              {showActionBar && (
                <div
                  className={`relative z-39 mb-[-20px] mt-[12px] flex translate-y-[-7px] items-center justify-end gap-[4px] pr-[16px] ${
                    selectedIds.length > 0 || salvagingIds.length > 0
                      ? ""
                      : "invisible"
                  }`}
                  onClick={(event) => event.stopPropagation()}
                >
                  <div className="absolute left-[-14px] flex items-center gap-[4px]">
                    <BTTooltip tooltip="Sell selected item(s)">
                      <span className="inline-flex">
                        <button
                          aria-label="Sell selected item(s)"
                          disabled={
                            unlockedSelectedIds.length === 0 ||
                            isSellingItems ||
                            !!sellError
                          }
                          onClick={() => {
                            void onSellSelectedItems();
                          }}
                          className="flex h-[26px] w-[26px] items-center justify-center rounded hover:bg-neutral-800 disabled:opacity-40"
                        >
                          <img
                            src="/client/ui/coins.webp"
                            alt="Sell"
                            className="h-[25px] w-auto"
                          />
                        </button>
                      </span>
                    </BTTooltip>
                    {salvagingIds.length > 0 ? (
                      <BTTooltip tooltip="Cancel the salvage in progress">
                        <span className="inline-flex">
                          <button
                            aria-label="Cancel the salvage in progress"
                            disabled={isCancellingSalvage}
                            onClick={() => {
                              void onCancelSalvage();
                            }}
                            className="flex h-[26px] w-[26px] items-center justify-center rounded hover:bg-neutral-800 disabled:opacity-40"
                          >
                            <img
                              src="/client/ui/cancel.webp"
                              alt="Cancel salvage"
                              className="h-[25px] w-auto"
                            />
                          </button>
                        </span>
                      </BTTooltip>
                    ) : (
                      <BTTooltip tooltip="Salvage selected item(s)">
                        <span className="inline-flex">
                          <button
                            aria-label="Salvage selected item(s)"
                            disabled={
                              salvageableSelectedIds.length === 0 || isSalvaging
                            }
                            onClick={() => {
                              void onBulkSalvage();
                            }}
                            className="flex h-[26px] w-[26px] items-center justify-center rounded hover:bg-neutral-800 disabled:opacity-40"
                          >
                            <img
                              src="/client/ui/salvage.webp"
                              alt="Salvage"
                              className="h-[25px] w-auto"
                            />
                          </button>
                        </span>
                      </BTTooltip>
                    )}
                  </div>
                  {(() => {
                    const lastSelectedId = selectedIds[selectedIds.length - 1];
                    const primaryItem = inventoryItems.find(
                      (item) => item.objectId === lastSelectedId,
                    );
                    const canCraftOrRepair =
                      !!primaryItem &&
                      primaryItem.object_type >= 2 &&
                      primaryItem.object_type <= 45;
                    const footerButtons: {
                      key: string;
                      label: string;
                      icon?: string;
                      title: string;
                      className: string;
                      disabled: boolean;
                      onClick: () => void;
                    }[] = [
                      {
                        key: "use",
                        label: "U",
                        icon: "/client/ui/potion.webp",
                        title: "Use item",
                        className: "text-neutral-100",
                        disabled:
                          !primaryItem ||
                          isUsingItem ||
                          !primaryItem.chargeType,
                        onClick: () => {
                          if (primaryItem) void onUseItem(primaryItem);
                        },
                      },
                      {
                        key: "delve",
                        label: "I",
                        icon: "/client/ui/eye.webp",
                        title: "Delve item",
                        className: "text-neutral-100",
                        disabled: !primaryItem || isDelvingItem,
                        onClick: () => {
                          if (primaryItem) void onDelveItem(primaryItem);
                        },
                      },
                      {
                        key: "repair",
                        label: "R",
                        icon: "/client/ui/hammer.webp",
                        title: "Repair item",
                        className: "text-neutral-100",
                        disabled: isRepairingItem || !canCraftOrRepair,
                        onClick: () => {
                          if (primaryItem) void onRepairItem(primaryItem);
                        },
                      },
                      {
                        key: "craft",
                        label: "C",
                        icon: "/client/ui/gem.webp",
                        title: "Self Craft",
                        className: "text-neutral-100",
                        disabled: isSelfCraftingItem || !canCraftOrRepair,
                        onClick: () => {
                          if (primaryItem) void onSelfCraftItem(primaryItem);
                        },
                      },
                      {
                        key: "drop",
                        label: "D",
                        icon: "/client/ui/drop.webp",
                        title: "Drop select item(s)",
                        className: "text-neutral-100",
                        disabled:
                          unlockedSelectedIds.length === 0 || isDroppingItem,
                        onClick: () => {
                          void onDropItem();
                        },
                      },
                      {
                        key: "destroy",
                        label: "D",
                        icon: "/client/ui/destroy.webp",
                        title: "Destroy selected item(s)",
                        className: "text-red-400",
                        disabled:
                          unlockedSelectedIds.length === 0 || isDestroyingItem,
                        onClick: () => {
                          void onDestroyItem();
                        },
                      },
                      {
                        key: "lock",
                        label: "L",
                        icon: "/client/ui/lock.webp",
                        title:
                          "Lock / unlock selected item(s). Locked items can't be sold, dropped, destroyed, traded, salvaged or moved into shared storage.",
                        className: "text-neutral-100",
                        disabled: selectedIds.length === 0 || isTogglingLock,
                        onClick: () => {
                          void onToggleLock();
                        },
                      },
                    ];
                    return footerButtons.map((button) => (
                      <BTTooltip key={button.key} tooltip={button.title}>
                        <span className="inline-flex">
                          <button
                            disabled={button.disabled}
                            onClick={button.onClick}
                            className={`flex h-[26px] w-[26px] items-center justify-center rounded text-sm font-semibold hover:bg-neutral-800 disabled:opacity-40 ${button.className}`}
                          >
                            {button.icon ? (
                              <img
                                src={button.icon}
                                alt={button.title}
                                className="h-[25px] w-auto"
                              />
                            ) : (
                              button.label
                            )}
                          </button>
                        </span>
                      </BTTooltip>
                    ));
                  })()}
                </div>
              )}

              <div
                className="absolute right-[-13px] bottom-20 z-30 flex flex-col gap-[18px]"
                onClick={(event) => event.stopPropagation()}
              >
                {Array.from({ length: BAG_COUNT }).map((_, bag) => {
                  const clip =
                    bagMode && isScrollable ? bagClips[bag] : undefined;
                  const showSelected = clip
                    ? clip.top + clip.bottom < 1
                    : false;
                  return (
                    <BTTooltip
                      key={bag}
                      tooltip={
                        bagMode
                          ? isScrollable
                            ? BAG_ICON_TITLE
                            : BAG_ICON_TITLE_NO_SCROLL
                          : isScrollable
                            ? HAND_ICON_TITLE
                            : HAND_ICON_TITLE_NO_SCROLL
                      }
                    >
                      <div
                        className="relative h-[22px] w-[20px] cursor-pointer select-none transition-[filter] hover:brightness-125"
                        onClick={() => handleBagClick(bag)}
                        onDoubleClick={() => handleBagDoubleClick(bag)}
                        onMouseEnter={() => handleBagDragEnter(bag)}
                        onMouseLeave={handleBagDragLeave}
                      >
                        <img
                          src={
                            bagMode
                              ? "/client/ui/bag.webp"
                              : "/client/ui/hand_select.webp"
                          }
                          alt={`Bag ${bag + 1}`}
                          draggable={false}
                          className="h-full w-full object-contain drop-shadow-[0_1px_2px_rgba(0,0,0,0.85)]"
                        />
                        {bagMode && showSelected && clip && (
                          <img
                            src="/client/ui/bag_selected.webp"
                            alt=""
                            draggable={false}
                            className="absolute left-0 top-0 h-full w-full object-contain"
                            style={{
                              clipPath: `inset(${clip.top * 100}% 0 ${
                                clip.bottom * 100
                              }% 0)`,
                            }}
                          />
                        )}
                      </div>
                    </BTTooltip>
                  );
                })}
              </div>
            </div>

            {vaultMode && (
              <div
                className="relative left-[15px] flex min-h-0 flex-col pl-2"
                style={{ width: vaultColumnWidth }}
              >
                {/* Mirrors the inventory column's weapons row so the vault
                    header and list line up with the inventory side. */}
                {showWeaponsTab && (
                  <div
                    style={{ height: WEAPONS_TAB_HEIGHT }}
                    aria-hidden="true"
                  />
                )}
                {/* Pulled up into the frame's top border like the inventory's
                    controls row, so the name row plus the tabs row keep the
                    same flow height as the inventory header. */}
                <div className="relative z-40 -mt-3 flex h-[16px] items-center gap-4 pl-[30px] text-sm leading-none text-neutral-300 whitespace-nowrap">
                  <span>{activeVaultConfig.label}</span>
                  {activeSlotRange && (
                    <span
                      className={
                        vaultUsedCount >= vaultCapacity
                          ? "text-orange-400"
                          : undefined
                      }
                    >
                      Items: {vaultUsedCount} / {vaultCapacity}
                    </span>
                  )}
                </div>
                <div className="relative z-40 pt-1 pb-1 pl-[30px] flex items-center gap-1">
                  {VAULT_TABS.map((tab) => (
                    <BTTooltip
                      key={tab.key}
                      tooltip={
                        isTargetedVaultType(tab.type)
                          ? `${tab.title} (click again to refresh the targeted vault)`
                          : tab.title
                      }
                    >
                      <button
                        onClick={() => {
                          // Targeted vaults (house / consignment) reflect whatever
                          // the player is targeting in-game and aren't pushed on
                          // in-game moves, so allow a re-click on the active tab to
                          // refetch the currently targeted one.
                          if (
                            tab.key === activeVaultTab &&
                            isTargetedVaultType(tab.type)
                          ) {
                            void refetchActiveVault();
                          } else {
                            setActiveVaultTab(tab.key);
                          }
                        }}
                        className={`rounded border px-2 py-0.5 text-xs font-semibold transition ${
                          activeVaultTab === tab.key
                            ? "border-yellow-400 text-yellow-400"
                            : "border-neutral-700 text-neutral-300 hover:bg-neutral-800"
                        }`}
                      >
                        {tab.key}
                      </button>
                    </BTTooltip>
                  ))}
                </div>

                <div className="relative z-0 -mt-[2px] flex min-h-0 flex-1 items-stretch gap-1">
                  <div className="flex shrink-0 flex-col items-center justify-center gap-2">
                    <BTTooltip tooltip="Move selected inventory items into this vault">
                      <span className="inline-flex">
                        <button
                          aria-label="Move selected inventory items into this vault"
                          className="transition hover:brightness-125 disabled:opacity-40"
                          disabled={!canMoveToVault || isMovingItems}
                          onClick={onMoveSelectedToVault}
                        >
                          <img
                            src="/client/RightArrowButton.webp"
                            alt="Move to vault"
                            draggable={false}
                            className="h-[26px] w-[26px] object-contain"
                          />
                        </button>
                      </span>
                    </BTTooltip>
                    <BTTooltip tooltip="Move selected vault items into your inventory">
                      <span className="inline-flex">
                        <button
                          aria-label="Move selected vault items into your inventory"
                          className="transition hover:brightness-125 disabled:opacity-40"
                          disabled={!canMoveToInventory || isMovingItems}
                          onClick={onMoveSelectedToInventory}
                        >
                          <img
                            src="/client/LeftArrowButton.webp"
                            alt="Move to inventory"
                            draggable={false}
                            className="h-[26px] w-[26px] object-contain"
                          />
                        </button>
                      </span>
                    </BTTooltip>
                  </div>

                  <div
                    // Only a resolved vault (with a slot range) is a valid drop
                    // target; without one there are no free slots to land in.
                    data-drop-container={activeSlotRange ? "vault" : undefined}
                    className={`relative min-h-0 min-w-0 flex-1 rounded border ${
                      dropTargetContainer === "vault"
                        ? "border-yellow-400/70 ring-1 ring-yellow-400/60"
                        : "border-neutral-700/60"
                    }`}
                  >
                    <div
                      className="h-full overflow-y-auto p-1"
                      style={{ scrollbarGutter: "stable" }}
                    >
                      <InventoryItemList
                        items={sortedVaultItems}
                        selectedIds={vaultSelectedIds}
                        iconVersion={iconVersion}
                        playerLevel={playerInfo?.level || 1}
                        sortBy={sortBy}
                        columns={layout.columns}
                        columnFlow="scroll"
                        showVaultTag={searchMode}
                        dragEnabled={bagMode || vaultMode}
                        dropContainerId="vault"
                        containerDropMode={containerDropMode}
                        onMoveItem={onMoveItem}
                        onDragActiveChange={(active) => {
                          setIsDraggingItem(active);
                          if (!active) {
                            clearBagHoverTimer();
                            setDropTargetContainer(null);
                          }
                        }}
                        dropTargetSlot={dropTargetSlot}
                        onDragOverSlotChange={setDropTargetSlot}
                        onDragOverContainerChange={setDropTargetContainer}
                        rowSpacingClassName="py-0"
                        rowPaddingClassName="pl-0.5 pr-2"
                        hideSortPrice={isConsignmentActive}
                        renderRightMeta={
                          isConsignmentActive
                            ? (item) => (
                                <DAoCGold price={item.sellPrice || 0} small />
                              )
                            : undefined
                        }
                        onToggleItem={onToggleVaultItem}
                        onBackgroundClick={onClearVaultSelection}
                        getTooltipCompareItems={
                          compareTooltips ? getTooltipCompareItems : undefined
                        }
                      />
                    </div>
                    {isVaultLoading && sortedVaultItems.length === 0 ? (
                      <div className="pointer-events-none absolute inset-0 flex items-center justify-center text-sm text-neutral-400">
                        Loading…
                      </div>
                    ) : isTargetedVaultType(activeVaultConfig.type) ? (
                      !activeSlotRange && (
                        // Targeted in-game; prompt to target (or surface the
                        // server's reason) and allow a retry.
                        <button
                          className="absolute inset-0 flex flex-col items-center justify-center gap-1 px-3 text-center text-base text-neutral-400 transition hover:text-neutral-200"
                          onClick={() => void refetchActiveVault()}
                        >
                          <span>
                            {vaultError ??
                              (activeVaultConfig.type === "consignment"
                                ? "Target a consignment merchant in-game to view it."
                                : "Target a house vault in-game to view it.")}
                          </span>
                          <span className="text-[16px] text-neutral-500">
                            Click to retry.
                          </span>
                        </button>
                      )
                    ) : (
                      !activeSlotRange && (
                        <div className="pointer-events-none absolute inset-0 flex items-center justify-center text-center text-base text-neutral-500">
                          {activeVaultConfig.label} vault is not available yet.
                        </div>
                      )
                    )}
                  </div>
                </div>

                {/* Footer mirrors the inventory column's two rows (money row +
                    action row) with invisible spacers, so the vault list keeps a
                    fixed height and its S:X sits at the same spot as the
                    inventory's, regardless of whether a selection exists. */}
                <div
                  className={`relative z-39 mt-auto flex translate-y-[7px] items-center justify-end gap-2 pt-1 ${
                    showActionBar ? "" : "mb-[-14px]"
                  }`}
                >
                  <div className="absolute inset-y-0 left-[34px] flex items-center gap-0.5 text-sm text-neutral-300">
                    {vaultSelectedIds.length > 0 && (
                      <span className="whitespace-nowrap">
                        S:{" "}
                        <span className="inline-block min-w-[1.2em] text-left">
                          {vaultSelectedIds.length}
                        </span>
                      </span>
                    )}
                    {vaultSelectedIds.length > 0 && (
                      <BTTooltip tooltip="Unselect all vault items">
                        <button
                          aria-label="Unselect all vault items"
                          className="settings-icon-button"
                          onClick={onClearVaultSelection}
                        >
                          <svg
                            xmlns="http://www.w3.org/2000/svg"
                            fill="none"
                            viewBox="0 0 24 24"
                            strokeWidth={1.5}
                            stroke="currentColor"
                            className="size-5 text-[#9c9590]"
                          >
                            <path
                              strokeLinecap="round"
                              strokeLinejoin="round"
                              d="M6 18 18 6M6 6l12 12"
                            />
                          </svg>
                        </button>
                      </BTTooltip>
                    )}
                  </div>
                  {/* The consignment merchant's till balance; clicking it opens
                      the withdrawal popup. Sits to the left of Set Price. */}
                  {isConsignmentActive && activeSlotRange && (
                    <BTTooltip tooltip="Money held by this consignment merchant — click to withdraw">
                      <button
                        aria-label="Money held by this consignment merchant — click to withdraw"
                        className="flex h-[32px] items-center rounded px-2 hover:bg-neutral-800"
                        onClick={openWithdraw}
                      >
                        <DAoCGold price={consignmentMoney} />
                      </button>
                    </BTTooltip>
                  )}
                  {/* Matches the inventory money/trade row height (trade button
                      = 24px icon + p-1). Doubles as the temporary Set Price
                      control for consignment listings. */}
                  {isConsignmentActive && vaultSelectedIds.length > 0 ? (
                    <BTTooltip tooltip="Set the listing price for the selected item(s)">
                      <span className="inline-flex">
                        <button
                          className="h-[32px] rounded border border-neutral-600 px-3 text-sm text-neutral-100 transition hover:bg-neutral-800 disabled:opacity-40"
                          disabled={isMovingItems}
                          onClick={onSetPrice}
                        >
                          Set Price
                        </button>
                      </span>
                    </BTTooltip>
                  ) : (
                    <div className="invisible h-[32px]" aria-hidden="true" />
                  )}
                </div>

                {/* Mirrors the inventory column's action row so both lists keep
                    their bottoms aligned. With that row gone the row above
                    absorbs the difference through its own negative margin. */}
                {showActionBar && (
                  <div
                    className="invisible mb-[-20px] mt-[14px] flex items-center justify-end gap-[10px]"
                    aria-hidden="true"
                  >
                    <div className="h-[26px] w-[26px]" />
                  </div>
                )}
              </div>
            )}

            {priceSelector && (
              <div
                className="absolute inset-0 z-[60] flex items-center justify-center bg-black/50"
                onClick={() => setPriceSelector(null)}
              >
                <div
                  className="w-[300px] rounded-md border border-neutral-700 bg-neutral-950/95 p-3 shadow-[0_8px_20px_rgba(0,0,0,0.45)]"
                  onClick={(event) => event.stopPropagation()}
                >
                  <div className="mb-2 text-center text-sm ysabeauBold text-neutral-100">
                    {priceSelector.title}
                  </div>
                  <div className="flex flex-col gap-1">
                    {CURRENCIES.map((currency) => (
                      <div
                        key={currency.key}
                        className="flex items-center gap-2"
                      >
                        <div className="flex w-[90px] items-center gap-1 text-sm text-neutral-200">
                          <img
                            src={currency.img}
                            className="w-[16px] h-[11px]"
                          />
                          <span>{currency.label}</span>
                        </div>
                        <input
                          type="number"
                          min={0}
                          max={PRICE_CAPS[currency.key]}
                          value={priceMoney[currency.key]}
                          onFocus={(event) => event.target.select()}
                          onChange={(event) =>
                            setPriceCurrency(
                              currency.key,
                              parseInt(event.target.value, 10),
                            )
                          }
                          className="w-[64px] rounded border border-neutral-700 bg-neutral-900 px-1 py-0.5 text-right text-sm text-neutral-100 outline-none"
                        />
                        <span className="w-[40px] text-right text-xs text-neutral-500">
                          /{PRICE_CAPS[currency.key]}
                        </span>
                      </div>
                    ))}
                  </div>
                  <div className="mt-2 flex items-center justify-between border-t border-neutral-700 pt-2">
                    <div className="text-[10px] text-neutral-400">Total</div>
                    <DAoCGold price={priceTotal} small />
                  </div>
                  <div className="mt-3 flex items-center justify-end gap-2">
                    <button
                      className="rounded px-3 py-1 text-sm text-neutral-400 hover:bg-neutral-800"
                      onClick={() => setPriceSelector(null)}
                    >
                      Cancel
                    </button>
                    <DAoCButton
                      className="h-[28px] w-[90px]"
                      onClick={() => {
                        const { onAccept } = priceSelector;
                        setPriceSelector(null);
                        onAccept(priceTotal);
                      }}
                    >
                      Accept
                    </DAoCButton>
                  </div>
                </div>
              </div>
            )}

            {showWithdrawPopup && (
              <div
                className="absolute inset-0 z-[60] flex items-center justify-center bg-black/50"
                onClick={() => setShowWithdrawPopup(false)}
              >
                <div
                  className="w-[270px] rounded-md border border-neutral-700 bg-neutral-950/95 p-3 shadow-[0_8px_20px_rgba(0,0,0,0.45)]"
                  onClick={(event) => event.stopPropagation()}
                >
                  <div className="mb-2 text-center text-sm ysabeauBold text-neutral-100">
                    Withdraw from merchant
                  </div>
                  <div className="flex flex-col gap-1">
                    {CURRENCIES.map((currency) => (
                      <div
                        key={currency.key}
                        className="flex items-center gap-2"
                      >
                        <div className="flex w-[90px] items-center gap-1 text-sm text-neutral-200">
                          <img
                            src={currency.img}
                            className="w-[16px] h-[11px]"
                          />
                          <span>{currency.label}</span>
                        </div>
                        <input
                          type="number"
                          min={0}
                          max={withdrawCurrencyMax(currency.key)}
                          value={withdrawMoney[currency.key]}
                          onFocus={(event) => event.target.select()}
                          onChange={(event) =>
                            setWithdrawCurrency(
                              currency.key,
                              parseInt(event.target.value, 10),
                            )
                          }
                          className="w-[64px] rounded border border-neutral-700 bg-neutral-900 px-1 py-0.5 text-right text-sm text-neutral-100 outline-none"
                        />
                      </div>
                    ))}
                  </div>
                  <div className="mt-2 flex items-center justify-between border-t border-neutral-700 pt-2">
                    <div className="text-[10px] text-neutral-400">Total</div>
                    <DAoCGold price={withdrawTotal} small />
                  </div>
                  <div className="mt-3 flex items-center justify-end gap-2">
                    <BTTextButton
                      height={28}
                      onClick={() => setWithdrawMoney(withdrawMax)}
                    >
                      All
                    </BTTextButton>
                    <BTTextButton
                      className="w-[100px]"
                      height={28}
                      onClick={() => void onWithdraw()}
                    >
                      Withdraw
                    </BTTextButton>
                    <BTTextButton
                      height={28}
                      onClick={() => setShowWithdrawPopup(false)}
                    >
                      Cancel
                    </BTTextButton>
                  </div>
                </div>
              </div>
            )}

            {searchOpen && (
              <div
                className="absolute -inset-[6px] z-50 flex flex-col rounded bg-neutral-950/[0.97]"
                onClick={(event) => event.stopPropagation()}
              >
                <div className="flex items-center gap-2 border-b border-neutral-700/60 p-2">
                  <img
                    src="/client/magnifying_glass.webp"
                    alt=""
                    className="h-[16px] w-auto opacity-80"
                  />
                  <input
                    autoFocus
                    value={searchQuery}
                    onChange={(event) => setSearchQuery(event.target.value)}
                    onKeyDown={(event) => {
                      if (event.key === "Escape") {
                        setSearchOpen(false);
                      }
                    }}
                    placeholder="Search all inventory and vaults…"
                    className="min-w-0 flex-1 rounded border border-neutral-700 bg-neutral-900 px-2 py-1 text-sm text-neutral-100 outline-none"
                  />
                  <BTTooltip tooltip="Close search">
                    <button
                      aria-label="Close search"
                      className="settings-icon-button"
                      onClick={() => setSearchOpen(false)}
                    >
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={1.5}
                        stroke="currentColor"
                        className="size-5 text-[#9c9590]"
                      >
                        <path
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          d="M6 18 18 6M6 6l12 12"
                        />
                      </svg>
                    </button>
                  </BTTooltip>
                </div>

                <div
                  ref={searchBodyRef}
                  className="min-h-0 flex-1 overflow-y-auto p-2"
                  style={{ scrollbarGutter: "stable" }}
                >
                  {!debouncedQuery.trim() ? (
                    <div className="flex h-full flex-col items-center justify-center gap-1 px-4 text-center text-base text-neutral-500">
                      <div>
                        Type to search across your backpack and all vaults.
                      </div>
                      <div>Press Escape to exit search mode.</div>
                    </div>
                  ) : searchResults.length === 0 ? (
                    <div className="flex h-full items-center justify-center px-4 text-center text-base text-neutral-500">
                      {searchVaultsLoading
                        ? "Loading vaults…"
                        : "No matching items."}
                    </div>
                  ) : (
                    <div>
                      {searchVaultsLoading && (
                        <div className="px-1 pb-1 text-[10px] text-neutral-500">
                          Loading vaults…
                        </div>
                      )}
                      <div
                        className="grid items-start gap-x-2"
                        style={{
                          gridTemplateColumns: `repeat(${searchColumns}, minmax(0, 1fr))`,
                        }}
                      >
                        {searchColumnGroups.map((group, groupIndex) => (
                          <div
                            key={groupIndex}
                            className="flex min-w-0 flex-col gap-0.5"
                          >
                            {group.map((row) => (
                              <div
                                key={row.key}
                                data-search-row
                                className="flex items-center gap-2 rounded px-1 py-0.5 hover:bg-neutral-800/60"
                              >
                                <OverlayItemTooltip
                                  item={row.item}
                                  playerLevel={playerInfo?.level || 1}
                                  compareItems={
                                    compareTooltips
                                      ? getTooltipCompareItems(row.item)
                                      : undefined
                                  }
                                >
                                  <div className="flex min-w-0 flex-1 items-center gap-2">
                                    <div
                                      className="h-[24px] w-[24px] shrink-0 rounded"
                                      style={{
                                        background: getItemImageUrl2(
                                          row.model,
                                          0.75,
                                          iconVersion,
                                        ),
                                      }}
                                    />
                                    <div className="min-w-0 flex-1 truncate text-left text-sm ysabeauBold">
                                      {row.name}
                                      {row.totalCount > 1 && (
                                        <span className="text-neutral-400">
                                          {" "}
                                          ×{row.totalCount}
                                        </span>
                                      )}
                                    </div>
                                  </div>
                                </OverlayItemTooltip>
                                {row.source.label && (
                                  <BTTooltip tooltip={row.source.title}>
                                    <div className="shrink-0 rounded border border-neutral-600 px-1 text-[10px] font-bold uppercase text-neutral-300">
                                      {row.source.label}
                                    </div>
                                  </BTTooltip>
                                )}
                              </div>
                            ))}
                          </div>
                        ))}
                      </div>
                    </div>
                  )}
                </div>
              </div>
            )}
          </div>
        </div>
      </BTUIWindow>
      {unequipDrag && (
        <ItemDragGhost
          item={unequipDrag.item}
          x={unequipDrag.x}
          y={unequipDrag.y}
          iconVersion={iconVersion}
        />
      )}
      {contextMenu &&
        contextMenuPosition &&
        (() => {
          return createPortal(
            <div
              className={`fixed z-[9999] rounded-md border border-neutral-700 bg-neutral-950/95 shadow-[0_8px_20px_rgba(0,0,0,0.45)] p-1 text-neutral-100 ${
                showActionsInMenu ? "max-w-[302px]" : "min-w-[260px]"
              }`}
              style={{
                left: contextMenuPosition.left,
                top: contextMenuPosition.top,
              }}
              onClick={(event) => event.stopPropagation()}
              onContextMenu={(event) => {
                event.preventDefault();
                event.stopPropagation();
                closeMenus();
              }}
            >
              {showActionsInMenu ? (
                renderFullActions(contextMenu.item)
              ) : (
                <>
                  {renderSelectionActions(true)}

                  <div className="my-1 border-t border-neutral-700"></div>
                  {renderCompactInventoryAction()}
                </>
              )}
            </div>,
            document.body,
          );
        })()}
      <ToastContainer position="top-right" autoClose={3000} />
    </>
  );
}

export default InventoryWindow;
