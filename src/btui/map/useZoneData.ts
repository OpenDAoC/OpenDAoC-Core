import { useMemo } from "react";
import { MapZone } from "../../models/MapZone";
import { ADJACENT_ZONE_IDS_BY_ZONE_ID } from "./MapConstants";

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
    if (currentMap?.ZoneType === "dungeon") {
      const dungeonProgress = playerInfo?.exploreZones?.[playerInfo.zoneId];
      const fullProgress = Math.max(
        dungeonProgress?.max ?? 0,
        dungeonProgress?.current ?? 0,
        1,
      );

      return {
        percent: "100%",
        current: fullProgress,
        max: fullProgress,
      };
    }

    if (
      !playerInfo?.exploreZones ||
      !playerInfo.exploreZones[playerInfo.zoneId]
    ) {
      return {
        percent: "0%",
        current: 0,
        max: 0,
      };
    }
    const percent = `${(
      (playerInfo.exploreZones[playerInfo.zoneId]?.current /
        playerInfo.exploreZones[playerInfo.zoneId]?.max) *
      100
    ).toFixed(0)}%`;
    const current = playerInfo.exploreZones[playerInfo.zoneId]?.current || 0;
    const max = playerInfo.exploreZones[playerInfo.zoneId]?.max || 0;
    return {
      percent,
      current,
      max,
    };
  }, [currentMap?.ZoneType, playerInfo]);

  return {
    realmXZones,
    playerZones,
    connectedZones,
    zoneExploreProgress,
  };
};
