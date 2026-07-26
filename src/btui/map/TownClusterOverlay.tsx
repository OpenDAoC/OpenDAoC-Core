import { useMemo } from "react";
import { MapZone } from "../../models/MapZone";
import { MapMarker } from "../../models/Quest";
import UIMapMarker from "../components/MapMarker";
import { MAP_RENDER_SIZE } from "./mapCoordinates";
import { getRadialSlots, TownCluster } from "./townClustering";

const FAN_ICON_WIDTH = 30;

interface TownClusterOverlayProps {
  cluster: TownCluster;
  isOpen: boolean;
  currentMap: MapZone | undefined;
  sizeScale: number;
  townWidth: number;
  onOpen: () => void;
  onClose: () => void;
  onSelectMarker: (marker: MapMarker) => void;
  onSelectTown: (marker: MapMarker) => void;
}

/**
 * Hover target sitting on top of a town. Closed it is barely more than the town
 * icon; open it grows to cover the fanned-out ring so the pointer can travel
 * from the town to any icon without the group collapsing underneath it.
 */
const TownClusterOverlay: React.FC<TownClusterOverlayProps> = ({
  cluster,
  isOpen,
  currentMap,
  sizeScale,
  townWidth,
  onOpen,
  onClose,
  onSelectMarker,
  onSelectTown,
}) => {
  const iconSize = FAN_ICON_WIDTH * sizeScale;
  const slots = useMemo(
    () =>
      getRadialSlots(
        cluster.members.length,
        iconSize,
        Math.max(townWidth * 0.62, iconSize * 1.15),
        {
          center: cluster.townCoords,
          bounds: { width: MAP_RENDER_SIZE, height: MAP_RENDER_SIZE },
        },
      ),
    [
      cluster.members.length,
      cluster.townCoords.x,
      cluster.townCoords.y,
      iconSize,
      townWidth,
    ],
  );

  const outerRadius = slots.reduce(
    (max, slot) => Math.max(max, Math.hypot(slot.x, slot.y)),
    0,
  );
  const hitRadius = isOpen
    ? outerRadius + iconSize * 0.85
    : Math.max(townWidth * 0.55, 16);
  const badgeOffset = Math.max(townWidth * 0.3, 12);

  return (
    <div
      className="btmap-town-cluster"
      style={{
        left: `${cluster.townCoords.x}px`,
        top: `${cluster.townCoords.y}px`,
        width: `${hitRadius * 2}px`,
        height: `${hitRadius * 2}px`,
      }}
      onMouseEnter={onOpen}
      onMouseLeave={onClose}
      onClick={(event) => {
        if (isOpen) return;
        event.stopPropagation();
        onSelectTown(cluster.town);
      }}
    >
      {isOpen && (
        <div
          className="btmap-town-cluster-halo"
          style={{
            width: `${(outerRadius + iconSize * 0.72) * 2}px`,
            height: `${(outerRadius + iconSize * 0.72) * 2}px`,
            left: `${hitRadius}px`,
            top: `${hitRadius}px`,
          }}
        />
      )}

      {!isOpen && (
        <span
          className="btmap-town-cluster-count ysabeauBold"
          style={{
            left: `${hitRadius + badgeOffset}px`,
            top: `${hitRadius + badgeOffset}px`,
            fontSize: `${Math.max(11 * sizeScale, 9)}px`,
          }}
        >
          {cluster.members.length}
        </span>
      )}

      {isOpen &&
        slots.map((slot, index) => {
          const member = cluster.members[index];
          if (!member) return null;

          return (
            <div
              key={member.marker.id}
              className="btmap-town-cluster-slot"
              style={{
                left: `${hitRadius + slot.x - member.coords.x}px`,
                top: `${hitRadius + slot.y - member.coords.y}px`,
              }}
            >
              <UIMapMarker
                currentMap={currentMap}
                marker={member.marker}
                setSelectedMarker={() => onSelectMarker(member.marker)}
                width={FAN_ICON_WIDTH}
                sizeScale={sizeScale}
              />
            </div>
          );
        })}
    </div>
  );
};

export default TownClusterOverlay;
