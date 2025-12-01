/**
 * Finds the most central zone from an array of zone data based on OffsetX and OffsetY coordinates.
 * The central zone is determined by calculating the geometric center of all points and then
 * finding the zone that is closest to that center.
 *
 * @param zoneData Array of zone objects with ZoneID, ZoneName, OffsetX, and OffsetY properties
 * @returns The zone object that is most central to all other zones
 */
export function findCentralZone(
  zoneData: Array<{
    ZoneID: number;
    ZoneName: string;
    OffsetX: number;
    OffsetY: number;
  }>,
) {
  // If the array is empty, return null
  if (zoneData.length === 0) {
    return null;
  }

  // If there's only one item, it's the center by default
  if (zoneData.length === 1) {
    return zoneData[0];
  }

  // Calculate the average of all X and Y coordinates to find the geometric center
  const sumX = zoneData.reduce((sum, zone) => sum + zone.OffsetX, 0);
  const sumY = zoneData.reduce((sum, zone) => sum + zone.OffsetY, 0);

  const centerX = sumX / zoneData.length;
  const centerY = sumY / zoneData.length;

  // Find the zone closest to the center by calculating the Euclidean distance
  let closestZone = zoneData[0];
  let minDistance = Number.MAX_VALUE;

  for (const zone of zoneData) {
    // Calculate the squared distance (no need for square root for comparison)
    const distance =
      Math.pow(zone.OffsetX - centerX, 2) + Math.pow(zone.OffsetY - centerY, 2);

    if (distance < minDistance) {
      minDistance = distance;
      closestZone = zone;
    }
  }

  return closestZone;
}
