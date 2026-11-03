import { type ReactElement, type ReactNode } from "react";
import { InventoryItem } from "../auctionhouse";
import OverlayTooltip, { type OverlayTooltipPlacement } from "./OverlayTooltip";

interface Props {
  item: InventoryItem;
  playerLevel: number;
  compareItems?: InventoryItem[];
  // Extra tooltip content. ReactNodes cannot cross into the overlay window,
  // so items carrying extra content fall back to the in-window tooltip.
  extra?: ReactNode;
  placement?: OverlayTooltipPlacement;
  showIcon?: boolean;
  // Adds a "Unique item" line for random generated drops.
  showUnique?: boolean;
  children: ReactElement;
}

/** An item tooltip, drawn in the overlay window so it is not clipped by the
 *  window it was hovered in. */
export default function OverlayItemTooltip({
  item,
  playerLevel,
  compareItems,
  extra,
  placement = "right",
  showIcon = true,
  showUnique,
  children,
}: Props) {
  return (
    <OverlayTooltip
      content={{
        kind: "item",
        item,
        compareItems,
        playerLevel,
        showIcon,
        showUnique,
      }}
      extra={extra}
      placement={placement}
    >
      {children}
    </OverlayTooltip>
  );
}
