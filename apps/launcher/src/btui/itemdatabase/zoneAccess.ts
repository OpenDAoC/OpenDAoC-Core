import { normalizeRealm } from "../../util";

export type ItemDbZone = {
  id: number;
  name: string;
  realm: number;
  unlocked: boolean;
};

export function getAvailableZones(
  zones: ItemDbZone[],
  realm: number,
): ItemDbZone[] {
  if (!realm || realm <= 0) return zones;
  // A tome grants access regardless of which realm owns the zone.
  return zones.filter((zone) => {
    const zoneRealm = normalizeRealm(zone.realm);
    return zone.unlocked || zoneRealm === realm || zoneRealm === 0;
  });
}
