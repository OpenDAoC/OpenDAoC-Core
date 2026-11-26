import type {
  BestiaryBook,
  BestiarySpecies,
  BestiaryZone,
} from "../api/bestiary";

export type StatusFilter = "all" | "discovered" | "tome" | "unknown";
export type SortOrder = "name" | "level" | "recent";
export type ZoneFilter = number | "all";

export interface LevelBand {
  value: string;
  label: string;
  min: number;
  max: number;
}

export const LEVEL_BANDS: LevelBand[] = [
  { value: "any", label: "Any level", min: 0, max: Infinity },
  { value: "1-10", label: "Levels 1–10", min: 1, max: 10 },
  { value: "11-20", label: "Levels 11–20", min: 11, max: 20 },
  { value: "21-30", label: "Levels 21–30", min: 21, max: 30 },
  { value: "31-40", label: "Levels 31–40", min: 31, max: 40 },
  { value: "41-50", label: "Levels 41–50", min: 41, max: 50 },
  { value: "51+", label: "Level 51+", min: 51, max: Infinity },
];

export const STATUS_OPTIONS: { value: StatusFilter; label: string }[] = [
  { value: "all", label: "All entries" },
  { value: "discovered", label: "Discovered" },
  { value: "tome", label: "From a Tome" },
  { value: "unknown", label: "Undiscovered" },
];

export const SORT_OPTIONS: { value: SortOrder; label: string }[] = [
  { value: "name", label: "By name" },
  { value: "level", label: "By level" },
  { value: "recent", label: "Recently found" },
];

export interface BestiaryFilters {
  search: string;
  zone: ZoneFilter;
  status: StatusFilter;
  level: string;
  sort: SortOrder;
}

export const DEFAULT_FILTERS: BestiaryFilters = {
  search: "",
  zone: "all",
  status: "all",
  level: "any",
  sort: "name",
};

const bandFor = (value: string) =>
  LEVEL_BANDS.find((band) => band.value === value) ?? LEVEL_BANDS[0];

/** Whether a species' level range overlaps the band; level-less species only match "any". */
export function inLevelBand(species: BestiarySpecies, value: string) {
  const band = bandFor(value);
  if (band.value === "any") return true;
  if (!species.maxLevel) return false;
  return species.minLevel <= band.max && species.maxLevel >= band.min;
}

const matchesSearch = (species: BestiarySpecies, term: string) => {
  if (!term) return true;
  if (species.name.toLowerCase().includes(term)) return true;
  return species.drops.some((drop) => drop.toLowerCase().includes(term));
};

/** The named species to list for these filters, sorted. */
export function filterSpecies(
  book: BestiaryBook | undefined,
  filters: BestiaryFilters,
): BestiarySpecies[] {
  if (!book || filters.status === "unknown") return [];
  const term = filters.search.trim().toLowerCase();
  const rows = book.species.filter(
    (species) =>
      (filters.zone === "all" ||
        species.homes.some((home) => home.zoneId === filters.zone)) &&
      (filters.status === "all" ||
        (filters.status === "discovered") === species.discovered) &&
      inLevelBand(species, filters.level) &&
      matchesSearch(species, term),
  );
  return sortSpecies(rows, filters.sort);
}

export function sortSpecies(rows: BestiarySpecies[], sort: SortOrder) {
  const byName = (a: BestiarySpecies, b: BestiarySpecies) =>
    a.name.localeCompare(b.name, undefined, { sensitivity: "base" });
  const sorted = [...rows];
  if (sort === "level")
    sorted.sort(
      (a, b) =>
        (a.minLevel || Infinity) - (b.minLevel || Infinity) ||
        a.maxLevel - b.maxLevel ||
        byName(a, b),
    );
  else if (sort === "recent")
    sorted.sort((a, b) => {
      const at = (s: BestiarySpecies) =>
        s.discoveredAt ? Date.parse(s.discoveredAt) : s.discovered ? 0 : -1;
      return at(b) - at(a) || byName(a, b);
    });
  else sorted.sort(byName);
  return sorted;
}

/**
 * How many species are still unknown (neither dug up nor revealed by a tome),
 * in one zone or summed over every listed zone. Search and level filters can't
 * apply to creatures whose names and levels are hidden, so they hide the count.
 */
export function unknownCount(
  book: BestiaryBook | undefined,
  filters: BestiaryFilters,
) {
  if (!book) return 0;
  if (filters.status === "discovered" || filters.status === "tome") return 0;
  if (filters.search.trim() || filters.level !== "any") return 0;
  return book.zones
    .filter((zone) => filters.zone === "all" || zone.id === filters.zone)
    .reduce((sum, zone) => sum + Math.max(0, zone.total - zone.known), 0);
}

/** The zone the character stands in first, then the rest by name. */
export function orderZones(book: BestiaryBook | undefined): BestiaryZone[] {
  if (!book) return [];
  return [...book.zones].sort((a, b) => {
    if (a.id === book.currentZoneId) return -1;
    if (b.id === book.currentZoneId) return 1;
    return a.name.localeCompare(b.name, undefined, { sensitivity: "base" });
  });
}

export function zonePercent(zone: BestiaryZone) {
  return zone.total > 0 ? Math.round((zone.discovered / zone.total) * 100) : 0;
}

export function formatLevels(min: number, max: number) {
  if (!max) return "";
  return min === max ? `Level ${min}` : `Levels ${min}–${max}`;
}

export function shortLevels(min: number, max: number) {
  if (!max) return "";
  return min === max ? `${min}` : `${min}–${max}`;
}

const DAY_MS = 24 * 60 * 60 * 1000;
const MONTHS = [
  "Jan",
  "Feb",
  "Mar",
  "Apr",
  "May",
  "Jun",
  "Jul",
  "Aug",
  "Sep",
  "Oct",
  "Nov",
  "Dec",
];

/** "Discovered today", "… 3 days ago", or a date once it is over a month old. */
export function formatDiscovered(iso: string | null, now = new Date()) {
  if (!iso) return "Discovered";
  const at = new Date(iso);
  if (Number.isNaN(at.getTime())) return "Discovered";
  const startOfDay = (d: Date) =>
    new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
  const days = Math.round((startOfDay(now) - startOfDay(at)) / DAY_MS);
  if (days <= 0) return "Discovered today";
  if (days === 1) return "Discovered yesterday";
  if (days < 31) return `Discovered ${days} days ago`;
  return `Discovered ${at.getDate()} ${MONTHS[at.getMonth()]} ${at.getFullYear()}`;
}

/** Species dug up in `next` that were not dug up in `previous`. */
export function newlyDiscovered(
  previous: BestiaryBook | undefined,
  next: BestiaryBook | undefined,
): string[] {
  if (!previous || !next) return [];
  const before = new Set(
    previous.species.filter((s) => s.discovered).map((s) => s.name),
  );
  return next.species
    .filter((s) => s.discovered && !before.has(s.name))
    .map((s) => s.name);
}
