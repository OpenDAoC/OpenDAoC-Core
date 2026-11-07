import DAoCGold from "../components/DAoCGold";
import type { InventoryItem } from "../auctionhouse";
import type { SelectionActions } from "./useSelectionActions";

const ROW =
  "flex w-full items-center justify-between gap-2 whitespace-nowrap rounded px-3 py-[3px] text-left text-[13px] text-neutral-100 hover:bg-neutral-800 hover:text-yellow-400 disabled:opacity-40 disabled:hover:bg-transparent disabled:hover:text-neutral-100";

/**
 * The old Inventory window's selection actions, as menu rows: the bar under the backpack, the settings menu
 * and the right-click menu all show this list. `primary` is the item single-item actions (use, delve, repair,
 * self craft) act on - the right-clicked one, or the only one selected.
 */
export default function SelectionActionList({
  selection,
  primary,
  onDone,
  withSelectControls = true,
}: {
  selection: SelectionActions;
  primary?: InventoryItem | null;
  onDone?: () => void;
  withSelectControls?: boolean;
}) {
  const { actions, busy, selectedIds, unlockedIds, salvageableIds, salvagingIds, sellValue } = selection;
  const item = primary ?? (selection.selectedItems.length === 1 ? selection.selectedItems[0] : null);
  const craftable = !!item && item.object_type >= 2 && item.object_type <= 45;
  const go = (action: () => unknown) => () => {
    void action();
    onDone?.();
  };

  return (
    <div className="flex flex-col">
      {withSelectControls && (
        <>
          <button className={ROW} onClick={go(selection.selectAll)}>Select all</button>
          <button className={ROW} disabled={selectedIds.length === 0} onClick={go(selection.clear)}>
            Clear selection
          </button>
          <div className="my-1 border-t border-neutral-700" />
        </>
      )}
      {item && (
        <>
          <button className={ROW} disabled={!!busy} onClick={go(() => actions.delve(item))}>Delve</button>
          <button className={ROW} disabled={!!busy || !item.chargeType} onClick={go(() => actions.use(item))}>Use</button>
          <button className={ROW} disabled={!!busy || !craftable} onClick={go(() => actions.repair(item))}>Repair</button>
          <button className={ROW} disabled={!!busy || !craftable} onClick={go(() => actions.selfCraft(item))}>Self Craft</button>
          <div className="my-1 border-t border-neutral-700" />
        </>
      )}
      <button className={ROW} disabled={!!busy || unlockedIds.length === 0} onClick={go(actions.sell)}>
        <span>{busy === "sell" ? "Selling items..." : `Sell selected (${unlockedIds.length})`}</span>
        {unlockedIds.length > 0 && <DAoCGold price={sellValue} small />}
      </button>
      {salvagingIds.length > 0 ? (
        <button className={ROW} disabled={!!busy} onClick={go(actions.cancelSalvage)}>Cancel salvage</button>
      ) : (
        <button className={ROW} disabled={!!busy || salvageableIds.length === 0} onClick={go(actions.salvage)}>
          Salvage selected ({salvageableIds.length})
        </button>
      )}
      <button
        className={ROW}
        disabled={!!busy || selectedIds.length === 0}
        title="Locked items can't be sold, dropped, destroyed, traded, salvaged or moved into shared storage."
        onClick={go(actions.lock)}
      >
        Lock/Unlock selected ({selectedIds.length})
      </button>
      <button className={ROW} disabled={!!busy || unlockedIds.length === 0} onClick={go(actions.drop)}>
        Drop selected ({unlockedIds.length})
      </button>
      <button
        className={`${ROW} text-red-400`}
        disabled={!!busy || unlockedIds.length === 0}
        onClick={go(actions.destroy)}
      >
        Destroy selected ({unlockedIds.length})
      </button>
      <div className="my-1 border-t border-neutral-700" />
      <button className={ROW} disabled={!!busy} onClick={go(actions.compact)}>Compact Inventory</button>
    </div>
  );
}
