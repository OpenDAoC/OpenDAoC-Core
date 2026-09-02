import { InventoryItem } from "./types";

export type SortValue = string | number | null;

/**
 * Reorders a fetched page against the values its rows actually render, since the
 * server orders by fields the tables do not always display.
 *
 * Rows with nothing to show in the sorted column sink to the bottom in both
 * directions rather than interleaving, and ties keep the order the server sent.
 */
export const sortByRenderedValue = (
  items: InventoryItem[],
  sortValue: (item: InventoryItem) => SortValue,
  direction: "asc" | "desc",
): InventoryItem[] => {
  const sign = direction === "asc" ? 1 : -1;

  return items
    .map((item, index) => ({ item, index, value: sortValue(item) }))
    .sort((a, b) => {
      if (a.value === null || b.value === null) {
        if (a.value === b.value) return a.index - b.index;
        return a.value === null ? 1 : -1;
      }

      const compared =
        typeof a.value === "number" && typeof b.value === "number"
          ? a.value - b.value
          : String(a.value).localeCompare(String(b.value));

      return compared !== 0 ? compared * sign : a.index - b.index;
    })
    .map((entry) => entry.item);
};

/** Lowercased text key for a sortable column, or null when there is nothing to show. */
export const textSortValue = (value: unknown): SortValue =>
  typeof value === "string" && value.length > 0 ? value.toLowerCase() : null;
