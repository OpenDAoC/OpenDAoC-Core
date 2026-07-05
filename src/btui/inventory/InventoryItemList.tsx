import {
  useLayoutEffect,
  useRef,
  useState,
  type MouseEvent,
  type ReactNode,
} from "react";
import Tooltip from "rc-tooltip";
import { InventoryItem } from "../auctionhouse";
import ItemTooltip from "../components/ItemTooltip";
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
  onBackgroundClick?: () => void;
  onRowContextMenu?: (event: MouseEvent, item: InventoryItem) => void;
  getItemStatus?: (item: InventoryItem) => string | undefined;
  getTooltipExtra?: (item: InventoryItem) => ReactNode;
  renderSubtitle?: (item: InventoryItem) => ReactNode;
  renderRightMeta?: (item: InventoryItem) => ReactNode;
  selectedClassName?: string;
  hoverClassName?: string;
  dimmedClassName?: string;
  statusClassName?: string;
  rowSpacingClassName?: string;
  rowPaddingClassName?: string;
  columns?: 1 | 2;
}

export default function InventoryItemList({
  items,
  selectedIds,
  iconVersion,
  playerLevel = 1,
  sortBy = "objectType",
  disabledIds = [],
  dimmedIds = [],
  onToggleItem,
  onBackgroundClick,
  onRowContextMenu,
  getItemStatus,
  getTooltipExtra,
  renderSubtitle,
  renderRightMeta,
  selectedClassName = "text-yellow-400",
  hoverClassName = "hover:border-neutral-400",
  dimmedClassName = "opacity-45 grayscale",
  statusClassName = "text-amber-300",
  rowSpacingClassName = "py-1",
  rowPaddingClassName = "px-2",
  columns = 1,
}: InventoryItemListProps) {
  const disabledSet = new Set(disabledIds);
  const dimmedSet = new Set(dimmedIds);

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

    if (item.isEmptySlot) {
      return (
        <div
          key={item.objectId}
          data-item-index={itemIndex}
          className={`block w-full break-inside-avoid snap-start rounded ${rowPaddingClassName} ${rowSpacingClassName} border border-transparent`}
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

    return (
      <button
        key={item.objectId}
        data-item-index={itemIndex}
        onClick={() => onToggleItem(item)}
        onContextMenu={(event) => onRowContextMenu?.(event, item)}
        disabled={disabled}
        className={`block w-full break-inside-avoid snap-start text-left rounded ${rowPaddingClassName} ${rowSpacingClassName} transition border outline-none ring-0 focus:outline-none focus-visible:outline-none focus:ring-0 focus-visible:ring-0 focus:border-transparent focus-visible:border-transparent ${
          disabled
            ? "border-amber-400/70 bg-amber-950/20 opacity-80"
            : "border-transparent"
        } ${selected ? selectedClassName : hoverClassName} ${
          dimmed ? dimmedClassName : ""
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
                <>
                  <ItemTooltip
                    item={item}
                    showIcon={true}
                    playerLevel={playerLevel}
                  />
                  {getTooltipExtra?.(item)}
                </>
              }
            >
              <div
                className={`w-[24px] h-[24px] rounded ${
                  disabled ? "animate-pulse" : ""
                }`}
                style={{
                  background: getItemImageUrl2(item.model, 0.75, iconVersion),
                }}
              ></div>
            </Tooltip>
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
            {item.isVaultItem && (
              <div className="text-[10px] uppercase tracking-[0.15em] text-blue-300 font-bold">
                [V]
              </div>
            )}
            {status && (
              <div
                className={`text-[10px] uppercase tracking-[0.15em] ${statusClassName}`}
              >
                {status}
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
  };

  const handleBackgroundClick = (event: MouseEvent) => {
    if (event.target === event.currentTarget) {
      onBackgroundClick?.();
    }
  };

  if (columns > 1) {
    const perColumn =
      rowsPerColumn ?? Math.max(1, Math.ceil(items.length / columns));
    const columnGroups: InventoryItem[][] = [];
    for (let i = 0; i < items.length; i += perColumn) {
      columnGroups.push(items.slice(i, i + perColumn));
    }
    if (columnGroups.length === 0) {
      columnGroups.push([]);
    }

    return (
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
    );
  }

  return (
    <div
      className="grid grid-cols-1 content-start min-h-full"
      onClick={handleBackgroundClick}
    >
      {items.map(renderItem)}
    </div>
  );
}
