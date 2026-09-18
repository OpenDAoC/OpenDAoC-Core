import { getItemImageUrl2 } from "../../util";
import { BTChip, BTItemSlot, BTTooltip } from "../design-system";

/**
 * The keep forge resources, in the order every window shows them. Keep
 * reforging and item extraction both spend them, so the icons, names and the
 * chip they are drawn in live here rather than in either window. The first
 * three are gathered in the frontiers; Veil Dust drops from mainland creatures
 * and treasure chests.
 */
export const FRONTIER_RESOURCES: Array<{
  key: FrontierResourceKey;
  shortName: string;
  name: string;
  source: string;
  model: number;
  /** Whether the carry cap applies. Veil Dust only has a stack size. */
  capped: boolean;
}> = [
  {
    key: "albion",
    shortName: "Herbs",
    name: "Avalon Herbs",
    source: "Albion frontier herb nodes",
    model: 535,
    capped: true,
  },
  {
    key: "midgard",
    shortName: "Ore",
    name: "Runic Ore",
    source: "Midgard frontier rockpiles",
    model: 514,
    capped: true,
  },
  {
    key: "hibernia",
    shortName: "Lumber",
    name: "Celtic Lumber",
    source: "Hibernia frontier lumber nodes",
    model: 520,
    capped: true,
  },
  {
    key: "veilDust",
    shortName: "Dust",
    name: "Veil Dust",
    source: "Creatures across the mainland, and treasure chests",
    model: 541,
    capped: false,
  },
];

export type FrontierResourceKey =
  | "albion"
  | "midgard"
  | "hibernia"
  | "veilDust";

export type FrontierResource = (typeof FRONTIER_RESOURCES)[number];

const TEXT_CLASS = "ysabeauBold text-base text-btgold";

/** How many of each capped resource a player may carry before the bonus raises it. */
export const DEFAULT_FRONTIER_RESOURCE_CARRY_CAP = 5;

/** The capped resources carried, and the most that could be, put together. */
export function cappedCarryTotals(
  counts: Partial<Record<FrontierResourceKey, number>> | undefined,
  carryCap: number,
) {
  let carried = 0;
  let cap = 0;
  for (const resource of FRONTIER_RESOURCES) {
    if (!resource.capped) continue;
    carried += counts?.[resource.key] ?? 0;
    cap += carryCap;
  }
  return { carried, cap };
}

/** One resource as carried in the pack, with what it is and where it comes from. */
export function ResourceCountChip({
  resource,
  count,
  cap,
  carriedTotal,
  carriedCap,
}: {
  resource: FrontierResource;
  count: number;
  /** The player's limit for this resource; omitted for an uncapped one. */
  cap?: number;
  carriedTotal: number;
  carriedCap: number;
}) {
  return (
    <BTTooltip
      placement="bottom"
      tooltip={
        <>
          <div className={TEXT_CLASS}>{resource.name}</div>
          <div>{resource.source}</div>
          <div className="text-[#b8d39b]">
            In pack: {count}
            {cap !== undefined ? ` / ${cap}` : ""}
          </div>
          {resource.capped ? (
            <div>
              Combined carried resources: {carriedTotal} / {carriedCap}
            </div>
          ) : null}
        </>
      }
    >
      <BTChip
        surface="flat"
        className="h-[24px] min-w-0 gap-[4px] border border-neutral-700/70 px-[4px]"
        aria-label={`In pack ${resource.name}: ${count}`}
      >
        <BTItemSlot
          background={getItemImageUrl2(resource.model, 18 / 32)}
          size={18}
          surface="flat"
          className="shrink-0"
        />
        <span className="w-[16px] text-right text-[13px] leading-[18px] text-neutral-200">
          {count}
        </span>
      </BTChip>
    </BTTooltip>
  );
}
