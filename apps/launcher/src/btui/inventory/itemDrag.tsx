import { createPortal } from "react-dom";
import { InventoryItem } from "../auctionhouse";
import { getItemImageUrl2, type IconVersion } from "../../util";

// How far the cursor must travel while pressed before a press turns into a
// drag. Movement below this is treated as a normal click.
export const DRAG_THRESHOLD = 5;

// Resolve the inventory slot under a point by reading it straight off the DOM,
// so a drop can land on either list — slot numbers are unique across both the
// backpack (40-79) and vault (110-149) ranges.
export function getSlotAtPoint(x: number, y: number): number | null {
  const el = document.elementFromPoint(x, y);
  const slotEl = el?.closest("[data-slot]");
  if (!slotEl) {
    return null;
  }
  const slot = Number(slotEl.getAttribute("data-slot"));
  return Number.isNaN(slot) ? null : slot;
}

interface ItemDragGhostProps {
  item: InventoryItem;
  x: number;
  y: number;
  // Present only when splitting a stack: the sub-count being moved.
  count?: number;
  iconVersion?: IconVersion;
}

// The item icon that follows the cursor during a drag. Rendered into
// document.body so it escapes the BTUI window's `transform: scale()` on
// #mainBTUI — a transformed ancestor becomes the containing block for
// position:fixed, which would otherwise scale/offset the ghost away from the
// real cursor.
export function ItemDragGhost({
  item,
  x,
  y,
  count,
  iconVersion,
}: ItemDragGhostProps) {
  return createPortal(
    <div
      className="pointer-events-none fixed z-[10000]"
      style={{ left: x - 10, top: y - 12 }}
    >
      <div
        className="relative w-[24px] h-[24px] rounded shadow-[0_2px_6px_rgba(0,0,0,0.6)]"
        style={{
          background: getItemImageUrl2(item.model, 0.75, iconVersion),
        }}
      >
        {count != null && (
          <div className="absolute -bottom-1 -right-1 rounded bg-neutral-950/90 px-1 text-[10px] font-bold leading-[14px] text-yellow-300 shadow">
            {count}
          </div>
        )}
      </div>
    </div>,
    document.body,
  );
}
