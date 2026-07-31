import {
  labelOverflowsBottom,
  TOWN_LABEL_FONT_SIZE,
  TOWN_LABEL_GAP,
} from "../components/MapMarker";
import { MAP_RENDER_SIZE } from "./mapCoordinates";
import { TownCluster } from "./townClustering";

// Pushes the badge out by the same 8px the town name gained, keeping both clear
// of quest icons that pile up on the town.
const BADGE_EXTRA_OFFSET_X = 16;

interface TownClusterBadgeProps {
  cluster: TownCluster;
  sizeScale: number;
  townWidth: number;
}

/**
 * Count of everything that belongs to a town, pinned to its icon. Purely a
 * hint that clicking the town opens the list — the town marker underneath
 * handles the click, so this never takes the pointer.
 */
const TownClusterBadge: React.FC<TownClusterBadgeProps> = ({
  cluster,
  sizeScale,
  townWidth,
}) => {
  const badgeOffsetX = Math.max(townWidth * 0.3, 12) + BADGE_EXTRA_OFFSET_X;
  const badgeOffsetY = Math.max(townWidth * 0.3, 12);
  // A town near the bottom edge flips its name above the icon; the badge hangs
  // below by default and would clip the same way, so it follows the name up.
  const sitsAboveTown = labelOverflowsBottom(
    cluster.townCoords.y,
    townWidth / 2 + TOWN_LABEL_GAP,
    Math.max(TOWN_LABEL_FONT_SIZE * sizeScale, 9),
    MAP_RENDER_SIZE,
  );

  return (
    <span
      className="btmap-town-cluster-count ysabeauBold"
      style={{
        left: `${cluster.townCoords.x + badgeOffsetX}px`,
        top: `${
          cluster.townCoords.y + (sitsAboveTown ? -badgeOffsetY : badgeOffsetY)
        }px`,
        fontSize: `${Math.max(11 * sizeScale, 9)}px`,
        zIndex: 4600,
      }}
    >
      {cluster.members.length}
    </span>
  );
};

export default TownClusterBadge;
