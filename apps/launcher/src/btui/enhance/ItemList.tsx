import type { ReactElement } from "react";

import { getItemImageUrl2, type IconVersion } from "../../util";
import { BTItemSlot, BTSegmented, BTSelect } from "../design-system";
import {
  getItemStatus,
  getSlots,
  isSealItem,
  type ItemToEnhance,
  type ItemToEnhanceGroup,
} from "./model";
import { SLOT_COLORS } from "./SlotRow";

interface ItemListProps {
  groups: ItemToEnhanceGroup[];
  selectedGroup?: ItemToEnhanceGroup;
  onSelectGroup: (name: string) => void;
  getGroupLabel: (name: string) => string;
  selectedItemId?: string;
  onSelectItem: (item: ItemToEnhance) => void;
  waitingIds: Set<string>;
  iconVersion: IconVersion;
  withTooltip: (item: ItemToEnhance, icon: ReactElement) => ReactElement;
}

const STATUS_COLORS = {
  ready: SLOT_COLORS.ready,
  blocked: SLOT_COLORS.blocked,
  waiting: "#d9b46a",
  done: SLOT_COLORS.muted,
} as const;

/**
 * Whose gear, then their items: each row says whether there is something to
 * do, and its three dots show which enhancements it has.
 */
export default function ItemList({
  groups,
  selectedGroup,
  onSelectGroup,
  getGroupLabel,
  selectedItemId,
  onSelectItem,
  waitingIds,
  iconVersion,
  withTooltip,
}: ItemListProps) {
  return (
    <aside className="flex min-h-0 flex-col gap-[8px]">
      {groups.length === 2 && selectedGroup && (
        <BTSegmented
          fill
          aria-label="Whose gear"
          value={selectedGroup.name}
          onValueChange={onSelectGroup}
          options={groups.map((group) => ({
            value: group.name,
            label: `${getGroupLabel(group.name)} · ${group.items.length}`,
          }))}
        />
      )}
      {/* Up to nine people can be nearby; past two the pills get too narrow to read. */}
      {groups.length > 2 && selectedGroup && (
        <BTSelect
          ariaLabel="Whose gear"
          className="bt-field h-[34px] w-full px-[10px] text-[14px]"
          value={selectedGroup.name}
          onChange={onSelectGroup}
          options={groups.map((group) => ({
            value: group.name,
            label: `${getGroupLabel(group.name)} · ${group.items.length}`,
          }))}
        />
      )}

      <div className="flex min-h-0 flex-1 flex-col overflow-hidden bt-border bg-black/35">
        <div className="min-h-0 flex-1 overflow-y-auto">
          {selectedGroup?.items.map((item) => {
            const { status, label } = getItemStatus(
              item,
              waitingIds.has(item.objectId),
            );
            const selected = item.objectId === selectedItemId;
            const seal = isSealItem(item);
            const filled = getSlots(item).map((slot) => slot.state === "done");

            return (
              <button
                key={item.objectId}
                type="button"
                onClick={() => onSelectItem(item)}
                aria-current={selected}
                className={`grid w-full grid-cols-[28px_minmax(0,1fr)_auto] items-center gap-[10px] bt-border-b py-[6px] pl-[10px] pr-[10px] text-left transition-colors ${
                  selected
                    ? "bg-[rgba(52,47,40,0.75)]"
                    : "hover:bg-[rgba(36,36,36,0.62)]"
                }`}
                style={{
                  boxShadow: `inset 3px 0 0 ${status === "done" ? "transparent" : STATUS_COLORS[status]}`,
                }}
              >
                {withTooltip(
                  item,
                  <BTItemSlot
                    background={getItemImageUrl2(item.model, 1, iconVersion)}
                    size={28}
                    surface="flat"
                    className="bt-border"
                  />,
                )}
                <span className="min-w-0">
                  <span className="block truncate text-[14px] font-semibold leading-tight text-white">
                    {item.name}
                  </span>
                  <span
                    className="block truncate text-[12px] leading-tight"
                    style={{ color: STATUS_COLORS[status] }}
                  >
                    {label}
                  </span>
                </span>
                {seal ? (
                  <span
                    className="h-[7px] w-[7px] rotate-45 border"
                    style={{ borderColor: SLOT_COLORS.seal }}
                    aria-hidden="true"
                  />
                ) : (
                  <span
                    className="flex gap-[3px]"
                    role="img"
                    aria-label={`Base craft ${filled[0] ? "added" : "open"}, Spellcrafting ${filled[1] ? "added" : "open"}, Alchemy ${filled[2] ? "added" : "open"}`}
                  >
                    <SlotDot filled={filled[0]} color={SLOT_COLORS.base} />
                    <SlotDot
                      filled={filled[1]}
                      color={SLOT_COLORS.spellcraft}
                    />
                    <SlotDot filled={filled[2]} color={SLOT_COLORS.alchemy} />
                  </span>
                )}
              </button>
            );
          })}
        </div>
        <div className="flex gap-[10px] border-t border-[rgba(64,64,64,0.55)] px-[10px] py-[5px] text-[11px] text-neutral-500">
          <Legend color={SLOT_COLORS.base} label="Base craft" />
          <Legend color={SLOT_COLORS.spellcraft} label="Spellcrafting" />
          <Legend color={SLOT_COLORS.alchemy} label="Alchemy" />
        </div>
      </div>
    </aside>
  );
}

function SlotDot({ filled, color }: { filled: boolean; color: string }) {
  return (
    <span
      className="box-border h-[7px] w-[7px] rounded-full"
      style={filled ? { background: color } : { border: "1px solid #5a5651" }}
    />
  );
}

function Legend({ color, label }: { color?: string; label: string }) {
  return (
    <span className="flex items-center gap-[4px] whitespace-nowrap">
      <SlotDot filled={!!color} color={color || ""} />
      {label}
    </span>
  );
}
