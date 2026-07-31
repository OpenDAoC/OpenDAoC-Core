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

  return (
    <span
      className="btmap-town-cluster-count ysabeauBold"
      style={{
        left: `${cluster.townCoords.x + badgeOffsetX}px`,
        top: `${cluster.townCoords.y + badgeOffsetY}px`,
        fontSize: `${Math.max(11 * sizeScale, 9)}px`,
        zIndex: 4600,
      }}
    >
      {cluster.members.length}
    </span>
  );
};

export default TownClusterBadge;
