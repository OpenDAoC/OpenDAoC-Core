import { useEffect, useMemo, useState, useCallback } from "react";
import { createPortal } from "react-dom";
import { ToastContainer } from "react-toastify";
import BTUIWindow from "../components/BTUIWindow";
import DAoCButton from "../components/DAoCButton";
import { InventoryItem } from "../auctionhouse";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useCharacterChange } from "../hooks/useCharacterChange";
import { WindowType, getItemImageUrl2 } from "../../util";
import { useIconVersion } from "../hooks/useIconVersion";
import IconVersionPicker from "../components/IconVersionPicker";
import {
  equipItem,
  moveVaultItemsToBackpack,
  salvageItems,
  sellItems,
  startTrade,
  useItem,
} from "../api/inventory";
import DAoCGold from "../components/DAoCGold";
import InventoryItemList from "./InventoryItemList";
import { useInventoryLayout } from "../hooks/useInventoryLayout";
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

type SortKey = "orderReceived" | "objectType" | "price" | "level" | "name";
type SortDirection = "asc" | "desc";

interface ContextMenuState {
  x: number;
  y: number;
  item: InventoryItem;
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

function breakdownMoney(price: number): TradeMoney {
  const platinum = Math.floor(price / CURRENCY_VALUES.platinum);
  price %= CURRENCY_VALUES.platinum;
  const gold = Math.floor(price / CURRENCY_VALUES.gold);
  price %= CURRENCY_VALUES.gold;
  const silver = Math.floor(price / CURRENCY_VALUES.silver);
  price %= CURRENCY_VALUES.silver;
  return { platinum, gold, silver, copper: price };
}

function InventoryWindow() {
  const { layoutMode, setLayoutMode } = useInventoryLayout();
  const layout = INVENTORY_LAYOUTS[layoutMode];

  const { playerInfo } = usePlayerInfo();
  const { iconVersion, showPicker, setIconVersion } = useIconVersion();
  const [viewingVault, setViewingVault] = useState(false);
  const { inventoryItems, refetchInventory } = usePlayerInventory(viewingVault);
  const [selectedIds, setSelectedIds] = useState<string[]>([]);
  const [sortBy, setSortBy] = useState<SortKey>("orderReceived");
  const [sortDirection, setSortDirection] = useState<SortDirection>("asc");
  const [isSalvaging, setIsSalvaging] = useState(false);
  const [isMovingVaultItems, setIsMovingVaultItems] = useState(false);
  const [isSellingItems, setIsSellingItems] = useState(false);
  const [isEquipping, setIsEquipping] = useState(false);
  const [isUsingItem, setIsUsingItem] = useState(false);
  const [salvagingIds, setSalvagingIds] = useState<string[]>([]);
  const [contextMenu, setContextMenu] = useState<ContextMenuState | null>(null);
  const [actionsMenuOpen, setActionsMenuOpen] = useState(false);
  const [sortSubmenuOpen, setSortSubmenuOpen] = useState(false);
  const [layoutSubmenuOpen, setLayoutSubmenuOpen] = useState(false);
  const [sellReward, setSellReward] = useState<SellRewardState | null>(null);
  const [sellError, setSellError] = useState<SellErrorState | null>(null);
  const [showMoneyPopup, setShowMoneyPopup] = useState(false);
  const [tradeMoney, setTradeMoney] = useState<TradeMoney>(EMPTY_TRADE_MONEY);

  // Reload inventory when character changes
  useCharacterChange(() => {
    void refetchInventory();
  });

  const selectedItems = useMemo(
    () => inventoryItems.filter((item) => selectedIds.includes(item.objectId)),
    [inventoryItems, selectedIds],
  );

  const salvageableSelectedIds = useMemo(
    () =>
      selectedItems.filter((item) => item.salvage).map((item) => item.objectId),
    [selectedItems],
  );

  const salvagePreviewItems = useMemo(() => {
    const preview = new Map<
      string,
      { id_nb: string; name: string; model: number; count: number }
    >();

    for (const item of selectedItems) {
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
  }, [selectedItems]);

  const totalSellGold = useMemo(
    () => selectedItems.reduce((sum, item) => sum + (item.price || 0), 0),
    [selectedItems],
  );

  const contextMenuPosition = useMemo(() => {
    if (!contextMenu) {
      return null;
    }

    const viewportWidth = window.innerWidth;
    const viewportHeight = window.innerHeight;
    const menuWidth = 280;
    const menuHeight = viewingVault ? 320 : 280;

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
  }, [contextMenu, viewingVault]);

  const sortedItems = useMemo(() => {
    const next = [...inventoryItems];

    if (sortBy === "orderReceived") {
      return next;
    }

    next.sort((a, b) => {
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
    });

    return next;
  }, [inventoryItems, sortBy, sortDirection]);

  const moneyMax = useMemo(
    () => breakdownMoney(playerInfo?.playerMoney || 0),
    [playerInfo?.playerMoney],
  );

  const tradeMoneyTotal = useMemo(
    () =>
      CURRENCIES.reduce(
        (sum, currency) =>
          sum + tradeMoney[currency.key] * CURRENCY_VALUES[currency.key],
        0,
      ),
    [tradeMoney],
  );

  const setTradeCurrency = (key: CurrencyKey, value: number) => {
    const clamped = Math.max(0, Math.min(value || 0, moneyMax[key]));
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

  const onToggleView = () => {
    setViewingVault((prev) => !prev);
    setSelectedIds([]);
    closeMenus();
  };

  const onBulkSalvage = async () => {
    if (salvageableSelectedIds.length === 0 || isSalvaging) {
      return;
    }

    setIsSalvaging(true);
    setSalvagingIds(salvageableSelectedIds);
    try {
      await salvageItems(salvageableSelectedIds);
      setSelectedIds([]);
      await refetchInventory();
    } finally {
      setIsSalvaging(false);
    }
  };

  const onMoveSelectedVaultItemsToBackpack = async () => {
    if (!viewingVault || selectedIds.length === 0 || isMovingVaultItems) {
      return;
    }

    setIsMovingVaultItems(true);
    try {
      const response = await moveVaultItemsToBackpack(selectedIds);
      if (!response?.success && response?.error) {
        console.warn("[Inventory] move vault items failed", response.error);
      }
      setSelectedIds([]);
      await refetchInventory();
    } finally {
      setIsMovingVaultItems(false);
    }
  };

  const onSellSelectedItems = async () => {
    if (viewingVault || selectedIds.length === 0 || isSellingItems) {
      return false;
    }

    setIsSellingItems(true);
    try {
      const response = await sellItems(selectedIds);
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
      await refetchInventory();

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

  const onEquipItem = async (item: InventoryItem) => {
    if (isEquipping) {
      return;
    }

    setIsEquipping(true);
    try {
      await equipItem(item.objectId);
      setSelectedIds([]);
      await refetchInventory();
    } finally {
      setIsEquipping(false);
    }
  };

  const onUseItem = async (item: InventoryItem) => {
    if (isUsingItem) {
      return;
    }

    setIsUsingItem(true);
    try {
      await useItem(item.objectId);
      setSelectedIds([]);
      await refetchInventory();
    } finally {
      setIsUsingItem(false);
    }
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
          No salvage materials from selected items.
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
              <div className="flex-1 truncate text-left">{material.name}</div>
              <div className="text-neutral-300">x{material.count}</div>
            </div>
          ))}
        </div>
      )}
    </>
  );

  const renderSelectionActions = (includePreview: boolean) => (
    <>
      {includePreview && (
        <>
          {renderSalvagePreview()}
          <div className="my-1 border-t border-neutral-700"></div>
        </>
      )}

      <button
        className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded disabled:opacity-40"
        disabled={salvageableSelectedIds.length === 0 || isSalvaging}
        onClick={async () => {
          await onBulkSalvage();
          closeMenus();
        }}
      >
        Salvage selected ({salvageableSelectedIds.length})
      </button>

      {viewingVault && (
        <button
          className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded disabled:opacity-40"
          disabled={selectedIds.length === 0 || isMovingVaultItems}
          onClick={async () => {
            await onMoveSelectedVaultItemsToBackpack();
            closeMenus();
          }}
        >
          {isMovingVaultItems
            ? "Moving items..."
            : `Move Items to Backpack (${selectedIds.length})`}
        </button>
      )}

      <div className="my-1 border-t border-neutral-700"></div>
      <button
        className={`w-full text-left px-3 py-1 text-sm rounded disabled:opacity-40 flex justify-between items-center ${
          sellError
            ? "bg-red-950/70 text-red-200"
            : "text-neutral-100 hover:bg-neutral-800"
        }`}
        disabled={
          viewingVault ||
          selectedIds.length === 0 ||
          isSellingItems ||
          !!sellError
        }
        onClick={async () => {
          const soldSuccessfully = await onSellSelectedItems();
          if (soldSuccessfully) {
            closeMenus();
          }
        }}
      >
        {sellError ? (
          <div className="w-full truncate text-left text-red-500 text-xs font-semibold tracking-[0.04em]">
            {sellError.message}
          </div>
        ) : (
          <>
            <div>
              {viewingVault
                ? "Sell selected (backpack only)"
                : isSellingItems
                  ? "Selling items..."
                  : `Sell selected (${selectedIds.length})`}
            </div>
            <DAoCGold price={totalSellGold} />
          </>
        )}
      </button>
    </>
  );

  return (
    <>
      {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
      <BTUIWindow
        width={layout.windowWidth}
        height={layout.windowHeight}
        parentSizes={layout.windowWidth * 10000 + layout.windowHeight}
        type={WindowType.Inventory}
        containerClassName=""
      >
        <div className="ysabeau w-full">
          <div
            className="text-sm relative inv-frame select-none text-white flex flex-col"
            style={{ width: layout.windowWidth, height: layout.windowHeight }}
          >
            <div className="relative pt-2 pb-1 flex justify-between items-center">
              <div className="text-lg ysabeauBold">
                {viewingVault ? "Vault" : "Inventory"}
              </div>
              <div className="pointer-events-none absolute left-1/2 -translate-x-1/2 text-sm text-neutral-300">
                Items: {inventoryItems.length} / 40
              </div>
              <div className="flex items-center gap-3">
                <div className="text-sm text-neutral-300">
                  Enc: {playerInfo?.inventoryWeight ?? 0} /{" "}
                  {playerInfo?.inventoryWeightMax ?? 0}
                </div>
                <div
                  className="relative"
                  onClick={(event) => event.stopPropagation()}
                >
                  <DAoCButton
                    className="w-[90px] h-[26px]"
                    onClick={() => {
                      setActionsMenuOpen((open) => !open);
                      setSortSubmenuOpen(false);
                      setLayoutSubmenuOpen(false);
                    }}
                  >
                    Actions
                  </DAoCButton>

                  {actionsMenuOpen && (
                    <div className="absolute right-0 top-[30px] z-[9999] min-w-[320px] rounded-md border border-neutral-700 bg-neutral-950/95 shadow-[0_8px_20px_rgba(0,0,0,0.45)] p-1 text-left text-neutral-100">
                      <div className="relative">
                        <button
                          className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded flex justify-between items-center"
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
                            <button
                              className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded"
                              onClick={() => {
                                setSortBy("orderReceived");
                                setSortDirection("asc");
                                closeMenus();
                              }}
                            >
                              Order Received
                            </button>
                            <button
                              className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded"
                              onClick={() => {
                                setSortBy("objectType");
                                setSortDirection("asc");
                                closeMenus();
                              }}
                            >
                              Object Type
                            </button>
                            <button
                              className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded"
                              onClick={() => {
                                setSortBy("name");
                                setSortDirection("asc");
                                closeMenus();
                              }}
                            >
                              A - Z
                            </button>
                            <button
                              className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded"
                              onClick={() => {
                                setSortBy("name");
                                setSortDirection("desc");
                                closeMenus();
                              }}
                            >
                              Z - A
                            </button>
                            <button
                              className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded"
                              onClick={() => {
                                setSortBy("price");
                                setSortDirection("asc");
                                closeMenus();
                              }}
                            >
                              Price ASC
                            </button>
                            <button
                              className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded"
                              onClick={() => {
                                setSortBy("price");
                                setSortDirection("desc");
                                closeMenus();
                              }}
                            >
                              Price DESC
                            </button>
                          </div>
                        )}
                      </div>

                      <div className="relative">
                        <button
                          className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded flex justify-between items-center"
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
                                className={`w-full text-left px-3 py-1 text-sm rounded hover:bg-neutral-800 flex justify-between items-center ${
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
                        className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded"
                        onClick={() => {
                          onSelectAll();
                          closeMenus();
                        }}
                      >
                        Select all
                      </button>

                      <button
                        className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded"
                        onClick={() => {
                          onClearSelection();
                          closeMenus();
                        }}
                      >
                        Clear
                      </button>

                      <div className="border-t border-neutral-700 my-1" />

                      {renderSelectionActions(true)}

                      <div className="border-t border-neutral-700 my-1" />

                      {/*<button
                      className="w-full text-left px-3 py-1 text-sm hover:bg-neutral-800 rounded"
                      onClick={onToggleView}
                    >
                      {viewingVault ? "View Inventory" : "View Vault"}
                    </button>*/}
                    </div>
                  )}
                </div>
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
                  <div className="ysabeauBold text-[11px] uppercase tracking-[0.22em] text-yellow-300/85">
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
              className="min-h-0 overflow-y-auto border border-neutral-700/60 rounded p-1"
              style={{ height: layout.listHeight }}
            >
              <InventoryItemList
                items={sortedItems}
                selectedIds={selectedIds}
                disabledIds={salvagingIds}
                iconVersion={iconVersion}
                playerLevel={playerInfo?.level || 1}
                sortBy={sortBy}
                columns={layout.columns}
                rowSpacingClassName="py-0"
                onToggleItem={onToggleItem}
                onBackgroundClick={onClearSelection}
                onRowContextMenu={onRowContextMenu}
                getItemStatus={(item) =>
                  salvagingIds.includes(item.objectId) ? "Salvaging" : undefined
                }
              />
            </div>

            <div className="mt-1 flex items-center justify-between border-t border-neutral-700/60 pt-1">
              {/* TEMP: test start-trade */}
              <button
                className="rounded p-1 hover:bg-neutral-800"
                title="Start Trade"
                onClick={() => {
                  void startTrade(0, selectedIds);
                }}
              >
                <img
                  src="/client/ui/bag_trade_arrows.webp"
                  alt="Trade"
                  className="h-[24px] w-auto"
                />
              </button>
              <div
                className="relative"
                onClick={(event) => event.stopPropagation()}
              >
                <button
                  className="cursor-pointer rounded px-1 hover:bg-neutral-800"
                  onClick={() => setShowMoneyPopup((open) => !open)}
                >
                  <DAoCGold price={playerInfo?.playerMoney || 0} />
                </button>

                {showMoneyPopup && (
                  <div className="absolute right-0 bottom-[30px] z-[9999] flex items-stretch gap-2 rounded-md border border-neutral-700 bg-neutral-950/95 p-2 shadow-[0_8px_20px_rgba(0,0,0,0.45)]">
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
                            max={moneyMax[currency.key]}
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
                          <span className="w-[48px] text-right text-xs text-neutral-500">
                            /{moneyMax[currency.key]}
                          </span>
                        </div>
                      ))}
                    </div>

                    <div className="flex flex-col gap-1 border-l border-neutral-700 pl-2">
                      <div className="text-[10px] text-neutral-400">Total</div>
                      <div className="mb-1">
                        <DAoCGold price={tradeMoneyTotal} small />
                      </div>
                      <button
                        className="flex justify-center rounded p-1 hover:bg-neutral-800"
                        title="Start Trade"
                        onClick={() => {
                          void startTrade(tradeMoneyTotal, selectedIds);
                          closeMenus();
                        }}
                      >
                        <img
                          src="/client/ui/bag_trade_arrows.webp"
                          alt="Trade"
                          className="h-[24px] w-auto"
                        />
                      </button>
                      <DAoCButton
                        className="w-[90px] h-[24px]"
                        onClick={() => setTradeMoney(EMPTY_TRADE_MONEY)}
                      >
                        Reset
                      </DAoCButton>
                    </div>
                  </div>
                )}
              </div>
            </div>
          </div>
        </div>
      </BTUIWindow>
      {contextMenu &&
        contextMenuPosition &&
        createPortal(
          <div
            className="fixed z-[9999] min-w-[260px] rounded-md border border-neutral-700 bg-neutral-950/95 shadow-[0_8px_20px_rgba(0,0,0,0.45)] p-1 text-neutral-100"
            style={{
              left: contextMenuPosition.left,
              top: contextMenuPosition.top,
            }}
            onClick={(event) => event.stopPropagation()}
            onContextMenu={(event) => event.preventDefault()}
          >
            {renderSelectionActions(true)}

            <div className="my-1 border-t border-neutral-700"></div>
            <button
              className="w-full text-left px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800 rounded disabled:opacity-40"
              disabled={isUsingItem}
              onClick={async () => {
                await onUseItem(contextMenu.item);
                closeMenus();
              }}
            >
              {isUsingItem ? "Using item..." : "Use item"}
            </button>
          </div>,
          document.body,
        )}
      <ToastContainer position="top-right" autoClose={3000} />
    </>
  );
}

export default InventoryWindow;
