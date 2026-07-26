import { MapZone } from "../../models/MapZone";
import { MapMarker } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";
import { getMapMarkerDrawCoords } from "./mapCoordinates";

// Radius in 588-space pixels. Anything of a clusterable type inside this
// distance from a town is absorbed into that town's radial group.
export const TOWN_CLUSTER_RADIUS = 34;

// Types that stay on the map at their real position: live/positional markers
// the player is tracking, and landmarks whose geography is the point.
const NEVER_CLUSTERED = new Set<MapMarkerType>([
  MapMarkerType.Town,
  MapMarkerType.MainPlayer,
  MapMarkerType.GroupMember,
  MapMarkerType.MapPing,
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
  selectedQuestId?: number;
  radius?: number;
}

const hasFiniteCoords = (coords: { x: number; y: number }) =>
  Number.isFinite(coords.x) && Number.isFinite(coords.y);

/**
 * Split the drawable markers into the ones that still render at their own
 * position and the ones folded into a town. Towns in DAoC stack their
 * merchants, trainers and healers within a few metres of each other, so their
 * exact pixel is noise — the radial group is more readable than the pile.
 */
export const buildTownClusters = (
  markers: MapMarker[],
  currentMap: MapZone | undefined,
  options: BuildTownClustersOptions = {},
): { visibleMarkers: MapMarker[]; clusters: TownCluster[] } => {
  const {
    focusedMarkerId,
    selectedQuestId,
    radius = TOWN_CLUSTER_RADIUS,
  } = options;

  const townEntries: TownCluster[] = markers
    .filter((marker) => marker.type === MapMarkerType.Town)
    .map((town) => ({
      town,
      townCoords: getMapMarkerDrawCoords(town, currentMap),
      members: [],
    }))
    .filter((entry) => hasFiniteCoords(entry.townCoords));

  if (townEntries.length === 0) {
    return { visibleMarkers: markers, clusters: [] };
  }

  const clustered = new Set<MapMarker>();
  const hasSelectedQuest = selectedQuestId != null && selectedQuestId > 0;

  for (const marker of markers) {
    if (NEVER_CLUSTERED.has(marker.type)) continue;
    if (marker.id === focusedMarkerId) continue;
    // A quest the player is actively following keeps its own markers visible —
    // that view is already filtered down and is the whole reason they opened it.
    if (hasSelectedQuest && marker.questId === selectedQuestId) continue;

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
    clustered.add(marker);
  }

  return {
    visibleMarkers:
      clustered.size === 0
        ? markers
        : markers.filter((marker) => !clustered.has(marker)),
    clusters: townEntries.filter((entry) => entry.members.length > 0),
  };
};

export interface RadialSlot {
  x: number;
  y: number;
}

export interface RadialLayoutOptions {
  /** Town position in map space, needed to test slots against the map edges. */
  center?: { x: number; y: number };
  /** Map extents in the same space as `center`. */
  bounds?: { width: number; height: number };
  margin?: number;
}

const ARC_SAMPLE_COUNT = 180;

interface PlaceableArc {
  startAngle: number;
  length: number;
}

/**
 * Longest stretch of a ring that stays inside the map. Towns sitting against a
 * zone border would otherwise fan half their icons off the edge; sampling the
 * ring and keeping the largest contiguous in-bounds run pushes the whole group
 * inward instead. Returns null when the full circle fits (the common case) or
 * when nothing does, both of which fall back to an even 360° spread.
 */
const getPlaceableArc = (
  center: { x: number; y: number },
  radius: number,
  bounds: { width: number; height: number },
  margin: number,
): PlaceableArc | null => {
  const valid: boolean[] = new Array(ARC_SAMPLE_COUNT);
  let validCount = 0;

  for (let index = 0; index < ARC_SAMPLE_COUNT; index += 1) {
    const angle = (index / ARC_SAMPLE_COUNT) * Math.PI * 2;
    const x = center.x + Math.cos(angle) * radius;
    const y = center.y + Math.sin(angle) * radius;
    const inBounds =
      x >= margin &&
      x <= bounds.width - margin &&
      y >= margin &&
      y <= bounds.height - margin;

    valid[index] = inBounds;
    if (inBounds) validCount += 1;
  }

  if (validCount === ARC_SAMPLE_COUNT || validCount === 0) {
    return null;
  }

  let bestStart = 0;
  let bestLength = 0;
  let runStart = 0;
  let runLength = 0;

  // Walk twice around so a run spanning the 0°/360° seam is found intact.
  for (let index = 0; index < ARC_SAMPLE_COUNT * 2; index += 1) {
    if (valid[index % ARC_SAMPLE_COUNT]) {
      if (runLength === 0) runStart = index % ARC_SAMPLE_COUNT;
      runLength += 1;
      if (runLength > bestLength) {
        bestLength = runLength;
        bestStart = runStart;
      }
    } else {
      runLength = 0;
    }
  }

  const sampleStep = (Math.PI * 2) / ARC_SAMPLE_COUNT;
  return {
    startAngle: bestStart * sampleStep,
    length: Math.min(bestLength, ARC_SAMPLE_COUNT) * sampleStep,
  };
};

/**
 * Lay `count` icons out on concentric rings around the origin, packing each ring
 * to capacity before starting the next so a busy capital reads as rings rather
 * than one huge circle. With `center` and `bounds` supplied, each ring is
 * confined to the part of itself that stays on the map.
 */
export const getRadialSlots = (
  count: number,
  iconSize: number,
  minRadius: number,
  options: RadialLayoutOptions = {},
): RadialSlot[] => {
  const { center, bounds, margin = iconSize * 0.55 } = options;
  const slots: RadialSlot[] = [];
  const step = iconSize * 1.12;
  let remaining = count;
  let ring = 0;

  while (remaining > 0) {
    const radius = minRadius + ring * step;
    const arc =
      center && bounds ? getPlaceableArc(center, radius, bounds, margin) : null;
    const arcLength = arc ? arc.length : Math.PI * 2;
    const capacity = Math.max(1, Math.floor((arcLength * radius) / step));
    const inRing = Math.min(remaining, capacity);

    let startAngle: number;
    let angleStep: number;

    if (arc) {
      // Inset by half a slot so icons don't sit right on the clipped edge, and
      // centre a lone icon in the arc rather than pinning it to one end.
      const pad = Math.min(arc.length / 2, step / radius / 2);
      startAngle =
        inRing > 1 ? arc.startAngle + pad : arc.startAngle + arc.length / 2;
      angleStep = inRing > 1 ? (arc.length - pad * 2) / (inRing - 1) : 0;
    } else {
      angleStep = (Math.PI * 2) / inRing;
      // Stagger every other ring so icons don't line up along the same spoke.
      startAngle = -Math.PI / 2 + (ring % 2 === 1 ? angleStep / 2 : 0);
    }

    for (let index = 0; index < inRing; index += 1) {
      const angle = startAngle + index * angleStep;
      slots.push({
        x: Math.cos(angle) * radius,
        y: Math.sin(angle) * radius,
      });
    }

    remaining -= inRing;
    ring += 1;
  }

  return slots;
};
