import { useMemo } from "react";
import { MapZone } from "../../models/MapZone";
import { ADJACENT_ZONE_IDS_BY_ZONE_ID } from "./MapConstants";
import { isValidZoneId } from "../../util";

interface UseZoneDataProps {
  allZones: MapZone[];
  currentMap: MapZone | undefined;
  playerInfo: any;
}

export const useZoneData = ({
  allZones,
  currentMap,
  playerInfo,
}: UseZoneDataProps) => {
  const realmXZones: MapZone[] = useMemo(() => {
    return allZones.filter(
      (a) => a.Realm === playerInfo?.realm || a.Realm === 0 || a.IsFrontiers,
    );
  }, [playerInfo, allZones]);

  const playerZones = useMemo(() => {
    return realmXZones.filter(
      (a) => a.Realm === playerInfo?.realm || a.Realm === 0,
    );
  }, [playerInfo?.realm, realmXZones]);

  const connectedZones = useMemo(() => {
    if (!currentMap)
      return {
        north: [] as MapZone[],
        south: [] as MapZone[],
        west: [] as MapZone[],
        east: [] as MapZone[],
      };

    const toZones = (ids: number[]) =>
      ids
        .map((id) => allZones.find((z) => z.ZoneID === id))
        .filter(Boolean) as MapZone[];

    return {
      north: toZones(
        ADJACENT_ZONE_IDS_BY_ZONE_ID.north.get(currentMap.ZoneID) || [],
      ),
      south: toZones(
        ADJACENT_ZONE_IDS_BY_ZONE_ID.south.get(currentMap.ZoneID) || [],
      ),
      west: toZones(
        ADJACENT_ZONE_IDS_BY_ZONE_ID.west.get(currentMap.ZoneID) || [],
      ),
      east: toZones(
        ADJACENT_ZONE_IDS_BY_ZONE_ID.east.get(currentMap.ZoneID) || [],
      ),
    };
  }, [allZones, currentMap]);

  const zoneExploreProgress = useMemo(() => {
    const zoneId = currentMap?.ZoneID;
    if (
      !playerInfo?.exploreZones ||
      !isValidZoneId(zoneId) ||
      !playerInfo.exploreZones[zoneId]
    ) {
      return {
        percent: "0%",
        current: 0,
        max: 0,
      };
    }
    const current = playerInfo.exploreZones[zoneId]?.current || 0;
    const max = playerInfo.exploreZones[zoneId]?.max || 0;
    const percent = max > 0 ? `${((current / max) * 100).toFixed(0)}%` : "0%";
    return {
      percent,
      current,
      max,
    };
  }, [currentMap?.ZoneID, playerInfo]);

  return {
    realmXZones,
    playerZones,
    connectedZones,
    zoneExploreProgress,
  };
};
