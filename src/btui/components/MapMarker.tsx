import { useMemo, useRef } from "react";
import { MapMarker } from "../../models/Quest";
import ItemTooltip from "./ItemTooltip";
import { getItemImageUrl2 } from "../../util";
import Tooltip from "rc-tooltip";
import { MapZone } from "../../models/MapZone";
import { usePlayerInfo } from "./PlayerInfoProvider";
import { getMapMarkerDrawCoords } from "../map/mapCoordinates";

interface Props {
  children?: React.ReactElement;
  marker: MapMarker;
  currentMap?: MapZone;
  setSelectedMarker: (marker: MapMarker) => void;
  width?: number; // Optional width parameter for the marker
  isFocused?: boolean;
  sizeScale?: number;
  showLabel?: boolean;
  /** Map bottom edge in draw space. Omit where the view scrolls (no fixed edge). */
  labelBottomBound?: number;
}
export enum MapMarkerType {
  QuestAccept = "QuestAccept",
  QuestFinish = "QuestFinish",
  MainPlayer = "MainPlayer",
  GroupMember = "GroupMember",
  QuestStepGoal = "QuestStepGoal",
  Town = "Town",
  Dungeon = "Dungeon",
  Keep = "Keep",
  RelicTemple = "RelicTemple",
  PortCamp = "PortCamp",
  LootRecommendation = "LootRecommendation",
  Boss = "Boss",
  EchoCamp = "EchoCamp",
  SharedLocation = "SharedLocation",
  ClassTrainer = "ClassTrainer",
  PoisonMerchant = "PoisonMerchant",
  PotionMerchant = "PotionMerchant",
  ArrowMerchant = "ArrowMerchant",
  VaultMerchant = "VaultMerchant",
  ArmorMerchant = "ArmorMerchant",
  WeaponMerchant = "WeaponMerchant",
  DyeMerchant = "DyeMerchant",
  Healer = "Healer",
  BindStone = "BindStone",
  Recharger = "Recharger",
  Gravestone = "Gravestone",
  EmptyLot = "EmptyLot",
  SupplyCamp = "SupplyCamp",
  ScoutCamp = "ScoutCamp",
  MapPing = "MapPing",
}

const serviceMarkerConfig: Partial<
  Record<MapMarkerType, { src: string; alt: string; glow: string }>
> = {
  [MapMarkerType.PoisonMerchant]: {
    src: "/client/maps/objects/poison_merchant.webp",
    alt: "Poison Merchant",
    glow: "rgba(192,132,252,0.75)",
  },
  [MapMarkerType.PotionMerchant]: {
    src: "/client/maps/objects/potion_merchant.webp",
    alt: "Potion Merchant",
    glow: "rgba(59,130,246,0.8)",
  },
  [MapMarkerType.ArrowMerchant]: {
    src: "/client/maps/objects/arrow_merchant.webp",
    alt: "Arrow Merchant",
    glow: "rgba(250,204,21,0.75)",
  },
  [MapMarkerType.VaultMerchant]: {
    src: "/client/maps/objects/vault_merchant.webp",
    alt: "Vault Merchant",
    glow: "rgba(251,191,36,0.75)",
  },
  [MapMarkerType.ArmorMerchant]: {
    src: "/client/maps/objects/armor_merchant.webp",
    alt: "Armor Merchant",
    glow: "rgba(148,163,184,0.75)",
  },
  [MapMarkerType.WeaponMerchant]: {
    src: "/client/maps/objects/weapon_merchant.webp",
    alt: "Weapon Merchant",
    glow: "rgba(248,113,113,0.75)",
  },
  [MapMarkerType.DyeMerchant]: {
    src: "/client/maps/objects/dye_merchant.webp",
    alt: "Dye Merchant",
    glow: "rgba(244,114,182,0.75)",
  },
  [MapMarkerType.Healer]: {
    src: "/client/maps/objects/healer.webp",
    alt: "Healer",
    glow: "rgba(248,113,113,0.75)",
  },
  [MapMarkerType.BindStone]: {
    src: "/client/maps/objects/bind_stone.webp",
    alt: "Bind Stone",
    glow: "rgba(34,211,238,0.75)",
  },
  [MapMarkerType.Recharger]: {
    src: "/client/maps/objects/recharger.webp",
    alt: "Recharger",
    glow: "rgba(96,165,250,0.75)",
  },
  [MapMarkerType.SupplyCamp]: {
    src: "/client/maps/objects/supply_camp.webp",
    alt: "Supply Camp",
    glow: "rgba(251,191,36,0.95)",
  },
  [MapMarkerType.ScoutCamp]: {
    src: "/client/maps/objects/scout_camp.webp",
    alt: "Scout Camp",
    glow: "rgba(132,204,22,0.95)",
  },
};

export const serviceMarkerTypes = new Set<MapMarkerType>(
  Object.keys(serviceMarkerConfig) as MapMarkerType[],
);

export const getServiceMarkerIcon = (type: MapMarkerType) =>
  serviceMarkerConfig[type]?.src;

/**
 * Labels hang under their icon by default. Near the bottom of a fixed-extent
 * map that clips, so flip them above. The caller passes an upper bound for the
 * icon's half-height — erring high only flips a few pixels early, which is
 * harmless — and the map's bottom edge, or nothing where the view scrolls over
 * content larger than itself and no fixed edge exists.
 */
const labelOverflowsBottom = (
  centerY: number,
  iconHalfHeight: number,
  fontSize: number,
  bottomBound?: number,
) =>
  bottomBound != null &&
  centerY + iconHalfHeight + fontSize * 1.1 + 4 > bottomBound;

const getPlayerMarkerRotation = (heading?: number) => {
  if (!Number.isFinite(heading)) {
    return 0;
  }

  return ((((heading ?? 0) % 4096) / 4096) * 360 + 180) % 360;
};

export default function UIMapMarker({
  currentMap,
  marker,
  setSelectedMarker,
  width = 40,
  isFocused = false,
  sizeScale = 1,
  showLabel = false,
  labelBottomBound,
}: Props) {
  const { playerInfo } = usePlayerInfo();
  const markerWidth = width * sizeScale;
  const scaledSize = (size: number) => size * sizeScale;
  // Tracks accumulated rotation (unbounded degrees) to ensure the shortest-path
  // CSS transition is taken across the 0°/360° boundary.
  const accumulatedRotationRef = useRef<number | null>(null);
  //const [toggled, setToggled] = useState<boolean>(defaultValue ? defaultValue : false);
  const drawCoords = useMemo(() => {
    if (!Number.isFinite(marker.x) || !Number.isFinite(marker.y)) {
      return { x: Number.NaN, y: Number.NaN };
    }

    return getMapMarkerDrawCoords(marker, currentMap);
  }, [
    marker.x,
    marker.y,
    marker.zoneId,
    marker.zoneWidth,
    marker.zoneHeight,
    marker.mapAreaX,
    marker.mapAreaY,
    marker.mapAreaWidth,
    marker.mapAreaHeight,
    currentMap,
  ]);
  const getKeepPathSrc = (marker: MapMarker) => {
    if (marker.metadata?.isPortalKeep) {
      switch (marker.metadata?.realm) {
        case 1:
          return `/client/maps/objects/keep_alb.webp`;
        case 2:
          return `/client/maps/objects/keep_mid.webp`;
        case 3:
          return `/client/maps/objects/keep_hib.webp`;
      }
    }
    switch (marker.metadata?.realm) {
      case 0:
        return `/client/maps/objects/keep_none.webp`;
      case 1:
        return `/client/maps/objects/keep_alb.webp`;
      case 2:
        return `/client/maps/objects/keep_mid.webp`;
      case 3:
        return `/client/maps/objects/keep_hib.webp`;
    }
    return `/client/maps/objects/${marker.imagePath}`;
  };
  const getKeepDropShadow = () =>
    "drop-shadow(0 0 1px rgba(255, 255, 255, 0.65)) drop-shadow(0 2px 2px rgba(0, 0, 0, 0.9))";
  const stopMarkerEvent = (event: React.SyntheticEvent) => {
    event.stopPropagation();
  };

  if (!Number.isFinite(drawCoords.x) || !Number.isFinite(drawCoords.y)) {
    return null;
  }

  const markerElement = (() => {
    switch (marker.type) {
      case MapMarkerType.MainPlayer: {
        const rawRotation = getPlayerMarkerRotation(marker.heading);

        // Shortest-path rotation: prevents wrap-around spinning (e.g. 359° → 1°
        // animating backwards 358° instead of forwards 2°). We accumulate an
        // unbounded degree value so the CSS transition always takes the short arc.
        let rotation: number;
        if (Number.isFinite(marker.heading)) {
          if (accumulatedRotationRef.current !== null) {
            const prev = accumulatedRotationRef.current;
            let delta = (((rawRotation - prev) % 360) + 360) % 360;
            if (delta > 180) delta -= 360;
            rotation = prev + delta;
          } else {
            rotation = rawRotation;
          }
          accumulatedRotationRef.current = rotation;
        } else {
          rotation = accumulatedRotationRef.current ?? 0;
        }

        const markerSize = markerWidth * 0.28;

        return (
          <div
            key={marker.id}
            className="absolute text-sm"
            style={{
              zIndex: 31,
              left: 0,
              top: 0,
              width: `${markerSize}px`,
              height: `${markerSize}px`,
              // translate() is compositor-only (GPU-accelerated) — no layout
              // recalculations, so movement is significantly smoother than
              // animating left/top which both trigger paint.
              transform: `translate(${drawCoords.x - markerSize / 2}px, ${drawCoords.y - markerSize / 2}px)`,
              transition: "transform 0.2s linear",
              willChange: "transform",
              filter: "drop-shadow(0 1px 3px rgba(0,0,0,0.8))",
            }}
            title={marker.name || "You"}
          >
            <svg
              viewBox="0 0 32 32"
              className="h-full w-full"
              style={{
                transform: `rotate(${rotation}deg)`,
                transformOrigin: "50% 50%",
                transition: "transform 0.18s linear",
              }}
              aria-label="Player direction"
            >
              <path
                d="M16 4 L27 27 L16 20 L5 27 Z"
                fill="rgba(126,34,206,0.95)"
                stroke="rgba(233,213,255,0.85)"
                strokeWidth="1.5"
                strokeLinejoin="round"
              />
            </svg>
          </div>
        );
      }

      case MapMarkerType.GroupMember:
        return (
          <button
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="group absolute z-30 -translate-x-1/2 -translate-y-1/2 cursor-pointer"
            style={{
              left: `${drawCoords.x}px`,
              top: `${drawCoords.y}px`,
              width: `${scaledSize(34)}px`,
              height: `${scaledSize(34)}px`,
              filter:
                "drop-shadow(0 0 2px rgba(255,255,255,0.75)) drop-shadow(0 0 8px rgba(52,211,153,0.9)) drop-shadow(0 2px 2px rgba(0,0,0,0.95))",
            }}
            title={marker.name || "Group member"}
          >
            <img
              src="/client/maps/objects/group_member_marker.webp"
              alt="Group member"
              className="h-full w-full object-contain"
              draggable={false}
            />
            {marker.name && (
              <span className="pointer-events-none absolute left-1/2 top-[-20px] hidden max-w-[120px] -translate-x-1/2 whitespace-nowrap border border-yellow-700/80 bg-black/90 px-1.5 py-0.5 text-[11px] leading-[13px] text-yellow-100 shadow-[0_2px_5px_rgba(0,0,0,0.85)] group-hover:block">
                {marker.name}
              </span>
            )}
          </button>
        );

      case MapMarkerType.QuestAccept:
        return (
          <div
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="btmap-pop-marker cursor-pointer"
            style={{
              zIndex: 24,
              width: `${markerWidth}px`,
              height: `${markerWidth}px`,
              position: "absolute",
              left: `${drawCoords.x - 0}px`,
              top: `${drawCoords.y - 0}px`,
              transform: "translateX(-50%) translateY(-50%)",
            }}
            title={marker.name}
          >
            <img
              src={
                marker.metadata?.isAreaTask
                  ? "/client/maps/objects/area_task_icon.webp"
                  : "/client/maps/objects/quest_accept_icon.webp"
              }
              alt={
                marker.metadata?.isAreaTask ? "Area task" : "Quest available"
              }
              className="h-full w-full object-contain"
              draggable={false}
            />
          </div>
        );
      case MapMarkerType.QuestFinish:
        return (
          <div
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="btmap-pop-marker cursor-pointer"
            style={{
              zIndex: 25,
              width: `${markerWidth}px`,
              height: `${markerWidth}px`,
              position: "absolute",
              left: `${drawCoords.x - 0}px`,
              top: `${drawCoords.y - 0}px`,
              transform: "translateX(-50%) translateY(-50%)",
            }}
            title={marker.name}
          >
            <img
              src="/client/maps/objects/quest_finish_icon.webp"
              alt="Quest turn-in"
              className="h-full w-full object-contain"
              draggable={false}
            />
          </div>
        );
      case MapMarkerType.QuestStepGoal:
        return (
          <button
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="absolute z-20 flex -translate-x-1/2 -translate-y-1/2 items-center justify-center border border-orange-200 bg-black/85 leading-none text-orange-200 shadow-[0_0_8px_rgba(251,146,60,0.85)]"
            style={{
              left: `${drawCoords.x}px`,
              top: `${drawCoords.y}px`,
              width: `${scaledSize(26)}px`,
              height: `${scaledSize(26)}px`,
              fontSize: `${Math.max(scaledSize(18), 10)}px`,
            }}
            title={marker.name}
          >
            x
          </button>
        );
      case MapMarkerType.ClassTrainer:
        return (
          <div
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="class-trainer-marker-container cursor-pointer"
            style={{
              position: "absolute",
              left: `${drawCoords.x - 0}px`,
              top: `${drawCoords.y - 0}px`,
              transform: "translateX(-50%) translateY(-50%)",
              width: `${markerWidth}px`,
              height: "auto",
              filter:
                "drop-shadow(0 0 1px rgba(255, 255, 255, 0.7)) drop-shadow(0 0 3px rgba(125, 211, 252, 0.6))",
              transition: "all 0.3s ease",
              zIndex: 2,
            }}
            title={marker.name}
          >
            <img
              src="/client/maps/objects/class_trainer.webp"
              alt="Class Trainer"
              style={{
                width: "100%",
                height: "auto",
                display: "block",
              }}
            />
          </div>
        );
      case MapMarkerType.PoisonMerchant:
      case MapMarkerType.PotionMerchant:
      case MapMarkerType.ArrowMerchant:
      case MapMarkerType.VaultMerchant:
      case MapMarkerType.ArmorMerchant:
      case MapMarkerType.WeaponMerchant:
      case MapMarkerType.DyeMerchant:
      case MapMarkerType.Healer:
      case MapMarkerType.BindStone:
      case MapMarkerType.Recharger:
      case MapMarkerType.SupplyCamp:
      case MapMarkerType.ScoutCamp: {
        const config = serviceMarkerConfig[marker.type];
        if (!config) return null;
        const isCampMarker =
          marker.type === MapMarkerType.SupplyCamp ||
          marker.type === MapMarkerType.ScoutCamp;

        return (
          <div
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="absolute z-20 cursor-pointer"
            style={{
              left: `${drawCoords.x}px`,
              top: `${drawCoords.y}px`,
              width: `${markerWidth}px`,
              transform: "translateX(-50%) translateY(-50%)",
              filter: isCampMarker
                ? `drop-shadow(0 0 1px rgba(255,255,255,0.95)) drop-shadow(0 0 3px ${config.glow}) drop-shadow(0 2px 2px rgba(0,0,0,0.95))`
                : `drop-shadow(0 0 2px rgba(255,255,255,0.65)) drop-shadow(0 0 6px ${config.glow})`,
            }}
            title={marker.name}
          >
            <img
              src={config.src}
              alt={config.alt}
              style={{
                width: "100%",
                height: "auto",
                display: "block",
              }}
            />
          </div>
        );
      }
      case MapMarkerType.Gravestone:
        return (
          <div
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="absolute z-30 cursor-pointer"
            style={{
              left: `${drawCoords.x}px`,
              top: `${drawCoords.y}px`,
              width: `${markerWidth}px`,
              transform: "translateX(-50%) translateY(-50%)",
              filter:
                "drop-shadow(0 0 2px rgba(255,255,255,0.7)) drop-shadow(0 0 8px rgba(129,140,248,0.85)) drop-shadow(0 2px 2px rgba(0,0,0,0.95))",
            }}
            title={marker.name}
          >
            <img
              src="/client/maps/objects/gravestone_marker.webp"
              alt="Gravestone"
              className="h-auto w-full object-contain"
              draggable={false}
            />
          </div>
        );
      case MapMarkerType.EmptyLot:
        return (
          <div
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="absolute z-20 cursor-pointer"
            style={{
              left: `${drawCoords.x}px`,
              top: `${drawCoords.y}px`,
              width: `${Math.max(markerWidth * 0.82, 16)}px`,
              transform: "translateX(-50%) translateY(-50%)",
              filter:
                "drop-shadow(0 0 2px rgba(255,255,255,0.72)) drop-shadow(0 0 7px rgba(251,191,36,0.85)) drop-shadow(0 2px 2px rgba(0,0,0,0.9))",
            }}
            title={marker.name}
          >
            <img
              src="/client/maps/objects/empty_lot_marker.webp"
              alt="Empty lot"
              className="h-auto w-full object-contain"
              draggable={false}
            />
          </div>
        );
      case MapMarkerType.Town: {
        if (!marker.imagePath) return null;
        const labelFontSize = Math.max(scaledSize(13), 9);
        // Town art is never taller than it is wide (measured max h/w 1.02), so
        // markerWidth stands in for the container height without a layout read.
        const labelAbove = labelOverflowsBottom(
          drawCoords.y,
          markerWidth / 2,
          labelFontSize,
          labelBottomBound,
        );

        return (
          <div
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="town-marker-container"
            style={{
              position: "absolute",
              left: `${drawCoords.x - 0}px`,
              top: `${drawCoords.y - 0}px`,
              transform: "translateX(-50%) translateY(-50%)",
              width: `${markerWidth}px`, // Town markers are larger than regular markers
              height: "auto",
              transition: "all 0.3s ease",
              zIndex: 1,
            }}
          >
            <div
              style={{
                filter:
                  "drop-shadow(0 0 1px rgba(255, 255, 255, 0.7)) drop-shadow(0 0 3px rgba(255, 215, 255, 0.5))",
                borderRadius: "10px",
                overflow: "hidden",
              }}
            >
              <img
                src={`/client/maps/objects/${marker.imagePath}`}
                alt="Town"
                style={{
                  width: "100%",
                  height: "auto",
                  display: "block",
                }}
              />
            </div>
            {showLabel && marker.name && (
              <span
                className={`btmap-marker-label ysabeauBold${
                  labelAbove ? " btmap-marker-label-above" : ""
                }`}
                style={{ fontSize: `${labelFontSize}px` }}
              >
                {marker.name}
              </span>
            )}
          </div>
        );
      }
      case MapMarkerType.Dungeon: {
        const dungeonLabelFontSize = Math.max(scaledSize(12), 9);
        // dungeon_icon.png is a fixed 1024x610, so its height is exactly 0.6w.
        const dungeonLabelAbove = labelOverflowsBottom(
          drawCoords.y,
          (markerWidth * 0.6) / 2,
          dungeonLabelFontSize,
          labelBottomBound,
        );

        return (
          <div
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="absolute z-[20] cursor-pointer"
            style={{
              left: `${drawCoords.x}px`,
              top: `${drawCoords.y}px`,
              width: `${markerWidth}px`,
              transform: "translateX(-50%) translateY(-50%)",
            }}
            title={marker.name}
          >
            <img
              src="/client/maps/objects/dungeon_icon.webp"
              alt="Dungeon"
              className="h-auto w-full object-contain"
              draggable={false}
              style={{
                filter:
                  "drop-shadow(0 0 2px rgba(255,255,255,0.7)) drop-shadow(0 0 4px rgba(148,163,184,0.75)) drop-shadow(0 2px 2px rgba(0,0,0,0.95))",
              }}
            />
            {showLabel && marker.name && (
              <span
                className={`btmap-marker-label ysabeauBold${
                  dungeonLabelAbove ? " btmap-marker-label-above" : ""
                }`}
                style={{ fontSize: `${dungeonLabelFontSize}px` }}
              >
                {marker.name}
              </span>
            )}
          </div>
        );
      }
      case MapMarkerType.PortCamp:
        if (!marker.imagePath) return null;
        return (
          <div
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="port-camp-marker-container"
            style={{
              position: "absolute",
              left: `${drawCoords.x - 0}px`,
              top: `${drawCoords.y - 0}px`,
              transform: "translateX(-50%) translateY(-50%)",
              width: `${markerWidth}px`, // Town markers are larger than regular markers
              height: "auto",
              filter:
                "drop-shadow(0 0 1px rgba(255, 255, 255, 0.7)) drop-shadow(0 0 3px rgba(255, 215, 255, 0.5))",
              borderRadius: "10px",
              overflow: "hidden",
              transition: "all 0.3s ease",
              zIndex: 1,
            }}
          >
            <img
              src={`/client/maps/objects/spawncamp.webp`}
              alt="Port Camp"
              style={{
                width: "100%",
                height: "auto",
                display: "block",
              }}
            />
          </div>
        );
      case MapMarkerType.RelicTemple: {
        const realm = Number(marker.metadata?.realm);
        const templeImage =
          realm === 1
            ? "/client/maps/objects/albion_relic_temple.webp"
            : realm === 2
              ? "/client/maps/objects/midgard_relic_temple.webp"
              : realm === 3
                ? "/client/maps/objects/hibernia_relic_temple.webp"
                : "/client/maps/objects/keep_none.webp";
        const realmGlow =
          realm === 1
            ? "rgba(248,113,113,0.9)"
            : realm === 2
              ? "rgba(125,211,252,0.9)"
              : realm === 3
                ? "rgba(74,222,128,0.9)"
                : "rgba(250,204,21,0.8)";

        return (
          <button
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="absolute z-20 cursor-pointer"
            style={{
              left: `${drawCoords.x}px`,
              top: `${drawCoords.y}px`,
              width: `${markerWidth * 1.2}px`,
              transform: "translateX(-50%) translateY(-50%)",
              filter: `drop-shadow(0 0 2px rgba(255,255,255,0.75)) drop-shadow(0 0 7px ${realmGlow}) drop-shadow(0 2px 2px rgba(0,0,0,0.95))`,
            }}
            title={marker.name}
          >
            <span className="pointer-events-none absolute left-1/2 top-1/2 block h-[64%] w-[72%] -translate-x-1/2 -translate-y-1/2 rounded-full border border-yellow-200/80 bg-black/45 shadow-[0_0_8px_rgba(250,204,21,0.75)]" />
            <img
              src={templeImage}
              alt="Relic temple"
              className="relative h-auto w-full object-contain"
              draggable={false}
            />
          </button>
        );
      }
      case MapMarkerType.Keep: {
        const keepScale = 0.7;
        const keepImageWidth = markerWidth * 2 * keepScale;
        const keepBackdropWidth = markerWidth * 1.85 * keepScale;
        const keepBackdropHeight = markerWidth * 1.3 * keepScale;
        const combatFlameWidth = markerWidth * 2 * keepScale;
        const combatFlameOffset = markerWidth * 0.6 * keepScale;
        const keepLabelFontSize = Math.max(scaledSize(12), 9);
        // Keep art is never taller than it is wide (measured max h/w 1.00).
        const keepLabelAbove = labelOverflowsBottom(
          drawCoords.y,
          keepImageWidth / 2,
          keepLabelFontSize,
          labelBottomBound,
        );

        return (
          <div
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="keep-marker-container"
            style={{
              overflow: "hidden",
              transition: "all 0.3s ease",
              zIndex: 1,
            }}
          >
            <div
              style={{
                position: "absolute",
                left: `${drawCoords.x - 0}px`,
                top: `${drawCoords.y - 0}px`,
                transform: "translateX(-50%) translateY(-50%)",
                width: `${keepBackdropWidth}px`,
                height: `${keepBackdropHeight}px`,
                borderRadius: "999px",
                background:
                  "radial-gradient(circle, rgba(0,0,0,0.72) 0%, rgba(0,0,0,0.48) 48%, rgba(0,0,0,0) 74%)",
                zIndex: 2,
                pointerEvents: "none",
              }}
            />
            {marker.metadata?.isPlayerGuildKeep && (
              <div
                style={{
                  position: "absolute",
                  left: `${drawCoords.x - 0}px`,
                  top: `${drawCoords.y - markerWidth * 0.95 * keepScale}px`,
                  transform: "translateX(-50%) translateY(-50%)",
                  minWidth: `${Math.max(markerWidth * 1.2 * keepScale, 28)}px`,
                  padding: "2px 6px",
                  border: "1px solid rgba(245, 158, 11, 0.85)",
                  background:
                    "linear-gradient(180deg, rgba(38, 23, 5, 0.96) 0%, rgba(18, 12, 3, 0.96) 100%)",
                  color: "rgba(254, 240, 138, 0.98)",
                  fontSize: "11px",
                  lineHeight: 1.1,
                  textAlign: "center",
                  fontWeight: 700,
                  letterSpacing: "0.06em",
                  textTransform: "uppercase",
                  boxShadow:
                    "0 0 10px rgba(245, 158, 11, 0.35), 0 2px 4px rgba(0,0,0,0.8)",
                  zIndex: 4,
                  pointerEvents: "none",
                }}
              >
                Guild
              </div>
            )}
            {marker.metadata?.inCombat && (
              <img
                src={"/client/maps/objects/fire.webp"}
                className="flameAnim"
                alt="fire"
                style={{
                  position: "absolute",
                  left: `${drawCoords.x - 0}px`,
                  top: `${drawCoords.y - combatFlameOffset}px`,
                  transform: "translateX(-50%) translateY(-50%)",
                  width: `${combatFlameWidth}px`,
                  height: "auto",
                  display: "block",
                  zIndex: 2,
                }}
              />
            )}
            <div
              style={{
                position: "absolute",
                left: `${drawCoords.x - 0}px`,
                top: `${drawCoords.y - 0}px`,
                transform: "translateX(-50%) translateY(-50%)",
                width: `${keepImageWidth}px`,
                zIndex: 3,
              }}
            >
              <img
                src={getKeepPathSrc(marker)}
                alt={`Keep ${marker.name} ${marker.metadata?.realm}`}
                style={{
                  width: "100%",
                  height: "auto",
                  display: "block",
                  filter: getKeepDropShadow(),
                }}
              />
              {showLabel && marker.name && (
                <span
                  className={`btmap-marker-label ysabeauBold${
                    keepLabelAbove ? " btmap-marker-label-above" : ""
                  }`}
                  style={{ fontSize: `${keepLabelFontSize}px` }}
                >
                  {marker.name}
                </span>
              )}
            </div>
          </div>
        );
      }
      case MapMarkerType.LootRecommendation:
        return (
          <div
            key={marker.id}
            className="bg-black absolute text-sm border-neutral-200 "
            style={{
              zIndex: 3,
              left: `${drawCoords.x}px`,
              top: `${drawCoords.y}px`,
              width: `${scaledSize(32)}px`,
              height: `${scaledSize(32)}px`,
              transform: "translateX(-50%) translateY(-50%)",
              transition: "all 0.2s ease",
            }}
          >
            <Tooltip
              overlayClassName="pop-in pointer-events-none"
              destroyTooltipOnHide={true}
              placement="top"
              trigger={["hover"]}
              overlay={
                <ItemTooltip
                  playerLevel={playerInfo ? playerInfo.level : 12}
                  showIcon={false}
                  item={marker.metadata.item}
                />
              }
            >
              <div className="flex justify-start items-center w-full h-full">
                <div
                  style={{
                    background: getItemImageUrl2(marker.metadata.item.model, 1),
                  }}
                  className="mr-1 rounded-lg cursor-pointer border border-transparent w-[33px] h-[32px]"
                ></div>
              </div>
            </Tooltip>
          </div>
        );

      case MapMarkerType.Boss:
        return (
          <div
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="absolute cursor-pointer"
            style={{
              zIndex: 4,
              left: `${drawCoords.x}px`,
              top: `${drawCoords.y}px`,
              transform: "translateX(-50%) translateY(-50%)",
              transition: "all 0.2s ease",
            }}
            title={marker.name}
          >
            <div
              style={{
                position: "absolute",
                left: "50%",
                top: "50%",
                width: "18px",
                height: "1px",
                transform: "translate(-1px, -50%)",
                background:
                  "linear-gradient(90deg, rgba(208, 188, 128, 0.9), rgba(208, 188, 128, 0.35))",
                boxShadow: "0 1px 2px rgba(0,0,0,0.9)",
                pointerEvents: "none",
              }}
            />
            <div
              style={{
                position: "absolute",
                left: "50%",
                top: "50%",
                width: "6px",
                height: "6px",
                transform: "translate(-50%, -50%)",
                borderRadius: "999px",
                border: "1px solid rgba(225, 207, 150, 0.95)",
                background: "rgba(42, 34, 18, 0.95)",
                boxShadow:
                  "0 0 0 1px rgba(0,0,0,0.9), 0 0 4px rgba(235, 211, 139, 0.45)",
                pointerEvents: "none",
              }}
            />
            <div
              style={{
                position: "absolute",
                left: "18px",
                top: "50%",
                transform: "translateY(-50%)",
                minWidth: "42px",
                maxWidth: "132px",
                padding: "3px 9px 4px",
                borderRadius: "6px",
                border: "1px solid rgba(121, 107, 74, 0.96)",
                background:
                  "linear-gradient(180deg, rgba(35, 33, 26, 0.94) 0%, rgba(17, 16, 13, 0.96) 100%)",
                color: "rgba(246, 238, 210, 0.98)",
                fontFamily: "Georgia, 'Times New Roman', serif",
                fontSize: "13px",
                lineHeight: "15px",
                textAlign: "center",
                textShadow:
                  "0 1px 1px rgba(0,0,0,0.95), 0 0 4px rgba(255, 239, 189, 0.22)",
                boxShadow:
                  "inset 0 0 0 1px rgba(255,255,255,0.06), inset 0 1px 0 rgba(255,255,255,0.12), 0 2px 4px rgba(0,0,0,0.88), 0 0 5px rgba(238, 210, 139, 0.18)",
                whiteSpace: "normal",
                overflowWrap: "break-word",
              }}
            >
              {marker.name}
            </div>
          </div>
        );
      case MapMarkerType.EchoCamp:
        return (
          <div
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="port-camp-marker-container"
            style={{
              position: "absolute",
              left: `${drawCoords.x - 0}px`,
              top: `${drawCoords.y - 0}px`,
              transform: "translateX(-50%) translateY(-50%)",
              width: `${markerWidth}px`, // Town markers are larger than regular markers
              height: "auto",
              filter:
                "drop-shadow(0 0 1px rgba(255, 255, 255, 0.7)) drop-shadow(0 0 3px rgba(255, 215, 255, 0.5))",
              borderRadius: "10px",
              overflow: "hidden",
              transition: "all 0.3s ease",
              zIndex: 1,
            }}
          >
            <img
              src={`/client/maps/objects/lostsouls.webp`}
              alt="Port Camp"
              style={{
                width: "100%",
                height: "auto",
                display: "block",
              }}
            />
          </div>
        );
      case MapMarkerType.SharedLocation:
        return (
          <button
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="absolute z-40 flex -translate-x-1/2 -translate-y-1/2 items-center justify-center border border-yellow-200 bg-black/80 leading-none text-yellow-200 shadow-[0_0_8px_rgba(250,204,21,0.8)]"
            style={{
              left: `${drawCoords.x}px`,
              top: `${drawCoords.y}px`,
              width: `${scaledSize(22)}px`,
              height: `${scaledSize(22)}px`,
              fontSize: `${Math.max(scaledSize(16), 10)}px`,
            }}
            title={marker.name}
          >
            +
          </button>
        );
      case MapMarkerType.MapPing:
        return (
          <button
            key={marker.id}
            onClick={() => setSelectedMarker(marker)}
            className="absolute z-50 -translate-x-1/2 -translate-y-1/2 cursor-pointer"
            style={{
              left: `${drawCoords.x}px`,
              top: `${drawCoords.y}px`,
              width: `${scaledSize(52)}px`,
              height: `${scaledSize(52)}px`,
              filter:
                "drop-shadow(0 0 2px rgba(255,255,255,0.95)) drop-shadow(0 0 12px rgba(250,204,21,0.95)) drop-shadow(0 2px 3px rgba(0,0,0,0.95))",
            }}
            title={marker.name}
          >
            <span
              className="absolute left-1/2 top-1/2 -translate-x-1/2 -translate-y-1/2 animate-ping rounded-full border border-yellow-200/90 bg-yellow-300/20"
              style={{
                width: `${scaledSize(46)}px`,
                height: `${scaledSize(46)}px`,
              }}
            />
            <img
              src="/client/maps/objects/map_ping_marker_96.webp"
              alt="Group map ping"
              className="relative h-full w-full object-contain"
              draggable={false}
            />
          </button>
        );
    }
    return <div className="bg-red-500 text-white" key={marker.id}></div>;
  })();

  return (
    <>
      {isFocused && (
        <div
          className="btmap-focused-marker"
          style={{
            left: `${drawCoords.x}px`,
            top: `${drawCoords.y}px`,
            width: `${Math.max(markerWidth * 2.1, 34)}px`,
            height: `${Math.max(markerWidth * 2.1, 34)}px`,
          }}
        >
          <div className="btmap-focused-marker-ring" />
          <div className="btmap-focused-marker-corner btmap-focused-marker-corner-tl" />
          <div className="btmap-focused-marker-corner btmap-focused-marker-corner-tr" />
          <div className="btmap-focused-marker-corner btmap-focused-marker-corner-bl" />
          <div className="btmap-focused-marker-corner btmap-focused-marker-corner-br" />
        </div>
      )}
      <div
        onMouseDownCapture={stopMarkerEvent}
        onPointerDownCapture={stopMarkerEvent}
        onClick={stopMarkerEvent}
      >
        {markerElement}
      </div>
    </>
  );
}
