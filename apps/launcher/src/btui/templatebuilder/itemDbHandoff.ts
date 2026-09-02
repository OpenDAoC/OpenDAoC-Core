import { useEffect, useRef } from "react";

import { InventoryItem } from "../auctionhouse/types";
import { getBTStore, setBTStore, useBTStore } from "../hooks/useBTStore";
import { publishBTHandoff, useBTHandoff } from "../hooks/useBTHandoff";

// The Item Database window opened from the Template Builder reports the picked
// item back, and previews the hovered one on the doll. Both windows are
// separate browsers in game, so the shared BT store carries the traffic.
const SELECTION_HANDOFF_KEY = "tbItemDbSelection";
const HOVER_KEY = "tbItemDbHoveredItem";

export function emitItemDbSelection(item: InventoryItem): void {
  publishBTHandoff(SELECTION_HANDOFF_KEY, item);
}

export function useItemDbSelection(
  onSelected: (item: InventoryItem) => void,
): void {
  useBTHandoff<InventoryItem>(SELECTION_HANDOFF_KEY, (item) => {
    if (item) onSelected(item);
  });
}

// Hovering runs over a list, so the same item must not be republished to every
// window on each pointer event that lands on the row already being previewed.
const identifyItem = (item: InventoryItem | null): string =>
  item ? String((item as any).objectId ?? (item as any).id ?? item.name) : "";

export function emitItemDbHover(item: InventoryItem | null): void {
  const current = getBTStore(
    (state) => state[HOVER_KEY],
  ) as unknown as InventoryItem | null;
  if (identifyItem(current ?? null) === identifyItem(item)) return;

  setBTStore((draft) => {
    if (item) draft[HOVER_KEY] = item as never;
    else delete draft[HOVER_KEY];
  });
}

export function useItemDbHoveredItem(
  onHover: (item: InventoryItem | null) => void,
): void {
  const hovered = useBTStore((state) => state[HOVER_KEY]) as unknown as
    | InventoryItem
    | undefined;
  const callbackRef = useRef(onHover);
  callbackRef.current = onHover;

  useEffect(() => {
    callbackRef.current(hovered ?? null);
  }, [hovered]);
}
