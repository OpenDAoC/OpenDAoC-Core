import { useMemo, useRef } from "react";
import { MapMarker } from "../../models/Quest";
import { getItemImageUrl2 } from "../../util";
import Tooltip from "rc-tooltip";
import OverlayItemTooltip from "./OverlayItemTooltip";
import { MapZone } from "../../models/MapZone";
import { usePlayerInfo } from "./PlayerInfoProvider";
import { getMapMarkerDrawCoords } from "../map/mapCoordinates";
import {
  getDungeonMarkerImage,
  getDungeonMarkerAspectRatio,
  getDungeonMarkerScale,
  getKeepMarkerImage,
  getRealmGlow,
  getRelicTempleImage,
} from "../map/markerArt";
import { BTTooltip } from "../design-system";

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
  EnemyMark = "EnemyMark",
  /** A living objective monster in the player's time trial. */
  TrialMob = "TrialMob",
}

const serviceMarkerConfig: Partial<
  Record<MapMarkerType, { src: string; alt: string; glow: string }>
> = {
  [MapMarkerType.ClassTrainer]: {
    src: "/client/maps/objects/class_trainer.webp",
    alt: "Class Trainer",
    glow: "rgba(125,211,252,0.6)",
  },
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

const MARKER_ICON_SCALE = 0.5;

const CAMP_OWNER_EMBLEMS: Partial<
  Record<number, { src: string; name: string }>
> = {
  1: { src: "/client/ui/albion_cup.webp", name: "Albion" },
  2: { src: "/client/ui/midgard_hammer.webp", name: "Midgard" },
  3: { src: "/client/ui/hibernia_tree.webp", name: "Hibernia" },
};

const CAMP_OWNER_EMBLEM_SCALE = 0.6;

const AREA_TASK_ICON_SCALE = 0.65;
const MARKER_DISC_RATIO = 1.1;
/** Mirrors the offset `.btmap-marker-label-town` adds in shared.css. */
export const TOWN_LABEL_GAP = 10;
/** Type size of a town's name label, before the map's marker scaling. */
export const TOWN_LABEL_FONT_SIZE = 15;

const markerDiscStyle: React.CSSProperties = {
  borderRadius: "999px",
  border: "1px solid rgba(121, 107, 74, 0.75)",
  background:
    "linear-gradient(180deg, rgba(35, 33, 26, 0.78) 0%, rgba(17, 16, 13, 0.82) 100%)",
  boxShadow: "inset 0 1px 0 rgba(255,255,255,0.08), 0 2px 4px rgba(0,0,0,0.65)",
};

/**
 * Small icons get lost against busy terrain at full size, so NPC and quest
 * markers draw at half scale on a translucent disc modelled on the named-mob
 * name badge.
 */
const MarkerIconDisc = ({
  src,
  alt,
  title,
  iconWidth,
  x,
  y,
  zIndex,
  hoverLabel,
  onClick,
}: {
  src: string;
  alt: string;
  title?: string;
  iconWidth: number;
  x: number;
  y: number;
  zIndex: number;
  /** Name shown on hover, in a tooltip portalled clear of the map's layers. */
  hoverLabel?: string;
  onClick: () => void;
}) => {
  const discSize = iconWidth * MARKER_DISC_RATIO;

  const disc = (
    <BTTooltip tooltip={title}>
      <div
        onClick={onClick}
        className="absolute flex cursor-pointer items-center justify-center"
        style={{
          ...markerDiscStyle,
          left: `${x}px`,
          top: `${y}px`,
          width: `${discSize}px`,
          height: `${discSize}px`,
          transform: "translateX(-50%) translateY(-50%)",
          zIndex,
        }}
      >
        <img
          src={src}
          alt={alt}
          draggable={false}
          style={{
            width: `${iconWidth}px`,
            height: "auto",
            display: "block",
          }}
        />
      </div>
    </BTTooltip>
  );

  if (!hoverLabel) {
    return disc;
  }

  // The map stacks fog and marker layers above these icons, so an in-place
  // label has to fight the stacking order. A tooltip rendered into the body
  // sidesteps that entirely.
  return (
    <Tooltip
      overlayClassName="pop-in pointer-events-none"
      destroyTooltipOnHide={true}
      placement="top"
      trigger={["hover"]}
      getTooltipContainer={() => document.body}
      overlay={
        <div className="ysabeauBold border border-[#796b4a] bg-black px-2 py-1 text-[13px] text-[#f6eed2]">
          {hoverLabel}
        </div>
      }
    >
      {disc}
    </Tooltip>
  );
};

export const serviceMarkerTypes = new Set<MapMarkerType>(
  Object.keys(serviceMarkerConfig) as MapMarkerType[],
);

const campMarkerTypes = new Set<MapMarkerType>([
  MapMarkerType.SupplyCamp,
  MapMarkerType.ScoutCamp,
]);

/** Service markers that sit on an actual NPC, i.e. everything but the camps. */
export const npcMarkerTypes = new Set<MapMarkerType>(
  [...serviceMarkerTypes].filter((type) => !campMarkerTypes.has(type)),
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
export const labelOverflowsBottom = (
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
        let rotation = accumulatedRotationRef.current ?? rawRotation;
        if (Number.isFinite(marker.heading)) {
          const previous = accumulatedRotationRef.current;
          if (previous == null) {
            rotation = rawRotation;
          } else {
            let delta = (((rawRotation - previous) % 360) + 360) % 360;
            if (delta > 180) delta -= 360;
            rotation = previous + delta;
          }
          accumulatedRotationRef.current = rotation;
        }

        const markerSize = markerWidth * 0.28;

        return (
          <BTTooltip key={marker.id} tooltip={marker.name || "You"}>
            <div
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
            >
              <svg
                viewBox="0 0 32 32"
                className="h-full w-full"
                style={{
                  transform: `rotate(${rotation}deg)`,
                  transformOrigin: "50% 50%",
                  transition: "transform 90ms linear",
                  willChange: "transform",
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
          </BTTooltip>
        );
      }

      case MapMarkerType.TrialMob:
        // Hundreds per trial: a plain dot that never takes clicks or covers other markers.
        return (
          <div
            key={marker.id}
            aria-hidden="true"
            className="pointer-events-none absolute z-20 -translate-x-1/2 -translate-y-1/2 rounded-full border border-black/70 bg-red-500"
            style={{
              left: `${drawCoords.x}px`,
              top: `${drawCoords.y}px`,
              width: `${scaledSize(8)}px`,
              height: `${scaledSize(8)}px`,
              boxShadow: "0 0 4px rgba(239,68,68,0.8)",
            }}
          />
        );

      case MapMarkerType.GroupMember:
        return (
          <BTTooltip key={marker.id} tooltip={marker.name || "Group member"}>
            <button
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
          </BTTooltip>
        );

      case MapMarkerType.QuestAccept:
        return (
          <MarkerIconDisc
            key={marker.id}
            src={
              marker.metadata?.isAreaTask
                ? "/client/maps/objects/area_task_icon.webp"
                : "/client/maps/objects/quest_accept_icon.webp"
            }
            alt={marker.metadata?.isAreaTask ? "Area task" : "Quest available"}
            title={marker.name}
            iconWidth={markerWidth * AREA_TASK_ICON_SCALE}
            x={drawCoords.x}
            y={drawCoords.y}
            zIndex={24}
            onClick={() => setSelectedMarker(marker)}
          />
        );
      case MapMarkerType.QuestFinish:
        return (
          <MarkerIconDisc
            key={marker.id}
            src="/client/maps/objects/quest_finish_icon.webp"
            alt="Quest turn-in"
            title={marker.name}
            iconWidth={markerWidth * MARKER_ICON_SCALE}
            x={drawCoords.x}
            y={drawCoords.y}
            zIndex={25}
            onClick={() => setSelectedMarker(marker)}
          />
        );
      case MapMarkerType.QuestStepGoal:
        return (
          <BTTooltip key={marker.id} tooltip={marker.name}>
            <button
              aria-label={marker.name}
              onClick={() => setSelectedMarker(marker)}
              className="absolute z-20 -translate-x-1/2 -translate-y-1/2 rounded-full border border-white bg-red-600 shadow-[0_0_10px_3px_rgba(255,0,0,0.95)]"
              style={{
                left: `${drawCoords.x}px`,
                top: `${drawCoords.y}px`,
                width: `${scaledSize(12)}px`,
                height: `${scaledSize(12)}px`,
              }}
            />
          </BTTooltip>
        );
      case MapMarkerType.ClassTrainer:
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
        if (campMarkerTypes.has(marker.type)) {
          const owner = CAMP_OWNER_EMBLEMS[Number(marker.metadata?.realm)];
          return (
            <BTTooltip
              key={marker.id}
              tooltip={`${marker.name} — ${owner?.name ?? "Unclaimed"}`}
            >
              <div
                onClick={() => setSelectedMarker(marker)}
                className="absolute z-20 cursor-pointer"
                style={{
                  left: `${drawCoords.x}px`,
                  top: `${drawCoords.y}px`,
                  width: `${markerWidth}px`,
                  transform: "translateX(-50%) translateY(-50%)",
                }}
              >
                <img
                  src={config.src}
                  alt={config.alt}
                  style={{
                    width: "100%",
                    height: "auto",
                    display: "block",
                    filter: `drop-shadow(0 0 1px rgba(255,255,255,0.95)) drop-shadow(0 0 3px ${config.glow}) drop-shadow(0 2px 2px rgba(0,0,0,0.95))`,
                  }}
                />
                {owner && (
                  <img
                    src={owner.src}
                    alt={`${owner.name} controlled`}
                    className="absolute -top-px object-contain"
                    style={{
                      right: `-${markerWidth * CAMP_OWNER_EMBLEM_SCALE * 0.65}px`,
                      width: `${markerWidth * CAMP_OWNER_EMBLEM_SCALE}px`,
                      height: `${markerWidth * CAMP_OWNER_EMBLEM_SCALE}px`,
                      maxWidth: "none",
                      filter:
                        "drop-shadow(0 0 1px rgba(255,255,255,0.95)) drop-shadow(0 2px 2px rgba(0,0,0,0.95))",
                    }}
                  />
                )}
              </div>
            </BTTooltip>
          );
        }

        return (
          <MarkerIconDisc
            key={marker.id}
            src={config.src}
            alt={config.alt}
            title={marker.name}
            iconWidth={markerWidth * MARKER_ICON_SCALE}
            x={drawCoords.x}
            y={drawCoords.y}
            zIndex={20}
            onClick={() => setSelectedMarker(marker)}
          />
        );
      }
      case MapMarkerType.EnemyMark: {
        const enemy = CAMP_OWNER_EMBLEMS[Number(marker.metadata?.enemyRealm)];
        if (!enemy) return null;
        const groupSizes: number[] = Array.isArray(marker.metadata?.groupSizes)
          ? marker.metadata.groupSizes
          : [];
        const place = marker.metadata?.polygonName;
        return (
          <MarkerIconDisc
            key={marker.id}
            src={enemy.src}
            alt={`${enemy.name} groups sighted`}
            hoverLabel={`${enemy.name} groups${place ? ` in ${place}` : ""}: ${groupSizes.join(", ")}`}
            iconWidth={markerWidth * CAMP_OWNER_EMBLEM_SCALE}
            x={drawCoords.x}
            y={drawCoords.y}
            zIndex={26}
            onClick={() => setSelectedMarker(marker)}
          />
        );
      }
      case MapMarkerType.Gravestone:
        return (
          <BTTooltip key={marker.id} tooltip={marker.name}>
            <div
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
            >
              <img
                src="/client/maps/objects/gravestone_marker.webp"
                alt="Gravestone"
                className="h-auto w-full object-contain"
                draggable={false}
              />
            </div>
          </BTTooltip>
        );
      case MapMarkerType.EmptyLot:
        return (
          <BTTooltip key={marker.id} tooltip={marker.name}>
            <div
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
            >
              <img
                src="/client/maps/objects/empty_lot_marker.webp"
                alt="Empty lot"
                className="h-auto w-full object-contain"
                draggable={false}
              />
            </div>
          </BTTooltip>
        );
      case MapMarkerType.Town: {
        if (!marker.imagePath) return null;
        const labelFontSize = Math.max(scaledSize(TOWN_LABEL_FONT_SIZE), 9);
        // Town art is never taller than it is wide (measured max h/w 1.02), so
        // markerWidth stands in for the container height without a layout read.
        // The extra gap of `.btmap-marker-label-town` counts toward the reach.
        const labelAbove = labelOverflowsBottom(
          drawCoords.y,
          markerWidth / 2 + TOWN_LABEL_GAP,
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
                className={`btmap-marker-label btmap-marker-label-town ysabeauBold${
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
        const dungeonMarkerWidth = markerWidth * getDungeonMarkerScale(marker);
        const dungeonMarkerHeight =
          dungeonMarkerWidth * getDungeonMarkerAspectRatio(marker);
        const dungeonLabelFontSize = Math.max(scaledSize(15), 9);
        const dungeonLabelAbove = labelOverflowsBottom(
          drawCoords.y,
          dungeonMarkerHeight / 2,
          dungeonLabelFontSize,
          labelBottomBound,
        );

        return (
          <BTTooltip key={marker.id} tooltip={marker.name}>
            <div
              onClick={() => setSelectedMarker(marker)}
              className="absolute z-[20] cursor-pointer"
              style={{
                left: `${drawCoords.x}px`,
                top: `${drawCoords.y}px`,
                width: `${dungeonMarkerWidth}px`,
                transform: "translateX(-50%) translateY(-50%)",
              }}
            >
              <img
                src={getDungeonMarkerImage(marker)}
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
          </BTTooltip>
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
        const templeImage = getRelicTempleImage(realm);
        const realmGlow = getRealmGlow(realm);
        const templeWidth = markerWidth * 1.2;
        const templeLabelFontSize = Math.max(scaledSize(15), 9);
        const templeLabelAbove = labelOverflowsBottom(
          drawCoords.y,
          templeWidth / 2,
          templeLabelFontSize,
          labelBottomBound,
        );

        return (
          <BTTooltip key={marker.id} tooltip={marker.name}>
            <button
              onClick={() => setSelectedMarker(marker)}
              className="absolute z-20 cursor-pointer"
              style={{
                left: `${drawCoords.x}px`,
                top: `${drawCoords.y}px`,
                width: `${templeWidth}px`,
                transform: "translateX(-50%) translateY(-50%)",
                filter: `drop-shadow(0 0 2px rgba(255,255,255,0.75)) drop-shadow(0 0 7px ${realmGlow}) drop-shadow(0 2px 2px rgba(0,0,0,0.95))`,
              }}
            >
              <span className="pointer-events-none absolute left-1/2 top-1/2 block h-[64%] w-[72%] -translate-x-1/2 -translate-y-1/2 rounded-full border border-yellow-200/80 bg-black/45 shadow-[0_0_8px_rgba(250,204,21,0.75)]" />
              <img
                src={templeImage}
                alt="Relic temple"
                className="relative h-auto w-full object-contain"
                draggable={false}
              />
              {showLabel && marker.name && (
                <span
                  className={`btmap-marker-label ysabeauBold${
                    templeLabelAbove ? " btmap-marker-label-above" : ""
                  }`}
                  style={{ fontSize: `${templeLabelFontSize}px` }}
                >
                  {marker.name}
                </span>
              )}
            </button>
          </BTTooltip>
        );
      }
      case MapMarkerType.Keep: {
        const keepScale = 0.7;
        const keepImageWidth = markerWidth * 2 * keepScale;
        const keepBackdropWidth = markerWidth * 1.85 * keepScale;
        const keepBackdropHeight = markerWidth * 1.3 * keepScale;
        const combatFlameWidth = markerWidth * 2 * keepScale;
        const combatFlameOffset = markerWidth * 0.6 * keepScale;
        const keepLabelFontSize = Math.max(scaledSize(15), 9);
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
                src={getKeepMarkerImage(marker)}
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
            <OverlayItemTooltip
              placement="top"
              playerLevel={playerInfo ? playerInfo.level : 12}
              showIcon={false}
              item={marker.metadata.item}
            >
              <div className="flex justify-start items-center w-full h-full">
                <div
                  style={{
                    background: getItemImageUrl2(marker.metadata.item.model, 1),
                  }}
                  className="mr-1 rounded-lg cursor-pointer border border-transparent w-[33px] h-[32px]"
                ></div>
              </div>
            </OverlayItemTooltip>
          </div>
        );

      case MapMarkerType.Boss:
        return (
          <MarkerIconDisc
            key={marker.id}
            src="/client/maps/objects/named_icon.webp"
            alt="Named monster"
            iconWidth={markerWidth * MARKER_ICON_SCALE}
            x={drawCoords.x}
            y={drawCoords.y}
            zIndex={4}
            hoverLabel={marker.name}
            onClick={() => setSelectedMarker(marker)}
          />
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
          <BTTooltip key={marker.id} tooltip={marker.name}>
            <button
              onClick={() => setSelectedMarker(marker)}
              className="absolute z-40 flex -translate-x-1/2 -translate-y-1/2 items-center justify-center border border-yellow-200 bg-black/80 leading-none text-yellow-200 shadow-[0_0_8px_rgba(250,204,21,0.8)]"
              style={{
                left: `${drawCoords.x}px`,
                top: `${drawCoords.y}px`,
                width: `${scaledSize(22)}px`,
                height: `${scaledSize(22)}px`,
                fontSize: `${Math.max(scaledSize(16), 10)}px`,
              }}
            >
              +
            </button>
          </BTTooltip>
        );
      case MapMarkerType.MapPing:
        return (
          <BTTooltip key={marker.id} tooltip={marker.name}>
            <button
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
          </BTTooltip>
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
