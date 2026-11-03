import { MapZone } from "../../models/MapZone";
import { MapMarker } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";
import { getMapMarkerDrawCoords } from "./mapCoordinates";

// Radius in 588-space pixels. Anything of a clusterable type inside this
// distance from a town is counted as part of that town.
export const TOWN_CLUSTER_RADIUS = 34;

// Quest markers belong to a town's list but are never hidden from the map -
// they're the whole reason the player is looking at the zone.
const ALWAYS_DRAWN = new Set<MapMarkerType>([
  MapMarkerType.QuestAccept,
  MapMarkerType.QuestFinish,
  MapMarkerType.QuestStepGoal,
]);

// Types that stay on the map at their real position: live/positional markers
// the player is tracking, and landmarks whose geography is the point.
const NEVER_CLUSTERED = new Set<MapMarkerType>([
  MapMarkerType.Town,
  MapMarkerType.MainPlayer,
  MapMarkerType.GroupMember,
  MapMarkerType.MapPing,
  MapMarkerType.EnemyMark,
  MapMarkerType.SharedLocation,
  MapMarkerType.Keep,
  MapMarkerType.RelicTemple,
  MapMarkerType.Dungeon,
  MapMarkerType.PortCamp,
  MapMarkerType.EchoCamp,
  MapMarkerType.SupplyCamp,
  MapMarkerType.ScoutCamp,
  MapMarkerType.Boss,
  MapMarkerType.LootRecommendation,
]);

export interface ClusterMember {
  marker: MapMarker;
  coords: { x: number; y: number };
}

export interface TownCluster {
  town: MapMarker;
  townCoords: { x: number; y: number };
  members: ClusterMember[];
}

interface BuildTownClustersOptions {
  focusedMarkerId?: string | null;
  radius?: number;
}

const hasFiniteCoords = (coords: { x: number; y: number }) =>
  Number.isFinite(coords.x) && Number.isFinite(coords.y);

// Capital cities (Camelot, Jordheim, Tir Na Nog) carry a town marker with no
// artwork, so the map draws nothing for them. Gathering markers under one of
// those would hide them behind a badge with no icon to click.
export const isClusterAnchorTown = (marker: MapMarker) =>
  marker.type === MapMarkerType.Town && !!marker.imagePath;

/**
 * Work out which markers belong to each town and which of them the map should
 * stop drawing. Towns in DAoC stack their merchants, trainers and healers
 * within a few metres of each other, so their exact pixel is noise — those are
 * dropped from the map and reachable through the town's detail panel instead.
 * Quest markers and whatever the player has focused stay drawn, but still get
 * listed under their town.
 */
export const buildTownClusters = (
  markers: MapMarker[],
  currentMap: MapZone | undefined,
  options: BuildTownClustersOptions = {},
): { visibleMarkers: MapMarker[]; clusters: TownCluster[] } => {
  const { focusedMarkerId, radius = TOWN_CLUSTER_RADIUS } = options;

  const townEntries: TownCluster[] = markers
    .filter(isClusterAnchorTown)
    .map((town) => ({
      town,
      townCoords: getMapMarkerDrawCoords(town, currentMap),
      members: [],
    }))
    .filter((entry) => hasFiniteCoords(entry.townCoords));

  if (townEntries.length === 0) {
    return { visibleMarkers: markers, clusters: [] };
  }

  const hidden = new Set<MapMarker>();

  for (const marker of markers) {
    if (NEVER_CLUSTERED.has(marker.type)) continue;

    const coords = getMapMarkerDrawCoords(marker, currentMap);
    if (!hasFiniteCoords(coords)) continue;

    let nearest: TownCluster | undefined;
    let nearestDistance = radius;
    for (const entry of townEntries) {
      const distance = Math.hypot(
        coords.x - entry.townCoords.x,
        coords.y - entry.townCoords.y,
      );
      if (distance <= nearestDistance) {
        nearest = entry;
        nearestDistance = distance;
      }
    }

    if (!nearest) continue;
    nearest.members.push({ marker, coords });

    if (!ALWAYS_DRAWN.has(marker.type) && marker.id !== focusedMarkerId) {
      hidden.add(marker);
    }
  }

  return {
    visibleMarkers:
      hidden.size === 0
        ? markers
        : markers.filter((marker) => !hidden.has(marker)),
    clusters: townEntries.filter((entry) => entry.members.length > 0),
  };
};
