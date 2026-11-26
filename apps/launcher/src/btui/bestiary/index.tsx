import { CSSProperties, useEffect, useMemo, useRef, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import BTUIWindow from "../components/BTUIWindow";
import {
  BTSearchField,
  BTSelect,
  BTTextButton,
  BTTooltip,
} from "../design-system";
import { WindowType } from "../../util";
import { isBTUIRuntime } from "../../http/http";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import {
  BestiaryBook,
  BestiaryHabitats,
  BestiarySpecies,
  BestiaryZone,
  getBestiary,
  getBestiaryHabitats,
} from "../api/bestiary";
import {
  BestiaryFilters,
  DEFAULT_FILTERS,
  LEVEL_BANDS,
  SORT_OPTIONS,
  STATUS_OPTIONS,
  filterSpecies,
  formatDiscovered,
  formatLevels,
  newlyDiscovered,
  orderZones,
  shortLevels,
  unknownCount,
  zonePercent,
} from "./bestiaryModel";
import HabitatPreview from "./HabitatPreview";
import { bestiaryCreaturePayload, itemSearchPayload } from "./bestiaryLinks";
import { MOCK_BESTIARY, mockHabitats } from "./mockBestiary";
import "../shared.css";

const SIZE = { Width: 900, Height: 600 };
const PREVIEW_PX = 188;
/** Undiscovered placeholders drawn for one zone; the rest are summed up. */
const MAX_SILHOUETTES = 24;

export const BESTIARY_QUERY_KEY = ["bestiary"];

function canUseMockData() {
  const search = new URLSearchParams(window.location.search);
  return search.get("mock") === "1" || (!isBTUIRuntime && import.meta.env.DEV);
}

async function loadHabitats(name: string): Promise<BestiaryHabitats[]> {
  if (canUseMockData()) return mockHabitats(name) ?? [];
  const result = await getBestiaryHabitats(name);
  if (!result?.success || !result.data)
    throw new Error(result?.error || "Where it lives could not be loaded.");
  return result.data;
}

async function loadBestiary(): Promise<BestiaryBook> {
  if (canUseMockData()) return MOCK_BESTIARY;
  const result = await getBestiary();
  if (!result?.success || !result.data)
    throw new Error(result?.error || "The bestiary could not be loaded.");
  return result.data;
}

type Selection =
  | { kind: "species"; name: string }
  | { kind: "unknown"; zoneId: number; index: number };

/** Width of a redacted-name bar, stable per row. */
const silhouetteWidth = (index: number) => 38 + ((index * 37) % 42);

function ZoneRow({
  label,
  zone,
  count,
  current,
  selected,
  onSelect,
}: {
  label: string;
  zone?: BestiaryZone;
  count?: string;
  current?: boolean;
  selected: boolean;
  onSelect: () => void;
}) {
  const percent = zone ? zonePercent(zone) : 0;
  return (
    <button
      type="button"
      data-testid={zone ? `bestiary-zone-${zone.id}` : "bestiary-zone-all"}
      className={`block w-full border-l-2 px-3 py-[7px] text-left outline-none transition-colors ${
        selected
          ? "border-cyan-200/60 bg-cyan-950/[0.24]"
          : "border-transparent hover:bg-white/[0.035]"
      }`}
      onClick={onSelect}
    >
      <div className="flex items-baseline gap-2">
        <span
          className={`min-w-0 flex-1 truncate text-sm ${
            selected ? "text-white" : "text-neutral-300"
          }`}
        >
          {label}
        </span>
        <span className="shrink-0 text-[13px] text-neutral-500">
          {count ?? (zone ? `${zone.discovered}/${zone.total}` : "")}
        </span>
      </div>
      {zone && (
        <>
          <div className="mt-[5px] h-[3px] w-full bg-white/[0.08]">
            <div
              className="h-full bg-[#ac9f93]"
              style={{ width: `${percent}%` }}
            />
          </div>
          {(current || zone.tome) && (
            <div className="mt-[3px] flex gap-2 text-[13px] leading-4 text-neutral-500">
              {current && <span>You are here</span>}
              {zone.tome && <span className="text-btgold">Tome</span>}
            </div>
          )}
        </>
      )}
    </button>
  );
}

function SpeciesRow({
  species,
  fresh,
  selected,
  onSelect,
}: {
  species: BestiarySpecies;
  fresh: boolean;
  selected: boolean;
  onSelect: () => void;
}) {
  const ref = useRef<HTMLButtonElement>(null);
  // A new discovery selects itself: bring it into view in the list.
  useEffect(() => {
    if (selected) ref.current?.scrollIntoView?.({ block: "nearest" });
  }, [selected]);
  return (
    <button
      ref={ref}
      type="button"
      data-testid="bestiary-species"
      data-name={species.name}
      className={`flex h-[32px] w-full items-center gap-2 border-l-2 px-3 text-left outline-none transition-colors ${
        selected
          ? "border-cyan-200/60 bg-cyan-950/[0.24]"
          : "border-transparent hover:bg-white/[0.035]"
      }`}
      onClick={onSelect}
    >
      <span
        className={`min-w-0 flex-1 truncate text-sm capitalize ${
          species.discovered ? "text-neutral-100" : "text-neutral-400"
        }`}
      >
        {species.name}
      </span>
      {fresh && <span className="shrink-0 text-[13px] text-btgold">New</span>}
      <span className="shrink-0 text-[13px] text-neutral-500">
        {shortLevels(species.minLevel, species.maxLevel)}
      </span>
    </button>
  );
}

function SilhouetteRow({
  index,
  selected,
  onSelect,
}: {
  index: number;
  selected: boolean;
  onSelect: () => void;
}) {
  return (
    <button
      type="button"
      data-testid="bestiary-silhouette"
      aria-label="Undiscovered creature"
      className={`flex h-[32px] w-full items-center border-l-2 px-3 outline-none transition-colors ${
        selected
          ? "border-neutral-500 bg-white/[0.04]"
          : "border-transparent hover:bg-white/[0.025]"
      }`}
      onClick={onSelect}
    >
      <span
        className="h-[9px] bg-white/[0.07]"
        style={{ width: `${silhouetteWidth(index)}%` }}
      />
    </button>
  );
}

function Section({
  title,
  children,
}: {
  title: string;
  children: React.ReactNode;
}) {
  return (
    <div className="mt-5">
      <div className="mb-2 border-b border-white/[0.08] pb-1 text-base text-btgold">
        {title}
      </div>
      {children}
    </div>
  );
}

function SpeciesDetail({
  species,
  zones,
  preferredZoneId,
}: {
  species: BestiarySpecies;
  zones: Map<number, BestiaryZone>;
  /** The zone picked in the zone list: its habitat is shown first. */
  preferredZoneId?: number;
}) {
  const homes = species.homes.filter((home) => zones.has(home.zoneId));
  const initialHome =
    homes.find((home) => home.zoneId === preferredZoneId) ?? homes[0];
  const [homeId, setHomeId] = useState(initialHome?.zoneId);
  useEffect(() => {
    if (
      preferredZoneId != null &&
      homes.some((h) => h.zoneId === preferredZoneId)
    )
      setHomeId(preferredZoneId);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [preferredZoneId]);
  const home = homes.find((h) => h.zoneId === homeId) ?? homes[0];
  const homeZone = home ? zones.get(home.zoneId) : undefined;
  // Where it lives comes per species, and only for one dug up: the book itself carries no habitat cells.
  const { data: habitats } = useQuery({
    queryKey: ["bestiary-habitats", species.name],
    queryFn: () => loadHabitats(species.name),
    enabled: species.discovered,
    staleTime: Infinity,
  });
  const homeHabitats =
    habitats?.find((h) => h.zoneId === home?.zoneId)?.habitats ?? [];
  const tomeZones = homes
    .map((h) => zones.get(h.zoneId))
    .filter((zone) => zone?.tome);

  const subline = [
    formatLevels(species.minLevel, species.maxLevel),
    species.discovered
      ? formatDiscovered(species.discoveredAt)
      : tomeZones.length
        ? `Revealed by the Tome of ${tomeZones[0]!.name}`
        : "Revealed by a Tome",
  ].filter(Boolean);

  return (
    <div data-testid="bestiary-detail" className="px-5 pb-5 pt-4">
      <div className="ysabeauBold truncate text-xl capitalize text-white">
        {species.name}
      </div>
      <div className="mt-[2px] text-[13px] text-neutral-400">
        {subline.join("  ·  ")}
      </div>

      <Section title="Habitat">
        {!species.discovered && homes.length ? (
          <div data-testid="bestiary-unlocated">
            <div className="text-sm text-neutral-300">
              {homes.map((h) => zones.get(h.zoneId)!.name).join(", ")}
            </div>
            <div className="mt-1 text-[13px] text-neutral-500">
              Dig one up to see where it lives.
            </div>
          </div>
        ) : home && homeZone ? (
          <div className="flex gap-4">
            <HabitatPreview
              zoneId={home.zoneId}
              zoneWidth={homeZone.width}
              zoneHeight={homeZone.height}
              habitats={homeHabitats}
              size={PREVIEW_PX}
            />
            <div className="flex min-w-0 flex-1 flex-col">
              <div className="custom-scrollbar min-h-0 flex-1 overflow-y-auto">
                {homes.map((h) => {
                  const zone = zones.get(h.zoneId)!;
                  const active = h.zoneId === home.zoneId;
                  return (
                    <button
                      type="button"
                      key={h.zoneId}
                      data-testid="bestiary-home"
                      className={`block w-full border-l-2 py-[5px] pl-2 text-left outline-none ${
                        active
                          ? "border-cyan-200/60"
                          : "border-transparent hover:border-white/20"
                      }`}
                      onClick={() => setHomeId(h.zoneId)}
                    >
                      <div
                        className={`truncate text-sm ${active ? "text-white" : "text-neutral-300"}`}
                      >
                        {zone.name}
                      </div>
                      <div className="text-[13px] text-neutral-500">
                        {[
                          shortLevels(h.minLevel, h.maxLevel) &&
                            `Lv ${shortLevels(h.minLevel, h.maxLevel)}`,
                          h.spawns === 1 ? "1 spawn" : `${h.spawns} spawns`,
                        ]
                          .filter(Boolean)
                          .join("  ·  ")}
                      </div>
                    </button>
                  );
                })}
              </div>
              <BTTextButton
                className="mt-2 w-full"
                height={28}
                tooltip={`Open the map on ${homeZone.name} with where it lives`}
                onClick={() =>
                  void openWindow(
                    { WindowName: "Map" },
                    bestiaryCreaturePayload({
                      zoneId: home.zoneId,
                      name: species.name,
                    }),
                    { forceShow: true },
                  )
                }
              >
                Show on map
              </BTTextButton>
            </div>
          </div>
        ) : (
          <div className="text-sm text-neutral-500">
            It has no lair in the open world.
          </div>
        )}
      </Section>

      <Section title="Known drops">
        {species.drops.length ? (
          <div className="grid grid-cols-2 gap-x-4">
            {species.drops.map((drop) => (
              <BTTooltip key={drop} tooltip="Look it up in the item database">
                <button
                  type="button"
                  data-testid="bestiary-drop"
                  className="truncate py-[3px] text-left text-sm text-neutral-300 outline-none hover-text-btgold"
                  onClick={() =>
                    void openWindow(
                      { WindowName: "Items" },
                      itemSearchPayload(drop),
                      { forceShow: true },
                    )
                  }
                >
                  {drop}
                </button>
              </BTTooltip>
            ))}
          </div>
        ) : (
          <div className="text-sm text-neutral-500">No recorded drops.</div>
        )}
      </Section>
    </div>
  );
}

function UnknownDetail({ zone }: { zone?: BestiaryZone }) {
  return (
    <div data-testid="bestiary-detail" className="px-5 pt-4">
      <div className="ysabeauBold text-xl text-neutral-500">
        Undiscovered creature
      </div>
      <p className="mt-3 max-w-[340px] text-sm leading-6 text-neutral-400">
        {zone
          ? `Something in ${zone.name} still eludes you. Defeat its kind and dig through the remains to learn of it${zone.tome ? "." : `, or redeem the Tome of ${zone.name} to name every creature here.`}`
          : "Defeat it and dig through the remains to learn of it."}
      </p>
    </div>
  );
}

function BestiaryContent() {
  const { data, error, isLoading, refetch } = useQuery({
    queryKey: BESTIARY_QUERY_KEY,
    queryFn: loadBestiary,
    staleTime: 10_000,
  });
  const [filters, setFilters] = useState<BestiaryFilters>(DEFAULT_FILTERS);
  const [selection, setSelection] = useState<Selection>();
  const [fresh, setFresh] = useState<Set<string>>(() => new Set());
  const previous = useRef<BestiaryBook | undefined>(undefined);

  // A dig (or a redeemed Tome) pushes an exploration refetch: reload the book.
  useListen("btwebsocketmessage", (event: any) => {
    if (event?.payload?.Type === MessageType.RefetchExplorationPolygons)
      void refetch();
  });

  useEffect(() => {
    const added = newlyDiscovered(previous.current, data);
    previous.current = data;
    if (!added.length) return;
    setFresh((current) => new Set([...current, ...added]));
    setFilters((current) =>
      current.status === "unknown" || current.status === "tome"
        ? { ...current, status: "all" }
        : current,
    );
    setSelection({ kind: "species", name: added[0] });
  }, [data]);

  const zones = useMemo(() => orderZones(data), [data]);
  const zoneById = useMemo(
    () => new Map(zones.map((zone) => [zone.id, zone])),
    [zones],
  );
  const rows = useMemo(() => filterSpecies(data, filters), [data, filters]);
  const unknown = useMemo(() => unknownCount(data, filters), [data, filters]);
  const singleZone =
    filters.zone === "all" ? undefined : zoneById.get(filters.zone);
  const silhouettes = singleZone ? Math.min(unknown, MAX_SILHOUETTES) : 0;

  // Keep a valid selection: the first listed row when the current one is gone.
  useEffect(() => {
    if (
      selection?.kind === "species" &&
      rows.some((r) => r.name === selection.name)
    )
      return;
    if (
      selection?.kind === "unknown" &&
      singleZone?.id === selection.zoneId &&
      selection.index < silhouettes
    )
      return;
    setSelection(
      rows.length
        ? { kind: "species", name: rows[0].name }
        : silhouettes
          ? { kind: "unknown", zoneId: singleZone!.id, index: 0 }
          : undefined,
    );
  }, [rows, selection, silhouettes, singleZone]);

  const selectedSpecies =
    selection?.kind === "species"
      ? data?.species.find((s) => s.name === selection.name)
      : undefined;
  const update = (change: Partial<BestiaryFilters>) =>
    setFilters((current) => ({ ...current, ...change }));

  const allCount = data?.discovered ?? 0;
  const empty = !!data && data.species.length === 0;

  return (
    <div className="flex h-full w-full flex-col overflow-hidden text-left">
      <div className="relative flex h-[34px] shrink-0 items-center justify-end px-4">
        <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
          <div className="ysabeauBold text-lg text-white outlineText">
            Bestiary
          </div>
        </div>
        <div
          data-testid="bestiary-total"
          className="relative z-10 mr-[22px] text-[13px] text-neutral-400"
        >
          {data
            ? `${allCount} ${allCount === 1 ? "creature" : "creatures"} discovered`
            : ""}
        </div>
      </div>

      <div className="flex h-[48px] shrink-0 items-center gap-2 px-3">
        <BTSearchField
          containerClassName="w-[244px]"
          placeholder="Search creatures or drops"
          value={filters.search}
          onChange={(e) => update({ search: e.target.value })}
        />
        <BTSelect
          ariaLabel="Entries"
          className="bt-field w-[150px] px-[10px]"
          value={filters.status}
          options={STATUS_OPTIONS}
          onChange={(status) => update({ status })}
        />
        <BTSelect
          ariaLabel="Level"
          className="bt-field w-[140px] px-[10px]"
          value={filters.level}
          options={LEVEL_BANDS.map(({ value, label }) => ({ value, label }))}
          onChange={(level) => update({ level })}
        />
        <BTSelect
          ariaLabel="Sort"
          className="bt-field w-[150px] px-[10px]"
          value={filters.sort}
          options={SORT_OPTIONS}
          onChange={(sort) => update({ sort })}
        />
      </div>

      <div className="mx-3 mb-3 flex min-h-0 flex-1 bt-border bg-black/40">
        <div className="custom-scrollbar w-[214px] shrink-0 overflow-y-auto border-r border-white/[0.08] py-1">
          <ZoneRow
            label="All zones"
            count={data ? String(allCount) : ""}
            selected={filters.zone === "all"}
            onSelect={() => update({ zone: "all" })}
          />
          {zones.map((zone) => (
            <ZoneRow
              key={zone.id}
              label={zone.name}
              zone={zone}
              current={zone.id === data?.currentZoneId}
              selected={filters.zone === zone.id}
              onSelect={() => update({ zone: zone.id })}
            />
          ))}
        </div>

        <div
          data-testid="bestiary-species-list"
          className="custom-scrollbar w-[262px] shrink-0 overflow-y-auto border-r border-white/[0.08] py-1"
        >
          {isLoading && (
            <div className="px-3 py-2 text-sm text-neutral-500">Loading…</div>
          )}
          {error && (
            <div className="px-3 py-2 text-sm text-red-300">
              {(error as Error).message}
            </div>
          )}
          {empty && unknown === 0 && (
            <div className="px-3 py-2 text-sm leading-6 text-neutral-500">
              Your bestiary is empty. Defeat a monster, then right-click its
              remains to dig through them.
            </div>
          )}
          {rows.map((species) => (
            <SpeciesRow
              key={species.name}
              species={species}
              fresh={fresh.has(species.name)}
              selected={
                selection?.kind === "species" && selection.name === species.name
              }
              onSelect={() =>
                setSelection({ kind: "species", name: species.name })
              }
            />
          ))}
          {singleZone &&
            Array.from({ length: silhouettes }, (_, index) => (
              <SilhouetteRow
                key={`unknown-${index}`}
                index={index}
                selected={
                  selection?.kind === "unknown" && selection.index === index
                }
                onSelect={() =>
                  setSelection({
                    kind: "unknown",
                    zoneId: singleZone.id,
                    index,
                  })
                }
              />
            ))}
          {unknown > silhouettes && (
            <div
              data-testid="bestiary-unknown-count"
              className="px-3 py-2 text-[13px] text-neutral-500"
            >
              {silhouettes
                ? `and ${unknown - silhouettes} more undiscovered`
                : `${unknown} undiscovered ${unknown === 1 ? "creature" : "creatures"} in ${zones.length === 1 ? "this zone" : "these zones"}`}
            </div>
          )}
          {data && !rows.length && !unknown && !empty && (
            <div className="px-3 py-2 text-sm text-neutral-500">
              Nothing matches.
            </div>
          )}
        </div>

        <div className="custom-scrollbar min-w-0 flex-1 overflow-y-auto">
          {selectedSpecies ? (
            <SpeciesDetail
              key={selectedSpecies.name}
              species={selectedSpecies}
              zones={zoneById}
              preferredZoneId={
                singleZone?.id ?? data?.currentZoneId ?? undefined
              }
            />
          ) : selection?.kind === "unknown" ? (
            <UnknownDetail zone={zoneById.get(selection.zoneId)} />
          ) : data ? (
            <div className="flex h-full items-center justify-center px-6 text-center text-sm text-neutral-500">
              {empty
                ? "Every creature you dig up is recorded here: where it lives, its levels and what it drops."
                : "Choose a creature to read its entry."}
            </div>
          ) : null}
        </div>
      </div>
    </div>
  );
}

export default function BestiaryWindow() {
  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.Bestiary}
      containerClassName=""
      showCornerIcons
      stickyInputFocus
    >
      <div
        className="ysabeau relative nine-slice-frame select-none text-neutral-100"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": "9px",
          } as CSSProperties
        }
      >
        <BestiaryContent />
      </div>
    </BTUIWindow>
  );
}
