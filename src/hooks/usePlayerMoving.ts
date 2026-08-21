import { useEffect, useRef, useState } from "react";

import {
  usePlayerPositionSamples,
  type PlayerPosition,
} from "./usePlayerPosition";

/** Coordinates never drift while a character stands still, so anything past a
 *  single game unit is the player actually going somewhere. */
const MOVEMENT_EPSILON = 1;

/**
 * How long the coordinates have to hold still before the player counts as
 * stopped. Samples arrive at 10 Hz and a standing character produces identical
 * ones, so this is only the delay before a stop is believed - long enough that
 * a stutter in the feed does not read as a stop, short enough to feel immediate.
 */
export const PLAYER_STOPPED_DELAY_MS = 350;

const hasCoordinates = (position: PlayerPosition): boolean =>
  position.x != null && position.y != null && position.z != null;

const movedBetween = (from: PlayerPosition, to: PlayerPosition): boolean =>
  Math.abs((to.x ?? 0) - (from.x ?? 0)) > MOVEMENT_EPSILON ||
  Math.abs((to.y ?? 0) - (from.y ?? 0)) > MOVEMENT_EPSILON ||
  Math.abs((to.z ?? 0) - (from.z ?? 0)) > MOVEMENT_EPSILON;

/**
 * Whether the player's coordinates are changing right now.
 *
 * Built on the same live position feed the map draws its player marker from.
 * The samples are read through refs, so a caller only re-renders when movement
 * starts or stops rather than on every sample.
 *
 * `enabled` is false for a window that has not opted into anything movement
 * driven: it keeps the hook's own state out of that window's renders entirely.
 */
export function usePlayerMoving(enabled: boolean): boolean {
  const [moving, setMoving] = useState(false);
  const lastPosition = useRef<PlayerPosition | null>(null);
  const stopTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  usePlayerPositionSamples((position) => {
    if (!enabled || !hasCoordinates(position)) return;

    const previous = lastPosition.current;
    lastPosition.current = position;
    if (!previous || !movedBetween(previous, position)) return;

    setMoving(true);
    if (stopTimer.current) clearTimeout(stopTimer.current);
    stopTimer.current = setTimeout(
      () => setMoving(false),
      PLAYER_STOPPED_DELAY_MS,
    );
  });

  useEffect(() => {
    if (enabled) return;

    // Turning the feature off mid-run must not leave the window stuck in
    // whatever movement was doing to it.
    lastPosition.current = null;
    setMoving(false);
  }, [enabled]);

  useEffect(
    () => () => {
      if (stopTimer.current) clearTimeout(stopTimer.current);
    },
    [],
  );

  return moving;
}
