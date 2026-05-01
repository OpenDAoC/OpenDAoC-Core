import { useEffect, useMemo, useState } from "react";
import { createPortal } from "react-dom";
import { ToastContainer } from "react-toastify";
import BTUIWindow from "../components/BTUIWindow";
import DAoCButton from "../components/DAoCButton";
import ItemTooltip from "../components/ItemTooltip";
import Tooltip from "rc-tooltip";
import { InventoryItem } from "../auctionhouse";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { WindowType, getItemImageUrl2 } from "../../util";
import { useIconVersion } from "../hooks/useIconVersion";
import IconVersionPicker from "../components/IconVersionPicker";
import {
  moveVaultItemsToBackpack,
  salvageItems,
  sellItems,
} from "../api/inventory";
import DAoCGold from "../components/DAoCGold";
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

type SortKey = "objectType" | "price" | "level";
type SortDirection = "asc" | "desc";

interface ContextMenuState {
  x: number;
  y: number;
  item: InventoryItem;
}

function InventoryWindow() {
  const SIZE = {
    Width: 461,
    Height: 790,
  };

  const { playerInfo } = usePlayerInfo();
  const { iconVersion, showPicker, setIconVersion } = useIconVersion();
  const [viewingVault, setViewingVault] = useState(false);
  const { inventoryItems, refetchInventory } = usePlayerInventory(viewingVault);
  const [selectedIds, setSelectedIds] = useState<string[]>([]);
  const [sortBy, setSortBy] = useState<SortKey>("objectType");
  const [sortDirection, setSortDirection] = useState<SortDirection>("asc");
  const [isSalvaging, setIsSalvaging] = useState(false);
  const [isMovingVaultItems, setIsMovingVaultItems] = useState(false);
  const [isSellingItems, setIsSellingItems] = useState(false);
  const [salvagingIds, setSalvagingIds] = useState<string[]>([]);
  const [contextMenu, setContextMenu] = useState<ContextMenuState | null>(null);
  const [actionsMenuOpen, setActionsMenuOpen] = useState(false);
  const [sortSubmenuOpen, setSortSubmenuOpen] = useState(false);
  const [sellReward, setSellReward] = useState<SellRewardState | null>(null);
  const [sellError, setSellError] = useState<SellErrorState | null>(null);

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
    next.sort((a, b) => {
      const direction = sortDirection === "asc" ? 1 : -1;

      if (sortBy === "objectType") {
        return ((a.object_type || 0) - (b.object_type || 0)) * direction;
      }

      if (sortBy === "price") {
        return ((a.price || 0) - (b.price || 0)) * direction;
      }

      return ((a.level || 0) - (b.level || 0)) * direction;
    });

    return next;
  }, [inventoryItems, sortBy, sortDirection]);

  const closeMenus = () => {
    setContextMenu(null);
    setActionsMenuOpen(false);
    setSortSubmenuOpen(false);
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

  const onRowContextMenu = (event: React.MouseEvent, item: InventoryItem) => {
    event.preventDefault();
    event.stopPropagation();
    if (!selectedIds.includes(item.objectId)) {
      setSelectedIds((previous) => [...new Set([...previous, item.objectId])]);
    }
    setActionsMenuOpen(false);
    setSortSubmenuOpen(false);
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
              className="flex items-center gap-2 px-2 py-1 text-xs rounded hover:bg-neutral-900"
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
        className="w-full text-left px-3 py-1 text-sm hover:bg-neutral-800 rounded disabled:opacity-40"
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
          className="w-full text-left px-3 py-1 text-sm hover:bg-neutral-800 rounded disabled:opacity-40"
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
          sellError ? "bg-red-950/70 text-red-200" : "hover:bg-neutral-800"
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
        width={SIZE.Width}
        height={SIZE.Height}
        type={WindowType.Inventory}
        containerClassName={`w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      >
        <div className="ysabeau w-full">
          <div className="text-sm relative pl-[11px] pr-[34px] bg_61p w-[461px] h-[756px] select-none text-white flex flex-col">
            <div className="pt-2 pb-1 flex justify-between items-center">
              <div className="text-lg ysabeauBold">
                {viewingVault ? "Vault" : "Inventory"}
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
                  }}
                >
                  Actions
                </DAoCButton>

                {actionsMenuOpen && (
                  <div className="absolute right-0 top-[30px] z-[9999] min-w-[320px] rounded-md border border-neutral-700 bg-black/95 shadow-[0_8px_20px_rgba(0,0,0,0.45)] p-1 text-left">
                    <div className="relative">
                      <button
                        className="w-full text-left px-3 py-1 text-sm hover:bg-neutral-800 rounded flex justify-between items-center"
                        onClick={() => setSortSubmenuOpen((open) => !open)}
                      >
                        <span>Sort By</span>
                        <span>{sortSubmenuOpen ? "-" : ">"}</span>
                      </button>

                      {sortSubmenuOpen && (
                        <div className="ml-2 mt-1 rounded border border-neutral-700 bg-black/90 p-1">
                          <button
                            className="w-full text-left px-3 py-1 text-sm hover:bg-neutral-800 rounded"
                            onClick={() => {
                              setSortBy("price");
                              setSortDirection("asc");
                              closeMenus();
                            }}
                          >
                            Price ASC
                          </button>
                          <button
                            className="w-full text-left px-3 py-1 text-sm hover:bg-neutral-800 rounded"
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

                    <button
                      className="w-full text-left px-3 py-1 text-sm hover:bg-neutral-800 rounded"
                      onClick={() => {
                        onSelectAll();
                        closeMenus();
                      }}
                    >
                      Select all
                    </button>

                    <button
                      className="w-full text-left px-3 py-1 text-sm hover:bg-neutral-800 rounded"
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

            <div className="min-h-0 h-[660px] overflow-y-auto border border-neutral-700/60 rounded p-1">
              <div className="grid grid-cols-1">
                {sortedItems.map((item) => {
                  const selected = selectedIds.includes(item.objectId);
                  const isBeingSalvaged = salvagingIds.includes(item.objectId);
                  return (
                    <button
                      key={item.objectId}
                      onClick={() => onToggleItem(item)}
                      onContextMenu={(event) => onRowContextMenu(event, item)}
                      disabled={isBeingSalvaged}
                      className={`text-left rounded px-2 py-1 transition border outline-none ring-0 focus:outline-none focus-visible:outline-none focus:ring-0 focus-visible:ring-0 focus:border-transparent focus-visible:border-transparent ${
                        isBeingSalvaged
                          ? "border-amber-400/70 bg-amber-950/20 opacity-80"
                          : "border-transparent"
                      } ${
                        selected
                          ? "text-yellow-400"
                          : "hover:border-neutral-400"
                      }`}
                    >
                      <div className="flex items-center justify-between gap-2">
                        <div className="flex items-center gap-1 min-w-0">
                          <Tooltip
                            overlayClassName="pop-in"
                            destroyTooltipOnHide={true}
                            placement="right"
                            trigger={["hover"]}
                            overlay={
                              <ItemTooltip
                                item={item}
                                showIcon={true}
                                playerLevel={playerInfo?.level || 1}
                              />
                            }
                          >
                            <div
                              className={`w-[24px] h-[24px] rounded ${
                                isBeingSalvaged ? "animate-pulse" : ""
                              }`}
                              style={{
                                background: getItemImageUrl2(
                                  item.model,
                                  0.75,
                                  iconVersion,
                                ),
                              }}
                            ></div>
                          </Tooltip>
                          <div className="min-w-0">
                            <div className="text-sm ysabeauBold truncate">
                              {item.count > 1
                                ? `${item.name} x${item.count}`
                                : item.name}
                            </div>
                          </div>
                        </div>
                        <div className="shrink-0 flex items-center gap-2">
                          {item.isVaultItem && (
                            <div className="text-[10px] uppercase tracking-[0.15em] text-blue-300 font-bold">
                              [V]
                            </div>
                          )}
                          {isBeingSalvaged && (
                            <div className="text-[10px] uppercase tracking-[0.15em] text-amber-300">
                              Salvaging
                            </div>
                          )}
                          {sortBy === "price" && (
                            <div className="text-xs text-right text-neutral-200">
                              <DAoCGold price={item.price || 0} />
                            </div>
                          )}
                        </div>
                      </div>
                    </button>
                  );
                })}
              </div>
            </div>
          </div>
        </div>
      </BTUIWindow>
      {contextMenu &&
        contextMenuPosition &&
        createPortal(
          <div
            className="fixed z-[9999] min-w-[260px] rounded-md border border-neutral-700 bg-black/95 shadow-[0_8px_20px_rgba(0,0,0,0.45)] p-1"
            style={{
              left: contextMenuPosition.left,
              top: contextMenuPosition.top,
            }}
            onClick={(event) => event.stopPropagation()}
            onContextMenu={(event) => event.preventDefault()}
          >
            {renderSelectionActions(true)}
          </div>,
          document.body,
        )}
      <ToastContainer position="top-right" autoClose={3000} />
    </>
  );
}

export default InventoryWindow;
