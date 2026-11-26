import type { ReactNode } from "react";
import ExperienceBar from "../components/ExperienceBar";
import DAoCGold from "../components/DAoCGold";
import { FRONTIER_RESOURCES } from "../components/FrontierResources";
import { BTItemSlot, BTTooltip } from "../design-system";
import { getItemImageUrl2 } from "../../util";
import { MapFogState } from "./mapFog";

const VEIL_DUST = FRONTIER_RESOURCES.find((r) => r.key === "veilDust")!;

/** One "n / N" progress, or nothing to show when max is 0. */
export interface Progress {
  current: number;
  max: number;
}

/** Territory card colours per realm: Albion red, Midgard blue, Hibernia green. */
const REALM_PALETTE: Record<
  number,
  { tint: string; deep: string; bright: string; border: string }
> = {
  1: {
    tint: "rgba(150,40,40,0.16)",
    deep: "rgba(140,35,35,0.9)",
    bright: "rgb(205,70,70)",
    border: "#5a2626",
  },
  2: {
    tint: "rgba(30,90,140,0.14)",
    deep: "rgba(30,90,140,0.9)",
    bright: "rgb(70,150,210)",
    border: "#2a4a66",
  },
  3: {
    tint: "rgba(40,120,60,0.15)",
    deep: "rgba(35,110,55,0.9)",
    bright: "rgb(80,175,100)",
    border: "#2a5233",
  },
};

export function realmPalette(realm: number | undefined) {
  return REALM_PALETTE[realm ?? 0] ?? REALM_PALETTE[2];
}

interface Props {
  zoneName: string;
  /** 1 Albion, 2 Midgard, 3 Hibernia: colours the Territories card. */
  realm?: number;
  /** The territory fog of the zone the map shows (null: dungeon, city, no fog). */
  fog: MapFogState | null;
  places: Progress;
  nameds: Progress | null;
  namedsHighlighted: boolean;
  onToggleNameds: () => void;
  hiddenQuests: number;
  loaded: boolean;
}

const share = (p: Progress | null) =>
  p && p.max > 0 ? Math.min(1, p.current / p.max) : null;

/** Mean of the zone's progress lines, for the tab label and the header. */
export function overallExploration(
  fog: MapFogState | null,
  places: Progress,
  nameds: Progress | null,
): number {
  const parts = [
    share(
      fog
        ? {
            current: fog.regions.filter((r) => fog.revealed.has(r.id)).length,
            max: fog.regions.length,
          }
        : null,
    ),
    share(places),
    share(nameds),
  ].filter((p): p is number => p != null);
  return parts.length
    ? Math.round((parts.reduce((a, b) => a + b, 0) / parts.length) * 100)
    : 0;
}

function Bar({ value, color }: { value: number; color: string }) {
  return (
    <div className="mt-[5px] h-[3px] w-full overflow-hidden bg-neutral-800/80">
      <div
        className="h-full"
        style={{ width: `${Math.round(value * 100)}%`, background: color }}
      />
    </div>
  );
}

function Row({
  label,
  progress,
  color,
  onClick,
  active,
  hint,
}: {
  label: string;
  progress: Progress;
  color: string;
  onClick?: () => void;
  active?: boolean;
  hint?: string;
}) {
  const body = (
    <>
      <div className="flex items-baseline justify-between text-sm">
        <span className={active ? "text-red-200" : "text-neutral-300"}>
          {label}
        </span>
        <span className="text-neutral-400 tabular-nums">
          {progress.current} / {progress.max}
        </span>
      </div>
      <Bar value={share(progress) ?? 0} color={color} />
      {hint && (
        <div className="mt-[4px] text-[11px] leading-[13px] text-neutral-500">
          {hint}
        </div>
      )}
    </>
  );
  const className = `block w-full border-b border-neutral-800 px-3 py-[9px] text-left ${
    active ? "bg-[#1a0606]" : ""
  }`;
  return onClick ? (
    <button
      type="button"
      onClick={onClick}
      className={`${className} hover:bg-neutral-900/70`}
    >
      {body}
    </button>
  ) : (
    <div className={className}>{body}</div>
  );
}

/**
 * The Exploration tab: one zone summary. Territories (the map fog) lead and carry
 * the zone's only reward, the completion bonus; places, nameds and hidden quests
 * are plain progress lines under it.
 */
export default function ExplorationSummary({
  zoneName,
  realm,
  fog,
  places,
  nameds,
  namedsHighlighted,
  onToggleNameds,
  hiddenQuests,
  loaded,
}: Props) {
  const charted = fog
    ? fog.regions.filter((r) => fog.revealed.has(r.id)).length
    : 0;
  const total = fog?.regions.length ?? 0;
  const done = total > 0 && charted >= total;
  const halfwayAt = fog?.halfwayAt ?? Math.ceil(total / 2);
  const overall = overallExploration(fog, places, nameds);
  const palette = realmPalette(realm);

  return (
    <div
      data-exploration-summary=""
      className="custom-scrollbar flex h-[578px] flex-col overflow-y-auto bg-neutral-950/90"
    >
      <div className="flex items-baseline justify-between border-b border-neutral-800 bg-black px-3 py-[7px]">
        <span className="ysabeauBold truncate text-[15px] text-btgold">
          {zoneName}
        </span>
        <span className="shrink-0 text-sm text-neutral-400 tabular-nums">
          {overall}% explored
        </span>
      </div>

      {fog && total > 0 && (
        <div
          data-map-charted=""
          data-realm={realm}
          className="border-b border-neutral-800 px-3 pb-3 pt-[10px]"
          style={{
            background: `linear-gradient(180deg, ${palette.tint}, rgba(0,0,0,0))`,
          }}
        >
          <div className="flex items-baseline justify-between">
            <span className="ysabeauBold text-[15px] text-neutral-100">
              Territories
            </span>
            <span className="text-sm text-neutral-300 tabular-nums">
              {charted} / {total}
            </span>
          </div>
          <div className="relative mt-[6px] h-[6px] w-full overflow-hidden bg-neutral-800/80">
            <div
              className="h-full"
              style={{
                width: `${Math.round((charted / total) * 100)}%`,
                background: done
                  ? palette.bright
                  : `linear-gradient(90deg, ${palette.deep}, ${palette.bright})`,
              }}
            />
            {!done && halfwayAt < total && (
              <div
                data-map-charted-half=""
                className="absolute top-0 h-full w-[2px] bg-neutral-300/70"
                style={{ left: `${(halfwayAt / total) * 100}%` }}
              />
            )}
          </div>
          {!done && (
            <div className="mt-[3px] text-[11px] leading-[13px] text-neutral-500">
              Walk into a territory to lift its fog.
            </div>
          )}

          <div
            data-map-charted-bonus=""
            className={`mt-[9px] border px-[9px] py-[7px] ${
              fog.completionRewarded
                ? "border-neutral-800 bg-black/40"
                : "bg-black/70"
            }`}
            style={
              fog.completionRewarded
                ? undefined
                : { borderColor: palette.border }
            }
          >
            <div className="text-[11px] uppercase leading-[13px] tracking-[0.08em] text-neutral-400">
              {fog.completionRewarded
                ? "Zone charted"
                : "Rewards for charting the zone"}
            </div>
            {fog.completionRewarded ? (
              <div className="mt-[4px] text-[13px] text-neutral-400">
                Completion reward received.
              </div>
            ) : fog.bonus ? (
              <>
                <RewardRow
                  at={halfwayAt}
                  total={total}
                  received={fog.halfwayRewarded}
                  name="half"
                >
                  {fog.bonus.experience > 0 && (
                    <div className="flex items-start gap-2">
                      <ExperienceBar
                        expPercentage={fog.bonus.experiencePercent}
                      />
                      <span className="ysabeauBold text-[12px] leading-[12px]">
                        XP
                      </span>
                    </div>
                  )}
                  {fog.bonus.money > 0 && (
                    <DAoCGold price={fog.bonus.money} small />
                  )}
                </RewardRow>
                {!!fog.bonus.veilDust && (
                  <RewardRow
                    at={total}
                    total={total}
                    received={false}
                    name="all"
                  >
                    <VeilDustReward count={fog.bonus.veilDust} />
                  </RewardRow>
                )}
              </>
            ) : null}
          </div>
        </div>
      )}

      {!loaded ? (
        <div className="px-3 py-3 text-sm text-neutral-400">
          Loading exploration…
        </div>
      ) : (
        <>
          {places.max > 0 && (
            <Row
              label="Places"
              progress={places}
              color="rgba(124,58,237,0.85)"
              hint="Special spots to find on foot."
            />
          )}
          {nameds && nameds.max > 0 && (
            <Row
              label="Nameds"
              progress={nameds}
              color="rgba(220,60,60,0.85)"
              onClick={onToggleNameds}
              active={namedsHighlighted}
              hint={
                namedsHighlighted
                  ? "Where they roam is marked on the map. Click to hide."
                  : "Click to mark where they roam on the map."
              }
            />
          )}
          {hiddenQuests > 0 && (
            <div className="flex items-baseline justify-between border-b border-neutral-800 px-3 py-[9px] text-sm">
              <span className="text-neutral-300">Hidden quests</span>
              <span className="text-neutral-400 tabular-nums">
                {hiddenQuests} to find
              </span>
            </div>
          )}
        </>
      )}
    </div>
  );
}

/** One milestone of the zone's reward: the territories it needs, and what it pays or that it was paid. */
function RewardRow({
  at,
  total,
  received,
  name,
  children,
}: {
  at: number;
  total: number;
  received: boolean;
  name: string;
  children: ReactNode;
}) {
  return (
    <div
      data-map-reward={name}
      className="mt-[6px] flex min-h-[18px] items-center gap-x-3"
    >
      <span className="w-[44px] shrink-0 text-[12px] text-neutral-400 tabular-nums">
        {at} / {total}
      </span>
      {received ? (
        <span className="text-[12px] text-neutral-500">Received</span>
      ) : (
        <div className="flex flex-1 flex-wrap items-center justify-between gap-x-3 gap-y-[6px]">
          {children}
        </div>
      )}
    </div>
  );
}

function VeilDustReward({ count }: { count: number }) {
  return (
    <BTTooltip
      placement="left"
      tooltip={
        <div data-map-charted-dust-tooltip="">
          <div className="ysabeauBold text-base text-btgold">
            {VEIL_DUST.name}
          </div>
          <div className="text-[#b8d39b]">
            {count} for charting every territory
          </div>
          <div>Spent at the Veil Dust merchant and on keep reforging.</div>
        </div>
      }
    >
      <div
        data-map-charted-dust=""
        className="flex items-center gap-[4px]"
        aria-label={`${count} ${VEIL_DUST.name}`}
      >
        <BTItemSlot
          background={getItemImageUrl2(VEIL_DUST.model, 18 / 32)}
          size={18}
          surface="flat"
          className="shrink-0"
        />
        <span className="ysabeauBold text-[12px] leading-[12px] text-neutral-200">
          {count} {VEIL_DUST.shortName}
        </span>
      </div>
    </BTTooltip>
  );
}
