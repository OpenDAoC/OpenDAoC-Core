import { MapMarker } from "../../models/Quest";
import { getServiceMarkerIcon, MapMarkerType } from "../components/MapMarker";

/**
 * Marker artwork, resolved apart from the map's own renderer so anything else
 * that draws markers - the compass, for one - shows the same icon the map does
 * for the same marker rather than keeping a second list of paths that drifts.
 */

const OBJECTS = "/client/maps/objects";

const REALM_KEEP_IMAGE: Record<number, string> = {
  0: `${OBJECTS}/keep_none.webp`,
  1: `${OBJECTS}/keep_alb.webp`,
  2: `${OBJECTS}/keep_mid.webp`,
  3: `${OBJECTS}/keep_hib.webp`,
};

const REALM_RELIC_TEMPLE_IMAGE: Record<number, string> = {
  1: `${OBJECTS}/albion_relic_temple.webp`,
  2: `${OBJECTS}/midgard_relic_temple.webp`,
  3: `${OBJECTS}/hibernia_relic_temple.webp`,
};

const DARKNESS_FALLS_IMAGE = `${OBJECTS}/DarknessFalls.png`;

const isDarknessFalls = (marker: MapMarker) =>
  marker.name.trim().toLowerCase() === "darkness falls";

export const REALM_GLOW: Record<number, string> = {
  1: "rgba(248,113,113,0.9)",
  2: "rgba(125,211,252,0.9)",
  3: "rgba(74,222,128,0.9)",
};

const NEUTRAL_GLOW = "rgba(250,204,21,0.8)";

export const getRealmGlow = (realm: unknown) =>
  REALM_GLOW[Number(realm)] ?? NEUTRAL_GLOW;

/** Keeps fly their owner's colours, portal keeps included; anything whose realm
 *  is not one of the three falls back to the art the marker arrived with. */
export const getKeepMarkerImage = (marker: MapMarker) =>
  REALM_KEEP_IMAGE[Number(marker.metadata?.realm)] ??
  `${OBJECTS}/${marker.imagePath}`;

export const getRelicTempleImage = (realm: unknown) =>
  REALM_RELIC_TEMPLE_IMAGE[Number(realm)] ?? REALM_KEEP_IMAGE[0];

/** Darkness Falls uses one shared portrait asset; all other dungeons keep generic art. */
export const getDungeonMarkerImage = (marker: MapMarker) => {
  if (isDarknessFalls(marker)) return DARKNESS_FALLS_IMAGE;

  return marker.imagePath
    ? `${OBJECTS}/${marker.imagePath}`
    : `${OBJECTS}/dungeon_icon.webp`;
};

/** DarknessFalls.png is portrait-oriented and should use the compact map size. */
export const getDungeonMarkerScale = (marker: MapMarker) =>
  isDarknessFalls(marker) ? 0.7 : 1;

export const getDungeonMarkerAspectRatio = (marker: MapMarker) =>
  isDarknessFalls(marker) ? 666 / 522 : 610 / 1024;

export interface MarkerArt {
  src: string;
  alt: string;
  /** Colour of the glow the map draws around this icon, where it draws one. */
  glow?: string;
}

/**
 * The image a marker draws itself with, or null for the few marker types the
 * map renders as a shape rather than artwork (quest goals, shared locations,
 * loot recommendations and the player's own arrow).
 */
export const getMarkerArt = (marker: MapMarker): MarkerArt | null => {
  switch (marker.type) {
    case MapMarkerType.QuestAccept:
      return marker.metadata?.isAreaTask
        ? { src: `${OBJECTS}/area_task_icon.webp`, alt: "Area task" }
        : { src: `${OBJECTS}/quest_accept_icon.webp`, alt: "Quest available" };
    case MapMarkerType.QuestFinish:
      return { src: `${OBJECTS}/quest_finish_icon.webp`, alt: "Quest turn-in" };
    case MapMarkerType.GroupMember:
      return {
        src: `${OBJECTS}/group_member_marker.webp`,
        alt: "Group member",
        glow: "rgba(52,211,153,0.9)",
      };
    case MapMarkerType.Boss:
      return { src: `${OBJECTS}/named_icon.webp`, alt: "Named monster" };
    case MapMarkerType.Dungeon:
      return {
        src: getDungeonMarkerImage(marker),
        alt: "Dungeon",
        glow: "rgba(148,163,184,0.75)",
      };
    case MapMarkerType.PortCamp:
      return { src: `${OBJECTS}/spawncamp.webp`, alt: "Port camp" };
    case MapMarkerType.EchoCamp:
      return { src: `${OBJECTS}/lostsouls.webp`, alt: "Echo camp" };
    case MapMarkerType.Gravestone:
      return {
        src: `${OBJECTS}/gravestone_marker.webp`,
        alt: "Gravestone",
        glow: "rgba(129,140,248,0.85)",
      };
    case MapMarkerType.EmptyLot:
      return {
        src: `${OBJECTS}/empty_lot_marker.webp`,
        alt: "Empty lot",
        glow: "rgba(251,191,36,0.85)",
      };
    case MapMarkerType.MapPing:
      return {
        src: `${OBJECTS}/map_ping_marker_96.webp`,
        alt: "Group map ping",
        glow: "rgba(250,204,21,0.95)",
      };
    case MapMarkerType.Keep:
      return {
        src: getKeepMarkerImage(marker),
        alt: "Keep",
        glow: getRealmGlow(marker.metadata?.realm),
      };
    case MapMarkerType.RelicTemple:
      return {
        src: getRelicTempleImage(marker.metadata?.realm),
        alt: "Relic temple",
        glow: getRealmGlow(marker.metadata?.realm),
      };
    case MapMarkerType.Town:
      return marker.imagePath
        ? { src: `${OBJECTS}/${marker.imagePath}`, alt: "Town" }
        : null;
    default: {
      const serviceIcon = getServiceMarkerIcon(marker.type);
      return serviceIcon ? { src: serviceIcon, alt: marker.name } : null;
    }
  }
};
