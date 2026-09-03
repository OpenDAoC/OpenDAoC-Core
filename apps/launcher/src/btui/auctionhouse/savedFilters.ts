import { DefaultSearchFilter, SearchFilter } from "./types";

export interface SavedSearchFilter {
  name: string;
  filter: SearchFilter;
}

const numericKeys = [
  "page",
  "minLevel",
  "maxLevel",
  "minQuality",
  "zoneId",
  "minPrice",
  "maxPrice",
  "handFilter",
  "characterClass",
  "btBonus1Value",
  "btBonus1",
  "btBonus2Value",
  "btBonus2",
  "btBonus3Value",
  "btBonus3",
] as const;

const stringKeys = [
  "searchTerm",
  "searchType",
  "zoneName",
  "btProcType",
  "btChargeType",
] as const;

const booleanKeys = [
  "effects",
  "useableOnly",
  "useableInLeftHandOnly",
  "unlockedItems",
] as const;

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === "object" && value !== null;

export const toFiniteNumber = (value: unknown, fallback = 0): number => {
  if (typeof value === "number") {
    return Number.isFinite(value) ? value : fallback;
  }

  if (typeof value === "string") {
    const parsed = Number(value.trim());
    return Number.isFinite(parsed) ? parsed : fallback;
  }

  if (isRecord(value)) {
    if (typeof value.valueAsNumber === "number") {
      return Number.isFinite(value.valueAsNumber)
        ? value.valueAsNumber
        : fallback;
    }

    if ("value" in value) {
      return toFiniteNumber(value.value, fallback);
    }
  }

  return fallback;
};

const toOptionalString = (value: unknown): string | undefined =>
  typeof value === "string" ? value : undefined;

const toBoolean = (value: unknown, fallback: boolean): boolean =>
  typeof value === "boolean" ? value : fallback;

export const sanitizeSearchFilter = (value: unknown): SearchFilter => {
  const source = isRecord(value) ? value : {};
  const filter: SearchFilter = { ...DefaultSearchFilter };
  const filterRecord = filter as unknown as Record<string, unknown>;
  const defaultRecord = DefaultSearchFilter as unknown as Record<
    string,
    unknown
  >;

  for (const key of numericKeys) {
    if (key in source) {
      filterRecord[key] = toFiniteNumber(
        source[key],
        defaultRecord[key] as number,
      );
    }
  }

  for (const key of stringKeys) {
    if (key in source) {
      filterRecord[key] = toOptionalString(source[key]);
    }
  }

  for (const key of booleanKeys) {
    if (key in source) {
      filterRecord[key] = toBoolean(source[key], Boolean(defaultRecord[key]));
    }
  }

  filter.btBonus1Value = toFiniteNumber(
    source.btBonus1Value ?? source.stat1Value,
  );
  filter.btBonus1 = toFiniteNumber(source.btBonus1 ?? source.stat1Type);
  filter.btBonus2Value = toFiniteNumber(
    source.btBonus2Value ?? source.stat2Value,
  );
  filter.btBonus2 = toFiniteNumber(source.btBonus2 ?? source.stat2Type);
  filter.btBonus3Value = toFiniteNumber(
    source.btBonus3Value ?? source.stat3Value,
  );
  filter.btBonus3 = toFiniteNumber(source.btBonus3 ?? source.stat3Type);

  filter.sortBy =
    source.sortBy === "name" ||
    source.sortBy === "level" ||
    source.sortBy === "utility" ||
    source.sortBy === "price" ||
    source.sortBy === "listed" ||
    source.sortBy === "zone" ||
    source.sortBy === "monster"
      ? source.sortBy
      : DefaultSearchFilter.sortBy;

  filter.sortByDirection =
    source.sortByDirection === "asc" || source.sortByDirection === "desc"
      ? source.sortByDirection
      : DefaultSearchFilter.sortByDirection;

  return filter;
};

export const normalizeSavedFilters = (value: unknown): SavedSearchFilter[] => {
  if (!Array.isArray(value)) return [];

  return value
    .map((entry): SavedSearchFilter | null => {
      if (!isRecord(entry) || typeof entry.name !== "string") return null;

      const name = entry.name.trim();
      if (!name) return null;

      return {
        name,
        filter: sanitizeSearchFilter(entry.filter),
      };
    })
    .filter((entry): entry is SavedSearchFilter => entry !== null);
};

export const parseSavedFilters = (
  stored: string | null,
): SavedSearchFilter[] => {
  if (!stored) return [];

  try {
    return normalizeSavedFilters(JSON.parse(stored));
  } catch (e) {
    console.error("[Filters] Failed to load saved filters", e);
    return [];
  }
};
