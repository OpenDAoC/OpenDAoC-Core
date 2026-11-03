import { type ReactNode } from "react";
import ItemTooltip from "./ItemTooltip";
import { InventoryItem } from "../auctionhouse";
import { inventorySlotToName } from "../templatebuilder/inventorySlotToName";

interface Props {
  item: InventoryItem;
  playerLevel: number;
  // Currently equipped item(s) the hovered item would replace, rendered to the
  // left of the hovered item's tooltip, each labeled with its equip slot.
  compareItems?: InventoryItem[];
  extra?: ReactNode;
  showIcon?: boolean;
  showUnique?: boolean;
}

export default function ItemCompareTooltip({
  item,
  playerLevel,
  compareItems = [],
  extra,
  showIcon = true,
  showUnique,
}: Props) {
  // Stat tinting only makes sense head-to-head. With two equipped candidates
  // (a ring or bracer pair) there is no single item the hovered one is being
  // measured against, so the comparison is left off.
  const counterpart = compareItems.length === 1 ? compareItems[0] : undefined;

  const hovered = (
    <>
      <ItemTooltip
        item={item}
        showIcon={showIcon}
        showUnique={showUnique}
        playerLevel={playerLevel}
        compareAgainst={counterpart}
      />
      {extra}
    </>
  );

  if (compareItems.length === 0) {
    return hovered;
  }

  const label = (text: string, equipped: boolean) => (
    <div
      className={`rounded-t-sm px-1.5 py-0.5 text-center text-[10px] font-bold uppercase tracking-wide ${
        equipped
          ? "bg-yellow-950 text-yellow-300"
          : "bg-neutral-800 text-neutral-300"
      }`}
    >
      {text}
    </div>
  );

  return (
    <div
      className="grid items-start gap-1.5"
      style={{
        // Companion windows can be narrower than two item cards. Wrap into
        // rows there, while keeping comparisons side by side on the overlay.
        width: (compareItems.length + 1) * 246 - 6,
        maxWidth: "calc(100vw - 32px)",
        gridTemplateColumns: "repeat(auto-fit, minmax(min(240px, 100%), 1fr))",
      }}
    >
      {compareItems.map((equipped) => (
        <div key={equipped.objectId} className="min-w-0 break-words">
          {label(
            equipped.slot != null
              ? `Equipped — ${inventorySlotToName(equipped.slot)}`
              : "Equipped",
            true,
          )}
          <ItemTooltip
            item={equipped}
            showIcon={showIcon}
            playerLevel={playerLevel}
            compareAgainst={counterpart ? item : undefined}
          />
        </div>
      ))}
      <div className="min-w-0 break-words">
        {label("Hovered", false)}
        {hovered}
      </div>
    </div>
  );
}
