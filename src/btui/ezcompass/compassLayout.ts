import { bearingToRibbonFraction } from "./compassMath";
import type { CompassSettings } from "./compassSettings";
import type { CompassTarget } from "./useCompassMarkers";

/** Icon size at the player's feet, in px before the window scale. */
export const COMPASS_ICON_SIZE = 26;

/** How much of that size a marker at the very edge of range keeps. */
const FAR_ICON_SCALE = 0.72;
const FAR_OPACITY = 0.45;
const PINNED_OPACITY_FACTOR = 0.55;

/** Icons this close together are the same direction as far as a player is
 *  concerned, so only the one that matters most is drawn. */
const MIN_SEPARATION_RATIO = 0.85;

/** A pinned edge is a hint that something is behind you, not a second list. */
const MAX_PINNED_PER_SIDE = 2;

export interface PlacedCompassMarker {
  target: CompassTarget;
  /** Centre of the icon, in px from the ribbon's left edge. */
  x: number;
  size: number;
  opacity: number;
  /** Set when the marker is off the arc and held against an edge. */
  pinnedSide?: "left" | "right";
}

const nearness = (distance: number, range: number) =>
  range <= 0 ? 0 : Math.min(1, Math.max(0, distance / range));

/**
 * Lay the targets out across a ribbon `width` px wide.
 *
 * Nearest wins a contested slice of the ribbon, except that a quest goal is
 * never hidden behind a bind stone: the ordering is by importance first and
 * distance second, and the first icon to claim a slice keeps it.
 */
export const layoutCompassMarkers = (
  targets: CompassTarget[],
  facingBearing: number,
  settings: CompassSettings,
  width: number,
): PlacedCompassMarker[] => {
  const iconSize = COMPASS_ICON_SIZE;
  const minSeparation = iconSize * MIN_SEPARATION_RATIO;
  const edgeInset = iconSize * 0.6;
  // Pinned slots sit a touch further apart than the crowding test demands, so
  // a slot never lands exactly on the threshold and fails it to rounding.
  const pinnedSlotGap = minSeparation * 1.1;

  const visible = targets
    .filter(
      (target) =>
        target.distance <= settings.range &&
        settings.markerVisibility[target.marker.type] === true,
    )
    .sort((a, b) =>
      a.priority === b.priority
        ? a.distance - b.distance
        : b.priority - a.priority,
    );

  const placed: PlacedCompassMarker[] = [];
  const claimedX: number[] = [];
  const pinnedCount = { left: 0, right: 0 };

  for (const target of visible) {
    const far = nearness(target.distance, settings.range);
    const size = iconSize * (1 - (1 - FAR_ICON_SCALE) * far);
    const opacity = 1 - (1 - FAR_OPACITY) * far;
    const fraction = bearingToRibbonFraction(
      target.bearing,
      facingBearing,
      settings.fieldOfView,
    );

    if (fraction < 0 || fraction > 1) {
      if (!settings.pinOffScreen) continue;

      const side = fraction < 0 ? "left" : "right";

      // Step inward until a slot is free: a marker just inside the same edge
      // of the arc may already be sitting where the first pin would go.
      let slot = pinnedCount[side];
      let x: number | null = null;
      while (slot < MAX_PINNED_PER_SIDE) {
        const candidate =
          side === "left"
            ? edgeInset + slot * pinnedSlotGap
            : width - edgeInset - slot * pinnedSlotGap;
        if (
          !claimedX.some((taken) => Math.abs(taken - candidate) < minSeparation)
        ) {
          x = candidate;
          break;
        }
        slot += 1;
      }
      if (x == null) continue;

      pinnedCount[side] = slot + 1;
      claimedX.push(x);
      placed.push({
        target,
        x,
        size,
        opacity: opacity * PINNED_OPACITY_FACTOR,
        pinnedSide: side,
      });
      continue;
    }

    const x = Math.min(
      width - edgeInset,
      Math.max(edgeInset, fraction * width),
    );
    if (claimedX.some((taken) => Math.abs(taken - x) < minSeparation)) continue;

    claimedX.push(x);
    placed.push({ target, x, size, opacity });
  }

  // Drawn left to right so the DOM order matches what the player sees, which
  // keeps overlapping icons stacking predictably.
  return placed.sort((a, b) => a.x - b.x);
};

/** Distances read as whole units up close and as thousands past that, which is
 *  the precision a player can act on without the label jittering every step. */
export const formatCompassDistance = (distance: number) =>
  distance >= 1000
    ? `${(distance / 1000).toFixed(1)}k`
    : `${Math.round(distance)}`;
