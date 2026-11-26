// Payloads the Bestiary window sends to the windows it links to.

export interface BestiaryCreatureLink {
  zoneId: number;
  name: string;
}

/** Map extra data: open `zoneId` on the Bestiary tab with `name` picked. */
export const bestiaryCreaturePayload = (creature: BestiaryCreatureLink) => ({
  bestiaryCreature: creature,
});

export function readBestiaryCreaturePayload(
  payload: unknown,
): BestiaryCreatureLink | null {
  const source = (payload as any)?.bestiaryCreature;
  if (!source || typeof source !== "object") return null;
  const zoneId = Number(source.zoneId);
  const name = typeof source.name === "string" ? source.name.trim() : "";
  return Number.isInteger(zoneId) && zoneId >= 0 && name
    ? { zoneId, name }
    : null;
}

/** Item database extra data: search for this item by name. */
export const itemSearchPayload = (itemName: string) => ({
  itemSearch: itemName,
});

export function readItemSearchPayload(payload: unknown): string | null {
  const term = (payload as any)?.itemSearch;
  return typeof term === "string" && term.trim() ? term.trim() : null;
}
