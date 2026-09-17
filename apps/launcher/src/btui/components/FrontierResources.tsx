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
}> = [
  {
    key: "albion",
    shortName: "Herbs",
    name: "Avalon Herbs",
    source: "Albion frontier herb nodes",
    model: 535,
  },
  {
    key: "midgard",
    shortName: "Ore",
    name: "Runic Ore",
    source: "Midgard frontier rockpiles",
    model: 514,
  },
  {
    key: "hibernia",
    shortName: "Lumber",
    name: "Celtic Lumber",
    source: "Hibernia frontier lumber nodes",
    model: 520,
  },
  {
    key: "veilDust",
    shortName: "Dust",
    name: "Veil Dust",
    source: "Creatures across the mainland, and treasure chests",
    model: 541,
  },
];

export type FrontierResourceKey =
  | "albion"
  | "midgard"
  | "hibernia"
  | "veilDust";

export type FrontierResource = (typeof FRONTIER_RESOURCES)[number];

const TEXT_CLASS = "ysabeauBold text-base text-btgold";

/** How many of each resource a player may carry before the bonus raises it. */
export const DEFAULT_FRONTIER_RESOURCE_CARRY_CAP = 5;
export const DEFAULT_VEIL_DUST_CARRY_CAP = 15;

export const DEFAULT_FRONTIER_RESOURCE_CARRY_CAPS: Record<
  FrontierResourceKey,
  number
> = {
  albion: DEFAULT_FRONTIER_RESOURCE_CARRY_CAP,
  midgard: DEFAULT_FRONTIER_RESOURCE_CARRY_CAP,
  hibernia: DEFAULT_FRONTIER_RESOURCE_CARRY_CAP,
  veilDust: DEFAULT_VEIL_DUST_CARRY_CAP,
};

/** The per-resource caps the server sent, falling back to the base limits. */
export function resolveCarryCaps(
  caps: Partial<Record<FrontierResourceKey, number>> | undefined,
): Record<FrontierResourceKey, number> {
  return {
    ...DEFAULT_FRONTIER_RESOURCE_CARRY_CAPS,
    ...(caps ?? {}),
  };
}

/** Everything a player may carry across all resources put together. */
export function totalCarryCap(caps: Record<FrontierResourceKey, number>) {
  return FRONTIER_RESOURCES.reduce(
    (sum, resource) => sum + caps[resource.key],
    0,
  );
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
          <div>
            Combined carried resources: {carriedTotal} / {carriedCap}
          </div>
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
