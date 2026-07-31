import {
  useLayoutEffect,
  useRef,
  useState,
  type MouseEvent,
  type ReactNode,
} from "react";
import { createPortal } from "react-dom";
import { InventoryItem } from "../auctionhouse";
import OverlayItemTooltip from "../components/OverlayItemTooltip";
import { getItemImageUrl2, type IconVersion } from "../../util";
import DAoCGold from "../components/DAoCGold";

interface InventoryItemListProps {
  items: InventoryItem[];
  selectedIds: string[];
  iconVersion?: IconVersion;
  playerLevel?: number;
  sortBy?:
    | "orderReceived"
    | "objectType"
    | "price"
    | "level"
    | "name"
    | "bagSlot";
  disabledIds?: string[];
  dimmedIds?: string[];
  onToggleItem: (item: InventoryItem) => void;
  // Double-clicking a row. The two single clicks still fire first (toggling
  // selection on and back off), so this needs no debounce on the caller side.
  onItemDoubleClick?: (item: InventoryItem) => void;
  onBackgroundClick?: () => void;
  onRowContextMenu?: (event: MouseEvent, item: InventoryItem) => void;
  getItemStatus?: (item: InventoryItem) => string | undefined;
  getTooltipExtra?: (item: InventoryItem) => ReactNode;
  // Opt-in tooltip comparison mode: return the currently equipped item(s) that
  // the hovered item would replace, and they render to the left of the hovered
  // item's tooltip, each labeled with its equip slot.
  getTooltipCompareItems?: (item: InventoryItem) => InventoryItem[];
  renderSubtitle?: (item: InventoryItem) => ReactNode;
  renderRightMeta?: (item: InventoryItem) => ReactNode;
  selectedClassName?: string;
  hoverClassName?: string;
  dimmedClassName?: string;
  statusClassName?: string;
  rowSpacingClassName?: string;
  rowPaddingClassName?: string;
  columns?: 1 | 2;
  // Suppress the built-in price readout shown when sorting by price (e.g. when
  // the caller renders its own price via renderRightMeta, as the CM does).
  hideSortPrice?: boolean;
  // Show the small [V] badge on vault-sourced items. Off by default; only the
  // future cross-container search view (which mixes inventory + vault results)
  // needs to distinguish where an item came from.
  showVaultTag?: boolean;
  // "balanced" (default) fills each column to capacity then flows into the next,
  // sized to fit without scrolling. "scroll" keeps a fixed column count filled
  // top-to-bottom and lets the list scroll vertically, for long lists like
  // vaults.
  columnFlow?: "balanced" | "scroll";
  dragEnabled?: boolean;
  onMoveItem?: (
    item: InventoryItem,
    targetSlot: number | null,
    count?: number,
    dropContainer?: string | null,
  ) => void;
  onDragActiveChange?: (active: boolean) => void;
  // Slot currently hovered as a drop target during a drag. Driven by the parent
  // so both the inventory and vault lists can highlight the same target.
  dropTargetSlot?: number | null;
  onDragOverSlotChange?: (slot: number | null) => void;
  // Identifier of the container this list represents ("inventory" / "vault"),
  // used to resolve which side a cross-container drop lands on.
  dropContainerId?: string;
  // When set, drops resolve to a whole container rather than a specific slot:
  // dropping over the other container moves the item into its next free slot.
  // Used for non-bag sorts where no per-slot targets are rendered.
  containerDropMode?: boolean;
  onDragOverContainerChange?: (container: string | null) => void;
  // When false, drags can still start (so equip drops keep working) but
  // releasing over a slot or container does nothing — used by sorted views
  // where reordering by drag has no meaning.
  moveDropsEnabled?: boolean;
  // When set, elements carrying data-equip-slot (the equipped-weapons row) are
  // drop targets too: releasing over one equips the dragged item into that
  // slot instead of moving it.
  onEquipToSlot?: (item: InventoryItem, slot: number, count?: number) => void;
  onDragOverEquipSlotChange?: (slot: number | null) => void;
}

const DRAG_THRESHOLD = 5;

export default function InventoryItemList({
  items,
  selectedIds,
  iconVersion,
  playerLevel = 1,
  sortBy = "objectType",
  disabledIds = [],
  dimmedIds = [],
  onToggleItem,
  onItemDoubleClick,
  onBackgroundClick,
  onRowContextMenu,
  getItemStatus,
  getTooltipExtra,
  getTooltipCompareItems,
  renderSubtitle,
  renderRightMeta,
  selectedClassName = "text-yellow-400",
  hoverClassName = "hover:border-neutral-400",
  dimmedClassName = "opacity-45 grayscale",
  statusClassName = "text-amber-300",
  rowSpacingClassName = "py-1",
  rowPaddingClassName = "px-2",
  columns = 1,
  hideSortPrice = false,
  showVaultTag = false,
  columnFlow = "balanced",
  dragEnabled = false,
  onMoveItem,
  onDragActiveChange,
  dropTargetSlot = null,
  onDragOverSlotChange,
  dropContainerId,
  containerDropMode = false,
  onDragOverContainerChange,
  moveDropsEnabled = true,
  onEquipToSlot,
  onDragOverEquipSlotChange,
}: InventoryItemListProps) {
  const disabledSet = new Set(disabledIds);
  const dimmedSet = new Set(dimmedIds);

  // Drag-to-move (bag mode only). Left-press an item, move past a small
  // threshold to begin dragging a ghost, then release over another slot to
  // move the item there. Movement below the threshold is treated as a normal
  // click so selecting items still works.
  const pendingDragRef = useRef<{
    item: InventoryItem;
    startX: number;
    startY: number;
  } | null>(null);
  const draggedRef = useRef(false);
  // Set when a press should not be treated as a plain click (e.g. it opened the
  // stack-split popup), so the trailing click doesn't toggle selection.
  const suppressClickRef = useRef(false);
  const [dragState, setDragState] = useState<{
    item: InventoryItem;
    x: number;
    y: number;
    // Present only when splitting a stack: the sub-count being moved.
    count?: number;
  } | null>(null);

  // Stack-split popup (bag mode, shift-left-click on a stack of count > 1).
  const [splitPopup, setSplitPopup] = useState<{
    item: InventoryItem;
    count: number;
    x: number;
    y: number;
  } | null>(null);

  // Resolve the inventory slot under a point by reading it straight off the DOM,
  // so a drop can land on either list — slot numbers are unique across both the
  // backpack (40-79) and vault (110-149) ranges.
  const getSlotAtPoint = (x: number, y: number): number | null => {
    const el = document.elementFromPoint(x, y);
    const slotEl = el?.closest("[data-slot]");
    if (!slotEl) {
      return null;
    }
    const slot = Number(slotEl.getAttribute("data-slot"));
    return Number.isNaN(slot) ? null : slot;
  };

  // Resolve which drop container (if any) sits under a point, ignoring the
  // list's own container so only a genuine cross-container drop is reported.
  const getDropContainerAtPoint = (x: number, y: number): string | null => {
    const el = document.elementFromPoint(x, y);
    const containerEl = el?.closest("[data-drop-container]");
    const container = containerEl?.getAttribute("data-drop-container") ?? null;
    return container && container !== dropContainerId ? container : null;
  };

  // Resolve the equip slot (weapon row cell) under a point, if any.
  const getEquipSlotAtPoint = (x: number, y: number): number | null => {
    if (!onEquipToSlot) {
      return null;
    }
    const el = document.elementFromPoint(x, y);
    const slotEl = el?.closest("[data-equip-slot]");
    if (!slotEl) {
      return null;
    }
    const slot = Number(slotEl.getAttribute("data-equip-slot"));
    return Number.isNaN(slot) ? null : slot;
  };

  // During a drag, highlight either the equip slot, the slot under the cursor
  // (bag mode) or the destination container (container-drop mode).
  const updateDropHighlight = (x: number, y: number) => {
    const equipSlot = getEquipSlotAtPoint(x, y);
    onDragOverEquipSlotChange?.(equipSlot);
    if (equipSlot != null || !moveDropsEnabled) {
      onDragOverSlotChange?.(null);
      onDragOverContainerChange?.(null);
      return;
    }
    if (containerDropMode) {
      onDragOverContainerChange?.(getDropContainerAtPoint(x, y));
      onDragOverSlotChange?.(null);
    } else {
      onDragOverSlotChange?.(getSlotAtPoint(x, y));
    }
  };

  // Commit a drop at a point: an equip slot in the weapons row, an exact slot
  // in bag mode, or the next free slot of the destination container in
  // container-drop mode.
  const commitDropAtPoint = (
    item: InventoryItem,
    x: number,
    y: number,
    count?: number,
  ) => {
    const equipSlot = getEquipSlotAtPoint(x, y);
    if (equipSlot != null) {
      onEquipToSlot?.(item, equipSlot, count);
      return;
    }
    if (!moveDropsEnabled) {
      return;
    }
    if (containerDropMode) {
      const container = getDropContainerAtPoint(x, y);
      if (container) {
        onMoveItem?.(item, null, count, container);
      }
      return;
    }
    const targetSlot = getSlotAtPoint(x, y);
    if (targetSlot != null && targetSlot !== item.slot) {
      onMoveItem?.(item, targetSlot, count);
    }
  };

  const handleItemMouseDown = (
    event: MouseEvent<HTMLButtonElement>,
    item: InventoryItem,
  ) => {
    if (!dragEnabled || event.button !== 0 || item.isEmptySlot) {
      return;
    }

    // Shift-left-click a stack (count > 1) opens the split popup. Any other
    // shift-click is left to the window-drag gesture on #mainBTUI, and never
    // starts an item drag.
    if (event.shiftKey) {
      if (item.count > 1 && !dragState) {
        event.preventDefault();
        event.stopPropagation();
        suppressClickRef.current = true;
        setSplitPopup({
          item,
          count: 1,
          x: event.clientX,
          y: event.clientY,
        });
      }
      return;
    }

    // A carry (post-split) drag is in progress — the window listener handles
    // the drop; don't start a second drag here.
    if (dragState) {
      return;
    }

    pendingDragRef.current = {
      item,
      startX: event.clientX,
      startY: event.clientY,
    };
    draggedRef.current = false;

    const onMove = (moveEvent: globalThis.MouseEvent) => {
      const pending = pendingDragRef.current;
      if (!pending) {
        return;
      }
      const dx = moveEvent.clientX - pending.startX;
      const dy = moveEvent.clientY - pending.startY;
      if (!draggedRef.current && Math.hypot(dx, dy) < DRAG_THRESHOLD) {
        return;
      }
      if (!draggedRef.current) {
        onDragActiveChange?.(true);
      }
      draggedRef.current = true;
      setDragState({
        item: pending.item,
        x: moveEvent.clientX,
        y: moveEvent.clientY,
      });
      updateDropHighlight(moveEvent.clientX, moveEvent.clientY);
    };

    const onUp = (upEvent: globalThis.MouseEvent) => {
      window.removeEventListener("mousemove", onMove);
      window.removeEventListener("mouseup", onUp);
      const pending = pendingDragRef.current;
      pendingDragRef.current = null;
      setDragState(null);
      if (draggedRef.current) {
        onDragActiveChange?.(false);
        onDragOverSlotChange?.(null);
        onDragOverContainerChange?.(null);
        onDragOverEquipSlotChange?.(null);
      }
      if (!draggedRef.current || !pending) {
        return;
      }
      commitDropAtPoint(pending.item, upEvent.clientX, upEvent.clientY);
    };

    window.addEventListener("mousemove", onMove);
    window.addEventListener("mouseup", onUp);
  };

  // Begin a "carry" drag after the user accepts a stack split. Unlike the
  // press-hold drag above, the mouse button is already released, so the ghost
  // follows the cursor and the next press drops it. The drop press is caught in
  // the capture phase and stopped so it can't reach item handlers (which would
  // start a new drag or toggle selection) and its trailing click is swallowed.
  const startCarry = (
    item: InventoryItem,
    count: number,
    startX: number,
    startY: number,
  ) => {
    onDragActiveChange?.(true);
    setDragState({
      item,
      x: startX,
      y: startY,
      count,
    });
    updateDropHighlight(startX, startY);

    const onMove = (moveEvent: globalThis.MouseEvent) => {
      setDragState((previous) =>
        previous
          ? {
              ...previous,
              x: moveEvent.clientX,
              y: moveEvent.clientY,
            }
          : previous,
      );
      updateDropHighlight(moveEvent.clientX, moveEvent.clientY);
    };

    const cleanup = () => {
      window.removeEventListener("mousemove", onMove);
      window.removeEventListener("mousedown", onDown, true);
      setDragState(null);
      onDragActiveChange?.(false);
      onDragOverSlotChange?.(null);
      onDragOverContainerChange?.(null);
      onDragOverEquipSlotChange?.(null);
    };

    const onDown = (downEvent: globalThis.MouseEvent) => {
      downEvent.preventDefault();
      downEvent.stopPropagation();
      // Swallow the click that follows this press so it can't toggle selection.
      const swallowClick = (clickEvent: globalThis.MouseEvent) => {
        clickEvent.preventDefault();
        clickEvent.stopPropagation();
        window.removeEventListener("click", swallowClick, true);
      };
      window.addEventListener("click", swallowClick, true);
      window.setTimeout(
        () => window.removeEventListener("click", swallowClick, true),
        400,
      );

      cleanup();

      commitDropAtPoint(item, downEvent.clientX, downEvent.clientY, count);
    };

    window.addEventListener("mousemove", onMove);
    window.addEventListener("mousedown", onDown, true);
  };

  const clampSplitCount = (value: number, max: number) =>
    Math.max(1, Math.min(max, Number.isNaN(value) ? 1 : value));

  const acceptSplit = (startX: number, startY: number) => {
    if (!splitPopup) {
      return;
    }
    const { item, count } = splitPopup;
    setSplitPopup(null);
    startCarry(item, count, startX, startY);
  };

  // For multi-column layouts we fill each column sequentially up to the number
  // of rows that fit the container height (same capacity a single column would
  // show), then flow into the next column. This avoids the CSS multi-column
  // quirk where an overflow column spawns a horizontal scrollbar that steals
  // vertical space and drops the first column's capacity by an item.
  const columnsRef = useRef<HTMLDivElement>(null);
  const [rowsPerColumn, setRowsPerColumn] = useState<number | null>(null);

  useLayoutEffect(() => {
    if (columns <= 1) {
      setRowsPerColumn(null);
      return;
    }

    const container = columnsRef.current;
    if (!container) {
      return;
    }

    const measure = () => {
      const firstItem = container.querySelector("button");
      const itemHeight = firstItem?.getBoundingClientRect().height ?? 0;
      const containerHeight = container.clientHeight;
      if (itemHeight > 0 && containerHeight > 0) {
        // Small tolerance so a row that fits within a sub-pixel of the bottom
        // still counts (matches what the single-column view shows).
        setRowsPerColumn(
          Math.max(1, Math.floor(containerHeight / itemHeight + 0.3)),
        );
      }
    };

    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(container);
    return () => observer.disconnect();
  }, [columns, items.length]);

  const indexByObjectId = new Map(items.map((item, i) => [item.objectId, i]));

  const renderItem = (item: InventoryItem) => {
    const itemIndex = indexByObjectId.get(item.objectId) ?? -1;
    const isDropTarget =
      dropTargetSlot != null &&
      item.slot === dropTargetSlot &&
      dragState?.item.objectId !== item.objectId;

    if (item.isEmptySlot) {
      return (
        <div
          key={item.objectId}
          data-item-index={itemIndex}
          data-slot={item.slot}
          className={`block w-full break-inside-avoid snap-start rounded ${rowPaddingClassName} ${rowSpacingClassName} border ${
            isDropTarget ? "border-yellow-400/70" : "border-transparent"
          }`}
        >
          <div className="flex items-center gap-1">
            <div className="w-[24px] h-[24px] rounded border border-dashed border-neutral-700/50 bg-neutral-800/20"></div>
          </div>
        </div>
      );
    }

    const selected = selectedIds.includes(item.objectId);
    const disabled = disabledSet.has(item.objectId);
    const dimmed = dimmedSet.has(item.objectId);
    const status = getItemStatus?.(item);

    const isDragSource =
      dragState != null && dragState.item.objectId === item.objectId;

    return (
      <button
        key={item.objectId}
        data-item-index={itemIndex}
        data-slot={item.slot}
        onMouseDown={(event) => handleItemMouseDown(event, item)}
        onClick={() => {
          if (draggedRef.current) {
            draggedRef.current = false;
            return;
          }
          if (suppressClickRef.current) {
            suppressClickRef.current = false;
            return;
          }
          onToggleItem(item);
        }}
        onDoubleClick={() => {
          if (draggedRef.current || suppressClickRef.current) {
            return;
          }
          onItemDoubleClick?.(item);
        }}
        onContextMenu={(event) => onRowContextMenu?.(event, item)}
        disabled={disabled}
        className={`relative block w-full break-inside-avoid snap-start text-left rounded ${rowPaddingClassName} ${rowSpacingClassName} transition border outline-none ring-0 focus:outline-none focus-visible:outline-none focus:ring-0 focus-visible:ring-0 focus:border-transparent focus-visible:border-transparent ${
          disabled
            ? "border-amber-400/70 bg-amber-950/20 opacity-80"
            : isDropTarget
              ? "border-yellow-400/70"
              : "border-transparent"
        } ${selected ? selectedClassName : hoverClassName} ${
          dimmed ? dimmedClassName : ""
        } ${isDragSource ? "opacity-40" : ""} ${
          dragEnabled ? "cursor-grab" : ""
        }`}
      >
        <div className="flex items-center justify-between gap-2">
          <div className="flex items-center gap-1 min-w-0">
            <OverlayItemTooltip
              item={item}
              playerLevel={playerLevel}
              compareItems={getTooltipCompareItems?.(item)}
              extra={getTooltipExtra?.(item)}
            >
              <div
                className={`w-[24px] h-[24px] rounded ${
                  disabled ? "animate-pulse" : ""
                }`}
                style={{
                  background: getItemImageUrl2(item.model, 0.75, iconVersion),
                }}
              ></div>
            </OverlayItemTooltip>
            <div className="min-w-0">
              <div className="text-sm ysabeauBold truncate">
                {item.count > 1 ? `${item.name} x${item.count}` : item.name}
              </div>
              {renderSubtitle && (
                <div className="truncate text-[10px] leading-[11px] text-neutral-400">
                  {renderSubtitle(item)}
                </div>
              )}
            </div>
          </div>
          <div className="shrink-0 flex items-center gap-2">
            {renderRightMeta?.(item)}
            {showVaultTag && item.isVaultItem && (
              <div className="text-[10px] uppercase text-blue-300 font-bold">
                [V]
              </div>
            )}
            {sortBy === "price" && !hideSortPrice && (
              <div className="text-xs text-right text-neutral-200">
                <DAoCGold price={item.price || 0} />
              </div>
            )}
            {item.isLocked && (
              <img
                src="/client/ui/lock.webp"
                alt="Locked"
                title="Locked — can't be sold, dropped, destroyed, traded, salvaged or moved into shared storage"
                draggable={false}
                className="h-[14px] w-auto"
              />
            )}
          </div>
        </div>
        {/* Overlaid (absolute) so the status label never adds to the row's
            intrinsic width — otherwise a content-sized list widens when a
            status such as "Salvaging" appears. */}
        {status && (
          <div
            className={`pointer-events-none absolute right-2 top-1/2 -translate-y-1/2 rounded bg-neutral-950/70 px-1 text-[10px] font-bold uppercase ${statusClassName}`}
          >
            {status}
          </div>
        )}
      </button>
    );
  };

  const handleBackgroundClick = (event: MouseEvent) => {
    if (event.target === event.currentTarget) {
      onBackgroundClick?.();
    }
  };

  // Rendered into document.body so it escapes the BTUI window's `transform:
  // scale()` on #mainBTUI — a transformed ancestor becomes the containing block
  // for position:fixed, which would otherwise scale/offset the ghost away from
  // the real cursor.
  const dragGhost =
    dragState &&
    createPortal(
      <div
        className="pointer-events-none fixed z-[10000]"
        style={{ left: dragState.x - 10, top: dragState.y - 12 }}
      >
        <div
          className="relative w-[24px] h-[24px] rounded shadow-[0_2px_6px_rgba(0,0,0,0.6)]"
          style={{
            background: getItemImageUrl2(
              dragState.item.model,
              0.75,
              iconVersion,
            ),
          }}
        >
          {dragState.count != null && (
            <div className="absolute -bottom-1 -right-1 rounded bg-neutral-950/90 px-1 text-[10px] font-bold leading-[14px] text-yellow-300 shadow">
              {dragState.count}
            </div>
          )}
        </div>
      </div>,
      document.body,
    );

  const splitPopupNode =
    splitPopup &&
    createPortal(
      (() => {
        const max = splitPopup.item.count;
        const POPUP_W = 160;
        const POPUP_H = 190;
        const left = Math.min(
          Math.max(8, splitPopup.x),
          window.innerWidth - POPUP_W - 8,
        );
        const top = Math.min(
          Math.max(8, splitPopup.y),
          window.innerHeight - POPUP_H - 8,
        );
        const setCount = (value: number) =>
          setSplitPopup((previous) =>
            previous
              ? {
                  ...previous,
                  count: clampSplitCount(value, previous.item.count),
                }
              : previous,
          );
        return (
          <>
            <div
              className="fixed inset-0 z-[9999]"
              onMouseDown={() => setSplitPopup(null)}
            />
            <div
              className="fixed z-[10000] w-[160px] rounded-md border border-neutral-700 bg-neutral-950/95 p-3 text-neutral-100 shadow-[0_8px_20px_rgba(0,0,0,0.45)]"
              style={{ left, top }}
              onMouseDown={(event) => event.stopPropagation()}
            >
              <div className="mb-2 truncate text-center text-sm ysabeauBold">
                {splitPopup.item.name}
              </div>
              <div className="mb-3 flex items-center justify-center gap-2">
                <button
                  className="flex h-[24px] w-[24px] items-center justify-center rounded border border-neutral-700 text-neutral-200 hover:bg-neutral-800 disabled:opacity-40"
                  disabled={splitPopup.count <= 1}
                  onMouseDown={(event) => event.preventDefault()}
                  onClick={() => setCount(splitPopup.count - 1)}
                >
                  ◀
                </button>
                <input
                  type="number"
                  min={1}
                  max={max}
                  value={splitPopup.count}
                  onFocus={(event) => event.target.select()}
                  onChange={(event) =>
                    setCount(parseInt(event.target.value, 10))
                  }
                  className="w-[52px] rounded border border-neutral-700 bg-neutral-900 px-1 py-0.5 text-center text-sm text-neutral-100 outline-none"
                />
                <button
                  className="flex h-[24px] w-[24px] items-center justify-center rounded border border-neutral-700 text-neutral-200 hover:bg-neutral-800 disabled:opacity-40"
                  disabled={splitPopup.count >= max}
                  onMouseDown={(event) => event.preventDefault()}
                  onClick={() => setCount(splitPopup.count + 1)}
                >
                  ▶
                </button>
              </div>
              <button
                className="mb-1 w-full rounded px-3 py-1 text-sm text-neutral-100 hover:bg-neutral-800"
                onClick={(event) => acceptSplit(event.clientX, event.clientY)}
              >
                Accept
              </button>
              <button
                className="w-full rounded px-3 py-1 text-sm text-neutral-400 hover:bg-neutral-800"
                onClick={() => setSplitPopup(null)}
              >
                Cancel
              </button>
            </div>
          </>
        );
      })(),
      document.body,
    );

  // Fixed column count filled top-to-bottom (column 1 first, then column 2),
  // sized to grow past the container so the list scrolls vertically instead of
  // spilling overflow into extra columns. Used for long lists like vaults.
  if (columns > 1 && columnFlow === "scroll") {
    const perColumn = Math.max(1, Math.ceil(items.length / columns));
    const columnGroups: InventoryItem[][] = [];
    for (let i = 0; i < items.length; i += perColumn) {
      columnGroups.push(items.slice(i, i + perColumn));
    }
    if (columnGroups.length === 0) {
      columnGroups.push([]);
    }

    return (
      <>
        <div className="flex min-h-full gap-2" onClick={handleBackgroundClick}>
          {columnGroups.map((group, index) => (
            <div key={index} className="flex min-w-0 flex-1 flex-col">
              {group.map(renderItem)}
            </div>
          ))}
        </div>
        {dragGhost}
        {splitPopupNode}
      </>
    );
  }

  if (columns > 1) {
    // Never spill past the configured column count: a measured capacity a row
    // or two short of what the list needs would otherwise open a third column
    // and shrink every column to a third of the width.
    const perColumn = Math.max(
      rowsPerColumn ?? 0,
      Math.ceil(items.length / columns),
      1,
    );
    const columnGroups: InventoryItem[][] = [];
    for (let i = 0; i < items.length; i += perColumn) {
      columnGroups.push(items.slice(i, i + perColumn));
    }
    // Always render the full set of columns so each keeps the same width even
    // when the items all fit in the first one.
    while (columnGroups.length < columns) {
      columnGroups.push([]);
    }

    return (
      <>
        <div
          ref={columnsRef}
          className="flex h-full gap-2"
          onClick={handleBackgroundClick}
        >
          {columnGroups.map((group, index) => (
            <div key={index} className="flex min-w-0 flex-1 flex-col">
              {group.map(renderItem)}
            </div>
          ))}
        </div>
        {dragGhost}
        {splitPopupNode}
      </>
    );
  }

  return (
    <>
      <div
        className="grid grid-cols-1 content-start min-h-full"
        onClick={handleBackgroundClick}
      >
        {items.map(renderItem)}
      </div>
      {dragGhost}
      {splitPopupNode}
    </>
  );
}
