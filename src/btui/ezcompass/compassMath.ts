/**
 * Bearings for the compass.
 *
 * DAoC headings run 0-4095 and turn clockwise from south: 0 is south, 1024
 * west, 2048 north, 3072 east. That is the same convention the player arrow on
 * BTMap is drawn with (`getPlayerMarkerRotation`), so the two always agree
 * about which way the character is looking.
 *
 * Zone coordinates are x-east / y-south, which is also how BTMap draws them -
 * screen right is +x and screen down is +y - so a bearing computed here reads
 * the same way round as the map does.
 */

export const HEADING_UNITS = 4096;

/** Wrap to [0, 360). */
export const normalizeBearing = (degrees: number) =>
  ((degrees % 360) + 360) % 360;

/** Wrap to (-180, 180], i.e. how far off centre and to which side. */
export const relativeBearing = (degrees: number) => {
  const wrapped = normalizeBearing(degrees);
  return wrapped > 180 ? wrapped - 360 : wrapped;
};

/** Compass bearing (0 N, 90 E, 180 S, 270 W) the character is looking along. */
export const headingToBearing = (heading: number | undefined) => {
  if (!Number.isFinite(heading)) return 0;
  return normalizeBearing(180 + ((heading as number) / HEADING_UNITS) * 360);
};

/** Compass bearing from one zone position to another. */
export const bearingBetween = (
  from: { x: number; y: number },
  to: { x: number; y: number },
) =>
  normalizeBearing((Math.atan2(to.x - from.x, from.y - to.y) * 180) / Math.PI);

export const distanceBetween = (
  from: { x: number; y: number },
  to: { x: number; y: number },
) => Math.hypot(to.x - from.x, to.y - from.y);

/**
 * Where a bearing sits across the ribbon, as a fraction of its width: 0 is the
 * left edge, 0.5 dead ahead, 1 the right edge. Values outside 0..1 are behind
 * the character and are the caller's to pin or drop.
 */
export const bearingToRibbonFraction = (
  bearing: number,
  facingBearing: number,
  fieldOfView: number,
) => 0.5 + relativeBearing(bearing - facingBearing) / fieldOfView;

export const CARDINALS = [
  { bearing: 0, label: "N" },
  { bearing: 45, label: "NE" },
  { bearing: 90, label: "E" },
  { bearing: 135, label: "SE" },
  { bearing: 180, label: "S" },
  { bearing: 225, label: "SW" },
  { bearing: 270, label: "W" },
  { bearing: 315, label: "NW" },
] as const;

export interface CompassTick {
  key: string;
  label?: string;
  /** Position across the ribbon, 0 (left) to 1 (right). */
  fraction: number;
  major: boolean;
}

/**
 * The ticks visible in the ribbon right now. Every gradation is emitted three
 * times - once for the turn before, once for this one, once for the next - so
 * a ribbon straddling north still shows the marks either side of it instead of
 * a gap where the bearing wrapped.
 */
export const buildCompassTicks = (
  facingBearing: number,
  fieldOfView: number,
  minorStepDegrees = 15,
): CompassTick[] => {
  const ticks: CompassTick[] = [];
  const halfFov = fieldOfView / 2;

  for (let bearing = 0; bearing < 360; bearing += minorStepDegrees) {
    const offset = relativeBearing(bearing - facingBearing);
    if (Math.abs(offset) > halfFov) continue;

    const cardinal = CARDINALS.find((entry) => entry.bearing === bearing);
    ticks.push({
      key: `tick-${bearing}`,
      label: cardinal?.label,
      fraction: 0.5 + offset / fieldOfView,
      major: cardinal != null,
    });
  }

  return ticks;
};
